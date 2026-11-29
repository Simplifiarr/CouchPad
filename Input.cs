using System.Runtime.InteropServices;

namespace CouchPad;

/// <summary>Injects mouse and keyboard input with Win32 SendInput, the same API Sunshine uses.</summary>
static class Input
{
    const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;

    const uint MOUSEEVENTF_MOVE = 0x0001;
    const uint MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004;
    const uint MOUSEEVENTF_RIGHTDOWN = 0x0008, MOUSEEVENTF_RIGHTUP = 0x0010;
    const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020, MOUSEEVENTF_MIDDLEUP = 0x0040;
    const uint MOUSEEVENTF_WHEEL = 0x0800, MOUSEEVENTF_HWHEEL = 0x1000;

    const uint KEYEVENTF_EXTENDEDKEY = 0x0001, KEYEVENTF_KEYUP = 0x0002, KEYEVENTF_UNICODE = 0x0004;

    public const ushort VK_BACK = 0x08, VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10,
        VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B;

    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }

    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    static extern short VkKeyScanW(char ch);

    static readonly object Gate = new();

    static void Send(params INPUT[] inputs)
    {
        if (inputs.Length == 0) return;
        lock (Gate) SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    static INPUT Mouse(uint flags, int dx = 0, int dy = 0, int data = 0) => new()
    {
        type = INPUT_MOUSE,
        u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = unchecked((uint)data), dwFlags = flags } }
    };

    static bool IsExtended(ushort vk) => vk is
        >= 0x21 and <= 0x28   // PgUp, PgDn, End, Home, arrows
        or 0x2D or 0x2E       // Insert, Delete
        or 0x5B or 0x5C or 0x5D // Win keys, Apps
        or 0x6F               // numpad divide
        or 0x90               // NumLock
        or >= 0xA6 and <= 0xB7; // browser, volume, media keys

    static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                wScan = (ushort)MapVirtualKeyW(vk, 0),
                dwFlags = (up ? KEYEVENTF_KEYUP : 0) | (IsExtended(vk) ? KEYEVENTF_EXTENDEDKEY : 0)
            }
        }
    };

    static INPUT Unicode(char c, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0) } }
    };

    public static void Move(int dx, int dy) => Send(Mouse(MOUSEEVENTF_MOVE, dx, dy));

    public static void Scroll(int vertical, int horizontal)
    {
        var list = new List<INPUT>(2);
        if (vertical != 0) list.Add(Mouse(MOUSEEVENTF_WHEEL, data: vertical));
        if (horizontal != 0) list.Add(Mouse(MOUSEEVENTF_HWHEEL, data: horizontal));
        Send(list.ToArray());
    }

    static (uint down, uint up)? ButtonFlags(char b) => b switch
    {
        'l' => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
        'r' => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
        'm' => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
        _ => null
    };

    public static void Button(char b, bool up)
    {
        if (ButtonFlags(b) is { } f) Send(Mouse(up ? f.up : f.down));
    }

    public static void Click(char b)
    {
        if (ButtonFlags(b) is { } f) Send(Mouse(f.down), Mouse(f.up));
    }

    public static void KeyEvent(ushort vk, bool up) => Send(Key(vk, up));

    public static void KeyTap(ushort vk, int times = 1)
    {
        var list = new List<INPUT>(times * 2);
        for (int i = 0; i < times; i++) { list.Add(Key(vk, false)); list.Add(Key(vk, true)); }
        Send(list.ToArray());
    }

    [DllImport("user32.dll")]
    static extern bool LockWorkStation();

    /// <summary>Locks the PC. (Windows ignores an injected Win+L, so this uses the API.)</summary>
    public static void Lock() => LockWorkStation();

    static readonly Dictionary<string, ushort> KeyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = VK_CONTROL, ["control"] = VK_CONTROL, ["alt"] = VK_MENU, ["shift"] = VK_SHIFT,
        ["win"] = VK_LWIN, ["windows"] = VK_LWIN, ["tab"] = VK_TAB, ["enter"] = VK_RETURN, ["return"] = VK_RETURN,
        ["esc"] = 0x1B, ["escape"] = 0x1B, ["space"] = 0x20, ["backspace"] = VK_BACK,
        ["pgup"] = 0x21, ["pageup"] = 0x21, ["pgdn"] = 0x22, ["pagedown"] = 0x22, ["end"] = 0x23, ["home"] = 0x24,
        ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
        ["printscreen"] = 0x2C, ["prtsc"] = 0x2C, ["insert"] = 0x2D, ["ins"] = 0x2D, ["delete"] = 0x2E, ["del"] = 0x2E,
        ["apps"] = 0x5D, ["menu"] = 0x5D,
        ["mute"] = 0xAD, ["volumedown"] = 0xAE, ["volumeup"] = 0xAF,
        ["next"] = 0xB0, ["previous"] = 0xB1, ["prev"] = 0xB1, ["stop"] = 0xB2, ["playpause"] = 0xB3,
    };

    /// <summary>Parses "Ctrl+Shift+Esc" style combos. Returns null if any part is unknown.</summary>
    public static List<ushort>? ParseCombo(string combo)
    {
        var vks = new List<ushort>();
        foreach (var raw in combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (KeyNames.TryGetValue(raw, out var vk)) vks.Add(vk);
            else if (raw.Length == 1 && char.IsAsciiLetterOrDigit(raw[0])) vks.Add(char.ToUpperInvariant(raw[0]));
            else if (raw.Length is 2 or 3 && (raw[0] is 'F' or 'f') && int.TryParse(raw[1..], out int f) && f is >= 1 and <= 24)
                vks.Add((ushort)(0x70 + f - 1));
            else return null;
        }
        return vks.Count > 0 ? vks : null;
    }

    /// <summary>Presses the keys in order, then releases them in reverse, in one batch.</summary>
    public static void Combo(List<ushort> vks)
    {
        var list = new List<INPUT>(vks.Count * 2);
        foreach (var vk in vks) list.Add(Key(vk, false));
        for (int i = vks.Count - 1; i >= 0; i--) list.Add(Key(vks[i], true));
        Send(list.ToArray());
    }

    /// <summary>
    /// Types text. Normally sent as Unicode so any character works regardless of keyboard layout.
    /// When Ctrl, Alt or Win is held, letters go out as real keys so shortcuts like Ctrl+C work.
    /// </summary>
    public static void Type(string text, bool shortcutMode)
    {
        var list = new List<INPUT>(text.Length * 2);
        foreach (var c in text)
        {
            if (c == '\n' || c == '\r') { list.Add(Key(VK_RETURN, false)); list.Add(Key(VK_RETURN, true)); continue; }
            if (c == '\t') { list.Add(Key(VK_TAB, false)); list.Add(Key(VK_TAB, true)); continue; }

            if (shortcutMode)
            {
                short scan = VkKeyScanW(char.ToLowerInvariant(c));
                if (scan != -1)
                {
                    ushort vk = (ushort)(scan & 0xFF);
                    list.Add(Key(vk, false)); list.Add(Key(vk, true));
                    continue;
                }
            }
            list.Add(Unicode(c, false)); list.Add(Unicode(c, true));
        }
        Send(list.ToArray());
    }
}

