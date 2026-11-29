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

    public static string Version => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "?";

    [STAThread]
    static void Main(string[] args)
    {
        // --autostart: started by the logon task, so stay quiet (no "running" popup).
        bool quiet = args.Contains("--autostart");
        int pi = Array.IndexOf(args, "--port");
        if (pi >= 0 && pi + 1 < args.Length && int.TryParse(args[pi + 1], out int port) && port is > 0 and < 65536) Port = port;

        using var single = new Mutex(true, Port == DefaultPort ? @"Global\CouchPad" : $@"Global\CouchPad-{Port}", out bool first);
        if (!first)
        {
            MessageBox.Show("CouchPad is already running. Look for its icon in the system tray.",
                "CouchPad", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var settings = Settings.Load();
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

        Log.Write($"CouchPad {Version} started on port {Port} (admin: {Tray.IsAdmin})");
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
        builder.WebHost.UseUrls($"http://0.0.0.0:{Port}");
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
