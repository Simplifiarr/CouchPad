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

    static bool SecureHelperInstalled
    {
        get
        {
            try { return System.ServiceProcess.ServiceController.GetServices().Any(s => s.ServiceName == "CouchPadSecure"); }
            catch { return false; }
        }
    }

    public Tray(Settings settings, bool showStartBalloon)
    {
        this.settings = settings;

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem($"CouchPad {Program.Version}, port {Program.Port}") { Enabled = false });
        pinItem = new ToolStripMenuItem { Enabled = false };
        menu.Items.Add(pinItem);
        menu.Items.Add(new ToolStripMenuItem(IsAdmin ? "Admin windows: supported" : "Admin windows: not supported (not running as admin)")
            { Enabled = false });
        menu.Items.Add(new ToolStripMenuItem(SecureHelperInstalled
            ? "UAC prompts and lock screen: supported" : "UAC prompts and lock screen: not set up") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Pair a phone or tablet…", null, (_, _) => ShowPairing());
        menu.Items.Add("New PIN…", null, (_, _) => PairingForm.AskNewPin(null, settings));
        menu.Items.Add("Edit shortcuts…", null, (_, _) => EditSettings());
        menu.Items.Add(Program.HttpsOn ? "HTTPS (Tailscale): on. Turn off…" : "Set up HTTPS (Tailscale)…", null,
            (_, _) => ToggleHttps());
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

    bool httpsBusy;

    async void ToggleHttps()
    {
        if (httpsBusy) return;
        if (Program.HttpsOn)
        {
            if (MessageBox.Show("Turn off HTTPS? Phones will need the plain http address again. CouchPad restarts.",
                    "CouchPad", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            settings.SetHttps(false);
            Program.Restart();
            return;
        }

        if (MessageBox.Show(
                "CouchPad can also run at a secure https address on your Tailscale network, using a free certificate " +
                "from Tailscale. Phones then trust it with no warnings, the clipboard works directly, and the " +
                "home-screen app behaves like a real app.\n\nThe phone needs Tailscale turned on to use that address. " +
                "The plain http address keeps working too.\n\nSet it up now?",
                "CouchPad", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

        httpsBusy = true;
        icon.Text = "CouchPad: getting a certificate…";
        string? error;
        try { error = await Task.Run(Tls.Fetch); }
        finally { httpsBusy = false; icon.Text = "CouchPad"; }

        if (error is not null)
        {
            MessageBox.Show(error, "CouchPad", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        settings.SetHttps(true);
        MessageBox.Show($"HTTPS is ready at https://{Tls.HostName}:{Program.HttpsPort}\n\nCouchPad restarts now. " +
            "Then scan the new QR code from the tray: the phone sees the https address as a new site, so it pairs once more.",
            "CouchPad", MessageBoxButtons.OK, MessageBoxIcon.Information);
        Program.Restart();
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
