using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace CouchPad;

static class Program
{
    public const int Port = 7171;

    public static string Version => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "?";

    [STAThread]
    static void Main(string[] args)
    {
        // --autostart: started by the logon task, so stay quiet (no "running" popup).
        bool quiet = args.Contains("--autostart");

        using var single = new Mutex(true, @"Global\CouchPad", out bool first);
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

    public static IEnumerable<string> LocalAddresses()
    {
        try
        {
            return Dns.GetHostAddresses(Dns.GetHostName())
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .Select(a => a.ToString())
                .ToList();
        }
        catch { return ["localhost"]; }
    }
}
