using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CouchPad;

sealed class Settings
{
    public string Pin { get; set; } = "";

    /// <summary>One-tap buttons on the phone. Edit settings.json to change them; phones pick up changes when they reconnect.</summary>
    public List<Shortcut>? Shortcuts { get; set; }

    /// <summary>Also serve the page over HTTPS with a Tailscale certificate (port 7172).</summary>
    public bool Https { get; set; }

    public void SetHttps(bool on)
    {
        ReloadShortcuts();
        Https = on;
        Save();
    }

    /// <summary>Raised after <see cref="NewPin"/> saves a new PIN.</summary>
    public event Action? PinChanged;

    /// <summary>Raised after <see cref="SaveShortcuts"/>; connected phones refresh their shortcut row.</summary>
    public event Action? ShortcutsChanged;

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CouchPad");

    public static string FilePath => Path.Combine(Folder, "settings.json");

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static List<Shortcut> DefaultShortcuts() =>
    [
        new() { Name = "Desktop", Keys = "Win+D" },
        new() { Name = "Close", Keys = "Alt+F4" },
        new() { Name = "Task view", Keys = "Win+Tab" },
        new() { Name = "Copy", Keys = "Ctrl+C" },
        new() { Name = "Paste", Keys = "Ctrl+V" },
        new() { Name = "Undo", Keys = "Ctrl+Z" },
        new() { Name = "Snip", Keys = "Win+Shift+S" },
        new() { Name = "Big Picture", Open = "steam://open/bigpicture" },
        new() { Name = "Lock", Action = "lock" },
    ];

    static Settings? Read()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception e) { Log.Write($"settings.json could not be read: {e.Message}"); return null; }
    }

    public static Settings Load()
    {
        var s = Read() ?? new();
        bool save = false;
        if (s.Shortcuts is null) { s.Shortcuts = DefaultShortcuts(); save = true; }
        if (s.Pin.Length != 6) s.NewPin();
        else if (save) s.Save();
        return s;
    }

    /// <summary>Re-reads shortcuts from disk so hand edits apply without restarting.</summary>
    public void ReloadShortcuts()
    {
        if (Read() is { Shortcuts: { } list }) Shortcuts = list;
    }

    /// <summary>Makes a fresh random PIN and saves it. Phones paired with the old PIN must pair again.</summary>
    public void NewPin()
    {
        ReloadShortcuts();   // don't overwrite hand edits made since startup
        Pin = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        Save();
        PinChanged?.Invoke();
    }

    public void SaveShortcuts(List<Shortcut> list)
    {
        Shortcuts = list;
        Save();
        ShortcutsChanged?.Invoke();
    }

    void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }
}

/// <summary>A one-tap button. Set exactly one of Keys, Open or Action.</summary>
sealed class Shortcut
{
    public Shortcut Clone() => (Shortcut)MemberwiseClone();

    /// <summary>Plain-English description for the editor, such as "Presses Win+D".</summary>
    public string Describe() =>
        !string.IsNullOrWhiteSpace(Keys) ? $"Presses {Keys}"
        : !string.IsNullOrWhiteSpace(Open) ? $"Opens {Open}"
        : string.Equals(Action, "lock", StringComparison.OrdinalIgnoreCase) ? "Locks the PC"
        : "Does nothing yet";

    public string Name { get; set; } = "";

    /// <summary>Key combo such as "Ctrl+Shift+Esc" or "Win+D".</summary>
    public string? Keys { get; set; }

    /// <summary>URL, file or program to open, such as "steam://open/bigpicture" or "https://example.com".</summary>
    public string? Open { get; set; }

    /// <summary>Built-in action: "lock".</summary>
    public string? Action { get; set; }
}

static class Log
{
    static readonly object Gate = new();
    public static string FilePath => Path.Combine(Settings.Folder, "couchpad.log");

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Settings.Folder);
                var f = new FileInfo(FilePath);
                if (f.Exists && f.Length > 512 * 1024) f.Delete();   // keep it small
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
        }
        catch { /* logging must never break input */ }
    }

}
