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
