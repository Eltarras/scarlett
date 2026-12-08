using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Gaming.Input;

namespace Scarlett.Services
{
    /// <summary>
    /// Quick Resume: freeze a game's processes and push their memory out to the page file, so the RAM is
    /// free for the game you play next. Resuming unfreezes it; Windows reads the memory back as the game
    /// touches it. Survives sleep (and hibernate), not a restart.
    /// How many fit depends on memory, not a count: a frozen game still holds its memory commitment
    /// (RAM + page file). Scarlett keeps <see cref="ReserveBytes"/> of that free for the game you play next;
    /// when it would drop below, the oldest suspended games are unfrozen and asked to quit (they save).
    /// </summary>
    public static class QuickResume
    {
        /// <summary>Commit kept free for the next game (big games commit 8–10 GB).</summary>
        public const long ReserveBytes = 10L << 30;

        public static event Action? Changed;

        private static Microsoft.UI.Dispatching.DispatcherQueue? _ui;
        private static readonly HashSet<string> _thawedForSleep = new();
        // A pending device notification per game. True means the built-in controller needs to be cycled.
        private static readonly Dictionary<string, bool> _missedDevices = new();
        private static bool _displayOff;
        private static long? _wakeAt;
        private static (IntPtr Window, long At) _lastBuiltInArrival;
        private static readonly TimeSpan WakeDeviceWindow = TimeSpan.FromSeconds(3);

        private static Microsoft.UI.Dispatching.DispatcherQueueTimer? _watch;

        /// <summary>
        /// Also starts watching suspended games: one that ends without Scarlett (Windows or the game's own launcher closed
        /// it, it crashed when thawed for sleep…) leaves Quick Resume within a few seconds instead of lingering there.
        /// </summary>
        public static void Init(Microsoft.UI.Dispatching.DispatcherQueue ui)
        {
            _ui = ui;
            if (_watch != null) return;
            Gamepad.GamepadAdded += (_, gamepad) => OnGamepadChanged(gamepad, arrived: true);
            Gamepad.GamepadRemoved += (_, gamepad) => OnGamepadChanged(gamepad, arrived: false);
            _watch = ui.CreateTimer();
            _watch.Interval = TimeSpan.FromSeconds(3);
            _watch.IsRepeating = true;
            _watch.Tick += (_, _) => { if (SettingsStore.Data.Suspended.Count > 0) Prune(); };
            _watch.Start();
        }

        /// <summary>Generic device changes only need a window notification, except around standby.</summary>
        public static void OnDevicesChanged()
        {
            _ui?.TryEnqueue(() =>
            {
                // Modern Standby can deliver device notifications on either side of display wake.
                bool waking = _displayOff || (_wakeAt is long wake && Stopwatch.GetElapsedTime(wake) < WakeDeviceWindow);
                MarkMissedDevices(reconnect: waking);
            });
        }

        public static void OnSystemWake() => _ui?.TryEnqueue(() => _wakeAt = Stopwatch.GetTimestamp());

        private static void OnGamepadChanged(Gamepad gamepad, bool arrived)
        {
            var at = Stopwatch.GetTimestamp();
            var foreground = arrived ? LaunchMonitor.Foreground : IntPtr.Zero;
            bool builtIn = false;
            try
            {
                var raw = RawGameController.FromGameController(gamepad);
                builtIn = raw != null && AllyController.IsBuiltInGamepad(raw.HardwareVendorId, raw.HardwareProductId);
            }
            catch (Exception ex) { DebugLogger.Log($"[QuickResume] could not identify a changed gamepad: {ex.Message}"); }
            _ui?.TryEnqueue(() =>
            {
                if (arrived && builtIn) _lastBuiltInArrival = (foreground, at);
                // External and virtual gamepads should never trigger a reset of the built-in controller.
                MarkMissedDevices(reconnect: builtIn);
            });
        }

