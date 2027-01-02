using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// Enhanced sleep's Hibernate setting (experimental). Modern Standby keeps the device instant-on but draws from the
    /// battery the whole time; hibernate draws nothing and takes several seconds to come back.
    /// Scarlett can't run during standby (Windows freezes it), so it decides ahead of every sleep
    /// (<see cref="HibernatePlanner"/>) and leaves the rest to Windows: sleep always begins as standby, and the plan's
    /// timeout is written as the power plans' "hibernate after" (<see cref="HibernateTimeoutPlans"/>), which Windows
    /// honours from standby. Standard is a short fixed timeout; Adaptive is Scarlett's own adaptive hibernate, which
    /// learns from every sleep it sees: how long the device was away and what standby cost
    /// (<see cref="SleepHistoryFile"/>), so the timeout follows this device's real drain and the player's habits.
    /// The timeout is kept current while Scarlett runs (battery level and time of day change it), so sleeps that
    /// don't go through Scarlett's flow get one too. A sleep Scarlett starts gets its own, possibly shorter, timeout
    /// right before it (<see cref="PrepareAsync"/>), plugged in too when it began on battery, and keeps it after the
    /// flow is over (<see cref="FlowOver"/>) until someone uses the device (<see cref="UserBack"/>): a wake nobody
    /// asked for (the charger plugged in, Windows waking by itself) is followed by Windows sleeping again by itself,
    /// and that sleep hibernates like the one before it. The plans' own values come back when Scarlett closes or the
    /// setting is switched off. Sleeps are remembered whatever the setting (wherever the PC can hibernate), so
    /// Adaptive knows the habits and the drain from the moment it is chosen. Every entry point is safe from any
    /// thread; the work runs on pool threads.
    /// </summary>
    internal static class Hibernation
    {
        private static readonly TimeSpan Beat = TimeSpan.FromMinutes(1);
        /// <summary>The plans are looked at again this often even when the timeout hasn't changed (a new plan, another tool).</summary>
        private static readonly TimeSpan Recheck = TimeSpan.FromMinutes(15);
        /// <summary>Shorter screen-off stretches aren't worth remembering.</summary>
        private const double ShortestRecordMinutes = 1;

        private static readonly object Gate = new();
        private static string? _stateFolder;
        private static HibernateTimeoutPlans? _plans;
        private static SleepHistoryFile? _historyFile;
        private static HibernateWatch? _watch;
        private static readonly TaskCompletionSource StartCheck = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private static List<SleepRecord> _history = new();
        private static Timer? _timer;
        private static bool _shutDown;
        /// <summary>What the power plans hold from Scarlett: the on-battery timeout and, when set, the plugged-in one. Null: nothing known.</summary>
        private static HibernateTimes? _applied;
        private static long _appliedAt;
        /// <summary>A sleep Scarlett started, whose own timeout is in force.</summary>
        private static readonly OwnSleepTimeout Own = new();
        /// <summary>The last plan. Written under Gate; read without it, as Gate is held while the power plans are written.</summary>
        private static volatile LastPlan? _plan;
        private sealed record LastPlan(HibernatePlan Plan);

        // The sleep under way, written on the screen notice's own thread (Scarlett is frozen milliseconds later).
        private static long _offUtcTicks;
        private static int _beatsSinceOff;
        private static Battery? _battery, _batteryAtOff;
        private static HibernateTimes? _appliedAtOff;
        // The beat's only.
        private static readonly HibernateOverdue Overdue = new();
        /// <summary>The watch file says that the device is overdue to hibernate. Set under Gate.</summary>
        private static volatile bool _overdueNoted;
        /// <summary>Windows' number for this run of Windows; null when it can't be read. Read once, in Init.</summary>
        private static long? _boot;

        private sealed record Battery(bool OnBattery, double? Percent);

        /// <summary>Whether this PC can hibernate at all. False: the setting is shown, blocked, with the reason.</summary>
        public static bool Available { get; private set; }

        /// <summary>The setting as saved: off, standard, timed or adaptive (<see cref="HibernatePlanner"/>).</summary>
        public static string Mode => HibernatePlanner.ModeFor(SettingsStore.Data.Hibernate);

        /// <summary>In use: Enhanced sleep is running, the PC can hibernate and the setting isn't off.</summary>
        public static bool Enabled => Available && PowerButtonService.Enabled && Mode != HibernatePlanner.Off;

        /// <summary>The power plans have, or are to have, a timeout of Scarlett's: the setting, or a sleep the tile asked for.</summary>
        private static bool InUse => Enabled || Own.Once;

        /// <summary>Adaptive: the standby time a sleep started now would get, in minutes; null otherwise, or before anything is planned.</summary>
        public static int? AdaptiveMinutesNow
        {
            get { return Enabled && Mode == HibernatePlanner.Adaptive && _plan is { } last ? last.Plan.OwnSleepSeconds / 60 : null; }
        }

        /// <summary>
        /// A sleep started now hibernates after this many minutes or fewer, when that is soon enough to say so
        /// (<see cref="HibernatePlanner.SoonMinutes"/>); null otherwise. From the last plan, at most a minute old: the
        /// sleep screen's thread never waits here for one being written.
        /// </summary>
        public static int? SoonMinutes
        {
            get
            {
                bool onBattery = _battery?.OnBattery ?? false;
                if (Own.Once) return HibernatePlanner.SoonMinutes(HibernatePlanner.Once, onBattery);
                return Enabled && _plan is { } last ? HibernatePlanner.SoonMinutes(last.Plan, onBattery) : null;
            }
        }

        /// <summary>
        /// Whether the player still has to be told that hibernating failed (the device couldn't come back, or got stuck) and
        /// that Hibernate is off now. Waits for the check at start.
        /// </summary>
        public static async Task<bool> FailureToTellAsync()
        {
            if (_stateFolder == null) return false;
            await StartCheck.Task;
            return _watch?.FailureToTell == true;
        }

        /// <summary>
        /// The player has seen it. Returns the setting it happened with, to offer turning it on again, and whether the device
        /// got stuck hibernating rather than coming back from it.
        /// </summary>
        public static (string Mode, bool Stuck) FailureTold()
        {
            var told = (HibernatePlanner.ModeFor(_watch?.FailedMode), _watch?.FailedStuck == true);
            _watch?.Told();
            return told;
        }

        /// <summary>
        /// The last run ended in a hibernate the device got stuck in or didn't come back from: Hibernate goes off, since the
        /// next one is likely to end the same way. Before the first plan, so nothing of the old setting reaches the power plans again.
        /// </summary>
        private static void CheckLastResume()
        {
            try
            {
                if (_watch is not { } watch) return;
                bool failed = watch.FoundFailure(QueryEventLog, Mode, _boot);
                if (watch.StuckVerdict is { } verdict)
                    DebugLogger.Log($"[Sleep] hibernate: the device was overdue to hibernate as the last run ended; {(failed ? "it got stuck" : "not called stuck")}: {verdict}");
                if (!failed) return;
                DebugLogger.Log($"[Sleep] hibernate: {(watch.FailedStuck ? "the device got stuck in the last hibernate" : "Windows couldn't resume from the last hibernate (Kernel-Boot 16)")}; setting {Mode} → off");
                SettingsStore.Data.HibernateAskFirst = true;
                SettingsStore.Data.HibernateGotStuck = watch.FailedStuck;
                SettingsStore.Data.Hibernate = HibernatePlanner.Off;
                SettingsStore.Save();
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] hibernate: checking the last resume failed: {ex.Message}"); }
            finally { StartCheck.TrySetResult(); }
        }

        public static void Init()
        {
            if (_stateFolder != null) return;
            try { _stateFolder = Windows.Storage.ApplicationData.Current.LocalFolder.Path; }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Sleep] hibernate: not available: {ex.Message}");
                return;
            }
            _plans = new HibernateTimeoutPlans(
                new WindowsPowerPlans(HibernateTimeoutPlans.SleepSubgroup, HibernateTimeoutPlans.HibernateTimeout),
                new PlanMarkerFile(Path.Combine(_stateFolder, HibernateTimeoutPlans.MarkerFileName)));
            _historyFile = new SleepHistoryFile(Path.Combine(_stateFolder, SleepHistoryFile.FileName));
            _watch = new HibernateWatch(Path.Combine(_stateFolder, HibernateWatch.FileName));
            _boot = ReadBootNumber();
            Available = PowerActions.CanHibernate;
            SettingsStore.Changed += Apply;
            UserActivity.Input += CheckHeld;
            Task.Run(() =>
            {
                bool cutShort = _watch?.UnderWay == true;
                CheckLastResume();
                // Beside the plans, which don't wait for it.
                if (cutShort) Task.Run(() => LogWindowsRecords("the last run ended without closing"));
                lock (Gate) _history = _historyFile.Load();
                DebugLogger.Log($"[Sleep] hibernate: {(Available ? "available" : "this PC can't hibernate (switched off in Windows)")}, "
                    + $"setting {Mode}, {_history.Count} sleep(s) remembered");
                LogCriticalBattery();
                Refresh("start");
                // The beat keeps the timeout current and tells a dark screen from a sleeping device (see OnWake).
                if (Available) _timer = new Timer(_ => OnBeat(), null, Beat, Beat);
            });
        }

        /// <summary>The setting (or Enhanced sleep) changed.</summary>
        public static void Apply()
        {
            if (_stateFolder == null) return;
            Task.Run(() => Refresh("setting"));
        }

        /// <summary>
        /// Scarlett is about to put the device to sleep (the sleep flow): plan it with the battery as it is now and get
        /// that sleep's own timeout into the plans. The caller waits for this, briefly, before it asks Windows to
        /// sleep, and calls <see cref="FlowOver"/> when the flow is over, whether or not the device slept. A sleep
        /// still held from before is replaced by this one.
        /// </summary>
        /// <param name="once">Hibernate after this sleep whatever the setting says (the Hibernate tile).</param>
        public static Task<HibernatePlan?> PrepareAsync(bool once = false)
        {
            Own.Begin(once && Available);
            return Task.Run(() => Refresh("sleep"));
        }

        /// <summary>
        /// The sleep flow is over. <paramref name="sleptAt"/>: when the device went to sleep (Stopwatch timestamp), or 0
        /// when it never did (download mode left, the screen never turned off). A sleep that never happened gives its
        /// timeout back at once; after a real one it stays until someone uses the device (<see cref="UserBack"/>),
        /// which may already have happened (the press that woke it). Safe to call more than once.
        /// </summary>
        public static void FlowOver(long sleptAt)
        {
            if (_stateFolder == null) return;
            // A screen-on notice that never came: the sleep is remembered all the same.
            OnWake();
            switch (Own.FlowOver(sleptAt, () => InUse, UserActivity.InputSince))
            {
                case OwnSleepTimeout.Over.NeverSlept:
                    Task.Run(() => Refresh("awake"));
                    break;
                case OwnSleepTimeout.Over.UserBack:
                    UserBack();
                    break;
                case OwnSleepTimeout.Over.Held:
                    DebugLogger.Log("[Sleep] hibernate: woke without anyone using the device; the sleep's own timeout stays in the plans");
                    break;
            }
        }

        /// <summary>
        /// Someone is using the device again: a sleep Scarlett started, held since the flow ended, gave its timeout
        /// back to the everyday one, which goes into the plans. Any thread.
        /// </summary>
        private static void UserBack()
        {
            DebugLogger.Log("[Sleep] hibernate: the device is in use again; the sleep's own timeout leaves the plans");
            if (_stateFolder != null) Task.Run(() => Refresh("awake"));
        }

        /// <summary>A held sleep ends with the first input after the device went to sleep (UserActivity's input, the beat, a wake).</summary>
        private static void CheckHeld()
        {
            if (Own.CheckHeld(UserActivity.InputSince)) UserBack();
        }

        /// <summary>The screen turned off or on (OverlayService's power notifications, the notice's own thread).</summary>
        public static void OnDisplay(bool on)
        {
            if (_stateFolder == null || !Available) return;
            if (!on) MarkOff();
            // On without an off before it (the screen coming back from dimmed while a sleep begins) says nothing.
            else if (Interlocked.Read(ref _offUtcTicks) != 0) OnWake();
        }

        /// <summary>
        /// The device is back (screen on), or the sleep flow is over: a sleep that was under way is remembered. The
        /// timeout of a sleep Scarlett started stays (<see cref="FlowOver"/>, <see cref="UserBack"/>); a held one ends
        /// here when the device was used since. Does nothing otherwise.
        /// </summary>
        private static void OnWake()
        {
            if (_stateFolder == null) return;
            CheckHeld();
            long offTicks = Interlocked.Exchange(ref _offUtcTicks, 0);
            if (offTicks == 0) return;
            var offUtc = new DateTime(offTicks, DateTimeKind.Utc);
            var wokeUtc = DateTime.UtcNow;
            int beats = Interlocked.Exchange(ref _beatsSinceOff, 0);
            var before = _batteryAtOff;
            var applied = _appliedAtOff;
            if (_overdueNoted) Task.Run(() => ForgetOverdue("the screen is on"));
            Task.Run(() => Remember(offUtc, wokeUtc, beats, before, applied));
        }

        /// <summary>Scarlett is closing: Windows' own hibernate timeouts come back.</summary>
        public static void ShutDown()
        {
            if (_stateFolder == null) return;
            UserActivity.Input -= CheckHeld;
            lock (Gate)
            {
                _shutDown = true;
                _timer?.Dispose();
                _timer = null;
                try { if (_plans?.HasMarker == true) _plans.Restore("Scarlett is closing"); }
                catch (Exception ex) { DebugLogger.Log($"[Sleep] hibernate: restoring the hibernate timeout failed: {ex.Message}"); }
                _applied = null;
                // Only once the check at start is through: until then the file is the last run's.
                if (StartCheck.Task.IsCompleted) _watch?.End();
            }
        }

        private static void MarkOff()
        {
            // Only the first off of a sleep counts; all of it is cheap enough for the notice's thread. Not only while
            // the setting is in use: what Adaptive learns from is gathered before anyone chooses it.
            if (!Available) return;
            if (Interlocked.CompareExchange(ref _offUtcTicks, DateTime.UtcNow.Ticks, 0) != 0) return;
            Interlocked.Exchange(ref _beatsSinceOff, 0);
            _batteryAtOff = _battery;
            _appliedAtOff = Volatile.Read(ref _applied);
        }

        private static void OnBeat()
        {
            if (Interlocked.Read(ref _offUtcTicks) != 0) Interlocked.Increment(ref _beatsSinceOff);
            try
            {
                CheckHeld();
                Refresh(null);
                LookForOverdue();
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] hibernate: {ex.Message}"); }
        }

        /// <summary>
        /// Whether Windows should have hibernated the device by now and it runs on (<see cref="HibernateOverdue"/>). Only
        /// logged and noted for the next start (<see cref="StuckHibernate"/>), onto the drive, and nothing is started for it:
        /// Windows may be in the middle of hibernating.
        /// </summary>
        private static void LookForOverdue()
        {
            long offTicks = Interlocked.Read(ref _offUtcTicks);
            if (offTicks == 0)
            {
                ForgetOverdue("the screen is on");
                return;
            }
            var battery = _battery;
            int? timeout = _appliedAtOff is { } applied ? battery?.OnBattery == true ? applied.Dc : applied.Ac : null;
            var look = Overdue.Look(new DateTime(offTicks, DateTimeKind.Utc), DateTime.UtcNow, timeout, Own.InForce);
            if (_overdueNoted)
            {
                // Someone using it: the notice that the screen is on may have been missed.
                if (!Overdue.RunsOn) ForgetOverdue("the device slept after all");
                else if (UserActivity.InputSince(Stopwatch.GetTimestamp() - (long)(Beat.TotalSeconds * 2 * Stopwatch.Frequency))) ForgetOverdue("the device is in use");
            }
            if (look is not var (due, running)) return;
            uint? asked = IdleSleep.ExecutionState();
            string asks = asked is not uint state ? "whether anything asks Windows to stay awake can't be read"
                : (state & 0x3) == 0 ? "nothing asks Windows to stay awake"
                : $"something asks Windows to keep the {((state & 0x2) != 0 ? "screen" : "device")} on";
            DebugLogger.LogToDisk($"[Sleep] hibernate: Windows should have hibernated the device at {due:yyyy-MM-dd HH:mm:ss}Z, and it has been running on for "
                + $"{running.TotalMinutes:0} min; {asks}; {(battery?.OnBattery == true ? "on battery" : "plugged in")}, {Percent(battery?.Percent)}");

            // Noted only when nothing else explains it: nothing keeps the device awake, the charger didn't come or go (which
            // may start Windows' time afresh), and nobody has used it since.
            if (_overdueNoted || running < StuckHibernate.NotedAfter || asked is not uint keeps || (keeps & 0x3) != 0
                || battery == null || battery.OnBattery != _batteryAtOff?.OnBattery
                || UserActivity.InputSince(Stopwatch.GetTimestamp() - (long)(running.TotalSeconds * Stopwatch.Frequency))) return;
            lock (Gate)
            {
                // The screen came on meanwhile, or Scarlett is closing.
                if (_shutDown || Interlocked.Read(ref _offUtcTicks) != offTicks) return;
                _watch?.NoteOverdue(new OverdueNote(_boot, battery.Percent));
                _overdueNoted = true;
            }
            DebugLogger.LogToDisk("[Sleep] hibernate: noted for the next start, in case the device doesn't get further");
        }

        /// <summary>An overdue hibernate came to a good end: the next start has nothing to look for.</summary>
        private static void ForgetOverdue(string why)
        {
            lock (Gate)
            {
                if (!_overdueNoted) return;
                _overdueNoted = false;
                if (_watch?.ForgetOverdue() != true) return;
            }
            DebugLogger.Log($"[Sleep] hibernate: {why}; no longer noted as overdue");
        }

        /// <summary>Windows counts its starts here; it is the number its own record of a start calls the last one by (Kernel-Boot 20).</summary>
        private static long? ReadBootNumber()
        {
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters");
                return key?.GetValue("BootId") is int boot ? (uint)boot : null;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Sleep] hibernate: Windows' number for this start can't be read: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// What Windows does at a nearly empty battery, into the log (<see cref="CriticalBattery"/>): at start, and for a problem
        /// report about power. Nothing on a PC without a battery.
        /// </summary>
        private static void LogCriticalBattery()
        {
            try
            {
                if (!SleepGate.HasBattery) return;
                string? values = CriticalBattery.Describe(new WindowsPowerPlans(CriticalBattery.Subgroup, CriticalBattery.Action),
                    new WindowsPowerPlans(CriticalBattery.Subgroup, CriticalBattery.Level));
                DebugLogger.Log($"[Power] at a nearly empty battery Windows itself does this: {values ?? "can't be read"}");
            }
            catch (Exception ex) { DebugLogger.Log($"[Power] what Windows does at a nearly empty battery can't be read: {ex.Message}"); }
        }

        /// <summary>
        /// Windows' own record of the last sleeps into the log (<see cref="WindowsSleepRecords"/>): after a run that didn't get
        /// to close, and for a problem report about power. Takes a moment; not on the UI thread.
        /// </summary>
        internal static void LogWindowsRecords(string why)
        {
            LogCriticalBattery();
            try
            {
                if (WindowsSleepRecords.Lines(QueryEventLog) is not { } lines)
                {
                    DebugLogger.Log($"[WindowsLog] {why}; Windows' record of its sleeps can't be read");
                    return;
                }
                DebugLogger.Log($"[WindowsLog] {why}; Windows' record of the last sleeps and starts ({lines.Count}), now {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z:");
                foreach (var line in lines) DebugLogger.Log($"[WindowsLog] {line}");
            }
            catch (Exception ex) { DebugLogger.Log($"[WindowsLog] reading Windows' record of its sleeps failed: {ex.Message}"); }
        }

        /// <summary>
        /// Plan for a sleep starting now and make the power plans match: the timeout written when it changed (or isn't in
        /// the active plan any more, or the recheck is due), the originals put back when the setting is off. During a sleep
        /// Scarlett started, and after it until someone uses the device, the plans hold that sleep's own timeout.
        /// <paramref name="why"/> null: the beat, which only logs a change. Returns the plan, null when off.
        /// </summary>
        private static HibernatePlan? Refresh(string? why)
        {
            if (_plans == null) return null;
            var battery = ReadBattery();
            _battery = battery;
            lock (Gate)
            {
                // A change of setting can come before the check at start is through; that check plans when it is.
                if (_shutDown || !StartCheck.Task.IsCompleted) return null;
                if (!InUse)
                {
                    // Nothing of a sleep Scarlett started is kept either.
                    Own.Clear();
                    _plan = null;
                    if (_plans.HasMarker)
                    {
                        _plans.Restore("Hibernate is off");
                        DebugLogger.Log("[Sleep] hibernate: off; Windows' hibernate timeouts are back");
                    }
                    _applied = null;
                    _watch?.End();
                    return null;
                }
                var (leaveAlone, p, look) = Own.Look(why, battery.OnBattery, () => Own.Once ? HibernatePlanner.Once :
                    HibernatePlanner.Plan(Mode, DateTime.Now, battery.OnBattery, battery.Percent, _history, SettingsStore.Data.HibernateBudget, SettingsStore.Data.HibernateAfter));
                if (leaveAlone) return _plan?.Plan;
                if (look is not { } want) return null;
                bool changed = want != _applied;
                bool due = Stopwatch.GetElapsedTime(_appliedAt) > Recheck;
                // The power button's guard puts Windows' own times back when the daemon alone was ended.
                bool gone = !changed && !_plans.InPlace((uint)want.Dc, (uint?)want.Ac);
                if (gone) DebugLogger.Log("[Sleep] hibernate: the active plan no longer has Scarlett's hibernate timeout; writing it again");
                if (changed || gone || due || why == "sleep")
                {
                    _watch?.Begin();
                    bool ok = _plans.Set((uint)want.Dc, want.Ac is int ac ? (uint)ac : null);
                    _appliedAt = Stopwatch.GetTimestamp();
                    if (ok) Volatile.Write(ref _applied, want);
                    else if (changed) DebugLogger.Log("[Sleep] hibernate: the hibernate timeout couldn't be written to the active plan");
                }
                if (changed || why == "sleep")
                    DebugLogger.Log($"[Sleep] hibernate ({why ?? "update"}): {p.Reason}; in the plans now: {Duration(want.Dc)} on battery, "
                        + $"{(want.Ac is int a ? Duration(a) : "Windows' own")} plugged in; {(battery.OnBattery ? "on battery" : "plugged in")}, {Percent(battery.Percent)}");
                _plan = new LastPlan(p);
                return p;
            }
        }

        /// <summary>Windows is about to be asked to hibernate directly: a failure is noticed at the next start.</summary>
        public static void DirectBegins()
        {
            lock (Gate) { if (!_shutDown && StartCheck.Task.IsCompleted) _watch?.Begin(); }
        }

        /// <summary>The PC is back from it, or Windows refused.</summary>
        public static void DirectOver(bool cameBack)
        {
            if (cameBack) HibernateWorked();
            lock (Gate) { if (!InUse && StartCheck.Task.IsCompleted) _watch?.End(); }
        }

        /// <summary>The device came back from a hibernate: the tile needn't ask any more.</summary>
        private static void HibernateWorked()
        {
            if (!SettingsStore.Data.HibernateAskFirst) return;
            SettingsStore.Data.HibernateAskFirst = SettingsStore.Data.HibernateGotStuck = false;
            SettingsStore.Save();
        }

        /// <summary>A sleep ended: work out what it was, remember it, and plan the next one.</summary>
        private static void Remember(DateTime offUtc, DateTime wokeUtc, int beats, Battery? before, HibernateTimes? applied)
        {
            try
            {
                double minutes = (wokeUtc - offUtc).TotalMinutes;
                if (minutes < ShortestRecordMinutes) return;
                if (SleepEvidence.WasAwake(beats, minutes))
                {
                    DebugLogger.Log($"[Sleep] hibernate: the screen was off for {minutes:0} min but the device stayed awake; not counted as a sleep");
                    return;
                }
                var after = ReadBattery();
                _battery = after;
                bool onBattery = before?.OnBattery ?? false;
                bool? logged = SleepEvidence.Hibernated(QueryHibernateEvents(offUtc));
                var record = SleepEvidence.Record(offUtc.ToLocalTime(), minutes, onBattery, before?.Percent, after.OnBattery, after.Percent, applied, logged);
                int timeoutSeconds = record.TimeoutSeconds;
                bool expected = SleepEvidence.TimeoutPassed(timeoutSeconds, minutes), hibernated = record.Hibernated;
                if (logged == true) HibernateWorked();
                double? drain;
                lock (Gate)
                {
                    _history.Add(record);
                    if (_history.Count > SleepHistoryFile.Keep) _history.RemoveRange(0, _history.Count - SleepHistoryFile.Keep);
                    _historyFile?.Save(_history);
                    drain = HibernatePlanner.DrainPerHour(_history);
                }
                string how = hibernated ? $"hibernated{(logged == null ? " (assumed from the time)" : "")}"
                    : expected ? "stayed in standby although the hibernate timeout had passed"
                    : "standby";
                DebugLogger.Log($"[Sleep] hibernate: asleep {minutes:0} min, {how}; battery {Percent(before?.Percent)} → {Percent(after.Percent)}"
                    + $" ({(onBattery ? "on battery" : "plugged in")} → {(after.OnBattery ? "on battery" : "plugged in")}), timeout {(timeoutSeconds > 0 ? Duration(timeoutSeconds) : "none")};"
                    + $" standby drain so far: {(drain is double d ? $"{d:0.0}%/h" : "not enough data")}");
                Refresh("wake");
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] hibernate: remembering the sleep failed: {ex.Message}"); }
        }

        /// <summary>Windows' own record of hibernating since <paramref name="sinceUtc"/> (the System event log), or null when it can't be read.</summary>
        private static string? QueryHibernateEvents(DateTime sinceUtc) => QueryEventLog(SleepEvidence.HibernateQueryArguments(sinceUtc.AddSeconds(-5)));

        /// <summary>Events from Windows' event log as XML (wevtutil with these arguments), or null when they can't be read.</summary>
        internal static string? QueryEventLog(string arguments)
        {
            try
            {
                var start = new ProcessStartInfo("wevtutil.exe", arguments)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                };
                using var process = Process.Start(start);
                if (process == null) return null;
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(5000))
                {
                    try { process.Kill(); } catch { }
                    return null;
                }
                return process.ExitCode == 0 && output.Wait(2000) ? output.Result : null;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Sleep] the event log couldn't be read: {ex.Message}");
                return null;
            }
        }

        private static string Percent(double? percent) => percent is double p ? $"{p:0.#}%" : "?%";

        private static string Duration(int seconds) => seconds < 120 ? $"{seconds} s" : $"{seconds / 60} min";

        // ── The battery ───────────────────────────────────────────────────

        /// <summary>On battery or not, and the charge: from the battery's own capacity figures where it gives them (finer than whole percents).</summary>
        private static Battery ReadBattery()
        {
            bool onBattery = false;
            double? percent = null;
            try
            {
                if (GetSystemPowerStatus(out var status))
                {
                    onBattery = status.ACLineStatus == 0;
                    if (status.BatteryLifePercent <= 100) percent = status.BatteryLifePercent;
                }
            }
            catch { }
            try
            {
                var report = Windows.Devices.Power.Battery.AggregateBattery.GetReport();
                if (report.RemainingCapacityInMilliwattHours is int left && report.FullChargeCapacityInMilliwattHours is int full && full > 0)
                    percent = Math.Clamp(100.0 * left / full, 0, 100);
            }
            catch { }
            return new Battery(onBattery, percent);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
            public uint BatteryLifeTime, BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
    }
}
