using System.Diagnostics;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace CouchPad;

/// <summary>
/// Optional HTTPS using a free certificate from Tailscale (<c>tailscale cert</c>). It serves the page at
/// https://your-pc.your-tailnet.ts.net:7172, which phones trust with no warnings. HTTPS lets the
/// page use the phone's clipboard directly and makes the home-screen app behave like a real app.
/// </summary>
static class Tls
{
    static string Dir => Path.Combine(Settings.Folder, "tls");
    static string CertFile => Path.Combine(Dir, "cert.pem");
    static string KeyFile => Path.Combine(Dir, "key.pem");

    /// <summary>The certificate Kestrel hands out; swapped in place when it's renewed.</summary>
    public static X509Certificate2? Current { get; private set; }

    /// <summary>The PC's Tailscale name, such as my-pc.tailnet-name.ts.net, once HTTPS is set up.</summary>
    public static string? HostName { get; private set; }

    public static string? TailscaleExe()
    {
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe");
        if (File.Exists(installed)) return installed;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = Path.Combine(dir.Trim(), "tailscale.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    static (int code, string output) Run(string exe, string args, int timeoutMs = 60_000)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return (-1, "timed out"); }
        return (p.ExitCode, (stdout.Result + "\n" + stderr.Result).Trim());
    }

    /// <summary>The name Tailscale can issue a certificate for, or null with the reason.</summary>
    public static string? CertDomain(out string why)
    {
        why = "";
        if (TailscaleExe() is not { } exe) { why = "Tailscale isn't installed on this PC."; return null; }
        var (code, output) = Run(exe, "status --json", 15_000);
        if (code != 0) { why = "Tailscale isn't running or isn't signed in."; return null; }
        try
        {
            using var doc = JsonDocument.Parse(output[..(output.LastIndexOf('}') + 1)]);
            if (doc.RootElement.TryGetProperty("CertDomains", out var d) && d.ValueKind == JsonValueKind.Array && d.GetArrayLength() > 0)
                return d[0].GetString();
        }
        catch (JsonException) { }
        why = "HTTPS certificates are off for your tailnet. Turn on \"HTTPS Certificates\" in the Tailscale admin console (DNS page), then try again.";
        return null;
    }

    /// <summary>Asks Tailscale for a fresh certificate and loads it. Returns an error message, or null on success.</summary>
    public static string? Fetch()
    {
        if (CertDomain(out var why) is not { } domain) return why;
        Directory.CreateDirectory(Dir);
        var (code, output) = Run(TailscaleExe()!, $"cert --cert-file \"{CertFile}\" --key-file \"{KeyFile}\" {domain}");
        if (code != 0)
        {
            Log.Write($"tailscale cert failed: {output}");
            return "Tailscale couldn't make a certificate: " + output.Split('\n')[0];
        }
        return Load() ? null : "The certificate from Tailscale couldn't be loaded. See the log.";
    }

    /// <summary>Loads the saved certificate. Returns false if there isn't a usable one.</summary>
    public static bool Load()
    {
        if (!File.Exists(CertFile) || !File.Exists(KeyFile)) return false;
        try
        {
            using var pem = X509Certificate2.CreateFromPemFile(CertFile, KeyFile);
            // Windows TLS can't use a key that only lives in memory; round-trip through PKCS#12 to fix that.
            var cert = X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), null);
            Current = cert;
            HostName = cert.GetNameInfo(X509NameType.DnsName, false);
            Log.Write($"HTTPS certificate loaded, valid until {cert.NotAfter:yyyy-MM-dd}");
            return true;
        }
        catch (Exception e)
        {
            Log.Write($"HTTPS certificate couldn't be loaded: {e.Message}");
            return false;
        }
    }

    /// <summary>Tailscale certificates last 90 days. Renew once fewer than 30 are left.</summary>
    public static void RenewIfDue()
    {
        if (Current is { } c && c.NotAfter - DateTime.Now > TimeSpan.FromDays(30)) return;
        if (Fetch() is { } error) Log.Write($"HTTPS renewal failed: {error}");
    }
}