        private static void MarkMissedDevices(bool reconnect)
        {
            foreach (var entry in SettingsStore.Data.Suspended)
            {
                if (reconnect) _missedDevices[entry.Key] = true;
                else _missedDevices.TryAdd(entry.Key, false);
            }
        }

        /// <summary>
        /// The game was frozen while the controller disconnected and came back (sleep). Steam Input, which runs inside the
        /// game, doesn't recover from missing that: the game ignores the controller until it sees a reconnect while
        /// running. Give the game focus during the resume transition, then cycle the built-in controller before
        /// unpausing it. Without the Ally's controller chip, repeat the device change to the game's windows.
        /// </summary>
        private static async Task ReconnectController(SuspendedGame entry)
        {
            var sw = Stopwatch.StartNew();
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Gamepad.GamepadAdded += GamepadAdded;
            try
            {
                if (await Task.Run(AllyController.Reconnect))
                {
                    // The firmware acknowledges enabling the controller before Windows finishes adding the gamepad.
                    await Task.WhenAny(ready.Task, Task.Delay(1000));
                    GameControllerMapping.Rewrite();
                    DebugLogger.Log($"[QuickResume] {entry.Name} missed a controller reconnect while frozen; reconnected the controller in {sw.ElapsedMilliseconds} ms");
                }
                else NudgeDevices(entry);
            }
            finally { Gamepad.GamepadAdded -= GamepadAdded; }

            void GamepadAdded(object? sender, Gamepad gamepad) => ready.TrySetResult();
        }

        /// <summary>Repeat "devices changed" to every window of the game (also its hidden message windows).</summary>
        private static void NudgeDevices(SuspendedGame entry)
        {
            var pids = new HashSet<uint>(entry.Pids.Select(p => (uint)p));
            int n = 0;
            EnumWindows((h, _) => { if (Owned(h)) { PostMessage(h, 0x0219, (IntPtr)0x0007, IntPtr.Zero); n++; } return true; }, IntPtr.Zero);
            IntPtr child = IntPtr.Zero;
            while ((child = FindWindowEx((IntPtr)(-3) /*HWND_MESSAGE*/, child, null, null)) != IntPtr.Zero)
                if (Owned(child)) { PostMessage(child, 0x0219, (IntPtr)0x0007, IntPtr.Zero); n++; }
            DebugLogger.Log($"[QuickResume] {entry.Name} missed a device change while frozen; told {n} of its windows that devices changed");

            bool Owned(IntPtr h) { GetWindowThreadProcessId(h, out uint pid); return pids.Contains(pid); }
        }

        public static void OnDisplay(bool on)
        {
            _ui?.TryEnqueue(() =>
            {
                if (on && _displayOff) _wakeAt = Stopwatch.GetTimestamp();
                _displayOff = !on;
            });
        }

        private static void Refreeze(SuspendedGame entry)
        {
            for (int i = 0; i < entry.Pids.Count; i++)
            {
                if (!SameProcess(entry.Pids[i], entry.Starts.ElementAtOrDefault(i))) continue;
                var h = OpenProcess(PROCESS_SUSPEND_RESUME | PROCESS_SET_QUOTA | PROCESS_QUERY_INFORMATION, false, (uint)entry.Pids[i]);
                if (h == IntPtr.Zero) continue;
                try { if (NtSuspendProcess(h) == 0) EmptyWorkingSet(h); }
                finally { CloseHandle(h); }
            }
        }

        public static IReadOnlyList<SuspendedGame> Games => SettingsStore.Data.Suspended;
        internal static bool HasSuspendedGames => SettingsStore.Data.Suspended.Any(AnyAlive);

        public static bool IsSuspended(string key) => SettingsStore.Data.Suspended.Any(s => s.Key == key);

