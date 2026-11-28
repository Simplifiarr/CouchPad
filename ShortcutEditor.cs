using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CouchPad;

/// <summary>Window for managing the phone's shortcut buttons without touching settings.json.</summary>
sealed class ShortcutListForm : Form
{
    readonly Settings settings;
    readonly List<Shortcut> items;
    readonly ListView list;
    readonly Button editBtn, removeBtn, upBtn, downBtn;
    bool dirty;

    public ShortcutListForm(Settings settings)
    {
        this.settings = settings;
        settings.ReloadShortcuts();
        items = (settings.Shortcuts ?? []).Select(s => s.Clone()).ToList();

        Text = "Shortcuts - CouchPad";
        Icon = Program.AppIcon(new Size(32, 32));
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = new Font("Segoe UI", 10f);
        ClientSize = new Size(700, 460);
        MinimumSize = new Size(560, 380);
        Padding = new Padding(12);

        var intro = new Label
        {
            Text = "These buttons appear in the ★ row on your phone. Changes show up on connected phones as soon as you save.",
            Dock = DockStyle.Top, AutoSize = true, MaximumSize = new Size(660, 0), Padding = new Padding(0, 0, 0, 10),
        };

        list = new ListView
        {
            View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
            Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.Nonclickable,
        };
        list.Columns.Add("Button", 170);
        list.Columns.Add("What it does", 330);
        list.SelectedIndexChanged += (_, _) => UpdateButtons();
        list.DoubleClick += (_, _) => EditSelected();
        list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); if (e.KeyCode == Keys.Enter) EditSelected(); };

        Button Side(string text, Action onClick)
        {
            var b = new Button { Text = text, Width = 140, Height = 34, Margin = new Padding(8, 0, 0, 6) };
            b.Click += (_, _) => onClick();
            return b;
        }
        var addBtn = Side("Add…", Add);
        editBtn = Side("Edit…", EditSelected);
        removeBtn = Side("Remove", RemoveSelected);
        upBtn = Side("Move up", () => MoveItem(-1));
        downBtn = Side("Move down", () => MoveItem(+1));
        var resetBtn = Side("Reset to defaults", ResetDefaults);
        resetBtn.Margin = new Padding(8, 18, 0, 6);

        var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
        side.Controls.AddRange([addBtn, editBtn, removeBtn, upBtn, downBtn, resetBtn]);

        var advanced = new LinkLabel { Text = "Advanced: open settings file", AutoSize = true, Anchor = AnchorStyles.Left };
        advanced.LinkClicked += (_, _) =>
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Settings.FilePath}\"") { UseShellExecute = true });

        var save = new Button { Text = "Save", Width = 100, Height = 34 };
        save.Click += (_, _) => { settings.SaveShortcuts(items.Select(s => s.Clone()).ToList()); dirty = false; Log.Write("Shortcuts saved"); Close(); };
        var cancel = new Button { Text = "Cancel", Width = 100, Height = 34, DialogResult = DialogResult.Cancel };
        cancel.Click += (_, _) => Close();
        AcceptButton = null;   // Enter edits the selected row instead
        CancelButton = cancel;

        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 3, Padding = new Padding(0, 10, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(advanced, 0, 0);
        bottom.Controls.Add(save, 1, 0);
        bottom.Controls.Add(cancel, 2, 0);

        Controls.Add(list);
        Controls.Add(side);
        Controls.Add(intro);
        Controls.Add(bottom);

        FormClosing += (_, e) =>
        {
            if (!dirty) return;
            var answer = MessageBox.Show(this, "Save your changes to the shortcuts?", "CouchPad",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel) e.Cancel = true;
            else if (answer == DialogResult.Yes) settings.SaveShortcuts(items.Select(s => s.Clone()).ToList());
        };

        Fill(0);
    }

    int Selected => list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : -1;

    void Fill(int select)
    {
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var s in items) list.Items.Add(new ListViewItem([s.Name, s.Describe()]));
        list.EndUpdate();
        if (items.Count > 0)
        {
            select = Math.Clamp(select, 0, items.Count - 1);
            list.Items[select].Selected = true;
            list.Items[select].Focused = true;
            list.EnsureVisible(select);
        }
        UpdateButtons();
    }

    void UpdateButtons()
    {
        int i = Selected;
        editBtn.Enabled = removeBtn.Enabled = i >= 0;
        upBtn.Enabled = i > 0;
        downBtn.Enabled = i >= 0 && i < items.Count - 1;
    }

    void Add()
    {
        using var f = new ShortcutEditForm(new Shortcut(), isNew: true);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        items.Add(f.Result);
        dirty = true;
        Fill(items.Count - 1);
    }

    void EditSelected()
    {
        int i = Selected;
        if (i < 0) return;
        using var f = new ShortcutEditForm(items[i].Clone(), isNew: false);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        items[i] = f.Result;
        dirty = true;
        Fill(i);
    }

    void RemoveSelected()
    {
        int i = Selected;
        if (i < 0) return;
        if (MessageBox.Show(this, $"Remove \"{items[i].Name}\"?", "CouchPad", MessageBoxButtons.OKCancel, MessageBoxIcon.Question)
            != DialogResult.OK) return;
        items.RemoveAt(i);
        dirty = true;
        Fill(i);
    }

    void MoveItem(int delta)
    {
        int i = Selected, j = i + delta;
        if (i < 0 || j < 0 || j >= items.Count) return;
        (items[i], items[j]) = (items[j], items[i]);
        dirty = true;
        Fill(j);
        list.Focus();
    }

    void ResetDefaults()
    {
        if (MessageBox.Show(this, "Replace all shortcuts with the original set?", "CouchPad",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        items.Clear();
        items.AddRange(Settings.DefaultShortcuts());
        dirty = true;
        Fill(0);
    }
}

/// <summary>Add or change one shortcut: press keys, open something, or lock the PC.</summary>
sealed class ShortcutEditForm : Form
{
    public Shortcut Result { get; private set; }

    static readonly (string Display, string Token)[] KeyChoices = BuildKeyChoices();

    readonly TextBox name;
    readonly RadioButton rbKeys, rbOpen, rbLock;
    readonly CheckBox ctrl, alt, shift, win;
    readonly ComboBox key;
    readonly Label preview;
    readonly TextBox target;
    readonly Panel keysPanel, openPanel;

    public ShortcutEditForm(Shortcut sc, bool isNew)
    {
        Result = sc;

        Text = isNew ? "Add shortcut" : "Edit shortcut";
        Icon = Program.AppIcon(new Size(32, 32));
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = new Font("Segoe UI", 10f);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(14);

        var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };

        root.Controls.Add(new Label { Text = "Button name (shown on your phone):", AutoSize = true });
        name = new TextBox { Width = 420, Text = sc.Name, Margin = new Padding(3, 3, 3, 12) };
        root.Controls.Add(name);

        root.Controls.Add(new Label { Text = "When tapped:", AutoSize = true });
        rbKeys = new RadioButton { Text = "Press keys", AutoSize = true };
        rbOpen = new RadioButton { Text = "Open a website, app or file", AutoSize = true };
        rbLock = new RadioButton { Text = "Lock the PC", AutoSize = true };

        // --- keys ---
        keysPanel = new Panel { AutoSize = true, Padding = new Padding(22, 0, 0, 6) };
        var keysLayout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
        var mods = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        ctrl = new CheckBox { Text = "Ctrl", AutoSize = true };
        alt = new CheckBox { Text = "Alt", AutoSize = true };
        shift = new CheckBox { Text = "Shift", AutoSize = true };
        win = new CheckBox { Text = "Win", AutoSize = true };
        mods.Controls.AddRange([win, ctrl, alt, shift, new Label { Text = "+", AutoSize = true, Margin = new Padding(6, 6, 6, 0) }]);
        key = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, MaxDropDownItems = 20 };
        foreach (var (display, _) in KeyChoices) key.Items.Add(display);
        key.SelectedIndex = 0;
        mods.Controls.Add(key);
        keysLayout.Controls.Add(mods);

        var capture = new KeyCaptureBox
        {
            Width = 400, Margin = new Padding(0, 8, 0, 2),
            PlaceholderText = "…or click here and press the keys",
        };
        capture.Captured += OnCaptured;
        keysLayout.Controls.Add(capture);
        keysLayout.Controls.Add(new Label
        {
            Text = "Windows keeps some Win shortcuts for itself, so for those tick Win above instead.",
            AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = Color.DimGray, Font = new Font("Segoe UI", 8.5f),
        });
        preview = new Label { AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold), Margin = new Padding(0, 8, 0, 0) };
        keysLayout.Controls.Add(preview);
        keysPanel.Controls.Add(keysLayout);

        // --- open ---
        openPanel = new Panel { AutoSize = true, Padding = new Padding(22, 0, 0, 6) };
        var openLayout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true };
        var openRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        target = new TextBox { Width = 310, Text = sc.Open ?? "" };
        var browse = new Button { Text = "Browse…", AutoSize = true };
        browse.Click += (_, _) => Browse();
        openRow.Controls.AddRange([target, browse]);
        openLayout.Controls.Add(openRow);
        openLayout.Controls.Add(new Label
        {
            Text = "A website (https://youtube.com), a link like steam://open/bigpicture, or a program. Opens as you, not as admin.",
            AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = Color.DimGray, Font = new Font("Segoe UI", 8.5f),
        });
        openPanel.Controls.Add(openLayout);

        root.Controls.Add(rbKeys);
        root.Controls.Add(keysPanel);
        root.Controls.Add(rbOpen);
        root.Controls.Add(openPanel);
        root.Controls.Add(rbLock);

        var ok = new Button { Text = "OK", Width = 90, Height = 32 };
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Text = "Cancel", Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.AddRange([ok, cancel]);
        root.Controls.Add(buttons);
        CancelButton = cancel;

        Controls.Add(root);

        foreach (var c in new Control[] { ctrl, alt, shift, win }) ((CheckBox)c).CheckedChanged += (_, _) => UpdatePreview();
        key.SelectedIndexChanged += (_, _) => UpdatePreview();
        foreach (var rb in new[] { rbKeys, rbOpen, rbLock }) rb.CheckedChanged += (_, _) => UpdateEnabled();

        // Load the existing shortcut
        if (!string.IsNullOrWhiteSpace(sc.Open)) rbOpen.Checked = true;
        else if (string.Equals(sc.Action, "lock", StringComparison.OrdinalIgnoreCase)) rbLock.Checked = true;
        else rbKeys.Checked = true;
        LoadCombo(sc.Keys);
        UpdateEnabled();
        UpdatePreview();
    }

    static (string, string)[] BuildKeyChoices()
    {
        var list = new List<(string, string)> { ("(no other key)", "") };
        for (char c = 'A'; c <= 'Z'; c++) list.Add((c.ToString(), c.ToString()));
        for (char c = '0'; c <= '9'; c++) list.Add((c.ToString(), c.ToString()));
        for (int f = 1; f <= 24; f++) list.Add(($"F{f}", $"F{f}"));
        list.AddRange([
            ("Esc", "Esc"), ("Tab", "Tab"), ("Enter", "Enter"), ("Space", "Space"), ("Backspace", "Backspace"),
            ("Delete", "Del"), ("Insert", "Insert"), ("Home", "Home"), ("End", "End"),
            ("Page Up", "PgUp"), ("Page Down", "PgDn"),
            ("Left arrow", "Left"), ("Right arrow", "Right"), ("Up arrow", "Up"), ("Down arrow", "Down"),
            ("Print Screen", "PrintScreen"), ("Menu key", "Apps"),
            ("Volume up", "VolumeUp"), ("Volume down", "VolumeDown"), ("Mute", "Mute"),
            ("Play/Pause", "PlayPause"), ("Next track", "Next"), ("Previous track", "Previous"), ("Stop media", "Stop"),
        ]);
        return list.ToArray();
    }

    static int ChoiceIndexForVk(ushort vk)
    {
        for (int i = 1; i < KeyChoices.Length; i++)
            if (Input.ParseCombo(KeyChoices[i].Token) is [var v] && v == vk) return i;
        return -1;
    }

    void LoadCombo(string? combo)
    {
        if (string.IsNullOrWhiteSpace(combo)) return;
        foreach (var part in combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": ctrl.Checked = true; break;
                case "alt": alt.Checked = true; break;
                case "shift": shift.Checked = true; break;
                case "win" or "windows": win.Checked = true; break;
                default:
                    if (Input.ParseCombo(part) is [var vk] && ChoiceIndexForVk(vk) is var i and >= 0) key.SelectedIndex = i;
                    break;
            }
        }
    }

    string BuildCombo()
    {
        var parts = new List<string>();
        if (win.Checked) parts.Add("Win");   // same order Windows uses: Win+Shift+S, Ctrl+Shift+Esc
        if (ctrl.Checked) parts.Add("Ctrl");
        if (alt.Checked) parts.Add("Alt");
        if (shift.Checked) parts.Add("Shift");
        var token = KeyChoices[Math.Max(0, key.SelectedIndex)].Token;
        if (token.Length > 0) parts.Add(token);
        return string.Join("+", parts);
    }

    void UpdatePreview()
    {
        var combo = BuildCombo();
        preview.Text = combo.Length > 0 ? $"Will press: {combo}" : "Pick at least one key.";
        preview.ForeColor = combo.Length > 0 ? SystemColors.ControlText : Color.Firebrick;
    }

    void UpdateEnabled()
    {
        keysPanel.Enabled = rbKeys.Checked;
        openPanel.Enabled = rbOpen.Checked;
    }

    void OnCaptured(Keys keyCode, bool c, bool a, bool s, bool w)
    {
        ctrl.Checked = c; alt.Checked = a; shift.Checked = s; win.Checked = w;
        key.SelectedIndex = KeyCaptureBox.TokenFor(keyCode) is { } token
            ? Math.Max(0, Array.FindIndex(KeyChoices, k => k.Token == token))
            : 0;
        rbKeys.Checked = true;
    }

    void Browse()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Pick a program or file",
            Filter = "Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd;*.url|All files|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            DereferenceLinks = false,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        target.Text = dlg.FileName;
        if (string.IsNullOrWhiteSpace(name.Text)) name.Text = Path.GetFileNameWithoutExtension(dlg.FileName);
    }

    void Accept()
    {
        var n = name.Text.Trim();
        if (n.Length == 0) { Warn("Give the button a name.", name); return; }

        var sc = new Shortcut { Name = n };
        if (rbKeys.Checked)
        {
            var combo = BuildCombo();
            if (combo.Length == 0) { Warn("Pick the keys to press.", key); return; }
            sc.Keys = combo;
        }
        else if (rbOpen.Checked)
        {
            var t = target.Text.Trim().Trim('"');
            if (t.Length == 0) { Warn("Type what to open, or use Browse.", target); return; }
            sc.Open = t;
        }
        else sc.Action = "lock";

        Result = sc;
        DialogResult = DialogResult.OK;
        Close();
    }

    void Warn(string text, Control focus)
    {
        MessageBox.Show(this, text, "CouchPad", MessageBoxButtons.OK, MessageBoxIcon.Information);
        focus.Focus();
    }
}

