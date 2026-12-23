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
    /// Start, its own timer), on a PC with Enhanced sleep whose power button stays with Windows. Windows calls just before it
    /// suspends and can't be held up: about two seconds on S3, a moment on Modern Standby. So the games to freeze are worked
    /// out beforehand, while they run, and the call only freezes them. No sleep screen, no download mode, best effort: a
    /// game that isn't caught sleeps as it always did. After waking, the game in front comes back as after Scarlett's own
    /// sleep (<see cref="SleepCoordinator.WaitForInput"/>).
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

        // One caught sleep, from Windows' notice to the resume; under Gate.
        private static readonly object Gate = new();
        private static List<(SuspendedGame Entry, bool InFront)>? _caught;
        private static long _noticeTicks;

        /// <param name="leaveAlone">Nothing is caught while this says so (UI thread).</param>
        public static void Start(DispatcherQueue ui, Func<bool> leaveAlone)
        {
            if (_ui != null) return;
            _ui = ui;
            _leaveAlone = leaveAlone;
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
            Unregister();
            List<(SuspendedGame Entry, bool InFront)>? caught;
            lock (Gate) (caught, _caught) = (_caught, null);
            if (caught != null) foreach (var (entry, _) in caught) QuickResume.LetGoAfterWindowsSleep(entry);
        }

        private static void Unregister()
        {
            var registration = Interlocked.Exchange(ref _registration, IntPtr.Zero);
            if (registration != IntPtr.Zero) PowerUnregisterSuspendResumeNotification(registration);
        }

        private static bool Wanted => SuspendCatchRules.Catches(SleepGate.Enabled, PowerButtonService.CanOwnButton,
            SettingsStore.Data.AutoSuspendOnSwitch, SleepCoordinator.Active);

        private static void Nothing()
        {
            Volatile.Write(ref _preparedFor, null);
            Volatile.Write(ref _targets, Array.Empty<QuickResume.SleepTarget>());
        }

        /// <summary>Match the settings, the device choice and the channel. Any thread.</summary>
        private static void Apply() => _ui?.TryEnqueue(() =>
        {
            if (!SleepGate.Enabled || PowerButtonService.CanOwnButton || !SettingsStore.Data.AutoSuspendOnSwitch)
            {
                Unregister();
                _timer?.Stop();
                Nothing();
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
                if (!Wanted || _leaveAlone()) { Nothing(); return; }
                var running = PowerService.RunningGameProcesses().Where(g => !g.Game.IsApp).ToArray();
                if (running.Length == 0) { Nothing(); return; }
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
                        Volatile.Write(ref _targets, running.Select(g => QuickResume.PrepareForSleep(g.Game, g.Pids, g.Game.Key == front))
                            .OfType<QuickResume.SleepTarget>().OrderByDescending(t => t.InFront).ToArray());
                        // Switched off meanwhile (Nothing): what was worked out doesn't count any more.
                        if (Volatile.Read(ref _preparedFor) == null) Volatile.Write(ref _targets, Array.Empty<QuickResume.SleepTarget>());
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
                    case 0x0004: GoingDown(); break;           // PBT_APMSUSPEND
                    case 0x0012: Resumed(); break;             // PBT_APMRESUMEAUTOMATIC: every wake
                    case 0x0007: Resumed(); PersonWoke(); break; // PBT_APMRESUMESUSPEND: after it, when a person woke the PC
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] Windows' sleep notice {type} wasn't handled: {ex.Message}"); }
            return 0;
        }

        private static void GoingDown()
        {
            long notice = Stopwatch.GetTimestamp();
            // Whether to catch at all was settled with the targets: there are none otherwise. Only a sleep of Scarlett's own may
            // have begun since, and it has suspended the games already.
            if (SleepCoordinator.Active) return;
            var targets = Volatile.Read(ref _targets);
            var caught = new List<(SuspendedGame, bool)>();
            lock (Gate)
            {
                // Frozen first and written down after: every line of the log costs time there may not be.
                foreach (var target in targets)
                    if (QuickResume.FreezeForWindowsSleep(target) is { } entry) caught.Add((entry, target.InFront));
                if (_caught != null) _caught.AddRange(caught); // a second notice without a resume between
                else (_caught, _noticeTicks) = (caught, notice);
            }
            var took = Stopwatch.GetElapsedTime(notice);
            DebugLogger.Log($"[Sleep] Windows is going to sleep: suspended {caught.Count} of {targets.Length} game(s) in {took.TotalMilliseconds:0.0} ms");
            _ui?.TryEnqueue(CheckNeverSlept);
        }

        /// <summary>
        /// Windows says when it is back, also from a sleep that failed. If that notice never comes, the games must not stay
        /// frozen on a PC that runs: after a while of the UI thread running, it counts as over.
        /// </summary>
        private static async void CheckNeverSlept()
        {
            try
            {
                long notice;
                lock (Gate) notice = _noticeTicks;
                // Counted in looks, not by the clock, which goes on while the PC sleeps.
                for (int i = 0; i < 10; i++)
                {
                    await Task.Delay(1000);
                    lock (Gate) if (_caught == null || _noticeTicks != notice) return;
                }
                DebugLogger.Log("[Sleep] Windows never said it is back; going on as after a wake");
                Resumed();
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] looking after a sleep Windows started failed: {ex.Message}"); }
        }

        private static void Resumed()
        {
            List<(SuspendedGame Entry, bool InFront)>? caught;
            long from;
            lock (Gate)
            {
                caught = _caught;
                _caught = null;
                from = SuspendCatchRules.InputCountsFrom(_noticeTicks, Stopwatch.GetTimestamp(), Stopwatch.Frequency);
            }
            if (caught == null) return;
            DebugLogger.Log($"[Sleep] awake again after a sleep Windows started; {caught.Count} game(s) suspended for it");
            _ui?.TryEnqueue(async () =>
            {
                string? front = null;
                foreach (var (entry, inFront) in caught)
                {
                    try
                    {
                        await QuickResume.KeepAfterWindowsSleepAsync(entry, inFront);
                        if (inFront) front = entry.Key;
                    }
                    catch (Exception ex) { DebugLogger.Log($"[Sleep] {entry.Name} couldn't be kept in Quick Resume: {ex.Message}"); }
                }
                try { SleepCoordinator.WaitForInput(front, from); }
                catch (Exception ex) { DebugLogger.Log($"[Sleep] waiting for input after a sleep Windows started failed: {ex.Message}"); }
            });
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