/// <summary>
/// The keyboard and mouse frames (m s c d u t b kd ku k), shared by phone sessions and the secure-desktop
/// helper so both inject exactly the same way.
/// </summary>
static class InputFrame
{
    public static bool IsInput(string cmd) => cmd is "m" or "s" or "c" or "d" or "u" or "t" or "b" or "kd" or "ku" or "k";

    static int Int(string s) => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    static ushort Vk(string s) => ushort.Parse(s, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Applies one input frame. Returns false if it isn't an input frame.</summary>
    public static bool Apply(string cmd, string rest, HashSet<char> heldButtons, HashSet<ushort> heldKeys)
    {
        string[] p = rest.Split(' ');
        switch (cmd)
        {
            case "m": Input.Move(Int(p[0]), Int(p[1])); return true;
            case "s": Input.Scroll(Int(p[0]), Int(p[1])); return true;
            case "c": Input.Click(rest[0]); return true;
            case "d": heldButtons.Add(rest[0]); Input.Button(rest[0], up: false); return true;
            case "u": heldButtons.Remove(rest[0]); Input.Button(rest[0], up: true); return true;
            case "t":
                bool shortcut = heldKeys.Contains(Input.VK_CONTROL) || heldKeys.Contains(Input.VK_MENU)
                                || heldKeys.Contains(Input.VK_LWIN);
                Input.Type(rest, shortcut);
                return true;
            case "b": Input.KeyTap(Input.VK_BACK, Math.Clamp(Int(p[0]), 0, 500)); return true;
            case "kd": { var vk = Vk(p[0]); heldKeys.Add(vk); Input.KeyEvent(vk, up: false); return true; }
            case "ku": { var vk = Vk(p[0]); heldKeys.Remove(vk); Input.KeyEvent(vk, up: true); return true; }
            case "k": Input.KeyTap(Vk(p[0])); return true;
            default: return false;
        }
    }
}
