using Microsoft.UI.Dispatching;
using Scarlett.Models;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// Suspends the running games when Windows itself starts the sleep (the power button left to it, the lid, the sleep key,
    /// Start, its own timer), on a PC with Enhanced sleep whose power button stays with Windows. Windows can't be held up, so
    /// the games to freeze are worked out beforehand, while they run, and its notice only freezes them. Two notices, whichever
    /// comes first. On Modern Standby the screen going off (<see cref="OnDisplay"/>): that is where the sleep begins, and
    /// programs run on for a moment. And Windows' call that it suspends, all there is on S3; on Modern Standby it comes later,
    /// and not at all while something keeps Windows from going on into standby. No sleep screen, no download mode, best
    /// effort: a game that isn't caught sleeps as it always did. After waking, the game in front comes back as after
    /// Scarlett's own sleep (<see cref="SleepCoordinator.WaitForInput"/>).
    /// </summary>
    internal static class SuspendCatch
    {
        private static readonly TimeSpan Look = TimeSpan.FromSeconds(5);

        private static DispatcherQueue? _ui;
        private static Func<bool> _leaveAlone = () => false;
        private static DispatcherQueueTimer? _timer;
        private static DEVICE_NOTIFY_CALLBACK_ROUTINE? _callback; // Windows keeps the pointer: never collected
        private static IntPtr _registration;
        private static string? _preparedFor;
        private static int _preparing;
        private static QuickResume.SleepTarget[] _targets = Array.Empty<QuickResume.SleepTarget>();
        // Whether sleeps are caught at all; that, and what one would suspend now or why nothing, as the log has it.
        private static volatile bool _watched;
        private static string? _watching;
        private static string _ready = "nothing worked out yet";

        // One caught sleep, from Windows' notice until its games are in Quick Resume; under Gate. The note holds the same for
        // the next start, should Scarlett end in between.
        private static readonly object Gate = new();
        private static SuspendCatchNote? _note;
        private static List<(SuspendedGame Entry, bool InFront)>? _caught;
        private static long _noticeTicks;
        // The same sleep: when the screen went off and when Windows called (0: not yet), the last look while going down, and
        // the one before Scarlett stood still (0: it didn't).
        private static long _screenOffTicks, _windowsTicks, _lookTicks, _stoodStillTicks;

        /// <param name="leaveAlone">Nothing is caught while this says so (UI thread).</param>
        public static void Start(DispatcherQueue ui, Func<bool> leaveAlone)
        {
            if (_ui != null) return;
            _ui = ui;
            _leaveAlone = leaveAlone;
            // Whatever the settings are now: the last run may have had others.
            try
            {
                _note = new SuspendCatchNote(System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, SuspendCatchNote.FileName));
                if (_note.Read() is { } left)
                {
                    if (left.Count > 0) QuickResume.LetGoLeftFrozen(left);
                    _note.Delete();
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] looking for games left suspended failed: {ex.Message}"); }
            _timer = ui.CreateTimer();
            _timer.Interval = Look;
            _timer.IsRepeating = true;
            _timer.Tick += (_, _) => Prepare();
            ForegroundMonitor.Changed += Prepare;
            SettingsStore.Changed += Apply;
            Apply();
        }

        /// <summary>Scarlett is closing: no more calls into it.</summary>
        public static void Stop()
        {
            SettingsStore.Changed -= Apply;
            ForegroundMonitor.Changed -= Prepare;
            _watched = false;
            Unregister();
            lock (Gate)
            {
                if (_caught == null) return;
                foreach (var (entry, _) in _caught) QuickResume.LetGoAfterWindowsSleep(entry);
                _caught = null;
                _note?.Delete();
            }
        }

        private static void Unregister()
        {
            var registration = Interlocked.Exchange(ref _registration, IntPtr.Zero);
            if (registration != IntPtr.Zero) PowerUnregisterSuspendResumeNotification(registration);
        }

        private static bool Wanted => SuspendCatchRules.Catches(SleepGate.Enabled, PowerButtonService.CanOwnButton,
            SettingsStore.Data.AutoSuspendOnSwitch, SleepCoordinator.Active);

        /// <param name="why">For the log; null when it says already that no sleep is watched.</param>
        private static void Nothing(string? why)
        {
            Volatile.Write(ref _preparedFor, null);
            Volatile.Write(ref _targets, Array.Empty<QuickResume.SleepTarget>());
            if (why != null) Ready($"nothing: {why}");
            else Volatile.Write(ref _ready, "");
        }

        /// <summary>What a sleep would suspend from now on, in the log when it changed.</summary>
        private static void Ready(string what)
        {
            if (Interlocked.Exchange(ref _ready, what) != what) DebugLogger.Log($"[Sleep] a sleep Windows starts would suspend {what}");
        }

        private static string Describe(QuickResume.SleepTarget t) =>
            $"{t.Game.Name} ({t.Pids.Length} processes, {(t.WindowPid != 0 ? "window found" : "no window yet")}{(t.InFront ? ", in front" : "")})";

        /// <summary>Match the settings, the device choice and the channel. Any thread.</summary>
        private static void Apply() => _ui?.TryEnqueue(() =>
        {
            string? whyNot = SuspendCatchRules.WhyNotWatched(PowerButtonService.CanOwnButton, SleepGate.CanRun, SettingsStore.Data.EnhancedSleep, SettingsStore.Data.AutoSuspendOnSwitch);
            string watching = whyNot == null ? $"yes ({(PowerActions.Way == SleepWay.ScreenOff ? "the screen going off, and Windows' call" : "Windows' call")})" : $"no, {whyNot}";
            if (watching != _watching) DebugLogger.Log($"[Sleep] sleeps Windows starts are watched: {_watching = watching}");
            _watched = whyNot == null;
            if (whyNot != null)
            {
                Unregister();
                _timer?.Stop();
                Nothing(null);
                return;
            }
            if (_registration == IntPtr.Zero) Register();
            _timer?.Start();
            Prepare();
        });

        private static void Register()
        {
            try
            {
                _callback ??= OnPower;
                var subscribe = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS { Callback = Marshal.GetFunctionPointerForDelegate(_callback) };
                uint error = PowerRegisterSuspendResumeNotification(2 /*DEVICE_NOTIFY_CALLBACK*/, ref subscribe, out var registration);
                if (error == 0) _registration = registration;
                DebugLogger.Log(error == 0 ? "[Sleep] listening for a sleep Windows starts" : $"[Sleep] a sleep Windows starts can't be caught ({error})");
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] a sleep Windows starts can't be caught: {ex.Message}"); }
        }

        // ── Beforehand ────────────────────────────────────────────────────

        /// <summary>
        /// Work out what a sleep would freeze now: from the processes the game scan already watches, and only again when they,
        /// the game in front or its Quick Resume choice changed. UI thread.
        /// </summary>
        private static void Prepare()
        {
            try
            {
                if (!Wanted) { Nothing("Scarlett's own sleep is under way, or they aren't watched any more"); return; }
                if (_leaveAlone()) { Nothing("the in-game menu is over the game, or a game is starting"); return; }
                var running = PowerService.RunningGameProcesses().Where(g => !g.Game.IsApp).ToArray();
                if (running.Length == 0) { Nothing("no game is running"); return; }
                string? front = SleepCoordinator.GameInFront()?.Key;
                string now = string.Join('|', running.Select(g => $"{g.Game.Key}:{string.Join(',', g.Pids)}:{g.Game.Key == front}:{SettingsStore.Data.NoSuspend.Contains(g.Game.Key)}"));
                // A game still starting has no window yet: looked at again until it does.
                if (now == _preparedFor && Volatile.Read(ref _targets).All(t => t.WindowPid != 0)) return;
                if (Interlocked.CompareExchange(ref _preparing, 1, 0) != 0) return;
                _preparedFor = now;
                // Off the UI thread: the first look at a game goes through its folder for anti-cheat.
                Task.Run(() =>
                {
                    try
                    {
                        var targets = running.Select(g => QuickResume.PrepareForSleep(g.Game, g.Pids, g.Game.Key == front))
                            .OfType<QuickResume.SleepTarget>().OrderByDescending(t => t.InFront).ToArray();
                        Volatile.Write(ref _targets, targets);
                        // Switched off meanwhile (Nothing): what was worked out doesn't count any more.
                        if (Volatile.Read(ref _preparedFor) == null) { Volatile.Write(ref _targets, Array.Empty<QuickResume.SleepTarget>()); return; }
                        var left = running.Where(g => !targets.Any(t => t.Game.Key == g.Game.Key)).Select(g => g.Game.Name).ToArray();
                        Ready((targets.Length > 0 ? string.Join(", ", targets.Select(Describe)) : "nothing")
                            + (left.Length > 0 ? $"; Quick Resume leaves alone or has already: {string.Join(", ", left)}" : ""));
                    }
                    catch (Exception ex) { DebugLogger.Log($"[Sleep] working out what a sleep suspends failed: {ex.Message}"); }
                    finally { Volatile.Write(ref _preparing, 0); }
                });
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] working out what a sleep suspends failed: {ex.Message}"); }
        }

        // ── Windows' notices (a thread of its own) ────────────────────────

        private static uint OnPower(IntPtr context, uint type, IntPtr setting)
        {
            try
            {
                switch (type)
                {
                    case 0x0004: GoingDown(screen: false); break;  // PBT_APMSUSPEND
                    case 0x0012: Resumed("Windows says so"); break; // PBT_APMRESUMEAUTOMATIC: every wake
                    case 0x0007: Resumed("Windows says so"); PersonWoke(); break; // PBT_APMRESUMESUSPEND: after it, when a person woke the PC
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] Windows' sleep notice {type} wasn't handled: {ex.Message}"); }
            return 0;
        }

        /// <summary>
        /// The screen went off or on (OverlayService, its thread). On Modern Standby the screen going off is the sleep, whoever
        /// turned it off; on S3 it is only a screen turned off. Logs so far always had this notice before standby.
        /// </summary>
        public static void OnDisplay(bool on)
        {
            try
            {
                if (!_watched || PowerActions.Way != SleepWay.ScreenOff) return;
                if (!on) GoingDown(screen: true);
                else if (!LetGoAfterBlink()) Resumed("the screen is on");
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] the screen going {(on ? "on" : "off")} wasn't handled: {ex.Message}"); }
        }

        private static void GoingDown(bool screen)
        {
            long notice = Stopwatch.GetTimestamp();
            // Whether to catch at all was settled with the targets: there are none otherwise. Only a sleep of Scarlett's own may
            // have begun since, and it has suspended the games already.
            if (SleepCoordinator.Active) return;
            var targets = Volatile.Read(ref _targets);
            var caught = new List<(SuspendedGame Entry, bool InFront)>();
            int already = 0;
            bool first;
            string after = "";
            lock (Gate)
            {
                // Frozen first and written down after: every line of the log costs time there may not be.
                foreach (var target in targets)
                {
                    // Frozen for the other notice of this sleep, or for the sleep before and not listed yet.
                    if (_caught?.Any(c => c.Entry.Key == target.Game.Key) == true) { already++; continue; }
                    if (QuickResume.FreezeForWindowsSleep(target) is { } entry) caught.Add((entry, target.InFront));
                }
                first = _caught == null;
                if (_caught != null) _caught.AddRange(caught); // the other notice, or a second one without a resume between
                else (_caught, _noticeTicks, _screenOffTicks, _windowsTicks, _lookTicks, _stoodStillTicks) = (caught, notice, 0, 0, notice, 0);
                if (screen) _screenOffTicks = notice;
                else
                {
                    _windowsTicks = notice;
                    if (_screenOffTicks != 0) after = $", {Seconds(_screenOffTicks, notice)} after the screen went off";
                }
                if (caught.Count > 0) _note?.Write(_caught.SelectMany(c => Noted(c.Entry, targets)));
            }
            var took = Stopwatch.GetElapsedTime(notice);
            DebugLogger.Log($"[Sleep] {(screen ? "the screen went off, not for a sleep of Scarlett's own" : $"Windows is going to sleep{after}")}: suspended {caught.Count} of {targets.Length} game(s) in {took.TotalMilliseconds:0.0} ms"
                + (already > 0 ? $", {already} already" : "") + (targets.Length == 0 ? $" ({Volatile.Read(ref _ready)})" : ""));
            if (first) _ui?.TryEnqueue(CheckNeverSlept);
        }

        private static string Seconds(long from, long to) =>
            Stopwatch.GetElapsedTime(from, to).TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";

        /// <summary>
        /// The screen was only off for a moment and Windows never called: no sleep (the button pressed twice, a display
        /// switched over). The games run on as if nothing had been. True when that was so.
        /// </summary>
        private static bool LetGoAfterBlink()
        {
            int count;
            lock (Gate)
            {
                if (_caught == null || !SuspendCatchRules.OnlyBlinked(_screenOffTicks == _noticeTicks ? _screenOffTicks : 0, _windowsTicks, Stopwatch.GetTimestamp(), Stopwatch.Frequency)) return false;
                count = _caught.Count;
                foreach (var (entry, _) in _caught) QuickResume.LetGoAfterWindowsSleep(entry);
                _caught = null;
                _note?.Delete();
            }
            DebugLogger.Log($"[Sleep] the screen is back on right away: no sleep, {count} game(s) let go");
            return true;
        }

        private static IEnumerable<SuspendCatchNote.Frozen> Noted(SuspendedGame entry, QuickResume.SleepTarget[] targets)
        {
            var target = Array.Find(targets, t => t.Game.Key == entry.Key);
            return entry.Pids.Select((pid, i) =>
            {
                int at = target == null ? -1 : Array.IndexOf(target.Pids, pid);
                return new SuspendCatchNote.Frozen(pid, entry.Starts[i], at < 0 ? null : target!.Programs[at]);
            });
        }

        /// <summary>
        /// Windows says when it is back, also from a sleep that failed. If that notice never comes, the games must not stay
        /// frozen on a PC that runs: after a while of the UI thread running, it counts as over. Not while the screen that went
        /// off for it is still off: Windows may take minutes into standby, and the screen coming on ends it. Also keeps how
        /// long Scarlett ran on, for the log.
        /// </summary>
        private static async void CheckNeverSlept()
        {
            try
            {
                long notice;
                lock (Gate) notice = _noticeTicks;
                // Counted in looks, not by the clock, which goes on while the PC sleeps.
                bool ask = false;
                for (int looks = 0; looks < 10; looks++)
                {
                    await Task.Delay(1000);
                    bool waits, stood = false;
                    lock (Gate)
                    {
                        if (_caught == null || _noticeTicks != notice) return;
                        long now = Stopwatch.GetTimestamp();
                        if (SuspendCatchRules.StoodStill(_lookTicks, now, Stopwatch.Frequency))
                        {
                            stood = true;
                            if (_stoodStillTicks == 0) _stoodStillTicks = _lookTicks;
                        }
                        _lookTicks = now;
                        waits = _screenOffTicks != 0 && OverlayService.ScreenOff;
                    }
                    if (!waits) continue;
                    looks = -1;
                    // It stood still, so the PC slept and runs again: a notice of the screen that was lost is asked for.
                    if (ask) OverlayService.AskDisplayState();
                    ask = stood;
                }
                Resumed("Windows never said so");
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] looking after a sleep Windows started failed: {ex.Message}"); }
        }

        private static void Resumed(string how)
        {
            long from;
            int count;
            string went;
            lock (Gate)
            {
                if (_caught == null) return;
                count = _caught.Count;
                long now = Stopwatch.GetTimestamp();
                from = SuspendCatchRules.InputCountsFrom(_noticeTicks, now, Stopwatch.Frequency);
                long stood = _stoodStillTicks != 0 ? _stoodStillTicks : SuspendCatchRules.StoodStill(_lookTicks, now, Stopwatch.Frequency) ? _lookTicks : 0;
                went = $"{Seconds(_noticeTicks, now)} after it began; Scarlett {(stood != 0 ? $"ran on for about {Seconds(_noticeTicks, stood)} of it" : "ran all along")}; "
                    + (_windowsTicks != 0 ? "Windows called that it suspends" : "Windows never called that it suspends");
                _screenOffTicks = 0; // over: Keep has the games next, and a blink no longer lets them go
            }
            DebugLogger.Log($"[Sleep] awake again after a sleep Windows started ({how}), {went}; {count} game(s) suspended for it");
            _ui?.TryEnqueue(() => Keep(from));
        }

        /// <summary>
        /// The caught games join Quick Resume. Each stays in _caught until it is listed, so one that isn't yet is let go when
        /// Scarlett closes (<see cref="Stop"/>). The pictures, which take a while, come once all are. UI thread.
        /// </summary>
        private static async void Keep(long from)
        {
            try
            {
                List<(SuspendedGame Entry, bool InFront)> caught;
                lock (Gate)
                {
                    if (_caught == null) return; // a second notice of the same wake
                    caught = _caught.ToList();
                }
                foreach (var (entry, _) in caught)
                {
                    try { QuickResume.KeepAfterWindowsSleep(entry); }
                    catch (Exception ex)
                    {
                        DebugLogger.Log($"[Sleep] {entry.Name} couldn't be kept in Quick Resume: {ex.Message}");
                        if (!QuickResume.IsSuspended(entry.Key)) QuickResume.LetGoAfterWindowsSleep(entry);
                    }
                }
                lock (Gate)
                {
                    // Another sleep may have caught more meanwhile.
                    _caught?.RemoveAll(c => caught.Any(kept => ReferenceEquals(kept.Entry, c.Entry)));
                    if (_caught?.Count == 0) _caught = null;
                }
                // The note goes once the list is on the drive, off this thread.
                _ = Task.Run(() =>
                {
                    SafeFile.Flush();
                    lock (Gate) if (_caught == null) _note?.Delete();
                });
                foreach (var (entry, inFront) in caught)
                {
                    try { await QuickResume.AddPicturesAsync(entry, inFront); }
                    catch (Exception ex) { DebugLogger.Log($"[Sleep] no still or clip of {entry.Name}: {ex.Message}"); }
                }
                string? front = caught.FirstOrDefault(c => c.InFront).Entry?.Key;
                SleepCoordinator.WaitForInput(front != null && QuickResume.IsSuspended(front) ? front : null, from);
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] keeping the games of a sleep Windows started failed: {ex.Message}"); }
        }

        /// <summary>
        /// The press that woke an S3 PC isn't always seen as input (its power button, the lid), so Windows' word for it counts
        /// as some. Also after a sleep of Scarlett's own.
        /// </summary>
        private static void PersonWoke()
        {
            if (SuspendCatchRules.WokenByPerson(PowerActions.Way)) _ui?.TryEnqueue(UserActivity.Note);
        }

        private delegate uint DEVICE_NOTIFY_CALLBACK_ROUTINE(IntPtr context, uint type, IntPtr setting);

        [StructLayout(LayoutKind.Sequential)]
        private struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
        {
            public IntPtr Callback;
            public IntPtr Context;
        }

        [DllImport("powrprof.dll")] private static extern uint PowerRegisterSuspendResumeNotification(uint flags, ref DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS recipient, out IntPtr registration);
        [DllImport("powrprof.dll")] private static extern uint PowerUnregisterSuspendResumeNotification(IntPtr registration);
    }
}