        /// <summary>Drop entries whose processes are gone (Scarlett restarted after a reboot, game killed…).</summary>
        public static void Prune()
        {
            if (DevPreview.FrozenHome) return; // demo recording: the suspended games aren't running on this PC
            var list = SettingsStore.Data.Suspended;
            int before = list.Count;
            var seen = new HashSet<string>();
            list.RemoveAll(s => !seen.Add(s.Key)); // one entry per game (older builds could add a game twice)
            list.RemoveAll(s =>
            {
                if (AnyAlive(s)) return false;
                DebugLogger.Log($"[QuickResume] {s.Name} ended while suspended (not by Scarlett); removed from Quick Resume");
                _thawedForSleep.Remove(s.Key);
                _missedDevices.Remove(s.Key);
                return true;
            });
            if (list.Count != before) { SettingsStore.Save(); Changed?.Invoke(); }
        }

        /// <summary>Why this game can't be suspended, or null if it can.</summary>
        public static string? Blocker(Game g)
        {
            if (SettingsStore.Data.NoSuspend.Contains(g.Key)) return L10n.Get("YouTurnedQuickResumeOffForThisGame");
            var dir = g.InstallDir;
            if (dir != null && Directory.Exists(dir))
            {
                try
                {
                    foreach (var d in Directory.EnumerateDirectories(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true }))
                    {
                        var n = Path.GetFileName(d);
                        if (n.Contains("EasyAntiCheat", StringComparison.OrdinalIgnoreCase) || n.Contains("BattlEye", StringComparison.OrdinalIgnoreCase))
                            return L10n.Get("ItUsesAntiCheatFrozenGameAsTampering");
                    }
                }
                catch { }
            }
            return null;
        }

        /// <summary>Freeze the game and page it out. Returns an error, or null on success. UI thread.</summary>
        public static string? Suspend(Game g, bool paused)
        {
            if (IsSuspended(g.Key)) return null;
            Prune();
            var (entry, error) = Freeze(g, paused, forSleep: false, inFront: true);
            if (entry != null) Keep(entry);
            return error;
        }

        /// <summary>
        /// Freeze a game because the device is going to sleep (Enhanced sleep). Like <see cref="Suspend(Game, bool)"/>, but
        /// its memory stays in RAM: paging 8–10 GB out on every sleep wastes battery and makes waking slow. The entry is
        /// marked <see cref="SuspendedGame.FrozenForSleep"/> and shows in Quick Resume like any other. Only the game in
        /// front gets a clip, since the recorder only has frames of the game in front.
        /// Called on the UI thread: the freezing runs on a worker, the Quick Resume list only changes back on the UI thread.
        /// </summary>
        public static async Task<string?> FreezeForSleepAsync(Game g, bool inFront)
        {
            if (IsSuspended(g.Key)) return null;
            Prune();
            var (entry, error) = await Task.Run(() => Freeze(g, paused: false, forSleep: true, inFront));
            if (entry != null) Keep(entry);
            return error;
        }

        /// <summary>The Quick Resume list takes a newly frozen game. UI thread, like every change to the list.</summary>
        private static void Keep(SuspendedGame entry)
        {
            SettingsStore.Data.Suspended.Add(entry);
            SettingsStore.Save();
            Changed?.Invoke();
        }

