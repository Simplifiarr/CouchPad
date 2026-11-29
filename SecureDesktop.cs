using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;

namespace CouchPad;

// UAC prompts and the lock screen run on Windows' "secure desktop". Normal programs, even admin ones,
// can't send input there; only a process running as SYSTEM on that desktop can. Sunshine solves this
// the same way. The pieces:
//
//   SecureService  "CouchPadSecure" Windows service (CouchPad.exe --service), runs as SYSTEM in session 0.
//                  Keeps one helper running in the signed-in user's session.
//   SecureAgent    the helper (CouchPad.exe --secure-agent): SYSTEM, on the secure desktop. Listens on a
//                  named pipe only elevated admins and SYSTEM can open, and injects what it receives.
//   SecureDesktop  used by the tray app: notices when the secure desktop is showing and forwards the
//                  phone's keyboard/mouse frames to the helper.
//
// The service is optional; install.ps1 adds it with -SecureDesktop.

static class SecureDesktop
{
    public const string PipeName = "CouchPadSecure";

    static volatile bool active;
    static System.Threading.Timer? poll;

    /// <summary>True while a UAC prompt or the lock screen has the keyboard and mouse.</summary>
    public static bool Active => active;

    /// <summary>Starts watching which desktop has input. Cheap: one check every 200 ms.</summary>
    public static void Start() => poll ??= new System.Threading.Timer(_ => active = Check(), null, 0, 200);

    static bool Check()
    {
        // Normal programs aren't allowed to open the secure desktop, so failing to open the input desktop
        // means it's showing. If we can open it, it's secure only if it isn't the usual "Default" one.
        var h = Native.OpenInputDesktop(0, false, Native.DESKTOP_READOBJECTS);
        if (h == IntPtr.Zero) return true;
        try { return !string.Equals(Native.DesktopName(h), "Default", StringComparison.OrdinalIgnoreCase); }
        finally { Native.CloseDesktop(h); }
    }

    static NamedPipeClientStream? pipe;
    static long nextTry;
    static readonly object Gate = new();
    static bool loggedMissing;

    /// <summary>Hands an input frame to the helper. False if the helper isn't installed or running.</summary>
    public static bool Forward(string frame)
    {
        lock (Gate)
        {
            if (pipe is not { IsConnected: true })
            {
                pipe?.Dispose(); pipe = null;
                if (Environment.TickCount64 < nextTry) return false;
                nextTry = Environment.TickCount64 + 2000;   // don't stall input retrying a missing helper
                var p = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                try
                {
                    p.Connect(150);
                    if (!IsOurHelper(p)) { p.Dispose(); Log.Write("Secure desktop: pipe isn't owned by CouchPad's helper; ignoring it"); return false; }
                    pipe = p;
                    Log.Write("Secure desktop: connected to the helper");
                }
                catch (Exception e) when (e is System.TimeoutException or IOException or UnauthorizedAccessException)
                {
                    p.Dispose();
                    if (!loggedMissing) { loggedMissing = true; Log.Write("Secure desktop is showing but the helper isn't available (install with -SecureDesktop)"); }
                    return false;
                }
            }
            try
            {
                var bytes = Encoding.UTF8.GetBytes(frame);
                pipe.Write(bytes, 0, bytes.Length);   // one write = one message
                return true;
            }
            catch (IOException) { pipe.Dispose(); pipe = null; return false; }
        }
    }

    /// <summary>
    /// Keystrokes here can be a Windows password, so never send them to a look-alike pipe: the process
    /// on the other end must be this same CouchPad.exe (installed in Program Files, which only admins can change).
    /// </summary>
    static bool IsOurHelper(NamedPipeClientStream p)
    {
        if (!Native.GetNamedPipeServerProcessId(p.SafePipeHandle, out uint pid)) return false;
        var path = Native.ProcessPath(pid);
        return path is not null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(Environment.ProcessPath!), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>The helper on the secure desktop (CouchPad.exe --secure-agent, started by the service as SYSTEM).</summary>
static class SecureAgent
{
    public static void Run()
    {
        Log.Write($"Secure helper started in session {Process.GetCurrentProcess().SessionId}");
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        // Only *elevated* admins: a normal user's token carries Administrators as deny-only, so this
        // doesn't let unelevated programs in. The tray app runs elevated when installed.
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));

        var heldButtons = new HashSet<char>();
        var heldKeys = new HashSet<ushort>();
        var buffer = new byte[70 * 1024];
        IntPtr desktop = IntPtr.Zero;

        while (true)
        {
            using var server = NamedPipeServerStreamAcl.Create(SecureDesktop.PipeName, PipeDirection.In, 1,
                PipeTransmissionMode.Message, PipeOptions.FirstPipeInstance, 0, 0, security);
            server.WaitForConnection();
            try
            {
                while (server.IsConnected)
                {
                    var msg = new MemoryStream();
                    do
                    {
                        int n = server.Read(buffer, 0, buffer.Length);
                        if (n == 0) break;
                        msg.Write(buffer, 0, n);
                    } while (!server.IsMessageComplete);
                    if (msg.Length == 0) break;

                    // Follow whichever desktop has input now (UAC prompt, lock screen, or back to normal).
                    var d = Native.OpenInputDesktop(0, false, Native.GENERIC_ALL);
                    if (d != IntPtr.Zero)
                    {
                        if (Native.SetThreadDesktop(d)) { if (desktop != IntPtr.Zero) Native.CloseDesktop(desktop); desktop = d; }
                        else Native.CloseDesktop(d);
                    }

                    var frame = Encoding.UTF8.GetString(msg.GetBuffer(), 0, (int)msg.Length);
                    int space = frame.IndexOf(' ');
                    string cmd = space < 0 ? frame : frame[..space], rest = space < 0 ? "" : frame[(space + 1)..];
                    try { InputFrame.Apply(cmd, rest, heldButtons, heldKeys); }
                    catch (Exception e) when (e is FormatException or IndexOutOfRangeException or OverflowException) { }
                }
            }
            catch (IOException) { /* tray app went away; wait for it again */ }
            foreach (var b in heldButtons) Input.Button(b, up: true);
            foreach (var k in heldKeys) Input.KeyEvent(k, up: true);
            heldButtons.Clear(); heldKeys.Clear();
        }
    }
}

