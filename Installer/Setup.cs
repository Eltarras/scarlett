using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.Win32;

namespace ScarlettSetup
{
    public enum StepState { Waiting, Working, Done, Failed }

    /// <summary>One line of the install list.</summary>
    public sealed class Step
    {
        public Step(string title, double weight) { Title = title; Weight = weight; }
        public string Title { get; }
        public double Weight { get; }
        public StepState State { get; set; }
        public string Detail { get; set; } = "Waiting";
    }

    /// <summary>
    /// Installs Scarlett from the packages embedded in this exe: trusts the signing certificate, installs the framework
    /// packages that are missing, then Scarlett and the Command Center widget. Package work goes through Windows PowerShell's
    /// Add-AppxPackage, the same path the old Install.ps1 used.
    /// </summary>
    public sealed class Setup
    {
        public const string FamilyName = "Scarlett_yzt3y8c8yzts0";
        public const int MinimumBuild = 26100;
        private const int HandheldDeviceForm = 46;
        internal const string TrustCertificateArgument = "--trust-certificate";

        public static readonly string LogPath = Path.Combine(Path.GetTempPath(), "ScarlettSetup.log");

        public Step Certificate { get; } = new Step("Trust Scarlett’s signing certificate", 15);
        public Step Frameworks { get; } = new Step("Windows App Runtime and other frameworks", 20);
        public Step App { get; } = new Step("Scarlett", 55);
        public Step Widget { get; } = new Step("Scarlett Command Center (Game Bar widget)", 10);
        public IReadOnlyList<Step> Steps => new[] { Certificate, Frameworks, App, Widget };

        /// <summary>Raised (on a worker thread) whenever a step or the overall progress changes.</summary>
        public event Action Changed;

        /// <summary>0–1 across all steps.</summary>
        public double Progress { get; private set; }

        public bool WasUpdate { get; private set; }

        private string _work;

        // ── Checks shown before installing ──────────────────────────────────────

        public static int WindowsBuild
        {
            get
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    return int.TryParse(key?.GetValue("CurrentBuildNumber") as string, out int b) ? b : Environment.OSVersion.Version.Build;
            }
        }

