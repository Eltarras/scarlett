using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Frame rate of the game in front, from Intel PresentMon (bundled in Tools\PresentMon, MIT licence).
    /// PresentMon reads the Windows graphics event trace, which needs admin rights or membership of the
    /// "Performance Log Users" group (set up once). It runs only while the overlay is on.
    /// </summary>
    public static class FpsService
    {
        private static readonly object Gate = new();
        private static Process? _proc;
        private static DateTime _retryAt;
        private static volatile bool _sessionFailed;
        private static Task _ending = Task.CompletedTask;
        private static readonly Dictionary<int, (string Name, Queue<(DateTime At, double Ms)> Frames)> _byPid = new();

        /// <summary>Why there is no frame rate (null when it works or hasn't been tried).</summary>
        public static string? Problem { get; private set; }

        // Presenters that are never "the game".
        private static readonly string[] Ignore =
        {
            "dwm.exe", "Scarlett.exe", "GameBar.exe", "ScarlettWidget.exe", "explorer.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe",
            "msedgewebview2.exe", "msedge.exe", "TextInputHost.exe", "SearchHost.exe", "steamwebhelper.exe", "EpicWebHelper.exe", "XboxPcApp.exe", "GameBarFTServer.exe",
        };

        private const string PerfLogUsers = FpsSetup.PerfLogUsers;

        /// <summary>This sign-in can read frame times: admin, or in "Performance Log Users".</summary>
        public static bool Ready { get; } = CheckReady();

        private static bool CheckReady()
        {
            try
            {
                var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                var p = new System.Security.Principal.WindowsPrincipal(id);
                return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)
                    || id.Groups?.Any(g => g.Value == PerfLogUsers) == true;
            }
            catch { return false; }
        }

        // Whether the account is in the group now (sign-in or not), read once and again after a setup; null when unknown.
        private static bool? _member;
        private static bool _memberRead;

        /// <summary>
        /// ok / setup (needs the one-time admin step) / signin (done; takes effect after signing in again). Read from
        /// the group itself where possible, so a setup that never worked (0.2.0 reported success either way) shows as
        /// still needed.
        /// </summary>
        public static string Status
        {
            get
            {
                if (Ready) return "ok";
                return FpsSetup.Status(false, MemberNow, SettingsStore.Data.FpsSetupDone);
            }
        }

        /// <summary>Whether the account is in "Performance Log Users" now (read once, and again after a setup); null when unknown.</summary>
        internal static bool? MemberNow
        {
            get
            {
                if (!_memberRead) { _member = IsMember(); _memberRead = true; }
                return _member;
            }
        }

        /// <summary>The group may have changed outside the setup (a device-control handoff adds the account too): read it again next time.</summary>
        internal static void ForgetMembership() => _memberRead = false;

        private static int _setupRunning;

        /// <summary>Whether a setup is waiting on its admin prompt or running.</summary>
        public static bool SetupRunning => Volatile.Read(ref _setupRunning) != 0;

        /// <summary>
        /// One-time setup: add this account to "Performance Log Users" (Windows asks for admin), then check that it is
        /// there. The account is named by its identifier, read here unelevated: whoever approves the prompt, it is the
        /// player who is added. On the ROG Allys whose power button only Windows' power events show, the same prompt
        /// also lets Enhanced sleep follow the button (PowerButtonAccess); that part failing is logged, and is not the
        /// frame counter's failure. Null when a setup is already running.
        /// </summary>
        public static async Task<FpsSetupResult?> SetupAsync()
        {
            bool grant = Sleep.PowerButtonAccessService.GrantWanted;
            if (await RunAccessSetupAsync(grant) is not { } run) return null;
            var (startError, exitCode) = run;
            var result = FpsSetup.Result(startError, exitCode, MemberNow);
            if (exitCode == FpsSetup.GrantFailedExit) DebugLogger.Log("[FPS] setup: the account is in the group, but the power button permission for Enhanced sleep couldn't be given");
            DebugLogger.Log($"[FPS] setup: {result}{(grant ? " (with the power button permission)" : "")}");
            if (grant && startError == null && exitCode == FpsSetup.MemberExit)
                Sleep.PowerButtonAccessService.AccessChanged("the frame counter's setup let this sign-in follow the power button");
            return result;
        }

        /// <summary>
        /// The one elevated script behind both the frame counter's setup and Enhanced sleep's (PowerButtonAccess.SetupScript):
        /// the group, and the power button permission when <paramref name="grant"/>. Returns the Windows error when it
        /// couldn't start (1223: the prompt was declined) or its exit code; null when a setup is already running.
        /// Afterwards the group is read again, and a setup that put the account there is remembered.
        /// </summary>
        internal static async Task<(int? StartError, int? ExitCode)?> RunAccessSetupAsync(bool grant)
        {
            if (Interlocked.Exchange(ref _setupRunning, 1) != 0) return null;
            try
            {
                var outcome = await RunScriptAsync(grant);
                bool memberByScript = outcome.StartError == null && outcome.ExitCode is FpsSetup.MemberExit or FpsSetup.GrantFailedExit;
                _member = IsMember() ?? (memberByScript ? true : _member);
                _memberRead = true;
                if (memberByScript && _member != false)
                {
                    SettingsStore.Data.FpsSetupDone = true;
                    SettingsStore.Save();
                }
                return outcome;
            }
            finally { Volatile.Write(ref _setupRunning, 0); }
        }

        private static async Task<(int? StartError, int? ExitCode)> RunScriptAsync(bool grant)
        {
            string? sid;
            try { sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value; }
            catch (Exception ex) { DebugLogger.Log("[FPS] couldn't read this account: " + ex.Message); return (-1, null); }
            if (!FpsSetup.IsSid(sid)) { DebugLogger.Log("[FPS] couldn't read this account's identifier"); return (-1, null); }
            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(Sleep.PowerButtonAccess.SetupScript(sid!, grant)));
            DebugLogger.Log($"[FPS] asking for admin to add this account to Performance Log Users{(grant ? " and let it follow the power button" : "")}");
            try
            {
                // Off the UI thread (the widget's command arrives there): Process.Start waits for the admin prompt.
                using var p = await Task.Run(() => Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + encoded)
                {
                    UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
                }));
                if (p == null) return (-1, null);
                await p.WaitForExitAsync();
                DebugLogger.Log($"[FPS] setup script exited with {p.ExitCode}");
                return (null, p.ExitCode);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                DebugLogger.Log(ex.NativeErrorCode == FpsSetup.PromptDeclined ? "[FPS] admin prompt declined" : $"[FPS] couldn't start the setup ({ex.NativeErrorCode}: {ex.Message})");
                return (ex.NativeErrorCode, null);
            }
            catch (Exception ex)
            {
                DebugLogger.Log("[FPS] setup failed: " + ex.Message);
                return (-1, null);
            }
        }

        /// <summary>
        /// Whether this account is in "Performance Log Users" now, read unelevated (any signed-in user may list a local
        /// group's members); null when it can't be read. Unlike <see cref="Ready"/> this sees a change made since sign-in.
        /// </summary>
        private static bool? IsMember()
        {
            IntPtr buffer = IntPtr.Zero;
            try
            {
                var me = System.Security.Principal.WindowsIdentity.GetCurrent().User;
                if (me == null) return null;
                string group = new System.Security.Principal.SecurityIdentifier(PerfLogUsers)
                    .Translate(typeof(System.Security.Principal.NTAccount)).Value.Split('\\')[^1];
                int status = NetLocalGroupGetMembers(null, group, 0, out buffer, -1, out int read, out _, IntPtr.Zero);
                if (status != 0) { DebugLogger.Log($"[FPS] couldn't list the group's members ({status})"); return null; }
                for (int i = 0; i < read; i++)
                {
                    var sid = Marshal.ReadIntPtr(buffer, i * IntPtr.Size);
                    if (sid != IntPtr.Zero && new System.Security.Principal.SecurityIdentifier(sid) == me) return true;
                }
                return false;
            }
            catch (Exception ex) { DebugLogger.Log("[FPS] couldn't read the group: " + ex.Message); return null; }
            finally { if (buffer != IntPtr.Zero) NetApiBufferFree(buffer); }
        }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetLocalGroupGetMembers(string? server, string group, int level, out IntPtr buffer, int maxLength,
            out int entriesRead, out int totalEntries, IntPtr resumeHandle);

        [DllImport("netapi32.dll")]
        private static extern int NetApiBufferFree(IntPtr buffer);

        public static void Ensure(bool wanted)
        {
            lock (Gate)
            {
                if (!wanted || !Ready) { Stop(); return; }
                if (_proc is { HasExited: false } || DateTime.UtcNow < _retryAt) return;
                if (!_ending.IsCompleted) return; // the overlay asks again on its next tick
                Start();
            }
        }

        private static void Start()
        {
            var exe = Path.Combine(AppContext.BaseDirectory, "Tools", "PresentMon", "PresentMon.exe");
            if (!File.Exists(exe)) { Problem = "PresentMon is missing"; _retryAt = DateTime.MaxValue; return; }
            var args = "--output_stdout --no_console_stats --session_name " + SessionName + " --stop_existing_session --no_track_input --no_track_gpu"
                     + string.Concat(Ignore.Select(n => " --exclude " + n));
            try
            {
                var p = new Process
                {
                    StartInfo = new ProcessStartInfo(exe, args)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true, RedirectStandardError = true,
                    },
                    EnableRaisingEvents = true,
                };
                p.Start();
                _proc = p;
                Problem = null;
                _ = Task.Run(() => ReadOutput(p));
                _ = Task.Run(() => ReadErrors(p));
                DebugLogger.Log("[FPS] PresentMon started");
            }
            catch (Exception ex)
            {
                Problem = ex.Message;
                _retryAt = DateTime.UtcNow.AddMinutes(1);
                DebugLogger.Log("[FPS] couldn't start PresentMon: " + ex.Message);
            }
        }

        private static void Stop()
        {
            bool killed = false;
            try { if (_proc is { HasExited: false }) { _proc.Kill(); killed = true; } } catch { }
            _proc = null;
            lock (_byPid) _byPid.Clear();
            // Killing PresentMon leaves its trace session running, and the next start then failed to replace it
            // ("failed to start trace session: error code 4201") and waited 30 s. End the session properly.
            if (killed) _ending = Task.Run(EndSession);
        }

        private const string SessionName = "ScarlettFps";

        private static void EndSession()
        {
            var exe = Path.Combine(AppContext.BaseDirectory, "Tools", "PresentMon", "PresentMon.exe");
            if (!File.Exists(exe)) return;
            try
            {
                using var p = Process.Start(new ProcessStartInfo(exe, $"--terminate_existing_session --session_name {SessionName}")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                });
                p?.WaitForExit(5000);
            }
            catch (Exception ex) { DebugLogger.Log("[FPS] couldn't end the trace session: " + ex.Message); }
        }

        private static void ReadOutput(Process p)
        {
            try
            {
                var header = p.StandardOutput.ReadLine();
                if (header == null) return;
                var cols = header.Split(',');
                int iApp = Array.IndexOf(cols, "Application"), iPid = Array.IndexOf(cols, "ProcessID"), iMs = Array.IndexOf(cols, "MsBetweenPresents");
                if (iApp < 0 || iPid < 0 || iMs < 0) { DebugLogger.Log("[FPS] unexpected columns: " + header); return; }
                string? line;
                while ((line = p.StandardOutput.ReadLine()) != null)
                {
                    var f = line.Split(',');
                    if (f.Length <= Math.Max(iMs, Math.Max(iApp, iPid))) continue;
                    if (!int.TryParse(f[iPid], out var pid) ||
                        !double.TryParse(f[iMs], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ms) || ms <= 0) continue;
                    var now = DateTime.UtcNow;
                    lock (_byPid)
                    {
                        if (!_byPid.TryGetValue(pid, out var e)) _byPid[pid] = e = (f[iApp], new Queue<(DateTime, double)>());
                        e.Frames.Enqueue((now, ms));
                        while (e.Frames.Count > 2000 || (e.Frames.Count > 0 && now - e.Frames.Peek().At > TimeSpan.FromSeconds(20))) e.Frames.Dequeue();
                    }
                }
            }
            catch (Exception ex) { DebugLogger.Log("[FPS] read failed: " + ex.Message); }
            finally
            {
                // A session that couldn't start (an old one still closing) is worth trying again soon.
                lock (Gate) { if (_proc == p) { _proc = null; _retryAt = DateTime.UtcNow.AddSeconds(_sessionFailed ? 3 : 30); _sessionFailed = false; } }
            }
        }

        private static void ReadErrors(Process p)
        {
            try
            {
                string? line;
                while ((line = p.StandardError.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    DebugLogger.Log("[FPS] " + line.Trim());
                    if (line.Contains("failed to start trace session", StringComparison.OrdinalIgnoreCase)) _sessionFailed = true;
                    if (line.Contains("access", StringComparison.OrdinalIgnoreCase) || line.Contains("privilege", StringComparison.OrdinalIgnoreCase) || line.Contains("admin", StringComparison.OrdinalIgnoreCase))
                    {
                        Problem = "needs setup";
                        lock (Gate) _retryAt = DateTime.UtcNow.AddMinutes(2);
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// Lossless Scaling presents its scaled (and generated) frames from its own window: never "the game", even though
        /// it presents the most frames while it generates them. Its own rate is <see cref="LosslessFps"/>.
        /// </summary>
        private const string LosslessApp = "LosslessScaling.exe";

        /// <summary>Frames per second Lossless Scaling put on screen over the last two seconds, or null when it isn't presenting.</summary>
        public static int? LosslessFps()
        {
            lock (_byPid)
            {
                var now = DateTime.UtcNow;
                var frames = _byPid.Values.Where(e => string.Equals(e.Name, LosslessApp, StringComparison.OrdinalIgnoreCase))
                    .Select(e => e.Frames.Where(x => now - x.At < TimeSpan.FromSeconds(2)).Select(x => x.Ms).ToList())
                    .OrderByDescending(f => f.Count).FirstOrDefault();
                if (frames == null || frames.Count < 5) return null;
                var last = frames.Skip(Math.Max(0, frames.Count - 120)).ToList();
                return (int)Math.Round(1000 / last.Average());
            }
        }

        /// <summary>FPS and 1% low of the busiest presenting process (the game), or null if nothing is presenting.</summary>
        public static (int Fps, int Low, double FrameMs, string App)? Current()
        {
            lock (_byPid)
            {
                var now = DateTime.UtcNow;
                var best = _byPid.Values
                    .Where(e => !string.Equals(e.Name, LosslessApp, StringComparison.OrdinalIgnoreCase))
                    .Select(e => (e.Name, Recent: e.Frames.Where(x => now - x.At < TimeSpan.FromSeconds(2)).ToList(), All: e.Frames))
                    .Where(e => e.Recent.Count >= 5)
                    .OrderByDescending(e => e.Recent.Count)
                    .FirstOrDefault();
                if (best.Recent == null) return null;
                var last = best.All.Skip(Math.Max(0, best.All.Count - 60)).Select(x => x.Ms).ToList();
                double avg = last.Average();
                var sorted = best.All.Select(x => x.Ms).OrderByDescending(x => x).ToList();
                double worst = sorted[Math.Min(sorted.Count - 1, Math.Max(0, sorted.Count / 100))];
                return ((int)Math.Round(1000 / avg), (int)Math.Round(1000 / worst), avg, best.Name);
            }
        }
    }
}
