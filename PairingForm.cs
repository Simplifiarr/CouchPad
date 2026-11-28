using QRCoder;

namespace CouchPad;

/// <summary>Shows a QR code (scan to open and pair in one go), the address and the PIN.</summary>
sealed class PairingForm : Form
{
    readonly Settings settings;
    readonly PictureBox qr;
    readonly ComboBox address;
    readonly Label pin;
    readonly List<(string Ip, string Adapter)> addresses = Program.Addresses();

    public PairingForm(Settings settings)
    {
        this.settings = settings;

        Text = "Pair a phone or tablet - CouchPad";
        Icon = Program.AppIcon(new Size(32, 32));
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font("Segoe UI", 10f);
        BackColor = Color.White;
        Padding = new Padding(16);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };

        qr = new PictureBox { Size = new Size(300, 300), SizeMode = PictureBoxSizeMode.Zoom, Anchor = AnchorStyles.None };
        layout.Controls.Add(qr);

        layout.Controls.Add(new Label
        {
            Text = "Scan with your phone's camera. CouchPad opens and pairs by itself.",
            AutoSize = true, MaximumSize = new Size(340, 0), Anchor = AnchorStyles.None, Margin = new Padding(0, 8, 0, 14),
            TextAlign = ContentAlignment.MiddleCenter,
        });

        layout.Controls.Add(new Label { Text = "Or open this address and type the PIN:", AutoSize = true, ForeColor = Color.DimGray });

        address = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340, Margin = new Padding(0, 4, 0, 8) };
        foreach (var (ip, adapter) in addresses) address.Items.Add($"http://{ip}:{Program.Port}   ({adapter})");
        address.SelectedIndex = 0;
        address.SelectedIndexChanged += (_, _) => Refresh_();
        layout.Controls.Add(address);

        pin = new Label { AutoSize = true, Font = new Font("Segoe UI", 26f, FontStyle.Bold), Anchor = AnchorStyles.None };
        layout.Controls.Add(pin);

        var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 12, 0, 0) };
        var newPin = new Button { Text = "New PIN", AutoSize = true };
        newPin.Click += (_, _) => AskNewPin(this, settings);
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        close.Click += (_, _) => Close();
        buttons.Controls.AddRange([newPin, close]);
        layout.Controls.Add(buttons);
        CancelButton = close;

        Controls.Add(layout);
        settings.PinChanged += OnPinChanged;
        FormClosed += (_, _) => settings.PinChanged -= OnPinChanged;
        Refresh_();
    }

    void OnPinChanged() { if (IsHandleCreated) BeginInvoke(Refresh_); }

    void Refresh_()
    {
        var (ip, _) = addresses[Math.Max(0, address.SelectedIndex)];
        // The PIN rides in the #fragment, which browsers never send to the server or put in its logs.
        var url = $"http://{ip}:{Program.Port}/#pin={settings.Pin}";
        using var data = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(20);
        var old = qr.Image;
        qr.Image = Image.FromStream(new MemoryStream(png));
        old?.Dispose();
        pin.Text = $"PIN  {settings.Pin[..3]} {settings.Pin[3..]}";
    }

    public static void AskNewPin(IWin32Window? owner, Settings settings)
    {
        if (MessageBox.Show(owner, "Make a new PIN? Phones paired with the old one will have to pair again next time they connect.",
                "CouchPad", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        settings.NewPin();
        Log.Write("PIN changed");
    }
}
