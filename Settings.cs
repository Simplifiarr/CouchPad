using System.Security.Cryptography;
using System.Text.Json;

namespace CouchPad;

sealed class Settings
{
    public string Pin { get; set; } = "";

    /// <summary>Raised after <see cref="NewPin"/> saves a new PIN.</summary>
    public event Action? PinChanged;

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CouchPad");

    static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { s = new(); }

        if (s.Pin.Length != 6) s.NewPin();
        return s;
    }

    /// <summary>Makes a fresh random PIN and saves it. Phones paired with the old PIN must pair again.</summary>
    public void NewPin()
    {
        Pin = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        Save();
        PinChanged?.Invoke();
    }

    void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
    }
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
