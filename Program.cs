using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CouchPad;

const int Port = 7171;

var settings = Settings.Load();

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
    await new Session(ws, ip, settings.Pin, failures).RunAsync(ctx.RequestAborted);
});

Console.Title = "CouchPad";
try
{
    await app.StartAsync();
}
catch (IOException e) when (e.InnerException is Microsoft.AspNetCore.Connections.AddressInUseException)
{
    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine($"CouchPad can't start: port {Port} is already in use.");
    Console.WriteLine("CouchPad is probably already running (check the taskbar or Task Manager).");
    Console.ResetColor();
    Console.WriteLine($"Your pairing PIN is still: {settings.Pin}");
    PauseIfInteractive();
    return;
}

Console.WriteLine($"CouchPad {typeof(Settings).Assembly.GetName().Version?.ToString(3)} running on port {Port}");
Console.WriteLine();
Console.ForegroundColor = ConsoleColor.Cyan;
Console.WriteLine($"   PAIRING PIN:  {settings.Pin}");
Console.ResetColor();
Console.WriteLine();
Console.WriteLine("Open one of these on your phone:");
foreach (var addr in LocalAddresses())
    Console.WriteLine($"   http://{addr}:{Port}");
Console.WriteLine();
Console.WriteLine("Leave this window open. Close it (or press Ctrl+C) to stop CouchPad.");

await app.WaitForShutdownAsync();

static void PauseIfInteractive()
{
    if (Console.IsInputRedirected) return;
    Console.WriteLine("Press any key to close.");
    Console.ReadKey(true);
}

static IEnumerable<string> LocalAddresses()
{
    try
    {
        return Dns.GetHostAddresses(Dns.GetHostName())
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
            .Select(a => a.ToString());
    }
    catch { return ["localhost"]; }
}

namespace CouchPad
{
    sealed class Settings
    {
        public string Pin { get; set; } = "";

        static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CouchPad", "settings.json");

        public static Settings Load()
        {
            Settings s;
            try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
            catch { s = new(); }

            if (s.Pin.Length != 6)
            {
                s.Pin = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(s));
            }
            return s;
        }
    }

    sealed class Session(WebSocket ws, IPAddress ip, string pin,
        ConcurrentDictionary<IPAddress, (int count, DateTime until)> failures)
    {
        const int MaxFailures = 5;
        static readonly TimeSpan Lockout = TimeSpan.FromSeconds(60);

        bool authed;
        readonly HashSet<char> heldButtons = [];
        readonly HashSet<ushort> heldKeys = [];

        public async Task RunAsync(CancellationToken ct)
        {
            var buffer = new byte[8192];
            var message = new MemoryStream();
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var result = await ws.ReceiveAsync(buffer, ct);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    message.Write(buffer, 0, result.Count);
                    if (!result.EndOfMessage) continue;
                    if (message.Length > 64 * 1024) break;

                    var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                    message.SetLength(0);
                    await HandleAsync(text, ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException) { }
            finally
            {
                // Never leave a key or mouse button stuck down when a phone drops off.
                foreach (var b in heldButtons) Input.Button(b, up: true);
                foreach (var k in heldKeys) Input.KeyEvent(k, up: true);
            }
        }

        Task SendAsync(string s, CancellationToken ct) =>
            ws.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, true, ct);

        static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);

        static ushort Vk(string s) => ushort.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        async Task HandleAsync(string msg, CancellationToken ct)
        {
            int space = msg.IndexOf(' ');
            string cmd = space < 0 ? msg : msg[..space];
            string rest = space < 0 ? "" : msg[(space + 1)..];

            if (!authed)
            {
                if (cmd != "a") { await SendAsync("auth", ct); return; }
                await SendAsync(TryAuth(rest), ct);
                return;
            }

            try
            {
                string[] p = rest.Split(' ');
                switch (cmd)
                {
                    case "m": Input.Move(Int(p[0]), Int(p[1])); break;
                    case "s": Input.Scroll(Int(p[0]), Int(p[1])); break;
                    case "c": Input.Click(rest[0]); break;
                    case "d": heldButtons.Add(rest[0]); Input.Button(rest[0], up: false); break;
                    case "u": heldButtons.Remove(rest[0]); Input.Button(rest[0], up: true); break;
                    case "t":
                        bool shortcut = heldKeys.Contains(Input.VK_CONTROL) || heldKeys.Contains(Input.VK_MENU)
                                        || heldKeys.Contains(Input.VK_LWIN);
                        Input.Type(rest, shortcut);
                        break;
                    case "b": Input.KeyTap(Input.VK_BACK, Math.Clamp(Int(p[0]), 0, 500)); break;
                    case "kd": { var vk = Vk(p[0]); heldKeys.Add(vk); Input.KeyEvent(vk, up: false); break; }
                    case "ku": { var vk = Vk(p[0]); heldKeys.Remove(vk); Input.KeyEvent(vk, up: true); break; }
                    case "k": Input.KeyTap(Vk(p[0])); break;
                    case "p": await SendAsync(msg, ct); break;
                }
            }
            catch (Exception e) when (e is FormatException or IndexOutOfRangeException or OverflowException)
            {
                // Ignore malformed frames.
            }
        }

        string TryAuth(string attempt)
        {
            var now = DateTime.UtcNow;
            if (failures.TryGetValue(ip, out var f) && f.count >= MaxFailures && f.until > now) return "locked";

            bool ok = CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(attempt.Trim()), Encoding.UTF8.GetBytes(pin));
            if (ok)
            {
                failures.TryRemove(ip, out _);
                authed = true;
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} Connected: {ip}");
                return "ok";
            }

            int count = (f.until > now ? f.count : 0) + 1;
            failures[ip] = (count, now + Lockout);
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} Wrong PIN from {ip} ({count}/{MaxFailures})");
            return count >= MaxFailures ? "locked" : "no";
        }
    }
}