        /// <summary>
        /// The freezing itself: the game's processes suspended, its still and clip kept. Touches nothing of Quick Resume's
        /// own state, so it may run on any thread. Returns the entry for <see cref="Keep"/>, or an error.
        /// </summary>
        private static (SuspendedGame? Entry, string? Error) Freeze(Game g, bool paused, bool forSleep, bool inFront)
        {
            if (Blocker(g) is string why) return (null, why);
            var pids = PowerService.GameProcessIds(g);
            if (pids.Count == 0) return (null, L10n.Get("TheGameIsNotRunning"));

            // Fullscreen games often keep their window "always on top". A frozen game can't let go of that, so
            // it would stay over Scarlett: ask it to drop it first (asynchronously, never blocking Scarlett).
            var top = GameSession.MainWindow(g);
            if (top != IntPtr.Zero && (GetWindowLong(top, -20 /*GWL_EXSTYLE*/) & 0x8 /*WS_EX_TOPMOST*/) != 0)
            {
                SetWindowPos(top, (IntPtr)(-2) /*HWND_NOTOPMOST*/, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x4000 /*NOSIZE|NOMOVE|NOACTIVATE|ASYNCWINDOWPOS*/);
                System.Threading.Thread.Sleep(150);
            }

            var sw = Stopwatch.StartNew();
            var entry = new SuspendedGame { Key = g.Key, Name = g.Name, At = DateTime.Now, Paused = paused, FrozenForSleep = forSleep };
            long before = 0, after = 0;
            foreach (var pid in pids)
            {
                var h = OpenProcess(PROCESS_SUSPEND_RESUME | PROCESS_QUERY_INFORMATION | PROCESS_SET_QUOTA, false, (uint)pid);
                if (h == IntPtr.Zero) continue;
                try
                {
                    before += WorkingSet(h);
                    entry.CommitBytes += Commit(h);
                    if (NtSuspendProcess(h) != 0) continue;
                    if (!forSleep) EmptyWorkingSet(h); // hand the pages to Windows' modified/standby lists → written to the page file
                    after += WorkingSet(h);
                    entry.Pids.Add(pid);
                    entry.Starts.Add(StartTicks(pid));
                }
                finally { CloseHandle(h); }
            }
            if (entry.Pids.Count == 0) return (null, L10n.Get("WindowsDidnTAllowScarlettToFreeze"));
            entry.FreedBytes = Math.Max(0, before - after);
            entry.Thumb = KeepFrame(g.Key, ClipRecorder.LatestFrame(pids));
            entry.Clip = inFront ? ClipRecorder.SaveClip(g.Key) : null;
            entry.HeroFrame = entry.Thumb != null ? BlurFrame(entry.Thumb) : null;
            DebugLogger.Log($"[QuickResume] {(forSleep ? "froze for sleep" : "suspended")} {g.Name}: {entry.Pids.Count} processes, working set {before / 1048576} MB → {after / 1048576} MB, commit {entry.CommitBytes / 1048576} MB, in {sw.ElapsedMilliseconds} ms");
            return (entry, null); // nothing to make room for yet: that happens when the next game launches
        }

