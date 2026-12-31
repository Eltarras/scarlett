using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using Scarlett.Models;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using Scarlett.Services.Sleep;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Preload game launchers (Settings → Library, Experimental channel): a while after Scarlett starts, and once Home is left
    /// alone, the launchers games go through are started one at a time without their windows, so the first game doesn't wait
    /// for them. Off until turned on; then every installed one, less those the player takes out. Once each time Scarlett
    /// runs: a launcher the player closes stays closed, and none is ever closed from here. On the charger only for now.
    /// Nothing in a launcher is clicked, typed or changed: one that shows a window goes behind Scarlett each time it comes
    /// to the front by itself (<see cref="AheadFront"/>), and waits to be opened by hand before it is started ahead again.
    /// What may start when is <see cref="PreloadRules"/>'. UI thread.
    /// </summary>
    internal static class PreloadLaunchers
    {
        /// <summary>A launcher Scarlett can start ahead.</summary>
        /// <param name="Id">As saved in the settings.</param>
        /// <param name="Name">Its own name, as it is in every language.</param>
        /// <param name="Processes">Its programs, without ".exe": the first is the launcher itself.</param>
        /// <param name="Exe">Its program, or null when it isn't installed.</param>
        /// <param name="Quiet">The arguments that start it without its window.</param>
        /// <param name="Ready">Why it can't start by itself now (for the log), or null.</param>
        private sealed record Launcher(string Id, string Name, string[] Processes, Func<string?> Exe, string Quiet, Func<string?>? Ready = null);

        private static readonly Launcher[] Known =
        {
            // The switch Scarlett has always used for a download or a change of account (SteamInstaller.StartSteamSilently).
            new("steam", "Steam", new[] { "steam", "steamwebhelper" }, SteamExe, "-silent", SteamReady),
            // Ubisoft documents no quiet start: its own entry in Windows' start-up list is used where there is one (StartUpArguments).
            new("ubisoft", "Ubisoft Connect", new[] { "upc", "UbisoftConnect", "UplayWebCore" }, UbisoftExe, ""),
            // As in its own entry in Windows' start-up list, read on a Legion Go 2 (2026-12-23).
            new("ea", "EA app", new[] { "EADesktop", "EALauncher", "EACefSubProcess" }, () => WindowsApps.LinkProgram("link2ea", "EALauncher.exe"), "-silentOs"),
            // The switches of the next three are what players report (Epic's a guess), not what the makers document. None was seen working by us.
            // Scarlett starts Epic's games through its own downloader where that is installed; the launcher isn't needed then.
            new("epic", "Epic Games Launcher", new[] { "EpicGamesLauncher", "EpicWebHelper" },
                () => Legendary.IsInstalled || Off("Epic") ? null : WindowsApps.LinkProgram("com.epicgames.launcher"), "-silent"),
            // GOG's games start by themselves unless the player has them go through Galaxy.
            new("gog", "GOG Galaxy", new[] { "GalaxyClient", "GalaxyClient Helper" },
                () => !SettingsStore.Data.LaunchGogViaGalaxy || Off("GOG") ? null : WindowsApps.LinkProgram("goggalaxy", "GalaxyClient.exe"), "/launchViaAutoStart"),
            new("battlenet", "Battle.net", new[] { "Battle.net", "Battle.net Launcher" }, () => WindowsApps.LinkProgram("battlenet", "Battle.net.exe"), "--autostarted"),
        };

        private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5), TickWaiting = TimeSpan.FromSeconds(20);
        private static DispatcherQueue? _ui;
        private static DispatcherQueueTimer? _timer;
        private static Func<bool> _launching = () => false, _leftAlone = () => false;
        private static bool _ticking, _powerWatched;
        private static long _nextAt;
        private static string? _waiting;
        /// <summary>Launchers started, found running or given up on since Scarlett started.</summary>
        private static readonly HashSet<string> Done = new();

        // The launcher started last, while it is watched.
        private static Launcher? _started;
        private static PreloadWatch? _watch;
        private static long _startedAt;

        // Every launcher started ahead and not the player's yet: it doesn't keep the front over Home (AheadFront).
        private static readonly List<(Launcher Launcher, AheadFront Front)> Ahead = new();
        private static readonly long Epoch = Stopwatch.GetTimestamp();
        private static DispatcherQueueTimer? _frontTimer;
        private static long _tookFrom, _tookTo;
        private static int _looks;
        private static TimeSpan? _input, _opened;

        internal static bool Offered => ExperimentalFeatures.IsOn(ExperimentalFeature.PreloadLaunchers);

        /// <param name="launching">A game is on its way.</param>
        /// <param name="leftAlone">Scarlett is in front and nobody pressed anything for <see cref="PreloadRules.Quiet"/>.</param>
        internal static void Start(DispatcherQueue ui, Func<bool> launching, Func<bool> leftAlone)
        {
            if (SafeStart.Active) return;
            _ui = ui;
            _launching = launching;
            _leftAlone = leftAlone;
            Begin();
        }

        // ── Settings ────────────────────────────────────────────────────

        /// <summary>The installed launchers, for their rows.</summary>
        internal static List<(string Id, string Name)> Installed() => Known.Where(l => l.Exe() != null).Select(l => (l.Id, l.Name)).ToList();

        internal static bool IsOn(string id) => !SettingsStore.Data.PreloadLeftOut.Contains(id);

        /// <summary>It opened a window last time and is left alone until the player opened it, or chose it again.</summary>
        internal static bool NeedsYou(string id) => SettingsStore.Data.PreloadNeedsYou.Contains(id);

        /// <summary>Chosen or taken out. The caller saves (SettingsRowsBase.Saved), then calls <see cref="Changed"/>.</summary>
        internal static void Choose(string id, bool on)
        {
            var d = SettingsStore.Data;
            d.PreloadNeedsYou.Remove(id);
            if (on) d.PreloadLeftOut.Remove(id);
            else if (!d.PreloadLeftOut.Contains(id)) d.PreloadLeftOut.Add(id);
            Done.Remove(id);
        }

        /// <summary>The switch or a launcher was changed in Settings.</summary>
        internal static void Changed() => Begin();

        // ── At work ─────────────────────────────────────────────────────

        private static void Begin()
        {
            if (_ui is not { } ui || !Offered || !SettingsStore.Data.PreloadLaunchers) { Stop(); return; }
            _nextAt = Math.Max(_nextAt, Environment.TickCount64 + (long)PreloadRules.First.TotalMilliseconds);
            if (!_powerWatched)
            {
                _powerWatched = true;
                // On battery nothing is looked at: the charger starts it again.
                Windows.System.Power.PowerManager.PowerSupplyStatusChanged += (_, _) => _ui?.TryEnqueue(() =>
                {
                    if (Offered && SettingsStore.Data.PreloadLaunchers && PowerService.Source == PowerSource.Plugged) _timer?.Start();
                });
            }
            if (_timer == null)
            {
                _timer = ui.CreateTimer();
                _timer.Interval = Tick;
                _timer.Tick += (_, _) => Look();
            }
            _timer.Start();
        }

        /// <summary>Nothing left to do, or not now: no timer runs. A launcher just started is still watched.</summary>
        private static void Stop()
        {
            if (_started == null) _timer?.Stop();
        }

        private static async void Look()
        {
            if (_ticking) return;
            _ticking = true;
            try
            {
                if (_started != null) await WatchAsync();
                else await NextAsync();
            }
            catch (Exception ex) { DebugLogger.Log($"[Preload] {ex.Message}"); }
            finally { _ticking = false; }
        }

        private static async Task NextAsync()
        {
            var d = SettingsStore.Data;
            if (!Offered || !d.PreloadLaunchers) { Stop(); return; }
            if (Environment.TickCount64 < _nextAt) return;
            var left = PreloadRules.Chosen(Known.Where(l => !Done.Contains(l.Id)).Select(l => l.Id), d.PreloadLeftOut, Array.Empty<string>());
            if (left.Count == 0) { Stop(); return; }
            var launcher = Known.First(l => l.Id == left[0]);

            // First, as it costs next to nothing: while a game runs no process is looked for.
            bool plugged = PowerService.Source == PowerSource.Plugged;
            string? waits = PreloadRules.WaitsFor(new(plugged, _leftAlone(), Busy(), FreeMemory(),
                QuickResume.HasSuspendedGames ? QuickResume.FreeCommit() - QuickResumeRules.ReserveBytes : null));
            if (_timer != null) _timer.Interval = waits == null ? Tick : TickWaiting;
            if (waits != null)
            {
                if (waits != _waiting) DebugLogger.Log($"[Preload] {launcher.Name} waits for {waits}");
                _waiting = waits;
                if (!plugged) Stop();
                return;
            }
            _waiting = null;

            var (exe, running, notReady) = await Task.Run(() =>
            {
                var path = launcher.Exe();
                bool up = path != null && Running(launcher.Processes);
                return (path, up, path == null || up ? null : launcher.Ready?.Invoke());
            });
            if (exe == null) { Done.Add(launcher.Id); return; }
            if (running)
            {
                // Windows, the player or a game started it: there is nothing to do, and it has been opened since.
                Done.Add(launcher.Id);
                if (d.PreloadNeedsYou.Remove(launcher.Id)) SettingsStore.Save();
                DebugLogger.Log($"[Preload] {launcher.Name} runs already");
                return;
            }
            if (NeedsYou(launcher.Id) || notReady != null)
            {
                Done.Add(launcher.Id);
                DebugLogger.Log($"[Preload] {launcher.Name} isn't started: {notReady ?? "it opened a window last time, and waits to be opened by hand"}");
                return;
            }

            Done.Add(launcher.Id);
            bool home = GameSession.IsForeground(App.MainHwnd);
            string arguments = await Task.Run(() => StartUpArguments(exe)) ?? launcher.Quiet;
            DebugLogger.Log($"[Preload] starting {launcher.Name}{(arguments.Length > 0 ? $" with {arguments}" : ", which has no quiet start that is known")}");
            try
            {
                Process.Start(new ProcessStartInfo(exe, arguments)
                {
                    UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)!, WindowStyle = ProcessWindowStyle.Minimized,
                })?.Dispose();
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Preload] {launcher.Name} didn't start: {ex.Message}");
                return;
            }
            if (_timer != null) _timer.Interval = Tick;
            _started = launcher;
            _watch = new PreloadWatch();
            _startedAt = Environment.TickCount64;
            KeepBehind(launcher, home);
        }

        /// <summary>The launcher just started: a window goes behind Scarlett, and one that stays means it wants the player.</summary>
        private static async Task WatchAsync()
        {
            if (_started is not { } launcher || _watch is not { } watch) return;
            // A game started meanwhile: the loading screen and the game deal with every window themselves.
            if (_launching() || PowerService.Playing) { EndWatch(); return; }
            var (window, permission) = await Task.Run(() => (WindowOf(launcher.Processes), Running("consent")));
            var at = TimeSpan.FromMilliseconds(Environment.TickCount64 - _startedAt);
            switch (watch.Look(at, window != IntPtr.Zero, permission))
            {
                case PreloadLook.PutBehind:
                    DebugLogger.Log($"[Preload] {launcher.Name} opened a window after {at.TotalSeconds:0} s: put behind Scarlett");
                    SetWindowPos(window, Bottom, 0, 0, 0, 0, OrderOnly);
                    LookAtFront();
                    break;
                case PreloadLook.NeedsYou:
                    DebugLogger.Log($"[Preload] {launcher.Name} {(permission ? "had Windows ask for permission" : "keeps its window open")}: not started ahead again until it was opened by hand");
                    if (!NeedsYou(launcher.Id))
                    {
                        SettingsStore.Data.PreloadNeedsYou.Add(launcher.Id);
                        SettingsStore.Save();
                    }
                    EndWatch();
                    break;
                case PreloadLook.Quiet:
                    DebugLogger.Log($"[Preload] {launcher.Name} is up without a window; {FreeMemory() / 1073741824.0:0.0} GB of memory free");
                    EndWatch();
                    break;
            }
        }

        private static void EndWatch()
        {
            _started = null;
            _watch = null;
            _nextAt = Environment.TickCount64 + (long)PreloadRules.Apart.TotalMilliseconds;
        }

        // ── The front ───────────────────────────────────────────────────

        /// <summary>
        /// Scarlett opens something outside itself for the player (a store's page, a launcher, an uninstaller): a launcher that
        /// comes to the front after it was asked for.
        /// </summary>
        internal static void PlayerOpens() => _opened = Stopwatch.GetElapsedTime(Epoch);

        /// <summary>This launcher was just started ahead: from now on it doesn't stay in front of Home by itself.</summary>
        private static void KeepBehind(Launcher launcher, bool home)
        {
            if (Ahead.Count == 0) ForegroundMonitor.Changed += FrontChanged;
            Ahead.Add((launcher, new AheadFront(home)));
            FrontChanged();
        }

        private static void FrontChanged() { _looks = 0; LookAtFront(); }

        /// <summary>The window in front changed, or it is time to look again.</summary>
        private static void LookAtFront()
        {
            try
            {
                if (Ahead.Count == 0) return;
                if (ForegroundMonitor.Holding) { ForegroundMonitor.AskAgain(); return; }
                // The sleep screens are over everything, and in desktop mode Scarlett's window is hidden on purpose.
                if (SleepCoordinator.Active || DesktopMode.Active) return;
                UserActivity.LookNow();
                long last = UserActivity.LastInputTimestamp;
                // Taking the front taps Alt, which Windows counts as the player's.
                if (last != 0 && (last < _tookFrom || last > _tookTo)) _input = Stopwatch.GetElapsedTime(Epoch, last);
                var window = LaunchMonitor.Foreground;
                string described = ForegroundMonitor.Describe();
                bool again = false;
                _looks++;
                foreach (var (launcher, front) in Ahead.ToArray())
                {
                    var whose = Whose(described, launcher.Processes);
                    var at = Stopwatch.GetElapsedTime(Epoch);
                    var act = front.Look(at, whose, _input, _opened, _launching() || PowerService.Playing);
                    if (front.Theirs)
                    {
                        DebugLogger.Log($"[Preload] {launcher.Name} is the player's now: left in front ({described})");
                        Ahead.Remove((launcher, front));
                        continue;
                    }
                    again |= AheadFront.LookAgain(whose, _looks);
                    if (act == AheadAct.None) continue;
                    if (act == AheadAct.Behind) SetWindowPos(window, Bottom, 0, 0, 0, 0, OrderOnly);
                    else ShowWindowAsync(window, 7 /* SW_SHOWMINNOACTIVE */);
                    _tookFrom = Stopwatch.GetTimestamp() - Stopwatch.Frequency / 20; // Windows' input times are that coarse
                    bool came = App.TakeForeground(App.MainHwnd, App.KeepOnTop);
                    _tookTo = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 20;
                    DebugLogger.Log($"[Preload] {launcher.Name} came in front of Scarlett by itself ({described}): {(act == AheadAct.Behind ? "put behind" : "minimised")}; Scarlett in front: {came}");
                }
                if (Ahead.Count == 0) ForegroundMonitor.Changed -= FrontChanged;
                WatchFront(again);
            }
            catch (Exception ex) { DebugLogger.Log($"[Preload] looking after the front: {ex.Message}"); }
        }

        /// <summary>Another look in a second (<see cref="AheadFront.LookAgain"/>), or none until the next change.</summary>
        private static void WatchFront(bool again)
        {
            if (!again) { _frontTimer?.Stop(); return; }
            if (_frontTimer == null)
            {
                if (_ui is not { } ui) return;
                _frontTimer = ui.CreateTimer();
                _frontTimer.Interval = AheadFront.Again;
                _frontTimer.Tick += (_, _) => LookAtFront();
            }
            if (!_frontTimer.IsRunning) _frontTimer.Start();
        }

        /// <param name="described"><see cref="ForegroundMonitor.Describe"/>'s "program [class]".</param>
        private static AheadWindow Whose(string described, string[] processes)
        {
            if (described is "nothing" or "explorer [GamingFallbackWindow]") return AheadWindow.Nothing;
            int end = described.LastIndexOf(" [", StringComparison.Ordinal);
            string program = end < 0 ? described : described[..end];
            return program == "Scarlett" ? AheadWindow.Scarlett
                : processes.Contains(program, StringComparer.OrdinalIgnoreCase) ? AheadWindow.Launcher : AheadWindow.Other;
        }

        private static bool Busy() => _launching() || PowerService.Playing || SleepCoordinator.Active || DownloadManager.ActiveJobs.Any();

        // ── The launchers ───────────────────────────────────────────────

        private static bool Off(string source) => SettingsStore.Data.DisabledSources.Contains(source);

        private static string? SteamExe() =>
            GameSources.SteamPath() is string steam && SteamInstaller.SteamExe(steam) is string exe && File.Exists(exe) ? exe : null;

        /// <summary>Steam comes up quietly only when it signs in by itself; otherwise its sign-in window would be all there is.</summary>
        private static string? SteamReady() =>
            SteamAccountSwitch.Current() is { Remembered: true } ? null : "Steam doesn't sign in by itself";

        private static string? UbisoftExe()
        {
            string? folder = null;
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher");
                folder = key?.GetValue("InstallDir") as string;
            }
            catch (Exception ex) { DebugLogger.Log($"[Preload] looking for Ubisoft Connect: {ex.Message}"); }
            folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Ubisoft", "Ubisoft Game Launcher");
            return new[] { "upc.exe", "UbisoftConnect.exe" }.Select(name => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
        }

        /// <summary>
        /// The arguments a launcher gave itself in Windows' start-up list, for its own "start with Windows": the one quiet
        /// start each maker chose. Null when it has no entry there. Only read: the entry is the player's to turn on or off.
        /// </summary>
        private static string? StartUpArguments(string exe)
        {
            const string run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
            foreach (var (hive, path) in new[] { (Registry.CurrentUser, run), (Registry.LocalMachine, run), (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run") })
            {
                try
                {
                    using var key = hive.OpenSubKey(path);
                    foreach (var name in key?.GetValueNames() ?? Array.Empty<string>())
                        if (key!.GetValue(name) is string command && StartUpEntry.Arguments(command, exe) is string arguments) return arguments;
                }
                catch (Exception ex) { DebugLogger.Log($"[Preload] reading Windows' start-up list: {ex.Message}"); }
            }
            return null;
        }

        // ── Windows ─────────────────────────────────────────────────────

        private static bool Running(params string[] names)
        {
            foreach (var name in names)
            {
                var found = Process.GetProcessesByName(name);
                foreach (var process in found) process.Dispose();
                if (found.Length > 0) return true;
            }
            return false;
        }

        private static HashSet<uint> ProcessIds(string[] names)
        {
            var ids = new HashSet<uint>();
            foreach (var name in names)
                foreach (var process in Process.GetProcessesByName(name))
                    using (process) ids.Add((uint)process.Id);
            return ids;
        }

        /// <summary>A window of the launcher's the player would see, or zero: not minimized, not a tray helper's, not hidden by the launcher itself.</summary>
        private static IntPtr WindowOf(string[] processes)
        {
            var ids = ProcessIds(processes);
            var found = IntPtr.Zero;
            if (ids.Count == 0) return found;
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
                GetWindowThreadProcessId(hwnd, out uint pid);
                if (!ids.Contains(pid) || !GetWindowRect(hwnd, out var r) || r.Right - r.Left < 200 || r.Bottom - r.Top < 100) return true;
                // Xbox mode cloaks what isn't in front, which doesn't count: that window is real.
                if (DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && (cloaked & 1 /* by the app itself */) != 0) return true;
                found = hwnd;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        private static readonly IntPtr Bottom = new(1); // HWND_BOTTOM
        private const uint OrderOnly = 0x0001 | 0x0002 | 0x0010; // no size, no move, no activate

        /// <summary>Memory not in use (bytes); as good as none when Windows doesn't say.</summary>
        private static long FreeMemory()
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            return GlobalMemoryStatusEx(ref m) ? (long)m.ullAvailPhys : 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc each, IntPtr data);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int show);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    }
}
