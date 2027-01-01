using Scarlett.Models;
using Scarlett.Services.Devices;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using Scarlett.Services.FrameLimiter;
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
    /// Quick Resume: freeze a game's processes. Under physical memory pressure, Windows can
    /// reclaim pages from the largest eligible working set. Survives sleep (and hibernate), not a restart.
    /// How many fit depends on memory, not a count: a frozen game still holds its memory commitment
    /// (RAM + page file). Scarlett keeps <see cref="QuickResumeRules.ReserveBytes"/> of that free for the game you play next;
    /// when it would drop below, the player can save and exit a game before trying again.
    /// </summary>
    /// <remarks>
    /// The list of suspended games is changed on the UI thread, under <see cref="_gate"/>; anything that reads it from
    /// another thread takes the lock too. What it decides is in <see cref="QuickResumeRules"/>, where the tests check it.
    /// </remarks>
    public static partial class QuickResume
    {
        /// <summary>How long a resumed game gets to answer again (its memory comes back from the page file first).</summary>
        private static readonly TimeSpan RespondTimeout = TimeSpan.FromSeconds(10);

        /// <summary>How long the controller must stay open in Steam, with no activation for the game, to count as settled.</summary>
        private static readonly TimeSpan SteamQuiet = TimeSpan.FromSeconds(4);

        /// <summary>
        /// How long Steam is followed after a reconnect. Steam can take far longer to activate the controller (20 s right
        /// after wake, 2026-12-08, likely while the network came back), so running out of time is no reason to reconnect again.
        /// </summary>
        private static readonly TimeSpan SteamSettleLimit = TimeSpan.FromSeconds(8);

        public static event Action? Changed;

        private static readonly object _gate = new();
        private static readonly HashSet<string> _changing = new();

        private static readonly Dictionary<string, (SuspendedGame Pending, SuspendedGame Source)> _pendingRelease = new();
        private static bool TryBeginFreeze(string key)
        {
            lock (_gate) return QuickResumeRules.TryReserve(key, SettingsStore.Data.Suspended, _changing);
        }

        private static bool Claim(SuspendedGame entry)
        {
            lock (_gate) return SettingsStore.Data.Suspended.Contains(entry) && _changing.Add(entry.Key);
        }

        private static void ReleaseClaim(string key)
        {
            (SuspendedGame Pending, SuspendedGame Source) retry;
            lock (_gate)
            {
                _changing.Remove(key);
                _pendingRelease.Remove(key, out retry);
            }
            if (retry.Pending != null) _ = RetryHelpersAsync(retry.Pending, retry.Source);
        }
        private static Microsoft.UI.Dispatching.DispatcherQueue? _ui;
        // A pending device notification per game. True means the built-in controller needs to be reconnected (Steam games).
        private static readonly Dictionary<string, bool> _missedDevices = new();
        private static bool _displayOff;
        private static long? _wakeAt;
        private static (IntPtr Window, long At) _lastBuiltInArrival;
        // When the built-in controller last arrived, whatever was in front (Stopwatch timestamp; 0: never). UI thread.
        private static long _lastBuiltInReturn;
        // Resumed behind the lock screen, by key: the controller is reconnected once they are in front (ReconnectInFront). UI thread.
        private static readonly Dictionary<string, SuspendedGame> _reconnectInFront = new();

        private static Microsoft.UI.Dispatching.DispatcherQueueTimer? _watch;

        /// <summary>
        /// Also starts watching suspended games: one that ends without Scarlett (Windows or the game's own launcher closed
        /// it, it crashed…) leaves Quick Resume within a few seconds instead of lingering there.
        /// </summary>
        internal static void Init(Microsoft.UI.Dispatching.DispatcherQueue ui, Action<string, NoticeKind> notice)
        {
            _ui = ui;
            if (_watch != null) return;
            _notice = notice;
            RecoverJournal();
            Gamepad.GamepadAdded += (_, gamepad) => OnGamepadChanged(gamepad, arrived: true);
            Gamepad.GamepadRemoved += (_, gamepad) => OnGamepadChanged(gamepad, arrived: false);
            _watch = ui.CreateTimer();
            _watch.Interval = TimeSpan.FromSeconds(3);
            _watch.IsRepeating = true;
            _watch.Tick += (_, _) =>
            {
                if (SettingsStore.Data.Suspended.Count == 0) return;
                Prune();
                FrozenGameTrace.CheckAll(Snapshot());
                LookAtMemoryWhenDue();
                KeepClearWhenDue();
            };
            _watch.Start();
        }

        /// <summary>Generic device changes only need a window notification, except around standby.</summary>
        public static void OnDevicesChanged()
        {
            _ui?.TryEnqueue(() =>
            {
                MarkMissedDevices(reconnect: QuickResumeRules.Waking(_displayOff, _wakeAt is long wake ? Stopwatch.GetElapsedTime(wake) : null));
            });
        }

        public static void OnSystemWake() => _ui?.TryEnqueue(() =>
        {
            _wakeAt = Stopwatch.GetTimestamp();
            NoteWake();
            FrozenGameTrace.CheckAll(Snapshot(), "wake");
            LookAtMemory("wake");
        });

        private static void OnGamepadChanged(Gamepad gamepad, bool arrived)
        {
            var at = Stopwatch.GetTimestamp();
            var foreground = arrived ? LaunchMonitor.Foreground : IntPtr.Zero;
            bool builtIn = IsBuiltIn(gamepad);
            _ui?.TryEnqueue(() =>
            {
                if (arrived && builtIn)
                {
                    _lastBuiltInArrival = (foreground, at);
                    _lastBuiltInReturn = at;
                }
                // External and virtual gamepads should never trigger a reset of the built-in controller.
                MarkMissedDevices(reconnect: builtIn);
            });
        }

        /// <summary>
        /// The device's own listener saw the built-in controller come back with its XInput gamepad (any thread). On a
        /// Legion Go 2 Windows.Gaming.Input has gone silent after a wake while the controller's own reports still came,
        /// so this is how a resume learns the controller arrived before the game was unfrozen (see
        /// <see cref="ControllerReturnRules"/>). Only noted: it marks no game, as Windows' own notices do that.
        /// </summary>
        public static void OnBuiltInControllerBack()
        {
            var at = Stopwatch.GetTimestamp();
            _ui?.TryEnqueue(() => { if (at > _lastBuiltInReturn) _lastBuiltInReturn = at; });
        }

        private static bool IsBuiltIn(Gamepad gamepad)
        {
            try
            {
                var raw = RawGameController.FromGameController(gamepad);
                return raw != null && Handheld.Current.ControllerConfig?.IsBuiltInGamepad(raw.HardwareVendorId, raw.HardwareProductId) == true;
            }
            catch (Exception ex) { DebugLogger.Log($"[QuickResume] could not identify a changed gamepad: {ex.Message}"); return false; }
        }

        /// <summary>USB ids of the handheld's own gamepad (never throws): for Steam's log, where another pad's opening doesn't count.</summary>
        private static bool IsBuiltInIds(ushort vendorId, ushort productId)
        {
            try { return Handheld.IsBuiltInGamepad(vendorId, productId) || Handheld.Current.ControllerConfig?.IsBuiltInGamepad(vendorId, productId) == true; }
            catch { return true; }
        }

        private static void MarkMissedDevices(bool reconnect) =>
            QuickResumeRules.MarkMissed(_missedDevices, Snapshot().Select(s => s.Key), reconnect);

        /// <summary>
        /// The game was frozen while the controller disconnected and came back (sleep). Steam Input, which runs inside a
        /// Steam game, doesn't recover from missing that, nor do some games without it: the game ignores the controller
        /// until it sees a reconnect while running. So with the game in front, reconnect the built-in controller once, then follow Steam's
        /// controller log (<paramref name="log"/>) for Steam Input taking it. Only when Steam clearly gave it to another
        /// app is the game brought to the front and the controller reconnected once more. Without Steam's log, or for a
        /// game without Steam (<paramref name="steamApp"/> null), once.
        /// <paramref name="afterFirst"/> runs after the first reconnect (the game is uncovered and unpaused).
        /// Behind the lock screen a reconnect does nothing for the game (Steam gives the controller to its own desktop
        /// layout) and takes the controller away from whoever unlocks with it, so a controller that is there is left alone:
        /// <see cref="ReconnectInFront"/> does it later. With <paramref name="mayRaise"/> false the game is never brought to
        /// the front for a second try: the player has left it.
        /// True when it was put off because of the lock screen, so the game is still owed a reconnect.
        /// </summary>
        private static async Task<bool> ReconnectController(SuspendedGame entry, string? steamApp, IntPtr hwnd, SteamInputLog? log, Func<Task> afterFirst, bool mayRaise = true)
        {
            if (BehindLockScreen(hwnd) && await Task.Run(ControllerThere))
            {
                DebugLogger.Log($"[QuickResume] the lock screen is in front, not {entry.Name}: no controller reconnect yet");
                return true;
            }
            if (log == null && steamApp != null) DebugLogger.Log($"[QuickResume] Steam's controller log not found: reconnecting the controller for {entry.Name} once, unchecked");
            for (int attempt = 1; ; attempt++)
            {
                if (attempt > 1)
                {
                    if (!AnyAlive(entry)) { DebugLogger.Log($"[QuickResume] {entry.Name} ended; no more controller reconnects for it"); return false; }
                    if (hwnd != IntPtr.Zero && !GameSession.IsForeground(hwnd))
                    {
                        bool locked = BehindLockScreen(hwnd);
                        if (locked || !mayRaise)
                        {
                            DebugLogger.Log($"[QuickResume] {(locked ? $"the lock screen is in front, not {entry.Name}" : $"{entry.Name} isn't in front any more")}: no second reconnect now");
                            return locked;
                        }
                        LaunchMonitor.BringToFront(hwnd);
                        await Task.Delay(400);
                    }
                }
                bool reconnected = await ReconnectOnce(entry);
                if (attempt == 1) await afterFirst();
                if (!reconnected) { NudgeDevices(entry); return false; }
                if (log == null || steamApp == null) return false;

                var waited = Stopwatch.StartNew();
                var result = await log.WaitForActivationAsync(steamApp, SteamQuiet, SteamSettleLimit);
                switch (result.Outcome)
                {
                    case SteamActivation.Outcome.Took:
                        DebugLogger.Log($"[QuickResume] Steam Input took the controller for {entry.Name} {waited.ElapsedMilliseconds} ms after reconnect {attempt}");
                        return false;
                    case SteamActivation.Outcome.OtherApp:
                        DebugLogger.Log($"[QuickResume] Steam Input took the controller for app {result.App}, not {entry.Name} ({steamApp}), after reconnect {attempt}");
                        break;
                    case SteamActivation.Outcome.Settled:
                        DebugLogger.Log($"[QuickResume] the controller settled in Steam {waited.ElapsedMilliseconds} ms after reconnect {attempt}, with no activation for {entry.Name} ({steamApp}) yet; not reconnecting again");
                        return false;
                    default:
                        DebugLogger.Log($"[QuickResume] no activation for {entry.Name} ({steamApp}) in Steam's log {SteamSettleLimit.TotalSeconds:0} s after reconnect {attempt}; not reconnecting again");
                        return false;
                }
                if (!QuickResumeRules.ReconnectAgain(result.Outcome, attempt))
                {
                    DebugLogger.Log($"[QuickResume] gave up reconnecting the controller for {entry.Name} after {attempt} tries");
                    return false;
                }
            }
        }

        /// <summary>
        /// The game was resumed behind the lock screen (a wake with sign-in on): the controller came back, or would have been
        /// reconnected, while the game had no focus, which Steam Input needs. Wait until the player has unlocked and the
        /// game is in front, however long that takes, then reconnect once. UI thread.
        /// </summary>
        private static async Task ReconnectInFront(SuspendedGame entry, string? steamApp, IntPtr hwnd)
        {
            _reconnectInFront[entry.Key] = entry;
            DebugLogger.Log($"[QuickResume] {entry.Name} was resumed behind the lock screen: the controller is reconnected once it is in front");
            try
            {
                for (int looks = 0; ;)
                {
                    await Task.Delay(ControllerReturnRules.FrontLook);
                    // Resumed again since, which looks after the controller itself.
                    if (!_reconnectInFront.TryGetValue(entry.Key, out var latest) || !ReferenceEquals(latest, entry)) return;
                    looks = GameInFront() ? looks + 1 : 0;
                    switch (ControllerReturnRules.WaitForFront(IsSuspended(entry.Key), AnyAlive(entry), Sleep.SleepCoordinator.Active, looks))
                    {
                        case ControllerReturnRules.Wait.On:
                            continue;
                        case ControllerReturnRules.Wait.Frozen:
                            _missedDevices[entry.Key] = true; // still owed, at its next resume
                            DebugLogger.Log($"[QuickResume] {entry.Name} was suspended again before it was in front: the controller reconnect waits for its next resume");
                            return;
                        case ControllerReturnRules.Wait.Gone:
                            DebugLogger.Log($"[QuickResume] {entry.Name} ended before it was in front: no controller reconnect");
                            return;
                    }
                    DebugLogger.Log($"[QuickResume] {entry.Name} is in front after the lock screen: reconnecting the controller");
                    if (!await ReconnectController(entry, steamApp, hwnd, steamApp != null ? SteamInputLog.Open() : null, () => Task.CompletedTask, mayRaise: false)) return;
                    looks = 0; // locked again before it could be done
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[QuickResume] reconnecting the controller for {entry.Name} after the lock screen failed: {ex.Message}"); }
            finally { if (_reconnectInFront.TryGetValue(entry.Key, out var last) && ReferenceEquals(last, entry)) _reconnectInFront.Remove(entry.Key); }

            // Any window of the game: it may have made a new one since.
            bool GameInFront()
            {
                var front = LaunchMonitor.Foreground;
                if (front == IntPtr.Zero) return false;
                if (front == hwnd) return true;
                GetWindowThreadProcessId(front, out uint pid);
                return pid != 0 && entry.Pids.Contains((int)pid);
            }
        }

        /// <summary>The lock screen or Windows' secure desktop is in front, or nothing is, as between the two.</summary>
        private static bool BehindLockScreen(IntPtr hwnd)
        {
            var front = LaunchMonitor.Foreground;
            return front == IntPtr.Zero || (front != hwnd && MenuFront.Unavailable(front, out _));
        }

        /// <summary>The built-in gamepad is connected now, so the lock screen has it. Takes a few milliseconds.</summary>
        private static bool ControllerThere() =>
            Handheld.Current.ControllerPower is { } power && (power.AlreadyBack || power.WindowsGamepad?.GamepadPresent() == true);

        /// <summary>
        /// Reconnect the built-in controller once: restart only the gamepad (<see cref="GamepadRestart"/>), when that is
        /// set up and works, else switch the whole controller off and on where the device can
        /// (<see cref="IControllerPower.HasWholeSwitch"/>: the Ally's chip, which loses its mapping, written again, or a
        /// Legion's controller mode).
        /// False when neither found the controller, or the device has neither.
        /// </summary>
        private static async Task<bool> ReconnectOnce(SuspendedGame entry)
        {
            // Held off for another controller (ExternalControllerSwitch): a reconnect would switch the built-in controls on behind it.
            if (ControllerPowerHold.Active)
            {
                DebugLogger.Log($"[QuickResume] the built-in controller is held off for another controller: not reconnecting it for {entry.Name}");
                return false;
            }
            var power = Handheld.Current.ControllerPower;
            if (power == null || (!power.RestartTasksInstalled && !power.HasWholeSwitch))
            {
                DebugLogger.Log($"[QuickResume] nothing can reconnect the controller for {entry.Name} on this device until {(power?.OffersModeSwitch == true ? "Switch controller mode is on" : "Gamepad only is set up")} (Settings, Controller reconnect after sleep)");
                return false;
            }
            var sw = Stopwatch.StartNew();
            var added = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Gamepad.GamepadAdded += GamepadAdded;
            try
            {
                if (power.RestartTasksInstalled && await Task.Run(power.StartRestart))
                {
                    // Only the arrival is waited for: a removed gamepad can no longer be identified as the built-in one.
                    if (await Within(added.Task, 6000))
                    {
                        DebugLogger.Log($"[QuickResume] restarted the gamepad for {entry.Name} in {sw.ElapsedMilliseconds} ms");
                        return true;
                    }
                    DebugLogger.Log(power.HasWholeSwitch
                        ? "[QuickResume] the gamepad didn't come back within 6 s of starting its restart; switching the controller off and on"
                        : "[QuickResume] the gamepad didn't come back within 6 s of starting its restart");
                    added = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }
                if (power.HasWholeSwitch && await Task.Run(power.ReconnectWhole))
                {
                    // The firmware acknowledges enabling the controller before Windows finishes adding the gamepad.
                    await Within(added.Task, 1000);
                    GameControllerMapping.Rewrite();
                    // The games still frozen missed this one. Windows' own notice of the gamepad, which marks them, can fail to
                    // come on a Go 2 after a wake (OnBuiltInControllerBack).
                    if (power.ReconnectsEveryGame) MarkMissedDevices(reconnect: true);
                    DebugLogger.Log($"[QuickResume] switched the controller off and on for {entry.Name} in {sw.ElapsedMilliseconds} ms");
                    return true;
                }
                return false;
            }
            finally { Gamepad.GamepadAdded -= GamepadAdded; }

            void GamepadAdded(object? sender, Gamepad gamepad) { if (IsBuiltIn(gamepad)) added.TrySetResult(); }
            static async Task<bool> Within(Task task, int ms) => await Task.WhenAny(task, Task.Delay(ms)) == task;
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
                bool changed = on == _displayOff;
                if (changed) FrozenGameTrace.CheckAll(Snapshot(), on ? "screen on" : "screen off");
                _displayOff = !on;
                if (_displayOff) StopKeepingClear();
                if (changed) LookAtMemory(on ? "screen on" : "screen off");
            });
        }

        private static bool Refreeze(SuspendedGame entry, int i)
        {
            if (!SameProcess(entry.Pids[i], entry.Starts.ElementAtOrDefault(i))) return false;
            var h = OpenProcess(PROCESS_SUSPEND_RESUME | PROCESS_QUERY_INFORMATION, false, (uint)entry.Pids[i]);
            if (h == IntPtr.Zero) return false;
            try
            {
                if (!Matches(h, entry.Starts.ElementAtOrDefault(i)) || NtSuspendProcess(h) != 0) return false;
                StopRunningThreads(entry, entry.Pids[i], h);
                return true;
            }
            finally { CloseHandle(h); }
        }

        public static IReadOnlyList<SuspendedGame> Games => SettingsStore.Data.Suspended;
        internal static bool HasSuspendedGames => Snapshot().Any(GameAlive);
        internal static int SuspendedCount => Snapshot().Count(GameAlive);
        /// <summary>The suspended games that are still there: what a restart ends.</summary>
        internal static IReadOnlyList<SuspendedGame> AliveGames() => Snapshot().Where(GameAlive).ToList();

        public static bool IsSuspended(string key)
        {
            lock (_gate) return SettingsStore.Data.Suspended.Any(s => s.Key == key);
        }

        private static List<SuspendedGame> Snapshot()
        {
            lock (_gate) return SettingsStore.Data.Suspended.ToList();
        }

        /// <summary>
        /// Processes Quick Resume holds frozen (still running ones), except those of <paramref name="exceptKey"/>. Games
        /// that run as the same program, like two games on one emulator, must not freeze, find or close each other's.
        /// </summary>
        internal static HashSet<int> HeldPids(string? exceptKey = null) => QuickResumeRules.Held(Snapshot(), exceptKey, SameProcess);

        /// <summary>For each game Quick Resume holds, its processes that are still there (Enhanced trackpad). Any thread.</summary>
        internal static List<(string Key, string Name, int[] Pids)> HeldByGame() =>
            Snapshot().Select(s => (s.Key, s.Name, Pids: s.Pids.Where((pid, i) => SameProcess(pid, s.Starts.ElementAtOrDefault(i))).ToArray()))
                .Where(held => held.Pids.Length > 0).ToList();

        /// <summary>
        /// Drop entries whose game is gone (Scarlett restarted after a reboot, game killed…): every process gone, or the one
        /// with the game's window (OpenNowRules.SuspendedAlive). Its helpers still frozen then are let go, so none is left
        /// frozen for good. Cheap (a process query or two per entry): the watch runs it every few seconds while a game is
        /// suspended, and Home, Quick access and a resume run it as they read or act on Quick Resume.
        /// </summary>
        public static void Prune()
        {
            if (DevPreview.FrozenHome) return; // demo recording: the suspended games aren't running on this PC
            int removed;
            List<SuspendedGame> gone;
            lock (_gate)
            {
                var list = SettingsStore.Data.Suspended;
                int before = list.Count;
                gone = QuickResumeRules.TakeGone(list, game => _changing.Contains(game.Key) || GameAlive(game));
                removed = before - list.Count;
                foreach (var item in gone) _unverified.Remove(item);
            }
            foreach (var s in gone)
            {
                if (s.CheckAfterWake && s.WindowPid != 0 && !PossiblyHeld(s.WindowPid, s.WindowStart))
                    _ = OnUi(() => RecordHealth(s, ResumeHealth.Sample.Ended));
                int helpers = StillThere(s).Count();
                if (helpers > 0)
                {
                    Unfreeze(s); // a crash handler or launcher stub of the game, frozen with it: it ends once let go
                    DebugLogger.Log($"[QuickResume] {s.Name} ended while suspended (its window's process {s.WindowPid} is gone, not by Scarlett); let go of {helpers} helper processes and removed it from Quick Resume");
                }
                else DebugLogger.Log($"[QuickResume] {s.Name} ended while suspended (not by Scarlett); removed from Quick Resume");
            }
            foreach (var s in gone)
            {
                OnUi(() => _missedDevices.Remove(s.Key));
                if (!AnyAlive(s)) Journal?.Forget(s.JournalId);
            }
            if (removed > 0) { SettingsStore.Save(); Changed?.Invoke(); }
            foreach (var s in gone) HostApi.HostEvents.GameExited(s.Key, s.Name);
        }

        internal static bool Excluded(Game g) => QuickResumeRules.Excluded(g.Key,
            SettingsStore.Data.NoSuspend, SettingsStore.Data.QuickResumeExcluded);

        /// <summary>Why this game can't be suspended, or null if it can.</summary>
        public static string? Blocker(Game g)
        {
            if (Excluded(g)) return L10n.Get("YouTurnedQuickResumeOffForThisGame");
            if (BattleNetClient.Has(g)) return L10n.Get("BattleNetGameNotFrozen");
            // The anti-cheat file rule Scarlett's frame limiter uses too, so the two never disagree about a game's files.
            // Only something found refuses here: a folder that can't be read (or isn't known) still freezes, as before.
            if (AntiCheatCheck.ScanFolder(g.InstallDir) is { Outcome: FolderOutcome.Found } scan)
            {
                DebugLogger.Log($"[QuickResume] {g.Name} not frozen: {scan.Name} ({scan.Match}) in its folder");
                return L10n.Get("ItUsesAntiCheatFrozenGameAsTampering");
            }
            return null;
        }

        /// <summary>Freeze the game and check physical memory pressure. Returns an error, or null on success. UI thread.</summary>
        public static string? Suspend(Game g, bool paused)
        {
            if (IsSuspended(g.Key)) return null;
            if (!TryBeginFreeze(g.Key)) return L10n.Get("WindowsDidnTAllowScarlettToFreeze");
            try
            {
                Prune();
                var (entry, error) = Freeze(g, paused, forSleep: false, inFront: true, HeldPids(exceptKey: g.Key));
                if (entry != null) Add(entry);
                return error;
            }
            finally { ReleaseClaim(g.Key); }
        }

        /// <summary>
        /// Freeze a game because the device is going to sleep (Enhanced sleep). Like <see cref="Suspend(Game, bool)"/>, but
        /// its memory stays in RAM: paging 8–10 GB out on every sleep wastes battery and makes waking slow. The entry is
        /// marked <see cref="SuspendedGame.FrozenForSleep"/> and shows in Quick Resume like any other. Only the game in
        /// front gets a clip, since the recorder only has frames of the game in front.
        /// The freezing runs on a pool thread; the entry joins Quick Resume on the UI thread.
        /// </summary>
        public static async Task<string?> FreezeForSleepAsync(Game g, bool inFront)
        {
            if (IsSuspended(g.Key)) return null;
            if (!TryBeginFreeze(g.Key)) return L10n.Get("WindowsDidnTAllowScarlettToFreeze");
            try
            {
                Prune();
                var held = HeldPids(exceptKey: g.Key);
                var (entry, error) = await Task.Run(() => Freeze(g, paused: false, forSleep: true, inFront, held));
                if (entry != null) await OnUi(() => Add(entry));
                return error;
            }
            finally { ReleaseClaim(g.Key); }
        }

        /// <summary>
        /// Freeze the game's processes (all but <paramref name="held"/>, which another suspended game holds) and keep its
        /// still and clip. Touches no shared state, so it may run on any thread. Returns the entry, or an error.
        /// </summary>
        /// <remarks>
        /// A freeze that misses the process with the game's window is undone: the game would keep running unseen, behind a
        /// Quick Resume entry. The same for a game without a window when any process that still runs is missed. Beside a frozen
        /// window, processes Windows won't let Scarlett freeze (helpers) are left running and logged.
        /// </remarks>
        private static (SuspendedGame? Entry, string? Error) Freeze(Game g, bool paused, bool forSleep, bool inFront, HashSet<int> held)
        {
            if (Blocker(g) is string why) return (null, why);
            HomeGameHold.ReleaseGame(g.Key, "Quick Resume takes it over");
            var pids = PowerService.GameProcessIds(g);
            pids.RemoveAll(held.Contains);
            if (pids.Count == 0) return (null, L10n.Get("TheGameIsNotRunning"));

            var starts = pids.Distinct().ToDictionary(pid => pid, StartTicks);

            // Fullscreen games often keep their window "always on top". A frozen game can't let go of that, so
            // it would stay over Scarlett: ask it to drop it first (asynchronously, never blocking Scarlett).
            var top = GameSession.MainWindow(new HashSet<int>(pids));
            uint windowPid = 0;
            if (top != IntPtr.Zero)
            {
                windowPid = (uint)DesktopControlsService.WindowProcessId(top);
                if ((GetWindowLong(top, -20 /*GWL_EXSTYLE*/) & 0x8 /*WS_EX_TOPMOST*/) != 0)
                {
                    SetWindowPos(top, (IntPtr)(-2) /*HWND_NOTOPMOST*/, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x4000 /*NOSIZE|NOMOVE|NOACTIVATE|ASYNCWINDOWPOS*/);
                    System.Threading.Thread.Sleep(150);
                }
            }

            var sw = Stopwatch.StartNew();
            var entry = new SuspendedGame { Key = g.Key, Name = g.Name, At = DateTime.Now, Paused = paused, FrozenForSleep = forSleep };
            if (!BeginJournal(entry, (int)windowPid, starts.Select(p => new QuickResumeJournal.ProcessId(p.Key, p.Value))))
                return (null, L10n.Get("ResumeJournalUnavailable"));
            var missed = new List<int>();
            long before = 0, largest = 0;
            int candidate = -1;
            foreach (var pid in starts.Keys)
            {
                var h = OpenProcess(PROCESS_SUSPEND_RESUME | PROCESS_QUERY_INFORMATION, false, (uint)pid);
                if (h == IntPtr.Zero)
                {
                    if (StartTicks(pid) != 0) missed.Add(pid); // still running, but Windows didn't let Scarlett open it
                    continue;
                }
                try
                {
                    long workingSet = WorkingSet(h), commit = Commit(h);
                    long created = CreationTicks(h);
                    if (!QuickResumeRules.SameProcess(created, starts[pid]) || NtSuspendProcess(h) != 0) { missed.Add(pid); continue; }
                    before += workingSet;
                    StopRunningThreads(entry, pid, h); // before its memory goes: they would bring some back
                    entry.CommitBytes += commit; // only what is frozen counts as held by Quick Resume
                    if (workingSet > largest) (largest, candidate) = (workingSet, entry.Pids.Count);
                    entry.Pids.Add(pid);
                    entry.Starts.Add(created);
                    // The process with the game's window decides whether the game is still there (GameAlive), when its
                    // start time could be read to tell it from a later process given the same ID.
                    if (pid == windowPid && entry.Starts[^1] != 0) (entry.WindowPid, entry.WindowStart) = (pid, entry.Starts[^1]);
                }
                finally { CloseHandle(h); }
            }
            bool holds = QuickResumeRules.FreezeHolds(windowPid, entry.Pids, missed, pid => StartTicks(pid) != 0);
            missed.RemoveAll(pid => StartTicks(pid) == 0); // the log names those that run on
            if (!holds)
            {
                if (entry.Pids.Count > 0)
                {
                    Unfreeze(entry, inPart: true);
                    DebugLogger.Log($"[QuickResume] couldn't freeze {g.Name}'s process {(windowPid != 0 ? $"{windowPid} (it has the game's window)" : $"{string.Join(", ", missed)} (it has no window, so any could be the game itself)")}; unfroze the other {entry.Pids.Count}");
                }
                if (entry.Pids.Count == 0) Journal?.Forget(entry.JournalId);
                bool administrator = QuickResumeRules.RefusedAsAdministrator((int)windowPid, missed, pid => ProcessElevation.Of((uint)pid),
                    ProcessElevation.Of((uint)Environment.ProcessId));
                DebugLogger.Log($"[QuickResume] Windows didn't let Scarlett freeze {g.Name} ({string.Join(", ", missed)}); because it runs as administrator: {administrator}");
                return (null, L10n.Get(administrator ? "TheGameRunsAsAdministrator" : "WindowsDidnTAllowScarlettToFreeze"));
            }
            if (missed.Count > 0)
                DebugLogger.Log($"[QuickResume] {g.Name}: Windows didn't let Scarlett freeze {missed.Count} of its processes ({string.Join(", ", missed)}); they keep running");
            Journal?.Mark(entry, QuickResumeJournal.Phase.Held);
            // Only after the entire freeze succeeded. Missing quota permission must never prevent suspension.
            entry.FreedBytes = TrimUnderPressure(entry, candidate);
            // Optional artwork must never stop Add from recording an already frozen game.
            try
            {
                entry.Thumb = KeepFrame(g.Key, ClipRecorder.LatestFrame(pids));
                entry.Clip = inFront ? ClipRecorder.SaveClip(g.Key) : null;
                entry.HeroFrame = entry.Thumb != null ? BlurFrame(entry.Thumb) : null;
            }
            catch (Exception ex) { DebugLogger.Log($"[QuickResume] preview unavailable: {ex.Message}"); }
            DebugLogger.Log($"[QuickResume] {(forSleep ? "froze for sleep" : "suspended")} {g.Name}: {entry.Pids.Count} processes, working set {before / 1048576} MB, trimmed {entry.FreedBytes / 1048576} MB, commit {entry.CommitBytes / 1048576} MB, in {sw.ElapsedMilliseconds} ms");
            return (entry, null); // nothing to make room for yet: that happens when the next game launches
        }

        // ── A sleep Windows starts (SuspendCatch) ─────────────────────────

        /// <summary>What a sleep Windows starts freezes of one game, worked out while it runs.</summary>
        /// <param name="Programs">What each process runs, for the note of what is frozen (SuspendCatchNote); null where it can't be read.</param>
        internal sealed record SleepTarget(Game Game, bool InFront, int[] Pids, long[] Starts, string?[] Programs, int WindowPid, long WindowStart);

        /// <summary>
        /// Work out beforehand what <see cref="FreezeForWindowsSleep"/> freezes: the slow part (the anti-cheat look through the
        /// game's folder, finding its window). Null for a game Quick Resume leaves alone. Any thread.
        /// </summary>
        internal static SleepTarget? PrepareForSleep(Game g, int[] pids, bool inFront)
        {
            if (Blocker(g) != null) return null;
            var held = HeldPids(exceptKey: g.Key);
            var mine = pids.Where(pid => !held.Contains(pid)).Select(pid => (Pid: pid, Start: StartTicks(pid))).Where(p => p.Start != 0).ToArray();
            if (mine.Length == 0) return null;
            int window = DesktopControlsService.WindowProcessId(GameSession.MainWindow(mine.Select(p => p.Pid).ToHashSet()));
            var owner = Array.Find(mine, p => p.Pid == window);
            return new SleepTarget(g, inFront, mine.Select(p => p.Pid).ToArray(), mine.Select(p => p.Start).ToArray(),
                mine.Select(p => PowerService.DescribeProcess(p.Pid).Path).ToArray(), owner.Pid, owner.Start);
        }

        /// <summary>
        /// Freeze a prepared game now: Windows is about to suspend the PC and doesn't wait. Only the freezing, a few system
        /// calls; <see cref="KeepAfterWindowsSleep"/> does the rest after waking. Null when it is suspended already or the
        /// freeze doesn't hold (<see cref="QuickResumeRules.FreezeHolds"/>; nothing is left frozen then). Any thread.
        /// </summary>
        internal static SuspendedGame? FreezeForWindowsSleep(SleepTarget target)
        {
            if (Excluded(target.Game) || !TryBeginFreeze(target.Game.Key)) return null;
            SuspendedGame? caught = null;
            try { return caught = FreezeCaught(target); }
            finally { if (caught == null) ReleaseClaim(target.Game.Key); }
        }

        private static SuspendedGame? FreezeCaught(SleepTarget target)
        {
            var entry = new SuspendedGame { Key = target.Game.Key, Name = target.Game.Name, At = DateTime.Now, FrozenForSleep = true };
            if (!BeginJournal(entry, target.WindowPid, target.Pids.Select((pid, i) =>
                new QuickResumeJournal.ProcessId(pid, target.Starts[i])))) return null;
            var missed = new List<int>();
            for (int i = 0; i < target.Pids.Length; i++)
            {
                int pid = target.Pids[i];
                if (!SameProcess(pid, target.Starts[i])) continue;
                var h = OpenProcess(PROCESS_SUSPEND_RESUME | 0x1000 /*QUERY_LIMITED_INFORMATION*/, false, (uint)pid);
                if (h == IntPtr.Zero) { missed.Add(pid); continue; }
                try
                {
                    if (!Matches(h, target.Starts[i]) || NtSuspendProcess(h) != 0) { missed.Add(pid); continue; }
                    entry.Pids.Add(pid);
                    entry.Starts.Add(target.Starts[i]);
                    if (pid == target.WindowPid) (entry.WindowPid, entry.WindowStart) = (pid, target.WindowStart);
                }
                finally { CloseHandle(h); }
            }
            if (QuickResumeRules.FreezeHolds((uint)target.WindowPid, entry.Pids, missed, pid => StartTicks(pid) != 0))
            {
                Journal?.Mark(entry, QuickResumeJournal.Phase.Held);
                return entry;
            }
            Unfreeze(entry, inPart: true);
            return null;
        }

        /// <summary>
        /// Awake again: the frozen game joins Quick Resume like any other, and is saved there. Its still and clip come after
        /// (<see cref="AddPicturesAsync"/>): should Scarlett end meanwhile, the pictures are lost and not the game. UI thread.
        /// </summary>
        internal static void KeepAfterWindowsSleep(SuspendedGame entry)
        {
            // Frozen by Quick Resume now; the hold behind Scarlett would only keep it so after its resume.
            HomeGameHold.ReleaseGame(entry.Key, "Quick Resume takes it over");
            Add(entry);
            ReleaseClaim(entry.Key);
        }

        /// <summary>The still and clip of a game kept after a sleep Windows started, unless it was resumed meanwhile. UI thread.</summary>
        internal static async Task AddPicturesAsync(SuspendedGame entry, bool inFront)
        {
            if (!Snapshot().Contains(entry)) return;
            var (commit, thumb, clip, hero) = await Task.Run(() =>
            {
                long bytes = 0;
                foreach (int pid in entry.Pids)
                {
                    var h = OpenProcess(PROCESS_QUERY_INFORMATION, false, (uint)pid);
                    if (h == IntPtr.Zero) continue;
                    try { bytes += Commit(h); }
                    finally { CloseHandle(h); }
                }
                string? still = KeepFrame(entry.Key, ClipRecorder.LatestFrame(entry.Pids));
                return (bytes, still, inFront ? ClipRecorder.SaveClip(entry.Key) : null, still != null ? BlurFrame(still) : null);
            });
            if (!Snapshot().Contains(entry)) return;
            (entry.CommitBytes, entry.Thumb, entry.Clip, entry.HeroFrame) = (commit, thumb, clip, hero);
            SettingsStore.Save();
            Changed?.Invoke();
        }

        /// <summary>Scarlett closes before it could keep the game, or couldn't: it runs on.</summary>
        internal static void LetGoAfterWindowsSleep(SuspendedGame entry)
        {
            try { if (!IsSuspended(entry.Key)) Unfreeze(entry, inPart: true); }
            finally { ReleaseClaim(entry.Key); }
        }

        /// <summary>
        /// Let go of what the last run froze for a sleep Windows started and never got to list: no entry leads to it, so it
        /// would stay frozen for good. Only processes that are certainly the same (<see cref="Sleep.SuspendCatchNote.LeftFrozen"/>).
        /// </summary>
        internal static void LetGoLeftFrozen(IReadOnlyList<Sleep.SuspendCatchNote.Frozen> noted)
        {
            var left = new SuspendedGame { Name = "a game left from a sleep" };
            foreach (var p in Sleep.SuspendCatchNote.LeftFrozen(noted, HeldPids(), StartTicks, pid => PowerService.DescribeProcess(pid).Path))
            {
                left.Pids.Add(p.Pid);
                left.Starts.Add(p.Start);
            }
            if (left.Pids.Count > 0) Unfreeze(left, inPart: true);
            DebugLogger.Log($"[QuickResume] Scarlett ended while games were suspended for a sleep Windows started: let go of {left.Pids.Count} of {noted.Count} processes");
        }

        /// <summary>Put a frozen game in Quick Resume. UI thread.</summary>
        private static void Add(SuspendedGame entry)
        {
            bool added;
            lock (_gate)
            {
                added = !SettingsStore.Data.Suspended.Any(s => s.Key == entry.Key);
                if (added) SettingsStore.Data.Suspended.Add(entry);
            }
            GamesChanged();
            if (!added)
            {
                // Already there (suspended twice at once): this freeze came on top of the first, so undo it.
                Unfreeze(entry, inPart: true);
                DebugLogger.Log($"[QuickResume] {entry.Name} was already suspended; undid the second freeze");
                return;
            }
            SettingsStore.Save();
            FrozenGameTrace.Started(entry);
            Changed?.Invoke();
            HostApi.HostEvents.GameSuspended(entry.Key, entry.Name);
        }

        /// <summary>Take an entry out of Quick Resume. Returns false if it was no longer there.</summary>
        private static bool Remove(SuspendedGame entry, bool retire = true)
        {
            lock (_gate) if (!SettingsStore.Data.Suspended.Remove(entry)) return false;
            GamesChanged();
            SettingsStore.Save();
            if (retire) _ = RetireAsync(entry.JournalId);
            lock (_gate) _unverified.Remove(entry);
            Changed?.Invoke();
            return true;
        }

        /// <summary>Run on the UI thread (inline when already there, or before Init).</summary>
        private static Task OnUi(Action action)
        {
            var ui = _ui;
            if (ui == null || ui.HasThreadAccess) { action(); return Task.CompletedTask; }
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!ui.TryEnqueue(() =>
            {
                try { action(); done.SetResult(); }
                catch (Exception ex) { done.SetException(ex); }
            }))
            {
                action();
                return Task.CompletedTask;
            }
            return done.Task;
        }

        /// <summary>Memory Windows can still promise, in bytes (<see cref="QuickResumeRules.FreeCommit"/>).</summary>
        public static long FreeCommit()
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref m)) return long.MaxValue;
            (long Size, long Free)? growsOn = null;
            if (AutoPageFile.Value)
            {
                try
                {
                    var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                    growsOn = (drive.TotalSize, drive.AvailableFreeSpace);
                }
                catch { }
            }
            return QuickResumeRules.FreeCommit((long)m.ullTotalPageFile, (long)m.ullAvailPageFile, (long)m.ullTotalPhys, growsOn);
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

        // The Windows Update restart flow still offers a graceful exit.
        private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(30);

        private static bool Refreeze(SuspendedGame entry)
        {
            var held = new SuspendedGame { JournalId = entry.JournalId, Key = entry.Key, Name = entry.Name, At = entry.At };
            for (int i = 0; i < entry.Pids.Count; i++)
            {
                if (i >= entry.Starts.Count || !PossiblyHeld(entry.Pids[i], entry.Starts[i])) continue;
                if (!Refreeze(entry, i))
                {
                    held.Threads = entry.Threads;
                    if (held.Pids.Count > 0) Unfreeze(held, inPart: true);
                    return false;
                }
                held.Pids.Add(entry.Pids[i]);
                held.Starts.Add(entry.Starts[i]);
            }
            if (held.Pids.Count == 0 || (entry.WindowPid != 0 && !held.Pids.Contains(entry.WindowPid)))
            {
                held.Threads = entry.Threads;
                if (held.Pids.Count > 0) Unfreeze(held, inPart: true);
                return false;
            }
            entry.Pids = held.Pids;
            entry.Starts = held.Starts;
            Journal?.Mark(entry, QuickResumeJournal.Phase.Held);
            return true;
        }

        /// <summary>
        /// Unfreeze a suspended game, ask it to quit (it saves through its own exit) and wait for it to end. Returns false
        /// when it didn't end in time (still saving, or asking "Are you sure?"): it is then frozen again and goes back to
        /// Quick Resume, so it never keeps running unseen behind the next game.
        /// </summary>
        internal static async Task<bool> CloseSuspendedAsync(SuspendedGame entry)
        {
            if (!CanClose(entry) || !Claim(entry)) return false;
            try { return await CloseForRestartAsync(entry); }
            finally { ReleaseClaim(entry.Key); }
        }

        private static async Task<bool> CloseForRestartAsync(SuspendedGame entry)
        {
            if (!Remove(entry, retire: false)) return true;
            var sw = Stopwatch.StartNew();
            FrozenGameTrace.Stopped(entry, "unfrozen to close");
            if (!Unfreeze(entry, out bool complete))
            {
                Add(entry); // still frozen: it can't be asked to quit
                return false;
            }
            if (!complete) return false;
            if (_missedDevices.Remove(entry.Key)) NudgeDevices(entry);
            int asked = await Task.Run(() => AskToQuit(entry, CloseTimeout));
            while (sw.Elapsed < CloseTimeout && AnyAlive(entry)) await Task.Delay(250);
            if (!AnyAlive(entry))
            {
                DebugLogger.Log($"[QuickResume] closed {entry.Name} before restart ({asked} windows asked) in {sw.ElapsedMilliseconds} ms");
                Journal?.Forget(entry.JournalId);
                HostApi.HostEvents.GameExited(entry.Key, entry.Name);
                return true;
            }
            if (!await Task.Run(() => Refreeze(entry)))
            {
                DebugLogger.Log($"[QuickResume] {entry.Name}: could not refreeze after exit timeout");
                _notice?.Invoke(L10n.Get("ResumeJournalUncertain"), NoticeKind.Error);
                return false;
            }
            DebugLogger.Log($"[QuickResume] {entry.Name} didn't end within {CloseTimeout.TotalSeconds:0} s of being asked to close ({asked} windows asked); froze it again and kept it in Quick Resume");
            Add(entry);
            return false;
        }

        /// <summary>
        /// Post WM_CLOSE to the game once it answers again. A game frozen for a while has its real window hidden by Windows
        /// behind a "Not responding" stand-in until it does, so a close sent right after unfreezing would reach no visible
        /// window. Returns how many windows were asked. Blocks: run it on a pool thread.
        /// </summary>
        private static int AskToQuit(SuspendedGame entry, TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            var pids = new HashSet<int>(StillThere(entry));
            if (pids.Count == 0) return 0;
            var any = GameSession.MainWindow(pids, includeHidden: true);
            // No SMTO_ABORTIFHUNG: right after unfreezing, the window still counts as hung until it reads its messages.
            if (any != IntPtr.Zero)
                SendMessageTimeout(any, 0 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero, 0x0000 /*SMTO_NORMAL*/, (uint)timeout.TotalMilliseconds, out _);
            // Answering again, Windows shows the real window shortly after.
            var showBy = sw.Elapsed + TimeSpan.FromSeconds(5);
            while (sw.Elapsed < showBy && sw.Elapsed < timeout && GameSession.MainWindow(pids) == IntPtr.Zero)
                System.Threading.Thread.Sleep(200);
            int asked = GameSession.RequestClose(pids);
            if (asked == 0 && any != IntPtr.Zero && PostMessage(any, 0x0010 /*WM_CLOSE*/, IntPtr.Zero, IntPtr.Zero)) asked = 1; // last resort
            return asked;
        }

        /// <summary>
        /// A library game woken from Quick Resume has the screen, with a check of whether the process it was frozen with is
        /// still running (any thread). UI thread.
        /// </summary>
        internal static event Action<Game, Func<bool>>? HandedOver;

        /// <summary>Unfreeze and bring it back to the front. Returns how long the window took to respond (ms), or null.</summary>
        /// <param name="minShow">Keep the game behind Scarlett at least this long (for the Quick Resume screen).</param>
        /// <param name="controllerOff">The controller was switched off before the game was frozen for sleep
        /// (SleepCoordinator): switch it on once the game runs, instead of any reconnect.</param>
        public static async Task<long?> ResumeAsync(string key, TimeSpan minShow = default, bool controllerOff = false)
        {
            // It runs behind Scarlett's Quick Resume screen for a while, and must: HomeGameHold leaves it alone meanwhile.
            var entry = Snapshot().FirstOrDefault(s => s.Key == key);
            if (entry == null) return null;
            if (!Claim(entry)) return null;
            try
            {
                using (HomeGameHold.Block()) return await ResumeGameAsync(entry, minShow, controllerOff);
            }
            finally
            {
                ReleaseClaim(key);
                if (IsSuspended(key)) Prune();
            }
        }

        private static async Task<long?> ResumeGameAsync(SuspendedGame entry, TimeSpan minShow, bool controllerOff)
        {
            string key = entry.Key;
            // Ended since it was listed (killed from outside, or only a helper of it left): nothing to wake or wait for.
            if (!GameAlive(entry))
            {
                DebugLogger.Log($"[QuickResume] {entry.Name} is gone: not resuming it");
                return null;
            }
            var sw = Stopwatch.StartNew();
            FrozenGameTrace.Stopped(entry, "resumed");
            _reconnectInFront.Remove(entry.Key); // this resume looks after the controller
            bool missedDevices = _missedDevices.Remove(entry.Key, out bool reconnect);
            // Marked before unfreezing: whatever Steam logs from here on, the game is running for.
            var steamLog = reconnect ? SteamInputLog.Open() : null;
            long thawAt = Stopwatch.GetTimestamp();
            if (!Unfreeze(entry, out bool fullyReleased))
            {
                // Still frozen, and still listed: the player is told, and can try again or close it.
                DebugLogger.Log($"[QuickResume] {entry.Name} couldn't be unfrozen: it stays in Quick Resume");
                if (missedDevices) _missedDevices[entry.Key] = reconnect;
                FrozenGameTrace.Started(entry);
                return null;
            }
            Power.DynamicPowerControl.GameResumed(entry.Key); // before Changed, which makes it the running game again
            Remove(entry, retire: fullyReleased);
            HostApi.HostEvents.GameResumed(entry.Key, entry.Name);

            var game = LibraryService.Games.FirstOrDefault(x => x.Key == key);
            string? steamApp = game == null ? null : game.Source == GameSource.Steam ? game.SourceId : LaunchIdentity.SteamAppId(game);
            bool everyGame = Handheld.Current.ControllerPower?.ReconnectsEveryGame == true;
            if (reconnect && steamApp == null && !everyGame) DebugLogger.Log($"[QuickResume] {entry.Name} isn't a Steam game: no controller reconnect for it");
            long? responsive = null;
            IntPtr hwnd = IntPtr.Zero;
            // A game that left the library while it was frozen is found by the processes that were.
            var pids = new HashSet<int>(StillThere(entry));
            IntPtr Window(bool includeHidden = false) =>
                game != null ? GameSession.MainWindow(game, includeHidden) : GameSession.MainWindow(pids, includeHidden);
            // A game frozen for more than a few seconds has its window hidden by Windows behind a
            // "Not responding" placeholder. Wait for the game to answer again (its memory comes back
            // from the SSD first), then for Windows to show the real window, and bring that to the front.
            // No SMTO_ABORTIFHUNG: right after unfreezing the window still counts as hung until it reads its
            // messages, so that flag gave up at once and the game was never seen answering.
            await Task.Run(async () =>
            {
                var deadline = DateTime.UtcNow.AddSeconds(30);
                var any = Window(includeHidden: true);
                if (any != IntPtr.Zero &&
                    SendMessageTimeout(any, 0 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero, 0x0000 /*SMTO_NORMAL*/, (uint)RespondTimeout.TotalMilliseconds, out _) != IntPtr.Zero)
                    responsive = sw.ElapsedMilliseconds;
                while (DateTime.UtcNow < deadline)
                {
                    hwnd = Window();
                    if (hwnd != IntPtr.Zero) break;
                    // It ended as it woke (or only a helper of it was left): no window is coming.
                    if (!GameAlive(entry))
                    {
                        DebugLogger.Log($"[QuickResume] {entry.Name} ended while being resumed: not waiting for its window");
                        break;
                    }
                    await Task.Delay(200);
                }
                if (hwnd == IntPtr.Zero) hwnd = any; // last resort: show it ourselves
            });

            // Steam Input needs the game running with focus, and the controller is away for a moment. Keep Scarlett's transition above it while the
            // controller comes back, and let that work overlap the transition's minimum display time.
            var cover = reconnect && (steamApp != null || everyGame) && hwnd != IntPtr.Zero && minShow > TimeSpan.Zero && GameSession.IsForeground(App.MainHwnd)
                ? App.MainHwnd : IntPtr.Zero;
            if (hwnd != IntPtr.Zero && cover == IntPtr.Zero) await WaitForTransition();
            bool raisedCover = cover != IntPtr.Zero && (GetWindowLong(cover, -20 /*GWL_EXSTYLE*/) & 0x8 /*WS_EX_TOPMOST*/) == 0;
            if (raisedCover) LaunchMonitor.SetTopmost(cover, true);
            bool released = false;
            try
            {
                long focusAttempt = Stopwatch.GetTimestamp();
                if (hwnd != IntPtr.Zero)
                {
                    LaunchMonitor.BringToFront(hwnd);
                    await Task.Delay(400);
                    if (!GameSession.IsForeground(hwnd)) LaunchMonitor.BringToFront(hwnd);
                }
                var step = QuickResumeRules.AfterResume(switchedOff: controllerOff, missed: missedDevices, reconnect: reconnect,
                    takesReconnect: steamApp != null || everyGame, stillThere: () => hwnd != IntPtr.Zero || AnyAlive(entry));
                bool locked = false, putOff = false;
                if (step == QuickResumeRules.ControllerStep.SwitchOn)
                {
                    // The game took the controller going away while it ran, before sleep; now it gets it back, running.
                    await Settle("switching the controller on");
                    locked = BehindLockScreen(hwnd);
                    var on = Stopwatch.StartNew();
                    bool alreadyBack = false;
                    await Task.Run(() =>
                    {
                        if (Handheld.Current.ControllerPower is not { } power) return;
                        alreadyBack = power.AlreadyBack;
                        power.TurnOn(DispatcherPost.To(_ui));
                    });
                    DebugLogger.Log($"[QuickResume] switched the controller on for {entry.Name} in {on.ElapsedMilliseconds} ms (off since before sleep)");
                    // Back by itself while the game was still frozen: nothing was connected just now, and the game waits on.
                    var beforeThaw = ArrivalBeforeThaw();
                    if (ControllerReturnRules.MissedReturn(alreadyBack, beforeThaw))
                    {
                        DebugLogger.Log($"[QuickResume] the controller had come back by itself {(beforeThaw is { } ms ? $"{ms.TotalMilliseconds:0} ms before {entry.Name} was unfrozen" : $"unseen while {entry.Name} was frozen")}: reconnecting");
                        putOff = await ReconnectController(entry, steamApp, hwnd, steamLog, Release);
                    }
                }
                else if (step == QuickResumeRules.ControllerStep.Reconnect)
                {
                    // Let the game handle the device changes it missed while frozen before the controller is reconnected.
                    // Unity games (Silksong, Haste) crashed inside Windows.Gaming.Input when the reset came about half a
                    // second after unfreezing, on top of the reconnect queued from the sleep.
                    if (!SawArrival()) await Settle("reconnecting the controller");
                    locked = BehindLockScreen(hwnd);
                    // The controller may have come back on its own meanwhile, with the game running: then no reset. After a
                    // short standby it does, about a second after wake, and the reset only made it connect two more times.
                    bool inFront = SawArrival();
                    // Steam's log is only read when needed: it moves the mark ReconnectController follows Steam from.
                    bool steamOpened = !inFront && steamApp != null && steamLog?.OpenedSinceMark(IsBuiltInIds) == true;
                    var arrivalBeforeThaw = ArrivalBeforeThaw();
                    switch (ControllerReturnRules.Decide(inFront, steamOpened, arrivalBeforeThaw, steamGame: steamApp != null))
                    {
                        case ControllerReturnRules.Return.InFront:
                            DebugLogger.Log($"[QuickResume] {entry.Name} had focus when the controller came back");
                            break;
                        case ControllerReturnRules.Return.Running:
                            DebugLogger.Log($"[QuickResume] the controller came back after {entry.Name} was unfrozen: no reconnect");
                            break;
                        case ControllerReturnRules.Return.SteamFound:
                            DebugLogger.Log($"[QuickResume] Steam found the controller again after {entry.Name} was unfrozen: no reconnect");
                            break;
                        case ControllerReturnRules.Return.SteamLate:
                            DebugLogger.Log($"[QuickResume] Steam's log shows the controller found after {entry.Name} was unfrozen, but it came back {arrivalBeforeThaw.GetValueOrDefault().TotalMilliseconds:0} ms before that: reconnecting");
                            putOff = await ReconnectController(entry, steamApp, hwnd, steamLog, Release);
                            break;
                        default:
                            putOff = await ReconnectController(entry, steamApp, hwnd, steamLog, Release);
                            break;
                    }
                }
                else if (step == QuickResumeRules.ControllerStep.TellWindows) NudgeDevices(entry);
                if (putOff || ControllerReturnRules.OwedInFront(step, takesReconnect: steamApp != null || everyGame,
                        locked: locked || BehindLockScreen(hwnd), returnedInFront: SawArrival()))
                    _ = ReconnectInFront(entry, steamApp, hwnd);

                TimeSpan? ArrivalBeforeThaw() => _lastBuiltInReturn != 0 ? Stopwatch.GetElapsedTime(_lastBuiltInReturn, thawAt) : null;
                bool SawArrival() => hwnd != IntPtr.Zero && _lastBuiltInArrival.Window == hwnd && _lastBuiltInArrival.At >= focusAttempt;
                await Release();
            }
            finally { if (raisedCover) LaunchMonitor.SetTopmost(cover, false); }
            if (entry.CheckAfterWake) _ = DiagnoseAsync(entry);
            DebugLogger.Log($"[QuickResume] resumed {entry.Name}: responding after {responsive?.ToString() ?? "?"} ms, window 0x{hwnd.ToInt64():X} in front={GameSession.IsForeground(hwnd)} after {sw.ElapsedMilliseconds} ms (suspended {(DateTime.Now - entry.At).TotalMinutes:0} min)");
            return hwnd != IntPtr.Zero ? responsive ?? sw.ElapsedMilliseconds : null;

            // Let the game run a moment from answering again (QuickResumeRules.SettleLeft).
            async Task Settle(string before)
            {
                var settle = QuickResumeRules.SettleLeft(sw.Elapsed, responsive);
                if (settle <= TimeSpan.Zero) return;
                DebugLogger.Log($"[QuickResume] {entry.Name}: letting it settle {settle.TotalMilliseconds:0} ms before {before}");
                await Task.Delay(settle);
            }

            Task WaitForTransition()
            {
                var wait = minShow - sw.Elapsed;
                return wait > TimeSpan.Zero ? Task.Delay(wait) : Task.CompletedTask;
            }

            // Hand the game to the player: stop covering it and unpause it. Runs after the first controller reconnect, so
            // further tries happen in plain sight, and a late Esc can't pause a game the player has already unpaused.
            async Task Release()
            {
                if (released) return;
                released = true;
                if (cover != IntPtr.Zero) await WaitForTransition();
                if (raisedCover) { LaunchMonitor.SetTopmost(cover, false); raisedCover = false; }
                if (hwnd != IntPtr.Zero && entry.Paused)
                {
                    await Task.Delay(300);
                    if (GameSession.IsForeground(hwnd)) await Task.Run(() => GameSession.TapKey(GameSession.VkEscape));
                }
                if (hwnd != IntPtr.Zero && game != null) await OnUi(() => HandedOver?.Invoke(game, () => GameAlive(entry)));
            }
        }

        /// <summary>
        /// X: end a suspended game right away (no save). Its processes are killed while still frozen. Returns false when
        /// Windows didn't let Scarlett end it: the game then stays frozen in Quick Resume rather than lingering unseen.
        /// </summary>
        public static async Task<bool> ForceCloseSuspendedAsync(SuspendedGame entry)
        {
            if (!CanClose(entry) || !Claim(entry)) return false;
            try { return await CloseClaimedAsync(entry); }
            finally { ReleaseClaim(entry.Key); }
        }

        private static async Task<bool> CloseClaimedAsync(SuspendedGame entry)
        {
            entry.CheckAfterWake = false;
            FrozenGameTrace.Stopped(entry, "force closed");
            await Task.Run(() =>
            {
                for (int i = 0; i < entry.Pids.Count; i++)
                {
                    if (!SameProcess(entry.Pids[i], entry.Starts.ElementAtOrDefault(i))) continue;
                    try
                    {
                        using var p = System.Diagnostics.Process.GetProcessById(entry.Pids[i]);
                        // Keep the verified handle open. Descendants can belong to another game.
                        if (!Matches(p.Handle, entry.Starts.ElementAtOrDefault(i))) continue;
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                    catch (Exception ex) { DebugLogger.Log($"[QuickResume] couldn't end {entry.Name}'s process {entry.Pids[i]}: {ex.Message}"); }
                }
            });
            if (AnyAlive(entry))
            {
                DebugLogger.Log($"[QuickResume] couldn't force close {entry.Name}: some of its processes are still running; it stays frozen in Quick Resume");
                FrozenGameTrace.Started(entry); // still frozen: keep watching it
                return false;
            }
            _missedDevices.Remove(entry.Key);
            Remove(entry);
            DebugLogger.Log($"[QuickResume] force closed {entry.Name}");
            HostApi.HostEvents.GameExited(entry.Key, entry.Name);
            return true;
        }

        /// <summary>
        /// Let the game's processes go. False when the one with its window (any of them, if that isn't known) is still there
        /// but couldn't be: the game then stays frozen as it was, except <paramref name="inPart"/>. One that has ended is no
        /// failure.
        /// </summary>
        private static bool Unfreeze(SuspendedGame entry, bool inPart = false) => Unfreeze(entry, out _, inPart);

        private static bool Unfreeze(SuspendedGame entry, out bool fullyReleased, bool inPart = false)
        {
            TrackpadStart.LettingGo(); // before the game runs again: it may have anti-cheat
            StopKeepingClear(); // it needs its memory now
            if (entry.JournalId != Guid.Empty && entry.Pids.Count != 0 &&
                Journal?.Mark(entry, QuickResumeJournal.Phase.Releasing) != true)
                DebugLogger.Log($"[QuickResume] {entry.Name}: releasing despite unavailable journal");
            var pending = new SuspendedGame { JournalId = entry.JournalId, Key = entry.Key, Name = entry.Name, At = entry.At };
            bool rollbackFailed = false;
            var released = QuickResumeRules.LetGo(entry, i =>
            {
                var outcome = Thaw(i);
                if (outcome == QuickResumeRules.Thaw.Stuck)
                {
                    pending.Pids.Add(entry.Pids[i]);
                    pending.Starts.Add(entry.Starts[i]);
                }
                return outcome;
            }, i => { if (!Refreeze(entry, i)) rollbackFailed = true; }, inPart);
            if (rollbackFailed)
            {
                lock (_gate) _unverified.Add(entry);
                DebugLogger.Log($"[QuickResume] {entry.Name}: rollback incomplete, close disabled");
            }
            bool stuck = pending.Pids.Count != 0 || entry.Threads.Count != 0;
            if (inPart && !stuck) Journal?.Forget(entry.JournalId);
            if (stuck && (released || inPart) && entry.JournalId != Guid.Empty)
            {
                pending.Threads = entry.Threads.ToList();
                bool deferred;
                lock (_gate)
                {
                    deferred = _changing.Contains(entry.Key);
                    if (deferred) _pendingRelease[entry.Key] = (pending, entry);
                }
                if (!deferred) _ = RetryHelpersAsync(pending, entry);
                DebugLogger.Log($"[QuickResume] {entry.Name}: partial release, retaining journal");
            }
            fullyReleased = released && !stuck;
            return released;

            QuickResumeRules.Thaw Thaw(int i)
            {
                int pid = entry.Pids[i];
                long start = entry.Starts.ElementAtOrDefault(i);
                if (!PossiblyHeld(pid, start)) return QuickResumeRules.Thaw.Gone;
                string why;
                var h = OpenProcess(PROCESS_SUSPEND_RESUME | 0x1000 /*QUERY_LIMITED_INFORMATION*/, false, (uint)pid);
                if (h == IntPtr.Zero) why = $"error {Marshal.GetLastWin32Error()}";
                else
                {
                    try
                    {
                        if (!Matches(h, start)) return QuickResumeRules.Thaw.Stuck;
                        int status = NtResumeProcess(h);
                        if (status >= 0)
                        {
                            LetThreadsGo(entry, pid);
                            return QuickResumeRules.Thaw.Running;
                        }
                        why = $"0x{status:X8}";
                    }
                    finally { CloseHandle(h); }
                }
                if (!PossiblyHeld(pid, start)) return QuickResumeRules.Thaw.Gone; // it ended meanwhile
                DebugLogger.Log($"[QuickResume] couldn't unfreeze {entry.Name}'s process {pid} ({why})");
                return QuickResumeRules.Thaw.Stuck;
            }
        }

        private static IEnumerable<int> StillThere(SuspendedGame s) => QuickResumeRules.StillThere(s, SameProcess);

        private static bool PossiblyHeld(int pid, long recorded) => QuickResumeRules.PossiblyHeld(ReadStart(pid), recorded);

        private static bool AnyAlive(SuspendedGame s) =>
            s.Pids.Where((pid, i) => PossiblyHeld(pid, s.Starts.ElementAtOrDefault(i))).Any();

        /// <summary>The game is still there: the process with its window, when known, or else any of its processes (OpenNowRules.SuspendedAlive).</summary>
        private static bool GameAlive(SuspendedGame s) =>
            OpenNowRules.SuspendedAlive(s.WindowPid != 0, s.WindowPid != 0 && PossiblyHeld(s.WindowPid, s.WindowStart), AnyAlive(s));

        private static long CreationTicks(IntPtr handle) =>
            GetProcessTimes(handle, out var created, out _, out _, out _) ? DateTime.FromFileTimeUtc(created).Ticks : 0;

        private static bool Matches(IntPtr handle, long recorded) =>
            QuickResumeRules.SameProcess(CreationTicks(handle), recorded);

        private static bool SameProcess(int pid, long startTicks) => QuickResumeRules.SameProcess(StartTicks(pid), startTicks);

        /// <summary>
        /// When the process started (UTC ticks), read with the limited query right so it also works for Store
        /// games (Process.StartTime needs more access and failed for Forza, which made Scarlett think the
        /// still-frozen game was gone and suspend it a second time).
        /// </summary>
        /// <remarks>
        /// A process that has ended stays readable while anything still holds a handle to it (Scarlett, Gaming Services,
        /// Game Bar…), start time included, so an ended game read as still suspended. It counts as gone once it has an
        /// exit code. Called from any thread.
        /// </remarks>
        private static long StartTicks(int pid) => ReadStart(pid) ?? 0;

        // Zero means gone. Access denied or a failed query is inconclusive, so pruning must wait.
        private static long? ReadStart(int pid)
        {
            var h = OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, false, (uint)pid);
            if (h == IntPtr.Zero) return Marshal.GetLastWin32Error() == 87 /*ERROR_INVALID_PARAMETER*/ ? 0L : null;
            try
            {
                if (!GetExitCodeProcess(h, out uint code)) return null;
                if (code != 259 /*STILL_ACTIVE*/)
                {
                    bool first;
                    lock (_loggedExits) first = _loggedExits.Add(pid); // also used while freezing for sleep, off the UI thread
                    if (first) DebugLogger.Log($"[QuickResume] process {pid} has ended (exit code 0x{code:X8}) {FrozenGameTrace.Ended(pid, h)}");
                    return 0;
                }
                long started = CreationTicks(h);
                return started > 0 ? started : null;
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

        private static long _lastTrim;

        private static long TrimUnderPressure(SuspendedGame entry, int index, bool background = false)
        {
            if (entry.FrozenForSleep || index < 0) return 0;
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref m)) return 0;
            long last = System.Threading.Interlocked.Read(ref _lastTrim);
            var elapsed = last == 0 ? TimeSpan.MaxValue : Stopwatch.GetElapsedTime(last);
            var h = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_SET_QUOTA, false, (uint)entry.Pids[index]);
            if (h == IntPtr.Zero) return 0;
            try
            {
                if (!Matches(h, entry.Starts[index])) return 0;
                long before = WorkingSet(h);
                if (!QuickResumeRules.ShouldTrim(entry.FrozenForSleep, (long)m.ullTotalPhys, (long)m.ullAvailPhys, before, elapsed))
                    return 0;
                // Reserve the cooldown across simultaneous switches, including a failed OS request.
                lock (_gate)
                {
                    if (background && (_displayOff || _changing.Contains(entry.Key) || !SettingsStore.Data.Suspended.Contains(entry))) return 0;
                    if (System.Threading.Interlocked.CompareExchange(ref _lastTrim, Stopwatch.GetTimestamp(), last) != last ||
                        !EmptyWorkingSet(h)) return 0;
                }
                long after = WorkingSet(h);
                return after > 0 ? Math.Max(0, before - after) : 0;
            }
            finally { CloseHandle(h); }
        }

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
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    }
}
