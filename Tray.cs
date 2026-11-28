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
        menu.Items.Add("Pairing info…", null, (_, _) => ShowPairing());
        menu.Items.Add("New PIN…", null, (_, _) => NewPin());
        menu.Items.Add("Open log", null, (_, _) => OpenLog());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit CouchPad", null, (_, _) => ExitThread());

        icon = new NotifyIcon
        {
            Icon = AppIcon(),
            Text = "CouchPad",
            ContextMenuStrip = menu,
            Visible = true,
        };
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowPairing(); };
        UpdatePinItem();

        if (showStartBalloon)
            icon.ShowBalloonTip(5000, "CouchPad is running",
                $"Pairing PIN: {settings.Pin}. Click the tray icon for the phone address.", ToolTipIcon.Info);
    }

    static Icon AppIcon()
    {
        try { return Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application; }
        catch { return SystemIcons.Application; }
    }

    void UpdatePinItem() => pinItem.Text = $"Pairing PIN: {settings.Pin}";

    void ShowPairing()
    {
        var urls = string.Join(Environment.NewLine, Program.LocalAddresses().Select(a => $"   http://{a}:{Program.Port}"));
        MessageBox.Show(
            $"Pairing PIN:  {settings.Pin}{Environment.NewLine}{Environment.NewLine}" +
            $"Open one of these on your phone or tablet:{Environment.NewLine}{urls}",
            "CouchPad pairing", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    void NewPin()
    {
        if (MessageBox.Show("Make a new PIN? Phones already paired stay connected until they reconnect, then they need the new PIN.",
                "CouchPad", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        settings.NewPin();
        UpdatePinItem();
        Log.Write("PIN changed from the tray");
        ShowPairing();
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