/// <summary>Text box that records the next key combo pressed in it (including Alt+F4, Tab and Enter).</summary>
sealed class KeyCaptureBox : TextBox
{
    public event Action<Keys, bool, bool, bool, bool>? Captured;

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

    public KeyCaptureBox() { ReadOnly = true; BackColor = SystemColors.Window; Cursor = Cursors.Hand; }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Record(keyData);
        return true;   // swallow it so Alt+F4, Esc, Enter don't act on the window
    }

    // Print Screen only arrives as a key-up.
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.PrintScreen) Record(e.KeyData);
        base.OnKeyUp(e);
    }

    void Record(Keys keyData)
    {
        var code = keyData & Keys.KeyCode;
        if (TokenFor(code) is not { } token) return;   // modifiers alone, or a key we don't support
        bool c = keyData.HasFlag(Keys.Control), a = keyData.HasFlag(Keys.Alt), s = keyData.HasFlag(Keys.Shift);
        bool w = (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;
        var parts = new List<string>();
        if (w) parts.Add("Win");
        if (c) parts.Add("Ctrl");
        if (a) parts.Add("Alt");
        if (s) parts.Add("Shift");
        parts.Add(token);
        Text = string.Join("+", parts);
        Captured?.Invoke(code, c, a, s, w);
    }

    public static string? TokenFor(Keys k) => k switch
    {
        >= Keys.A and <= Keys.Z => ((char)k).ToString(),
        >= Keys.D0 and <= Keys.D9 => ((char)k).ToString(),
        >= Keys.NumPad0 and <= Keys.NumPad9 => ((char)('0' + (k - Keys.NumPad0))).ToString(),
        >= Keys.F1 and <= Keys.F24 => $"F{k - Keys.F1 + 1}",
        Keys.Escape => "Esc", Keys.Tab => "Tab", Keys.Return => "Enter", Keys.Space => "Space", Keys.Back => "Backspace",
        Keys.Delete => "Del", Keys.Insert => "Insert", Keys.Home => "Home", Keys.End => "End",
        Keys.PageUp => "PgUp", Keys.PageDown => "PgDn",
        Keys.Left => "Left", Keys.Right => "Right", Keys.Up => "Up", Keys.Down => "Down",
        Keys.PrintScreen => "PrintScreen", Keys.Apps => "Apps",
        Keys.VolumeUp => "VolumeUp", Keys.VolumeDown => "VolumeDown", Keys.VolumeMute => "Mute",
        Keys.MediaPlayPause => "PlayPause", Keys.MediaNextTrack => "Next", Keys.MediaPreviousTrack => "Previous",
        Keys.MediaStop => "Stop",
        _ => null,
    };
}
