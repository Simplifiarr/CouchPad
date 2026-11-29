using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CouchPad;

/// <summary>One connected phone or tablet. Parses text frames and turns them into input.</summary>
sealed class Session(WebSocket ws, IPAddress ip, Settings settings,
    ConcurrentDictionary<IPAddress, (int count, DateTime until)> failures)
{
    const int MaxFailures = 5;
    static readonly TimeSpan Lockout = TimeSpan.FromSeconds(60);

    bool authed;
    readonly SemaphoreSlim sendLock = new(1, 1);   // WebSocket allows one send at a time
    readonly HashSet<char> heldButtons = [];
    readonly HashSet<ushort> heldKeys = [];
    Gamepad? gamepad;   // plugged in on the first gamepad frame, unplugged when the phone leaves gamepad mode
    bool gamepadFailed; // don't retry (and re-report) on every frame

    public async Task RunAsync(CancellationToken ct)
    {
        var buffer = new byte[8192];
        var message = new MemoryStream();
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                var result = await ws.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close) break;
                message.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage) continue;
                if (message.Length > 64 * 1024) break;

                var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                message.SetLength(0);
                await HandleAsync(text, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            // Never leave a key or mouse button stuck down when a phone drops off.
            foreach (var b in heldButtons) Input.Button(b, up: true);
            foreach (var k in heldKeys) Input.KeyEvent(k, up: true);
            gamepad?.Dispose();
            settings.ShortcutsChanged -= OnShortcutsChanged;
            Clip.Changed -= OnClipboardChanged;
            if (authed) Log.Write($"Disconnected: {ip}");
        }
    }

    async Task SendAsync(string s, CancellationToken ct)
    {
        await sendLock.WaitAsync(ct);
        try { await ws.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, true, ct); }
        finally { sendLock.Release(); }
    }

    Task SendShortcutsAsync(CancellationToken ct)
    {
        var names = (settings.Shortcuts ?? []).Select(x => x.Name).ToList();
        return SendAsync("sc " + JsonSerializer.Serialize(names), ct);
    }

    // Shortcuts edited on the PC show up on connected phones right away.
    async void OnShortcutsChanged()
    {
        try { if (ws.State == WebSocketState.Open) await SendShortcutsAsync(CancellationToken.None); }
        catch { /* phone went away; the receive loop cleans up */ }
    }

    // Text copied on the PC is offered to the phone straight away.
    async void OnClipboardChanged(string text)
    {
        try { if (ws.State == WebSocketState.Open) await SendAsync("cb " + text, CancellationToken.None); }
        catch { }
    }

    static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    static ushort Vk(string s) => ushort.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    async Task HandleAsync(string msg, CancellationToken ct)
    {
        int space = msg.IndexOf(' ');
        string cmd = space < 0 ? msg : msg[..space];
        string rest = space < 0 ? "" : msg[(space + 1)..];

        if (!authed)
        {
            if (cmd != "a") { await SendAsync("auth", ct); return; }
            await SendAsync(TryAuth(rest), ct);
            if (authed)
            {
                settings.ReloadShortcuts();
                await SendShortcutsAsync(ct);
                settings.ShortcutsChanged += OnShortcutsChanged;
                Clip.Changed += OnClipboardChanged;
            }
            return;
        }

        try
        {
            string[] p = rest.Split(' ');
            switch (cmd)
            {
                case "m": Input.Move(Int(p[0]), Int(p[1])); break;
                case "s": Input.Scroll(Int(p[0]), Int(p[1])); break;
                case "c": Input.Click(rest[0]); break;
                case "d": heldButtons.Add(rest[0]); Input.Button(rest[0], up: false); break;
                case "u": heldButtons.Remove(rest[0]); Input.Button(rest[0], up: true); break;
                case "t":
                    bool shortcut = heldKeys.Contains(Input.VK_CONTROL) || heldKeys.Contains(Input.VK_MENU)
                                    || heldKeys.Contains(Input.VK_LWIN);
                    Input.Type(rest, shortcut);
                    break;
                case "b": Input.KeyTap(Input.VK_BACK, Math.Clamp(Int(p[0]), 0, 500)); break;
                case "kd": { var vk = Vk(p[0]); heldKeys.Add(vk); Input.KeyEvent(vk, up: false); break; }
                case "ku": { var vk = Vk(p[0]); heldKeys.Remove(vk); Input.KeyEvent(vk, up: true); break; }
                case "k": Input.KeyTap(Vk(p[0])); break;
                case "x": RunShortcut(Int(p[0])); break;
                case "cs": Clip.SetText(rest); break;                       // phone -> PC clipboard
                case "cp": if (Clip.SetText(rest)) Input.Combo([Input.VK_CONTROL, 'V']); break;   // paste it
                case "cg": await SendAsync("cb " + Clip.GetText(), ct); break;  // phone asks for the PC clipboard
                case "mg": await SendMediaAsync(ct); break;                     // remote panel polls this
                case "mc": await Media.CommandAsync(p[0]); break;
                case "vs": Volume.Set(Int(p[0])); break;
                case "vm": Volume.ToggleMute(); break;
                case "g":
                    if (gamepad is null)
                    {
                        if (gamepadFailed) break;
                        gamepad = Gamepad.Create(out var why);
                        gamepadFailed = gamepad is null;
                        await SendAsync(gamepad is null ? "gp " + why : "gp ok", ct);
                        if (gamepad is null) break;
                    }
                    gamepad.Set(p);
                    break;
                case "g0": gamepad?.Dispose(); gamepad = null; gamepadFailed = false; break;
                case "p": await SendAsync(msg, ct); break;
            }
        }
        catch (Exception e) when (e is FormatException or IndexOutOfRangeException or OverflowException)
        {
            // Ignore malformed frames.
        }
        catch (Exception e) when (e is not OperationCanceledException and not WebSocketException)
        {
            Log.Write($"\"{cmd}\" failed: {e.Message}");   // one bad command must not drop the phone
        }
    }

    static readonly JsonSerializerOptions CamelCase = new(JsonSerializerDefaults.Web);
    string lastTrack = "\0";

    async Task SendMediaAsync(CancellationToken ct)
    {
        var state = await Media.GetAsync();
        await SendAsync("media " + JsonSerializer.Serialize(state, CamelCase), ct);
        // Album art only when the track changes; it's the one big thing.
        string track = $"{state.App}|{state.Title}|{state.Artist}";
        if (track != lastTrack)
        {
            lastTrack = track;
            await SendAsync("art " + (state.HasSession ? await Media.ArtAsync() : ""), ct);
        }
    }

    void RunShortcut(int index)
    {
        var list = settings.Shortcuts ?? [];
        if (index >= 0 && index < list.Count) ShortcutRunner.Run(list[index]);
    }

    string TryAuth(string attempt)
    {
        var now = DateTime.UtcNow;
        if (failures.TryGetValue(ip, out var f) && f.count >= MaxFailures && f.until > now) return "locked";

        bool ok = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(attempt.Trim()), Encoding.UTF8.GetBytes(settings.Pin));
        if (ok)
        {
            failures.TryRemove(ip, out _);
            authed = true;
            Log.Write($"Connected: {ip}");
            return "ok";
        }

        int count = (f.until > now ? f.count : 0) + 1;
        failures[ip] = (count, now + Lockout);
        Log.Write($"Wrong PIN from {ip} ({count}/{MaxFailures})");
        return count >= MaxFailures ? "locked" : "no";
    }
}

static class ShortcutRunner
{
    public static void Run(Shortcut sc)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(sc.Keys))
            {
                if (Input.ParseCombo(sc.Keys) is { } vks) Input.Combo(vks);
                else Log.Write($"Shortcut \"{sc.Name}\": unknown keys \"{sc.Keys}\"");
            }
            else if (!string.IsNullOrWhiteSpace(sc.Open))
            {
                // Through Explorer so it opens as the signed-in user, not with CouchPad's admin rights.
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{sc.Open}\"") { UseShellExecute = false });
            }
            else if (string.Equals(sc.Action, "lock", StringComparison.OrdinalIgnoreCase))
            {
                Input.Lock();
            }
        }
        catch (Exception e)
        {
            Log.Write($"Shortcut \"{sc.Name}\" failed: {e.Message}");
        }
    }
}
