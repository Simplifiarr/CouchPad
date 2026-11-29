using System.Globalization;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace CouchPad;

/// <summary>
/// A virtual Xbox 360 controller per phone, through the ViGEmBus driver (the same one Sunshine uses).
/// Games see it as a normal wired Xbox controller.
/// </summary>
sealed class Gamepad : IDisposable
{
    static readonly object Gate = new();
    static ViGEmClient? client;
    static bool driverMissing;

    readonly IXbox360Controller pad;

    Gamepad(IXbox360Controller pad) => this.pad = pad;

    /// <summary>Plugs in a new controller, or returns null with a reason if the driver isn't there.</summary>
    public static Gamepad? Create(out string? error)
    {
        error = null;
        lock (Gate)
        {
            try
            {
                if (driverMissing) { error = "nodriver"; return null; }
                client ??= new ViGEmClient();
                var pad = client.CreateXbox360Controller();
                pad.AutoSubmitReport = false;
                pad.Connect();
                Log.Write("Gamepad plugged in");
                return new Gamepad(pad);
            }
            catch (VigemBusNotFoundException)
            {
                driverMissing = true;
                error = "nodriver";
                Log.Write("Gamepad: the ViGEmBus driver isn't installed");
                return null;
            }
            catch (Exception e)
            {
                error = "failed";
                Log.Write($"Gamepad couldn't be created: {e.Message}");
                return null;
            }
        }
    }

    /// <summary>Whole controller state in one go: buttons bitmask, sticks -32768..32767, triggers 0..255.</summary>
    public void Set(string[] p)
    {
        static short S(string s) => (short)Math.Clamp(int.Parse(s, CultureInfo.InvariantCulture), short.MinValue, short.MaxValue);
        static byte T(string s) => (byte)Math.Clamp(int.Parse(s, CultureInfo.InvariantCulture), 0, 255);

        pad.SetButtonsFull((ushort)int.Parse(p[0], CultureInfo.InvariantCulture));
        pad.SetAxisValue(Xbox360Axis.LeftThumbX, S(p[1]));
        pad.SetAxisValue(Xbox360Axis.LeftThumbY, S(p[2]));
        pad.SetAxisValue(Xbox360Axis.RightThumbX, S(p[3]));
        pad.SetAxisValue(Xbox360Axis.RightThumbY, S(p[4]));
        pad.SetSliderValue(Xbox360Slider.LeftTrigger, T(p[5]));
        pad.SetSliderValue(Xbox360Slider.RightTrigger, T(p[6]));
        pad.SubmitReport();
    }

    public void Dispose()
    {
        try { pad.Disconnect(); Log.Write("Gamepad unplugged"); }
        catch { /* already gone */ }
    }
}