/// <summary>The "CouchPadSecure" service: keeps the helper running in whichever session is at the screen.</summary>
sealed class SecureService : ServiceBase
{
    Thread? worker;
    volatile bool stopping;
    Process? agent;
    uint agentSession = uint.MaxValue;

    public SecureService() { ServiceName = "CouchPadSecure"; CanStop = true; }

    protected override void OnStart(string[] args)
    {
        KillStrayAgents();
        worker = new Thread(Loop) { IsBackground = true, Name = "CouchPadSecure" };
        worker.Start();
    }

    protected override void OnStop()
    {
        stopping = true;
        worker?.Join(3000);
        StopAgent();
    }

    void Loop()
    {
        while (!stopping)
        {
            try
            {
                uint session = Native.WTSGetActiveConsoleSessionId();
                if (session != 0xFFFFFFFF && (agent is null || agent.HasExited || agentSession != session))
                {
                    StopAgent();
                    agent = Launch(session);
                    agentSession = session;
                }
            }
            catch (Exception e) { Log.Write($"Secure service: {e.Message}"); }
            for (int i = 0; i < 20 && !stopping; i++) Thread.Sleep(100);
        }
    }

    void StopAgent()
    {
        try { if (agent is { HasExited: false }) agent.Kill(); } catch { }
        agent?.Dispose(); agent = null;
    }

    static void KillStrayAgents()
    {
        // A helper left over from a crash would hold the pipe name.
        foreach (var p in Process.GetProcessesByName("CouchPad"))
        {
            try { if (p.SessionId != 0 && Native.IsSystemProcess(p)) p.Kill(); } catch { }
            p.Dispose();
        }
    }

    /// <summary>Starts CouchPad.exe --secure-agent as SYSTEM in the given session, on the secure desktop.</summary>
    static Process? Launch(uint session)
    {
        if (!Native.OpenProcessToken(Process.GetCurrentProcess().Handle, Native.TOKEN_ALL_ACCESS, out var token))
            throw new Win32Exception();
        try
        {
            if (!Native.DuplicateTokenEx(token, Native.MAXIMUM_ALLOWED, IntPtr.Zero, 2 /* impersonation */, 1 /* primary */, out var dup))
                throw new Win32Exception();
            try
            {
                if (!Native.SetTokenInformation(dup, 12 /* TokenSessionId */, ref session, 4)) throw new Win32Exception();
                var si = new Native.STARTUPINFO { cb = Marshal.SizeOf<Native.STARTUPINFO>(), lpDesktop = @"winsta0\winlogon" };
                string exe = Environment.ProcessPath!;
                if (!Native.CreateProcessAsUser(dup, exe, $"\"{exe}\" --secure-agent", IntPtr.Zero, IntPtr.Zero, false,
                        Native.CREATE_NO_WINDOW, IntPtr.Zero, Path.GetDirectoryName(exe), ref si, out var pi))
                    throw new Win32Exception();
                Native.CloseHandle(pi.hThread);
                Native.CloseHandle(pi.hProcess);
                Log.Write($"Secure service: helper started in session {session}");
                return Process.GetProcessById(pi.dwProcessId);
            }
            finally { Native.CloseHandle(dup); }
        }
        finally { Native.CloseHandle(token); }
    }
}

static class Native
{
    public const uint DESKTOP_READOBJECTS = 0x0001, GENERIC_ALL = 0x10000000, MAXIMUM_ALLOWED = 0x02000000;
    public const uint TOKEN_ALL_ACCESS = 0xF01FF, CREATE_NO_WINDOW = 0x08000000;

    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool GetUserObjectInformationW(IntPtr obj, int index, StringBuilder? info, int length, out int needed);

    public static string DesktopName(IntPtr desktop)
    {
        var sb = new StringBuilder(256);
        return GetUserObjectInformationW(desktop, 2 /* UOI_NAME */, sb, sb.Capacity * 2, out _) ? sb.ToString() : "";
    }

    [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint pid);

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder name, ref int size);

    public static string? ProcessPath(uint pid)
    {
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024); int size = sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    public static bool IsSystemProcess(Process p)
    {
        if (!OpenProcessToken(p.Handle, 0x0008 /* TOKEN_QUERY */, out var t)) return false;
        try { using var id = new WindowsIdentity(t); return id.User?.IsWellKnown(WellKnownSidType.LocalSystemSid) == true; }
        finally { CloseHandle(t); }
    }

    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int impersonation, int type, out IntPtr newToken);
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool SetTokenInformation(IntPtr token, int infoClass, ref uint info, int length);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct STARTUPINFO
    {
        public int cb; public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool CreateProcessAsUser(IntPtr token, string app, string cmdLine, IntPtr procAttr, IntPtr threadAttr,
        bool inherit, uint flags, IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
}
