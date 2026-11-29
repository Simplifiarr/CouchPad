using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.ServiceProcess;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CouchPadSetup
{
    /// <summary>
    /// CouchPad-Setup.exe: unpacks the ready-built app and runs scripts\install.ps1 -From on it, so the
    /// installer and the from-source install do exactly the same steps.
    ///   CouchPad-Setup.exe                     window with an Install button
    ///   CouchPad-Setup.exe /silent [/securedesktop]   no window (used by the one-line installer); exit code 0 = ok
    /// </summary>
    static class Program
    {
        static string Version => Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        [STAThread]
        static int Main(string[] args)
        {
            bool silent = args.Any(a => a.Equals("/silent", StringComparison.OrdinalIgnoreCase));
            bool secure = args.Any(a => a.Equals("/securedesktop", StringComparison.OrdinalIgnoreCase));
            if (silent)
            {
                var log = new StringBuilder();
                int code = Install(secure || HasService(), line => log.AppendLine(line)).GetAwaiter().GetResult();
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "CouchPad-setup.log"), log.ToString());
                return code;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
            return 0;
        }

        internal static bool HasService()
        {
            try { return ServiceController.GetServices().Any(s => s.ServiceName == "CouchPadSecure"); }
            catch { return false; }
        }

        /// <summary>Unpacks and installs. Returns the installer's exit code (0 = ok).</summary>
        internal static async Task<int> Install(bool secureDesktop, Action<string> log)
        {
            string work = Path.Combine(Path.GetTempPath(), "CouchPad-setup-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                log($"Unpacking CouchPad {Version}...");
                string app = Path.Combine(work, "app");
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(work);
                    var asm = Assembly.GetExecutingAssembly();
                    using (var zip = new ZipArchive(asm.GetManifestResourceStream("payload.zip")))
                        zip.ExtractToDirectory(app);
                    foreach (var name in new[] { "install.ps1", "uninstall.ps1" })
                        using (var s = asm.GetManifestResourceStream(name))
                        using (var f = File.Create(Path.Combine(work, name)))
                            s.CopyTo(f);
                });

                string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                var psi = new ProcessStartInfo(ps,
                    $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{Path.Combine(work, "install.ps1")}\" -From \"{app}\"" +
                    (secureDesktop ? " -SecureDesktop" : " -RemoveSecureDesktop"))
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                };
                using (var p = new Process { StartInfo = psi, EnableRaisingEvents = true })
                {
                    p.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data); };
                    p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data); };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    await Task.Run(() => p.WaitForExit());
                    return p.ExitCode;
                }
            }
            catch (Exception e)
            {
                log("Setup failed: " + e.Message);
                return 1;
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { /* temp folder; Windows cleans it eventually */ }
            }
        }
    }

    sealed class SetupForm : Form
    {
        readonly CheckBox secure = new CheckBox();
        readonly Button install = new Button();
        readonly TextBox output = new TextBox();

        public SetupForm()
        {
            Text = "CouchPad Setup";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(520, 400);
            Padding = new Padding(16);

            var title = new Label
            {
                Text = "CouchPad " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3),
                Font = new Font(Font.FontFamily, 15f), AutoSize = true, Location = new Point(16, 14),
            };
            var about = new Label
            {
                Text = "Use your phone as a touchpad, keyboard, remote and gamepad for this PC.\n" +
                       "CouchPad starts by itself when you sign in. Its tray icon shows a QR code to pair your phone.",
                Location = new Point(18, 52), Size = new Size(484, 48),
            };
            secure.Text = "Let the phone click UAC prompts and type on the lock screen\n(adds a small helper service)";
            secure.Location = new Point(18, 104);
            secure.Size = new Size(484, 40);
            secure.Checked = Program.HasService();

            output.Multiline = true;
            output.ReadOnly = true;
            output.ScrollBars = ScrollBars.Vertical;
            output.Location = new Point(18, 152);
            output.Size = new Size(484, 186);
            output.BackColor = SystemColors.Window;
            output.Text = "Click Install. Updating? Just run this again: your PIN and settings are kept.";

            install.Text = "Install";
            install.Size = new Size(110, 32);
            install.Location = new Point(392, 352);
            install.Click += async (_, __) => await RunInstall();
            AcceptButton = install;

            Controls.AddRange(new Control[] { title, about, secure, output, install });
        }

        void Log(string line)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(Log), line); return; }
            output.AppendText(line + Environment.NewLine);
        }

        async Task RunInstall()
        {
            if (install.Text == "Close") { Close(); return; }
            install.Enabled = secure.Enabled = false;
            output.Clear();
            int code = await Program.Install(secure.Checked, Log);
            install.Enabled = true;
            install.Text = "Close";
            if (code == 0)
                Log(Environment.NewLine + "All done. Click the CouchPad icon in the tray (by the clock) and scan the QR code with your phone.");
            else
                Log(Environment.NewLine + "Something went wrong (code " + code + "). The lines above say what.");
        }
    }
}
