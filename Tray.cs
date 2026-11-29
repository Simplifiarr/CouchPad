using System.Diagnostics;
using System.Security.Principal;

namespace CouchPad;

/// <summary>System tray icon: shows the PIN and addresses, and quits CouchPad.</summary>
sealed class Tray : ApplicationContext
{
    readonly NotifyIcon icon;
    readonly Settings settings;
    readonly ToolStripMenuItem pinItem;

    public static bool IsAdmin { get; } =
        new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public Tray(Settings settings, bool showStartBalloon)
    {
        this.settings = settings;

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem($"CouchPad {Program.Version}, port {Program.Port}") { Enabled = false });
        pinItem = new ToolStripMenuItem { Enabled = false };
        menu.Items.Add(pinItem);
        menu.Items.Add(new ToolStripMenuItem(IsAdmin ? "Admin windows: supported" : "Admin windows: not supported (not running as admin)")
            { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Pair a phone or tablet…", null, (_, _) => ShowPairing());
        menu.Items.Add("New PIN…", null, (_, _) => PairingForm.AskNewPin(null, settings));
        menu.Items.Add("Edit shortcuts…", null, (_, _) => EditSettings());
        menu.Items.Add("Open log", null, (_, _) => OpenLog());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit CouchPad", null, (_, _) => ExitThread());

        Clip.Init();   // the menu above installed the UI thread's context the clipboard needs

        icon = new NotifyIcon
        {
            Icon = Program.AppIcon(SystemInformation.SmallIconSize),
            Text = "CouchPad",
            ContextMenuStrip = menu,
            Visible = true,
        };
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowPairing(); };
        UpdatePinItem();
        settings.PinChanged += UpdatePinItem;

        if (showStartBalloon)
            icon.ShowBalloonTip(5000, "CouchPad is running",
                "Click the tray icon to pair your phone or tablet.", ToolTipIcon.Info);
    }

    void UpdatePinItem() => pinItem.Text = $"Pairing PIN: {settings.Pin}";

    PairingForm? pairing;

    void ShowPairing()
    {
        if (pairing is { IsDisposed: false }) { pairing.Activate(); return; }
        pairing = new PairingForm(settings);
        pairing.Show();
        pairing.Activate();
    }

    ShortcutListForm? shortcuts;

    void EditSettings()
    {
        if (shortcuts is { IsDisposed: false }) { shortcuts.Activate(); return; }
        shortcuts = new ShortcutListForm(settings);
        shortcuts.Show();
        shortcuts.Activate();
    }

    static void OpenLog()
    {
        if (!File.Exists(Log.FilePath)) Log.Write("Log opened");
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Log.FilePath}\"") { UseShellExecute = true });
    }

    protected override void ExitThreadCore()
    {
        icon.Visible = false;
        icon.Dispose();
        base.ExitThreadCore();
    }
}
