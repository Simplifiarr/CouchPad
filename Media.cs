using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Control;

namespace CouchPad;

/// <summary>Now playing (from Windows' media controls), transport buttons and the PC master volume.</summary>
static class Media
{
    public sealed record State(int Vol, bool Muted, string Title, string Artist, string App, bool Playing,
        double Pos, double Dur, bool HasSession);

    static GlobalSystemMediaTransportControlsSessionManager? manager;
    static readonly SemaphoreSlim gate = new(1, 1);

    static async Task<GlobalSystemMediaTransportControlsSession?> SessionAsync()
    {
        try
        {
            manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            return manager.GetCurrentSession();
        }
        catch (Exception e)
        {
            Log.Write($"Media controls unavailable: {e.Message}");
            return null;
        }
    }

    public static async Task<State> GetAsync()
    {
        var (vol, muted) = Volume.Get();
        await gate.WaitAsync();
        try
        {
            var s = await SessionAsync();
            if (s is null) return new State(vol, muted, "", "", "", false, 0, 0, false);
            string title = "", artist = "";
            try
            {
                var p = await s.TryGetMediaPropertiesAsync();
                title = p.Title ?? ""; artist = p.Artist ?? "";
                if (artist.Length == 0) artist = p.AlbumArtist ?? "";
            }
            catch { /* some apps refuse; show the app name only */ }
            var info = s.GetPlaybackInfo();
            var tl = s.GetTimelineProperties();
            double dur = (tl.EndTime - tl.StartTime).TotalSeconds;
            // Position is only as fresh as the app's last report; add the time since then while playing.
            double pos = (tl.Position - tl.StartTime).TotalSeconds;
            bool playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            if (playing && dur > 0) pos += (DateTimeOffset.Now - tl.LastUpdatedTime).TotalSeconds * (info.PlaybackRate ?? 1);
            pos = dur > 0 ? Math.Clamp(pos, 0, dur) : 0;
            return new State(vol, muted, title, artist, AppName(s.SourceAppUserModelId), playing, pos, dur, true);
        }
        finally { gate.Release(); }
    }

    /// <summary>Album art for the current track as a data: URL, or "" if there is none.</summary>
    public static async Task<string> ArtAsync()
    {
        var s = await SessionAsync();
        if (s is null) return "";
        try
        {
            var p = await s.TryGetMediaPropertiesAsync();
            if (p.Thumbnail is null) return "";
            using var stream = await p.Thumbnail.OpenReadAsync();
            if (stream.Size is 0 or > 2_000_000) return "";
            var bytes = new byte[stream.Size];
            await stream.ReadAsync(bytes.AsBuffer(), (uint)stream.Size, Windows.Storage.Streams.InputStreamOptions.None);
            string type = string.IsNullOrEmpty(stream.ContentType) ? "image/png" : stream.ContentType;
            return $"data:{type};base64,{Convert.ToBase64String(bytes)}";
        }
        catch { return ""; }
    }

    /// <summary>play, next, prev, stop, fwd, back. Uses the app's media controls, else media keys.</summary>
    public static async Task CommandAsync(string cmd)
    {
        var s = await SessionAsync();
        bool done = false;
        try
        {
            if (s is not null)
            {
                done = cmd switch
                {
                    "play" => await s.TryTogglePlayPauseAsync(),
                    "next" => await s.TrySkipNextAsync(),
                    "prev" => await s.TrySkipPreviousAsync(),
                    "stop" => await s.TryStopAsync(),
                    "fwd" or "back" => await SeekAsync(s, cmd == "fwd" ? 10 : -10),
                    _ => false,
                };
            }
        }
        catch { done = false; }
        if (done) return;
        ushort? vk = cmd switch { "play" => 0xB3, "next" => 0xB0, "prev" => 0xB1, "stop" => 0xB2, _ => null };
        if (vk is { } k) Input.KeyTap(k);
    }

    static async Task<bool> SeekAsync(GlobalSystemMediaTransportControlsSession s, int seconds)
    {
        if (!s.GetPlaybackInfo().Controls.IsPlaybackPositionEnabled) return false;
        var tl = s.GetTimelineProperties();
        var target = Math.Clamp((tl.Position + TimeSpan.FromSeconds(seconds)).Ticks, tl.StartTime.Ticks, tl.EndTime.Ticks);
        return await s.TryChangePlaybackPositionAsync(target);
    }

    static string AppName(string id)
    {
        if (string.IsNullOrEmpty(id)) return "";
        string n = id.Contains('!') ? id[(id.LastIndexOf('!') + 1)..] : id;
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        if (n.Equals("App", StringComparison.OrdinalIgnoreCase) && id.Contains('_')) n = id[..id.IndexOf('_')];
        n = n.Contains('.') ? n[(n.LastIndexOf('.') + 1)..] : n;   // "SpotifyAB.SpotifyMusic" -> "SpotifyMusic"
        n = n.ToLowerInvariant() switch { "msedge" => "Edge", "chrome" => "Chrome", "firefox" => "Firefox", "spotify" or "spotifymusic" => "Spotify", _ => n };
        return n.Length > 0 ? char.ToUpperInvariant(n[0]) + n[1..] : n;
    }
}

/// <summary>The default speakers' master volume, through Windows Core Audio.</summary>
static class Volume
{
    static readonly object Gate = new();
    static IAudioEndpointVolume? endpoint;

    static IAudioEndpointVolume? Endpoint()
    {
        if (endpoint is not null) return endpoint;
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            enumerator.GetDefaultAudioEndpoint(0 /* render */, 1 /* multimedia */, out var device);
            var iid = typeof(IAudioEndpointVolume).GUID;
            device.Activate(ref iid, 1 /* CLSCTX_INPROC_SERVER */, IntPtr.Zero, out var o);
            return endpoint = (IAudioEndpointVolume)o;
        }
        catch (Exception e) { Log.Write($"Volume unavailable: {e.Message}"); return null; }
    }

    /// <summary>Runs f; if the speakers changed (unplugged, new default), looks them up again once.</summary>
    static T With<T>(Func<IAudioEndpointVolume, T> f, T fallback)
    {
        lock (Gate)
        {
            for (int i = 0; i < 2; i++)
            {
                if (Endpoint() is not { } e) return fallback;
                try { return f(e); }
                catch (COMException) { endpoint = null; }
            }
            return fallback;
        }
    }

    public static (int vol, bool muted) Get() => With(e =>
    {
        e.GetMasterVolumeLevelScalar(out float v);
        e.GetMute(out bool m);
        return ((int)Math.Round(v * 100), m);
    }, (0, false));

    public static void Set(int percent) => With(e =>
    {
        var ctx = Guid.Empty;
        e.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref ctx);
        if (percent > 0) e.SetMute(false, ref ctx);
        return 0;
    }, 0);

    public static void ToggleMute() => With(e =>
    {
        var ctx = Guid.Empty;
        e.GetMute(out bool m);
        e.SetMute(!m, ref ctx);
        return 0;
    }, 0);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IntPtr notify);
        void UnregisterControlChangeNotify(IntPtr notify);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float levelDb, ref Guid context);
        void SetMasterVolumeLevelScalar(float level, ref Guid context);
        void GetMasterVolumeLevel(out float levelDb);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
        void SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        void GetChannelVolumeLevel(uint channel, out float levelDb);
        void GetChannelVolumeLevelScalar(uint channel, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
