using System.Diagnostics;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;

namespace CouchPad;

static class Program
{
    public const int DefaultPort = 7171;

    /// <summary>The port in use. <c>--port N</c> runs a second copy for testing next to the installed one.</summary>
    public static int Port { get; private set; } = DefaultPort;

    /// <summary>The app icon at a given size, drawn from the embedded multi-size .ico so it stays sharp.</summary>
    public static Icon AppIcon(Size size)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CouchPad.ico");
        return s is null ? SystemIcons.Application : new Icon(s, size);
    }

    /// <summary>HTTPS (Tailscale certificate) listens on the next port up: 7172.</summary>
    public static int HttpsPort => Port + 1;

    static Settings? current;
    public static bool HttpsOn => current?.Https == true && Tls.Current is not null;

    /// <summary>Addresses to open on the phone, best first: Tailscale HTTPS if it's on, then plain http.</summary>
    public static List<(string Url, string Label)> PageUrls()
    {
        var list = new List<(string, string)>();
        if (HttpsOn && Tls.HostName is { } host) list.Add(($"https://{host}:{HttpsPort}", "Tailscale, HTTPS"));
        foreach (var (ip, adapter) in Addresses()) list.Add(($"http://{ip}:{Port}", adapter));
        return list;
    }

    /// <summary>Starts a fresh copy (same rights) and closes this one, e.g. after turning HTTPS on.</summary>
    public static void Restart()
    {
        var args = $"--autostart --restart{(Port == DefaultPort ? "" : $" --port {Port}")}";
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = false });
        Application.Exit();
    }

    public static string Version => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "?";

    [STAThread]
    static void Main(string[] args)
    {
        // The optional secure-desktop service and the helper it starts (see SecureDesktop.cs).
        if (args.Contains("--service")) { System.ServiceProcess.ServiceBase.Run(new SecureService()); return; }
        if (args.Contains("--secure-agent")) { SecureAgent.Run(); return; }

        // --autostart: started by the logon task, so stay quiet (no "running" popup).
        bool quiet = args.Contains("--autostart");
        int pi = Array.IndexOf(args, "--port");
        if (pi >= 0 && pi + 1 < args.Length && int.TryParse(args[pi + 1], out int port) && port is > 0 and < 65536) Port = port;

        using var single = new Mutex(true, Port == DefaultPort ? @"Global\CouchPad" : $@"Global\CouchPad-{Port}", out bool first);
        // After Restart() the old copy may still be closing; give it a few seconds.
        if (!first && args.Contains("--restart"))
        {
            try { first = single.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { first = true; }
        }
        if (!first)
        {
            MessageBox.Show("CouchPad is already running. Look for its icon in the system tray.",
                "CouchPad", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var settings = current = Settings.Load();
        SecureDesktop.Start();
        if (settings.Https) Tls.Load();
        var app = BuildWebApp(args, settings);

        try
        {
            app.StartAsync().GetAwaiter().GetResult();
        }
        catch (IOException e) when (e.InnerException is Microsoft.AspNetCore.Connections.AddressInUseException)
        {
            MessageBox.Show($"CouchPad can't start: port {Port} is already used by another program.",
                "CouchPad", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Log.Write($"CouchPad {Version} started on port {Port}{(settings.Https ? $" and {HttpsPort} (HTTPS)" : "")} (admin: {Tray.IsAdmin})");

        // Tailscale certificates last 90 days: check now and once a day, renew with 30 days to spare.
        using var renew = settings.Https
            ? new System.Threading.Timer(_ => Tls.RenewIfDue(), null, TimeSpan.FromSeconds(5), TimeSpan.FromDays(1))
            : null;

        Application.Run(new Tray(settings, showStartBalloon: !quiet));

        app.StopAsync().GetAwaiter().GetResult();
        Log.Write("CouchPad stopped");
    }

    static WebApplication BuildWebApp(string[] args, Settings settings)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot"),
        });
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.ListenAnyIP(Port);
            if (settings.Https)
                k.ListenAnyIP(HttpsPort, l => l.UseHttps(h => h.ServerCertificateSelector = (_, _) => Tls.Current));
        });
        builder.Logging.ClearProviders();

        var app = builder.Build();

        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            // Phones cache aggressively; always revalidate so page updates show up.
            OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache"
        });
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });

        var failures = new ConcurrentDictionary<IPAddress, (int count, DateTime until)>();

        app.Map("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            var ip = ctx.Connection.RemoteIpAddress ?? IPAddress.None;
            await new Session(ws, ip, settings, failures).RunAsync(ctx.RequestAborted);
        });

        return app;
    }

    /// <summary>
    /// IPv4 addresses the phone could use, best first: real network adapters with a gateway (the home
    /// network), then VPN/tunnel adapters such as Tailscale, then the rest.
    /// </summary>
    public static List<(string Ip, string Adapter)> Addresses()
    {
        var list = new List<(string Ip, string Adapter, int Rank)>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                var props = nic.GetIPProperties();
                bool gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork);
                bool physical = nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                    or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT;
                int rank = physical && gateway ? 0 : physical ? 2 : 1;
                foreach (var a in props.UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork)
                        list.Add((a.Address.ToString(), nic.Name, rank));
            }
        }
        catch { }
        if (list.Count == 0) list.Add(("localhost", "this PC", 9));
        return list.OrderBy(x => x.Rank).Select(x => (x.Ip, x.Adapter)).ToList();
    }
}