        /// <summary>
        /// Memory Windows can still promise (bytes): RAM + the page file at the size it can grow to, minus what
        /// everything holds. A Windows-managed page file grows on its own up to 3× RAM (and 1/8 of the drive),
        /// as long as there's free space on the drive, so its current size isn't the limit.
        /// </summary>
        public static long FreeCommit()
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref m)) return long.MaxValue;
            long used = (long)(m.ullTotalPageFile - m.ullAvailPageFile);
            long limit = (long)m.ullTotalPageFile;
            if (AutoPageFile.Value)
            {
                try
                {
                    var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                    long ram = (long)m.ullTotalPhys;
                    long pfNow = Math.Max(0, (long)m.ullTotalPageFile - ram);
                    long pfMax = Math.Min(3 * ram, drive.TotalSize / 8);
                    pfMax = Math.Min(pfMax, pfNow + Math.Max(0, drive.AvailableFreeSpace - (2L << 30))); // keep 2 GB of disk free
                    limit = ram + Math.Max(pfNow, pfMax);
                }
                catch { }
            }
            return limit - used;
        }

        private static readonly Lazy<bool> AutoPageFile = new(() =>
        {
            try
            {
                using var q = new System.Management.ManagementObjectSearcher("SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem");
                foreach (System.Management.ManagementObject o in q.Get()) return o["AutomaticManagedPagefile"] is bool b && b;
            }
            catch { }
            return false;
        });

        /// <summary>
        /// Keep enough memory free for the game you play next: close the oldest suspended games (they're
        /// unfrozen and asked to quit, so they save) until the reserve is met. Called after suspending and
        /// before launching a game.
        /// </summary>
        public static void MakeRoom()
        {
            Prune();
            if (SettingsStore.Data.Suspended.Count == 0) return;
            long free = FreeCommit();
            DebugLogger.Log($"[QuickResume] before launch: {free / 1048576} MB can still be promised ({SettingsStore.Data.Suspended.Count} suspended)");
            foreach (var oldest in SettingsStore.Data.Suspended.OrderBy(s => s.At).ToList())
            {
                if (free >= ReserveBytes) break;
                DebugLogger.Log($"[QuickResume] only {free / 1048576} MB of memory left; closing {oldest.Name} ({oldest.CommitBytes / 1048576} MB)");
                CloseSuspended(oldest);
                free += oldest.CommitBytes;
            }
        }

        /// <summary>Unfreeze and bring it back to the front. Returns how long the window took to respond (ms), or null.</summary>
        /// <param name="minShow">Keep the game behind Scarlett at least this long (for the Quick Resume screen).</param>
        public static async Task<long?> ResumeAsync(string key, TimeSpan minShow = default)
        {
            var entry = SettingsStore.Data.Suspended.FirstOrDefault(s => s.Key == key);
            if (entry == null) return null;
            var sw = Stopwatch.StartNew();
            if (!_thawedForSleep.Remove(entry.Key)) Unfreeze(entry);
            bool missedDevices = _missedDevices.Remove(entry.Key, out bool reconnect);
            SettingsStore.Data.Suspended.Remove(entry);
            SettingsStore.Save();
            Changed?.Invoke();

            var game = LibraryService.Games.FirstOrDefault(x => x.Key == key);
            long? responsive = null;
            IntPtr hwnd = IntPtr.Zero;
            if (game != null)
            {
                // A game frozen for more than a few seconds has its window hidden by Windows behind a
                // "Not responding" placeholder. Wait for the game to answer again (its memory comes back
                // from the SSD first), then for Windows to show the real window, and bring that to the front.
                await Task.Run(async () =>
                {
                    var deadline = DateTime.UtcNow.AddSeconds(30);
                    var any = GameSession.MainWindow(game, includeHidden: true);
                    if (any != IntPtr.Zero &&
                        SendMessageTimeout(any, 0 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero, 0x0002 /*SMTO_ABORTIFHUNG*/, 25000, out _) != IntPtr.Zero)
                        responsive = sw.ElapsedMilliseconds;
                    while (DateTime.UtcNow < deadline)
                    {
                        hwnd = GameSession.MainWindow(game);
                        if (hwnd != IntPtr.Zero) break;
                        await Task.Delay(200);
                    }
                    if (hwnd == IntPtr.Zero) hwnd = any; // last resort: show it ourselves
                });
            }

            // Steam Input needs the game running with focus. Keep Scarlett's transition above it while the
            // controller comes back, and let that work overlap the transition's minimum display time.
            var cover = reconnect && hwnd != IntPtr.Zero && minShow > TimeSpan.Zero && GameSession.IsForeground(App.MainHwnd)
                ? App.MainHwnd : IntPtr.Zero;
            if (hwnd != IntPtr.Zero && cover == IntPtr.Zero) await WaitForTransition();
            bool raisedCover = cover != IntPtr.Zero && (GetWindowLong(cover, -20 /*GWL_EXSTYLE*/) & 0x8 /*WS_EX_TOPMOST*/) == 0;
            if (raisedCover) LaunchMonitor.SetTopmost(cover, true);
            try
            {
                long focusAttempt = Stopwatch.GetTimestamp();
                if (hwnd != IntPtr.Zero)
                {
                    LaunchMonitor.BringToFront(hwnd);
                    await Task.Delay(400);
                    if (!GameSession.IsForeground(hwnd)) LaunchMonitor.BringToFront(hwnd);
                }
                bool sawArrival = hwnd != IntPtr.Zero && _lastBuiltInArrival.Window == hwnd && _lastBuiltInArrival.At >= focusAttempt;
                if (reconnect && sawArrival)
                    DebugLogger.Log($"[QuickResume] {entry.Name} had focus when the controller came back");
                else if (reconnect && (hwnd != IntPtr.Zero || AnyAlive(entry))) await ReconnectController(entry);
                else if (missedDevices) NudgeDevices(entry);
                if (cover != IntPtr.Zero) await WaitForTransition();
                if (hwnd != IntPtr.Zero && entry.Paused)
                {
                    await Task.Delay(300);
                    if (GameSession.IsForeground(hwnd)) await Task.Run(() => GameSession.TapKey(GameSession.VkEscape));
                }
            }
            finally { if (raisedCover) LaunchMonitor.SetTopmost(cover, false); }
            DebugLogger.Log($"[QuickResume] resumed {entry.Name}: responding after {responsive?.ToString() ?? "?"} ms, window 0x{hwnd.ToInt64():X} in front={GameSession.IsForeground(hwnd)} after {sw.ElapsedMilliseconds} ms (suspended {(DateTime.Now - entry.At).TotalMinutes:0} min)");
            return hwnd != IntPtr.Zero ? responsive ?? sw.ElapsedMilliseconds : null;

            Task WaitForTransition()
            {
                var wait = minShow - sw.Elapsed;
                return wait > TimeSpan.Zero ? Task.Delay(wait) : Task.CompletedTask;
            }
        }

        /// <summary>Unfreeze a suspended game and ask it to quit (it saves through its own exit).</summary>
        public static void CloseSuspended(SuspendedGame entry)
        {
            if (!_thawedForSleep.Remove(entry.Key)) Unfreeze(entry);
            if (_missedDevices.Remove(entry.Key)) NudgeDevices(entry);
            SettingsStore.Data.Suspended.Remove(entry);
            SettingsStore.Save();
            var game = LibraryService.Games.FirstOrDefault(x => x.Key == entry.Key);
            if (game != null) GameSession.RequestClose(game);
            DebugLogger.Log($"[QuickResume] closing {entry.Name} to make room");
            Changed?.Invoke();
        }

        /// <summary>X: end a suspended game right away (no save). Its processes are killed while still frozen.</summary>
        public static void ForceCloseSuspended(SuspendedGame entry)
        {
            for (int i = 0; i < entry.Pids.Count; i++)
            {
                if (!SameProcess(entry.Pids[i], entry.Starts.ElementAtOrDefault(i))) continue;
                try { using var p = System.Diagnostics.Process.GetProcessById(entry.Pids[i]); p.Kill(entireProcessTree: true); }
                catch { }
            }
            _thawedForSleep.Remove(entry.Key);
            _missedDevices.Remove(entry.Key);
            SettingsStore.Data.Suspended.Remove(entry);
            SettingsStore.Save();
            DebugLogger.Log($"[QuickResume] force closed {entry.Name}");
            Changed?.Invoke();
        }

        private static void Unfreeze(SuspendedGame entry)
        {
            for (int i = 0; i < entry.Pids.Count; i++)
            {
                if (!SameProcess(entry.Pids[i], entry.Starts.ElementAtOrDefault(i))) continue;
                var h = OpenProcess(PROCESS_SUSPEND_RESUME, false, (uint)entry.Pids[i]);
                if (h == IntPtr.Zero) continue;
                try { NtResumeProcess(h); }
                finally { CloseHandle(h); }
            }
        }

        private static bool AnyAlive(SuspendedGame s) => s.Pids.Where((p, i) => SameProcess(p, s.Starts.ElementAtOrDefault(i))).Any();

        private static bool SameProcess(int pid, long startTicks)
        {
            long now = StartTicks(pid);
            if (now == 0) return false;                 // gone (or not readable at all)
            if (startTicks == 0) return true;           // recorded by an older build that couldn't read it
            return Math.Abs(now - startTicks) < TimeSpan.TicksPerSecond; // same process, not a reused id
        }

        /// <summary>
        /// When the process started (UTC ticks), read with the limited query right so it also works for Store
        /// games (Process.StartTime needs more access and failed for Forza, which made Scarlett think the
        /// still-frozen game was gone and suspend it a second time).
        /// </summary>
        /// <remarks>
        /// A process that has ended stays readable while anything still holds a handle to it (Scarlett, Gaming Services,
        /// Game Bar…), start time included, so an ended game read as still suspended. It counts as gone once it has an
        /// exit code.
        /// </remarks>
        private static long StartTicks(int pid)
        {
            var h = OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, false, (uint)pid);
            if (h == IntPtr.Zero) return 0;
            try
            {
                if (GetExitCodeProcess(h, out uint code) && code != 259 /*STILL_ACTIVE*/)
                {
                    bool first;
                    lock (_loggedExits) first = _loggedExits.Add(pid); // also used while freezing for sleep, off the UI thread
                    if (first) DebugLogger.Log($"[QuickResume] process {pid} has ended (exit code 0x{code:X8})");
                    return 0;
                }
                return GetProcessTimes(h, out var created, out _, out _, out _) ? DateTime.FromFileTimeUtc(created).Ticks : 0;
            }
            finally { CloseHandle(h); }
        }

        private static readonly HashSet<int> _loggedExits = new();

        [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr h, out uint code);

        private static string? KeepFrame(string key, byte[]? image)
        {
            if (image == null) return null;
            try
            {
                var dir = Path.Combine(Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path, "quickresume");
                Directory.CreateDirectory(dir);
                var name = string.Concat(key.Select(c => char.IsLetterOrDigit(c) ? c : '_')) + ".jpg";
                var dst = Path.Combine(dir, name);
                File.WriteAllBytes(dst, image);
                return dst;
            }
            catch { return null; }
        }

        /// <summary>A soft blur of the still for the hero background (shrink, then scale back up smoothly).</summary>
        private static string? BlurFrame(string sharp)
        {
            try
            {
                var dst = Path.ChangeExtension(sharp, null) + "-hero.jpg";
                using var src = new System.Drawing.Bitmap(sharp);
                using var small = new System.Drawing.Bitmap(160, 90);
                using (var g = System.Drawing.Graphics.FromImage(small)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; g.DrawImage(src, 0, 0, 160, 90); }
                using var big = new System.Drawing.Bitmap(1280, 720);
                using (var g = System.Drawing.Graphics.FromImage(big))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(small, new System.Drawing.Rectangle(-6, -6, 1292, 732));
                }
                big.Save(dst, System.Drawing.Imaging.ImageFormat.Jpeg);
                return dst;
            }
            catch { return null; }
        }

        private static long Commit(IntPtr h)
        {
            var c = new PROCESS_MEMORY_COUNTERS { cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS>() };
            return GetProcessMemoryInfo(h, ref c, c.cb) ? (long)c.PagefileUsage : 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        private static long WorkingSet(IntPtr h)
        {
            var c = new PROCESS_MEMORY_COUNTERS { cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS>() };
            return GetProcessMemoryInfo(h, ref c, c.cb) ? (long)c.WorkingSetSize : 0;
        }

        // ── Win32 ───────────────────────────────────────────────────────

        private const uint PROCESS_SUSPEND_RESUME = 0x0800, PROCESS_QUERY_INFORMATION = 0x0400, PROCESS_SET_QUOTA = 0x0100;

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_MEMORY_COUNTERS
        {
            public uint cb, PageFaultCount;
            public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
                QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage;
        }

        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr h);
        [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", EntryPoint = "K32EmptyWorkingSet")] private static extern bool EmptyWorkingSet(IntPtr h);
        [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")] private static extern bool GetProcessMemoryInfo(IntPtr h, ref PROCESS_MEMORY_COUNTERS c, uint cb);
        [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    }
}
