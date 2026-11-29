using System.Runtime.InteropServices;

namespace CouchPad;

/// <summary>
/// The PC clipboard: read, write and watch for changes. The clipboard needs the UI (STA) thread, so
/// every call is marshalled onto it. <see cref="Init"/> must run on that thread.
/// </summary>
static class Clip
{
    public const int MaxChars = 30_000;   // keeps a frame well under the 64 KB WebSocket limit

    static SynchronizationContext? ui;
    static Watcher? watcher;

    /// <summary>Raised (on the UI thread) with the new text whenever the PC clipboard gets text.</summary>
    public static event Action<string>? Changed;

    public static void Init()
    {
        ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Clip.Init needs the UI thread");
        watcher = new Watcher();
    }

    static T OnUi<T>(Func<T> f)
    {
        if (ui is null) return f();
        T result = default!;
        Exception? error = null;
        ui.Send(_ => { try { result = f(); } catch (Exception e) { error = e; } }, null);
        if (error is not null) throw error;
        return result;
    }

    /// <summary>Current clipboard text, or "" if it holds something else. Trimmed to <see cref="MaxChars"/>.</summary>
    public static string GetText() => OnUi(() =>
    {
        for (int i = 0; i < 5; i++)
        {
            try { return Trim(Clipboard.ContainsText() ? Clipboard.GetText() : ""); }
            catch (ExternalException) { Thread.Sleep(30); }   // another app has it open; try again
        }
        return "";
    });

    public static bool SetText(string text) => OnUi(() =>
    {
        if (text.Length == 0) return false;
        for (int i = 0; i < 5; i++)
        {
            try { Clipboard.SetText(text); return true; }
            catch (ExternalException) { Thread.Sleep(30); }
        }
        Log.Write("Couldn't set the clipboard: another program had it open");
        return false;
    });

    static string Trim(string s) => s.Length > MaxChars ? s[..MaxChars] : s;

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool AddClipboardFormatListener(IntPtr hwnd);

    /// <summary>Hidden message-only window that hears WM_CLIPBOARDUPDATE.</summary>
    sealed class Watcher : NativeWindow
    {
        const int WM_CLIPBOARDUPDATE = 0x031D;
        static readonly IntPtr HWND_MESSAGE = new(-3);
        string last = "";

        public Watcher()
        {
            CreateHandle(new CreateParams { Parent = HWND_MESSAGE });
            AddClipboardFormatListener(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CLIPBOARDUPDATE)
            {
                string text;
                try { text = Clipboard.ContainsText() ? Trim(Clipboard.GetText()) : ""; }
                catch (ExternalException) { text = ""; }
                if (text.Length > 0 && text != last) { last = text; Changed?.Invoke(text); }
            }
            base.WndProc(ref m);
        }
    }
}