        public static string WindowsVersionText
        {
            get
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string display = key?.GetValue("DisplayVersion") as string;
                    object ubr = key?.GetValue("UBR");
                    return $"Version {display ?? "?"}, build {WindowsBuild}{(ubr != null ? "." + ubr : "")}";
                }
            }
        }

        [DllImport("api-ms-win-gaming-experience-l1-1-0.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsGamingFullScreenExperienceSupported();

        /// <summary>True when Xbox mode exists on this PC at all.</summary>
        public static bool XboxModeAvailable
        {
            get { try { return IsGamingFullScreenExperienceSupported(); } catch { return false; } }
        }

        /// <summary>True for the handheld edition of Xbox mode, the one that allows a custom home app.</summary>
        public static bool XboxModeHandheldEdition
        {
            get
            {
                try
                {
                    using (var oem = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\OEM"))
                        return oem?.GetValue("DeviceForm") is int form && form == HandheldDeviceForm;
                }
                catch { return false; }
            }
        }

        // ── Install ─────────────────────────────────────────────────────────────

        public async Task RunAsync()
        {
            Log($"==== Scarlett setup {DateTime.Now:yyyy-MM-dd HH:mm:ss}, Windows {WindowsVersionText}");
            try
            {
                await Task.Run(() =>
                {
                    Unpack();
                    TrustCertificate();
                    InstallFrameworks();
                    WasUpdate = InstalledVersion("Scarlett") != null;
                    InstallPackage(App, "Scarlett_*.msix");
                    InstallPackage(Widget, "ScarlettWidget_*.msix");
                    Progress = 1;
                    Changed?.Invoke();
                });
            }
            finally
            {
                try { if (_work != null) Directory.Delete(_work, true); } catch { }
            }
        }

        private void Unpack()
        {
            Begin(Certificate, "Unpacking…");
            using (var zip = OpenPayload())
            {
                _work = Path.Combine(Path.GetTempPath(), "ScarlettSetup-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                zip.ExtractToDirectory(_work);
            }
            Log("unpacked to " + _work);
        }

        private void TrustCertificate()
        {
            using (var cert = ReadEmbeddedCertificate())
            {
                if (IsCertificateTrusted(cert))
                {
                    Finish(Certificate, "Already trusted");
                    return;
                }

                Begin(Certificate, "Waiting for Windows approval…");
                try
                {
                    using (var helper = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, TrustCertificateArgument)
                    {
                        UseShellExecute = true,
                        Verb = "runas",
                    }))
                    {
                        helper?.WaitForExit();
                    }
                }
                catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
                {
                    throw new SetupException("Windows approval was cancelled. Try again to trust Scarlett’s signing certificate.");
                }

                if (!IsCertificateTrusted(cert))
                    throw new SetupException("Windows couldn’t trust Scarlett’s signing certificate.");

                Finish(Certificate, "Done");
            }
        }

        private static ZipArchive OpenPayload()
        {
            Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip");
            if (payload == null) throw new SetupException("This copy of the installer has no packages inside it. Download it again from the Scarlett releases page.");
            return new ZipArchive(payload, ZipArchiveMode.Read);
        }

        private static X509Certificate2 ReadEmbeddedCertificate()
        {
            using (var zip = OpenPayload())
            using (var bytes = new MemoryStream())
            {
                var entry = zip.GetEntry("Scarlett.cer") ?? throw new SetupException("The installer is missing its signing certificate.");
                using (var certificate = entry.Open()) certificate.CopyTo(bytes);
                return new X509Certificate2(bytes.ToArray());
            }
        }

        private static bool IsCertificateTrusted(X509Certificate2 cert)
        {
            using (var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine))
            {
                store.Open(OpenFlags.ReadOnly);
                return store.Certificates.Find(X509FindType.FindByThumbprint, cert.Thumbprint, false).Count > 0;
            }
        }

        internal static void InstallEmbeddedCertificate()
        {
            using (var cert = ReadEmbeddedCertificate())
            using (var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine))
            {
                store.Open(OpenFlags.ReadWrite);
                store.Add(cert);
                Log($"certificate {cert.Subject} {cert.Thumbprint}: added");
            }
        }

        private void InstallFrameworks()
        {
            string dir = Path.Combine(_work, "Dependencies");
            var deps = Directory.Exists(dir)
                ? Directory.GetFiles(dir).Where(f => f.EndsWith(".appx", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".msix", StringComparison.OrdinalIgnoreCase)).ToArray()
                : new string[0];
            int installed = 0;
            for (int i = 0; i < deps.Length; i++)
            {
                var id = ReadIdentity(deps[i]);
                Begin(Frameworks, $"Checking {i + 1} of {deps.Length}…", (double)i / Math.Max(1, deps.Length));
                Version have = InstalledVersion(id.Name, id.Architecture);
                if (have != null && have >= id.Version) { Log($"{id.Name} {id.Version}: have {have}, skipped"); continue; }

                Begin(Frameworks, $"Installing {id.Name}…", (double)i / Math.Max(1, deps.Length));
                string result = AddPackage(deps[i], forceShutdown: false);
                if (result == null) installed++;
                else if (result.Contains("0x80073D06")) Log($"{id.Name}: newer version present");
                else if (result.Contains("0x80073D02")) Log($"{id.Name}: in use by another app, keeping the installed one");
                else throw new SetupException($"Couldn’t install {id.Name}.", result);
            }
            Finish(Frameworks, installed == 0 ? "Already installed" : $"Installed {installed}");
        }

        private void InstallPackage(Step step, string pattern)
        {
            string file = Directory.GetFiles(_work, pattern).FirstOrDefault();
            if (file == null) throw new SetupException($"The installer is missing {pattern}. Download it again.");
            var id = ReadIdentity(file);
            Version before = InstalledVersion(id.Name);
            if (before != null && IsDeveloperBuild(id.Name))
                throw new SetupException($"A developer build of {step.Title} is installed. Remove it first (Settings › Apps), then run setup again.");

            Begin(step, before == null ? "Installing…" : "Updating…", 0.1);
            string result = AddPackage(file, forceShutdown: true);
            if (result != null)
            {
                if (result.Contains("0x80073D06"))
                    throw new SetupException($"A newer version of {step.Title} ({before}) is already installed.", result);
                throw new SetupException($"Couldn’t install {step.Title}.", result);
            }
            Finish(step, before == null ? "Installed" : before == id.Version ? "Reinstalled" : $"Updated from {before.ToString(3)}");
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        private void Begin(Step step, string detail, double fraction = 0)
        {
            step.State = StepState.Working;
            step.Detail = detail;
            Progress = Steps.TakeWhile(s => s != step).Sum(s => s.Weight) / Steps.Sum(s => s.Weight)
                     + step.Weight * fraction / Steps.Sum(s => s.Weight);
            Changed?.Invoke();
        }

        private void Finish(Step step, string detail)
        {
            step.State = StepState.Done;
            step.Detail = detail;
            Progress = Steps.TakeWhile(s => s != step).Sum(s => s.Weight) / Steps.Sum(s => s.Weight) + step.Weight / Steps.Sum(s => s.Weight);
            Changed?.Invoke();
        }

        public void Fail(string detail)
        {
            var step = Steps.FirstOrDefault(s => s.State == StepState.Working);
            if (step != null) { step.State = StepState.Failed; step.Detail = detail; }
            Changed?.Invoke();
        }

        private sealed class Identity { public string Name; public Version Version; public string Architecture; }

        private static Identity ReadIdentity(string package)
        {
            using (var zip = ZipFile.OpenRead(package))
            {
                var entry = zip.GetEntry("AppxManifest.xml") ?? throw new SetupException($"{Path.GetFileName(package)} is damaged. Download the installer again.");
                var doc = new XmlDocument();
                using (var s = entry.Open()) doc.Load(s);
                var identity = doc.DocumentElement.ChildNodes.OfType<XmlElement>().First(e => e.LocalName == "Identity");
                return new Identity
                {
                    Name = identity.GetAttribute("Name"),
                    Version = Version.Parse(identity.GetAttribute("Version")),
                    Architecture = identity.GetAttribute("ProcessorArchitecture"),
                };
            }
        }

        private static Version InstalledVersion(string name, string architecture = null)
        {
            string filter = architecture == null ? "" : $" | Where-Object {{ \"$($_.Architecture)\" -eq {Quote(architecture)} }}";
            var (_, output) = PowerShell($"Get-AppxPackage -Name {Quote(name)}{filter} | ForEach-Object {{ $_.Version.ToString() }}");
            return output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => Version.TryParse(l.Trim(), out var v) ? v : null)
                .Where(v => v != null).OrderByDescending(v => v).FirstOrDefault();
        }

        private static bool IsDeveloperBuild(string name)
        {
            var (_, output) = PowerShell($"Get-AppxPackage -Name {Quote(name)} | ForEach-Object {{ $_.IsDevelopmentMode }}");
            return output.IndexOf("True", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Installs a package; null on success, otherwise the error text.</summary>
        private static string AddPackage(string path, bool forceShutdown)
        {
            var (_, output) = PowerShell(
                "$ErrorActionPreference = 'Stop'; try { Add-AppxPackage -Path " + Quote(path) + (forceShutdown ? " -ForceApplicationShutdown" : "") +
                "; 'SCARLETT-OK' } catch { 'SCARLETT-ERR ' + $_.Exception.Message }");
            if (output.Contains("SCARLETT-OK")) return null;
            int i = output.IndexOf("SCARLETT-ERR ", StringComparison.Ordinal);
            return i >= 0 ? output.Substring(i + 13).Trim() : output.Trim();
        }

        private static string Quote(string s) => "'" + s.Replace("'", "''") + "'";

        private static (int code, string output) PowerShell(string script)
        {
            Log("> " + script);
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            using (var p = Process.Start(psi))
            {
                var stderr = p.StandardError.ReadToEndAsync();
                string stdout = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                string all = stdout + stderr.Result;
                Log(all.TrimEnd());
                return (p.ExitCode, all);
            }
        }

        public static void Log(string line)
        {
            try { File.AppendAllText(LogPath, line + Environment.NewLine); } catch { }
        }

        // ── After installing ────────────────────────────────────────────────────

        /// <summary>Opens a file, protocol or packaged app through the Windows shell.</summary>
        public static void OpenAsUser(string target)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", target) { UseShellExecute = false }); }
            catch (Exception ex) { Log("open failed: " + ex.Message); }
        }

        /// <summary>
        /// Scarlett sets this event once its window is on screen (see Scarlett's App.SignalSetupShown), so setup can stay
        /// in front until then instead of dropping the user back to whatever was behind it.
        /// </summary>
        private const string ShownEventName = @"Local\Scarlett.Shown";

        [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        private const int AnyProcess = -1; // ASFW_ANY

        /// <summary>
        /// Opens Scarlett and waits until it shows a window (or the timeout passes). Setup is in the foreground, so it can
        /// hand Scarlett the right to take the foreground; without that, Windows (and Xbox mode) may keep it behind.
        /// </summary>
        public static async Task<bool> LaunchScarlettAndWaitAsync(TimeSpan timeout)
        {
            using (var shown = new EventWaitHandle(false, EventResetMode.ManualReset, ShownEventName))
            {
                shown.Reset();
                AllowSetForegroundWindow(AnyProcess);
                OpenAsUser($"shell:AppsFolder\\{FamilyName}!App");
                Log("waiting for Scarlett's window");

                var started = Stopwatch.StartNew();
                while (started.Elapsed < timeout)
                {
                    if (shown.WaitOne(0)) { Log($"Scarlett signalled after {started.ElapsedMilliseconds} ms"); return true; }
                    // Older builds don't set the event: a visible Scarlett window counts too, after a short grace period.
                    if (started.Elapsed > TimeSpan.FromSeconds(3) && ScarlettWindowVisible()) { Log($"Scarlett window seen after {started.ElapsedMilliseconds} ms"); return true; }
                    AllowSetForegroundWindow(AnyProcess);
                    await Task.Delay(200);
                }
                Log("Scarlett didn't show a window in time");
                return false;
            }
        }

        private static bool ScarlettWindowVisible()
        {
            foreach (var p in Process.GetProcessesByName("Scarlett"))
            {
                using (p)
                {
                    try { if (p.MainWindowHandle != IntPtr.Zero && IsWindowVisible(p.MainWindowHandle)) return true; }
                    catch { }
                }
            }
            return false;
        }

        public static void OpenXboxModeSettings() => OpenAsUser("ms-settings:gaming-fullscreen");
    }

    public sealed class SetupException : Exception
    {
        public SetupException(string message, string details = null) : base(message) { Details = details; }
        public string Details { get; }
    }
}
