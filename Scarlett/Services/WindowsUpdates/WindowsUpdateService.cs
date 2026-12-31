using Microsoft.Win32;
using Scarlett.Models;
using Scarlett.Services.Downloads;
using Scarlett.Services.Drivers;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.WindowsUpdates
{
    /// <summary>A Windows update's install as its row shows it: the step, how much of it is done, and how it ended.</summary>
    internal sealed record WindowsUpdateInstall(InstallStep Step, double? Fraction = null, WindowsUpdateResult? Result = null);

    /// <summary>An install ended: each update's result, how many were held back and why, and whether a restart finishes it.</summary>
    internal sealed record WindowsUpdateOutcome(IReadOnlyList<(string Title, WindowsUpdateResult Result)> Results, int Held, WindowsUpdateBlock HeldFor, bool RestartNeeded);

    /// <summary>An update a restart finished, or didn't.</summary>
    internal sealed record WindowsUpdateAfterRestart(string Title, bool Updated);

    /// <summary>
    /// Settings → Updates and about → Windows updates, on every Windows PC (design agreed with the user 2026-12-29,
    /// on both channels): once a day Windows Update is asked for software updates, without admin rights. Normal ones are
    /// announced once; one or all of them are installed when chosen, in the background with one admin prompt
    /// (<see cref="WindowsUpdateScripts"/>), never during a game, only on the charger at 30% or more. Drivers stay on their
    /// own page, and the two never install at the same time. Windows' settings are only read. Scarlett never restarts by
    /// itself: <see cref="RestartPending"/> is what the question on Home and the power menu go by (WindowsRestart.cs).
    /// </summary>
    internal static partial class WindowsUpdateService
    {
        internal enum State { NotChecked, Checking, UpToDate, Available, Failed }

        internal const string SettingsPage = "ms-settings:windowsupdate";
        private const string PolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        private const string PauseKey = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";

        private static readonly TimeSpan Interval = TimeSpan.FromDays(1);
        // Windows Update didn't answer: sooner than a day, not every hour.
        private static readonly TimeSpan RetryInterval = TimeSpan.FromHours(4);
        private static DateTime _retryAt = DateTime.MinValue;
        private static readonly SemaphoreSlim OneCheck = new(1, 1);
        private static readonly object Gate = new();
        private static readonly Dictionary<string, WindowsUpdateInstall> Installs = new();
        private static readonly List<WindowsUpdateOffer> _done = new();
        private static int _installing;
        private static bool? _windowsWantsRestart;
        /// <summary>The updates Windows wanted its restart for at the last check, by ID.</summary>
        private static IReadOnlySet<string> _stillWaiting = new HashSet<string>();

        /// <summary>Windows Update is there to ask: not on a Windows without it, nor under Wine (Scarlett on Linux).</summary>
        private static readonly Lazy<bool> Here = new(() =>
        {
            try
            {
                using var wine = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Wine");
                return wine == null && Type.GetTypeFromProgID("Microsoft.Update.Session") != null;
            }
            catch (Exception ex) { DebugLogger.Log($"[Windows updates] can't tell whether Windows Update is there: {ex.Message}"); return false; }
        });

        /// <summary>The page is shown and everything behind it works: where Windows Update exists.</summary>
        public static bool Supported =>
#if DEBUG
            (Pretending || Here.Value);
#else
            Here.Value;
#endif

        public static State Status { get; private set; } = State.NotChecked;
        public static IReadOnlyList<WindowsUpdateOffer> Offers { get; private set; } = Array.Empty<WindowsUpdateOffer>();
        /// <summary>What Install all installs, and the only ones announced.</summary>
        public static IReadOnlyList<WindowsUpdateOffer> Normal => Offers.Where(o => o.Group == WindowsUpdateGroup.Normal).ToList();
        public static DateTime? CheckedAt => SettingsStore.Data.WindowsUpdatesCheckedAt;
        public static bool Installing => Volatile.Read(ref _installing) != 0;
        /// <summary>Somebody else decides over this PC's updates (WindowsUpdateRules.Managed).</summary>
        public static bool Managed { get; private set; }
        /// <summary>Until when updates are paused in Windows Settings (UTC); null when they aren't.</summary>
        public static DateTime? PausedUntil { get; private set; }
        /// <summary>Windows' active hours, outside which it may restart by itself; null when they can't be read.</summary>
        public static (int Start, int End)? ActiveHours { get; private set; }
        /// <summary>What the last restart finished, or didn't, for the page.</summary>
        public static IReadOnlyList<WindowsUpdateAfterRestart> AfterRestart { get; private set; } = Array.Empty<WindowsUpdateAfterRestart>();

        /// <summary>The check, the list or the waiting restart changed (raised on any thread).</summary>
        public static event Action? Changed;
        /// <summary>A row's step changed (raised on any thread): the rows are redrawn, not rebuilt.</summary>
        public static event Action? Progress;
        /// <summary>An install ended (raised on any thread).</summary>
        public static event Action<WindowsUpdateOutcome>? InstallEnded;

        /// <summary>Updates wait for a restart, whoever installed them.</summary>
        public static bool RestartPending =>
            Supported && WindowsUpdateRules.RestartPending(_windowsWantsRestart, SettingsStore.Data.WindowsUpdatesAwaitingRestart, DriverUpdates.BootNow());

        /// <summary>
        /// Updates are managed or paused here and the restart isn't for one installed from Scarlett: somebody chose to leave
        /// updates alone, so Home doesn't ask. The page and the power menu still say that a restart waits.
        /// </summary>
        internal static bool RestartLeftAlone => (Managed || PausedUntil is { } end && end > DateTime.UtcNow)
            && !WindowsUpdateRules.RestartPending(null, SettingsStore.Data.WindowsUpdatesAwaitingRestart, DriverUpdates.BootNow());

        /// <summary>The updates installed since Scarlett started, shown as done until the restart.</summary>
        public static IReadOnlyList<WindowsUpdateOffer> Done
        {
            get { lock (Gate) return _done.ToList(); }
        }

        /// <summary>Where an update's install is (null: not being installed).</summary>
        public static WindowsUpdateInstall? InstallOf(string id)
        {
            lock (Gate) return Installs.TryGetValue(id, out var state) ? state : null;
        }

        // ── Reading ────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Reads again whether Windows waits for a restart, whether updates are paused or managed, and the active hours: a
        /// few registry values and one question to Windows Update that takes milliseconds. Never throws.
        /// </summary>
        public static async Task RefreshAsync()
        {
            if (!Supported) return;
#if DEBUG
            if (Pretending) return;
#endif
            bool was = RestartPending;
            var (managedWas, pausedWas) = (Managed, PausedUntil);
            await Task.Run(() =>
            {
                try
                {
                    var type = Type.GetTypeFromProgID("Microsoft.Update.SystemInfo");
                    if (type != null)
                    {
                        dynamic info = Activator.CreateInstance(type)!;
                        bool wants = info.RebootRequired;
                        if (_windowsWantsRestart != wants) DebugLogger.Log($"[Windows updates] Windows Update {(wants ? "waits for a restart" : "waits for no restart")}");
                        _windowsWantsRestart = wants;
                    }
                }
                catch (Exception ex) { DebugLogger.Log($"[Windows updates] whether a restart is due: {ex.GetType().Name} {ex.Message}"); }
                try
                {
                    using var policy = Registry.LocalMachine.OpenSubKey(PolicyKey);
                    using var automatic = policy?.OpenSubKey("AU");
                    Managed = WindowsUpdateRules.Managed(n => policy?.GetValue(n), n => automatic?.GetValue(n));
                    using var settings = Registry.LocalMachine.OpenSubKey(PauseKey);
                    PausedUntil = WindowsUpdateRules.PausedUntil(new[] { settings?.GetValue("PauseUpdatesExpiryTime") as string, settings?.GetValue("PauseQualityUpdatesEndTime") as string }, DateTime.UtcNow);
                    ActiveHours = WindowsUpdateRules.ActiveHours(settings?.GetValue("ActiveHoursStart"), settings?.GetValue("ActiveHoursEnd"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { DebugLogger.Log($"[Windows updates] settings: {ex.Message}"); }
                ReadMetered();
            });
            // The restart came: the next one that waits is asked about at once.
            if (_windowsWantsRestart == false && !RestartPending && SettingsStore.Data.WindowsRestartAskedAt != null)
            {
                SettingsStore.Data.WindowsRestartAskedAt = null;
                SettingsStore.Save();
            }
            if (was != RestartPending || managedWas != Managed || pausedWas != PausedUntil) Changed?.Invoke();
        }

        /// <summary>Asks Windows Update again when the last check is a day old (or <paramref name="force"/>). Never throws.</summary>
        public static async Task<State> CheckAsync(bool force = false)
        {
            if (!Supported || (!force && Fresh()) || Installing) return Status;
            await OneCheck.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!force && Fresh()) return Status;
#if DEBUG
                if (Pretend()) return Status;
#endif
                Status = State.Checking;
                Changed?.Invoke();
                var watch = Stopwatch.StartNew();
                var found = await Task.Run(Search).ConfigureAwait(false);
                if (found == null)
                {
                    _retryAt = DateTime.UtcNow + RetryInterval;
                    // A failed check keeps what the last one found, but doesn't say there is nothing.
                    Status = Offers.Count > 0 ? State.Available : State.Failed;
                    return Status;
                }
                var data = SettingsStore.Data;
                var done = Done.Select(o => o.Id).Concat(data.WindowsUpdatesAwaitingRestart.Where(r => r.Boot == DriverUpdates.BootNow()).Select(r => r.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                _stillWaiting = found.Where(u => u.RestartWaiting).Select(u => u.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                Offers = WindowsUpdateRules.Offers(found, data.WindowsUpdateFailures).Where(o => !done.Contains(o.Id)).ToList();
                data.WindowsUpdateFailures = data.WindowsUpdateFailures.Where(f => found.Any(u => u.Id.Equals(f.Key, StringComparison.OrdinalIgnoreCase))).ToDictionary(f => f.Key, f => f.Value);
                data.WindowsUpdatesCheckedAt = DateTime.UtcNow;
                SettingsStore.Save();
                Status = Offers.Count > 0 ? State.Available : State.UpToDate;
                DebugLogger.Log($"[Windows updates] checked in {watch.ElapsedMilliseconds} ms: {found.Count} from Windows Update; listing "
                    + (Offers.Count == 0 ? "nothing" : string.Join("; ", Offers.Select(o => $"{o.Title} {o.Kb} ({o.Group}{(o.Reason != WindowsSettingsReason.None ? $", {o.Reason}" : "")}, restart {o.Restart})"))));
                return Status;
            }
            finally
            {
                OneCheck.Release();
                Changed?.Invoke();
            }
        }

        private static bool Fresh() => Status != State.NotChecked
            && ((CheckedAt is { } last && DateTime.UtcNow - last < Interval) || DateTime.UtcNow < _retryAt);

        /// <summary>The software Windows Update offers, optional updates too; null when it didn't answer. Seconds, off the UI thread.</summary>
        private static IReadOnlyList<FoundUpdate>? Search()
        {
            try
            {
                var type = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (type == null) return null;
                dynamic session = Activator.CreateInstance(type)!;
                session.ClientApplicationID = "Scarlett";
                dynamic searcher = session.CreateUpdateSearcher();
                searcher.Online = true;
                dynamic result = searcher.Search(WindowsUpdateRules.Search);
                int code = result.ResultCode;
                if (code is not (2 or 3))
                {
                    DebugLogger.Log($"[Windows updates] the search ended with {code}");
                    return null;
                }
                var list = new List<FoundUpdate>();
                int count = result.Updates.Count;
                for (int i = 0; i < count; i++)
                {
                    dynamic u = result.Updates[i];
                    var kbs = new List<string>();
                    for (int k = 0, n = u.KBArticleIDs.Count; k < n; k++) kbs.Add((string)u.KBArticleIDs[k]);
                    var categories = new List<string>();
                    for (int k = 0, n = u.Categories.Count; k < n; k++) categories.Add((string)u.Categories[k].CategoryID);
                    int restart = 0;
                    bool asks = false;
                    // Not there for every update.
                    try { restart = (int)u.InstallationBehavior.RebootBehavior; asks = (bool)u.InstallationBehavior.CanRequestUserInput; } catch (Exception ex) when (ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or System.Runtime.InteropServices.COMException) { }
                    list.Add(new((string)u.Identity.UpdateID, (string?)u.Title ?? "", kbs, categories, (int)u.DeploymentAction, (bool)u.BrowseOnly,
                        (bool)u.EulaAccepted, asks, (int)u.Type == 1, restart, (bool)u.RebootRequired));
                }
                return list;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Windows updates] Windows Update: {ex.GetType().Name} {ex.Message}");
                return null;
            }
        }

        private static volatile bool _metered;
        private static long _meteredAt = long.MinValue / 2;

        /// <summary>Whether the connection is metered, off the UI thread; the rows follow when that changed.</summary>
        private static void ReadMetered()
        {
            _meteredAt = Environment.TickCount64;
            bool was = _metered;
            try { _metered = Updates.Connection.KnownMetered(); }
            catch (Exception ex) { DebugLogger.Log($"[Windows updates] the connection: {ex.Message}"); }
            if (was != _metered) Progress?.Invoke();
        }

        /// <summary>Why nothing can be installed now (read on the UI thread). <paramref name="ignoreBusy"/>: for the install running.</summary>
        public static WindowsUpdateBlock Block(bool ignoreBusy = false)
        {
#if DEBUG
            if (Pretending) return Managed ? WindowsUpdateBlock.Managed : PausedUntil != null ? WindowsUpdateBlock.Paused : WindowsUpdateBlock.None;
#endif
            // Asked for by every row of the page, and each second of an install.
            if (Environment.TickCount64 - _meteredAt > 5000)
            {
                _meteredAt = Environment.TickCount64;
                _ = Task.Run(ReadMetered);
            }
            return WindowsUpdateRules.Block(
                busy: !ignoreBusy && (Installing || DriverUpdates.Installing || ScriptRunning()),
                managed: Managed,
                paused: PausedUntil is { } end && end > DateTime.UtcNow,
                gameRunning: PowerService.Playing,
                pluggedIn: PowerService.Source == PowerSource.Plugged,
                batteryPercent: DriverUpdates.BatteryPercent(),
                metered: _metered,
                downloading: DownloadManager.ActiveJobs.Any());
        }

        /// <summary>An install started by an earlier Scarlett is still running: its script holds the lock (DriverScripts.ScriptMutex).</summary>
        internal static bool ScriptRunning()
        {
            try
            {
                if (!Mutex.TryOpenExisting(DriverScripts.ScriptMutex, out var held)) return false;
                held.Dispose();
                return true;
            }
            catch (UnauthorizedAccessException) { return true; } // an administrator's: it is there
            catch (IOException) { return false; }
        }

        // ── Installing ─────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Installs <paramref name="offers"/> in the background, one after another with one admin prompt. If a game starts, the
        /// charger comes out or the battery falls under 30% meanwhile, the update installing finishes and the rest are held
        /// back. False when an install is already running. Call on the UI thread.
        /// </summary>
        public static bool Install(IReadOnlyList<WindowsUpdateOffer> offers)
        {
#if DEBUG
            if (Pretending) return false;
#endif
            if (offers.Count == 0 || offers.Any(o => o.Group is not (WindowsUpdateGroup.Normal or WindowsUpdateGroup.Optional)) || DriverUpdates.Installing) return false;
            if (Interlocked.Exchange(ref _installing, 1) == 1) return false;
            _ = RunAsync(WindowsUpdateRules.InOrder(offers));
            return true;
        }

        private static void SetInstall(string id, WindowsUpdateInstall state)
        {
            lock (Gate)
            {
                if (Installs.TryGetValue(id, out var was) && was == state) return;
                Installs[id] = state;
            }
            Progress?.Invoke();
        }

        /// <summary>The run itself, on the UI thread between its awaits, where the game and the charger are read.</summary>
        private static async Task RunAsync(IReadOnlyList<WindowsUpdateOffer> order)
        {
            var run = Guid.NewGuid();
            var results = new Dictionary<string, WindowsUpdateResult>();
            var heldFor = WindowsUpdateBlock.None;
            // Windows' own sleep timers wait too (Scarlett's idle sleep does while Installing).
            using var awake = Sleep.StayAwakeRequest.Create("Scarlett is installing Windows updates");
            string holdFile = Path.Combine(Windows.Storage.ApplicationData.Current.TemporaryFolder.Path, "Drivers", $"hold-{run:N}.txt");
            foreach (var o in order) SetInstall(o.Id, new(InstallStep.Approve));
            Changed?.Invoke();
            DebugLogger.Log($"[Windows updates] installing {string.Join("; ", order.Select(o => $"{o.Title} {o.Kb}"))}");
            try
            {
                if (WindowsUpdateScripts.Install(order.Select(o => o.Id).ToList(), run, holdFile, Environment.ProcessId) is not { } script)
                    foreach (var o in order) results[o.Id] = WindowsUpdateResult.CouldNotStart;
                else
                {
                    var (ended, lines) = await DriverUpdates.RunAsync(script, run, $"install {order.Count} Windows updates",
                        approved: () => { foreach (var o in order) SetInstall(o.Id, new(InstallStep.Waiting)); },
                        eachSecond: () => { Show(DriverUpdates.ReadResultFile(run)); Hold(); });
                    for (int n = 0; n < order.Count; n++)
                    {
                        var state = WindowsUpdateScripts.StateOf(lines, n);
                        if (state.Result is { } result) results[order[n].Id] = result;
                        // Not reached: held back, or the script stopped before it (its own end says why).
                        else if (!state.Held)
                            results[order[n].Id] = state.Started || ended == DriverScriptResult.Installed ? WindowsUpdateResult.Failed : WindowsUpdateScripts.ResultOf(ended);
                    }
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Windows updates] install: {ex}");
                foreach (var o in order) results.TryAdd(o.Id, WindowsUpdateResult.Failed);
            }
            finally
            {
                try { File.Delete(holdFile); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                await FinishAsync(order, results, heldFor);
            }

            void Show(IReadOnlyDictionary<string, string> lines)
            {
                for (int n = 0; n < order.Count; n++)
                {
                    var state = WindowsUpdateScripts.StateOf(lines, n);
                    if (state.Result is { } result) SetInstall(order[n].Id, After(result));
                    else if (state.Started && !state.Held) SetInstall(order[n].Id, new(state.Installing ? InstallStep.Installing : InstallStep.Downloading, state.Fraction));
                }
            }

            void Hold()
            {
                if (heldFor != WindowsUpdateBlock.None || Block(ignoreBusy: true) is not (var block and not WindowsUpdateBlock.None)) return;
                heldFor = block;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(holdFile)!);
                    File.WriteAllText(holdFile, block.ToString());
                    DebugLogger.Log($"[Windows updates] {block}: the update installing finishes, the rest are held back");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { DebugLogger.Log($"[Windows updates] hold file: {ex.Message}"); }
            }
        }

        private static WindowsUpdateInstall After(WindowsUpdateResult result) => result switch
        {
            WindowsUpdateResult.Installed => new(InstallStep.Installed, Result: result),
            WindowsUpdateResult.InstalledNeedsRestart => new(InstallStep.NeedsRestart, Result: result),
            _ => new(InstallStep.Failed, Result: result),
        };

        /// <summary>
        /// After a run: installed updates leave the offers for the done list; one declined or held back shows Install again; a
        /// failed one keeps its reason on its row, and is left to Windows Settings the second time.
        /// </summary>
        private static async Task FinishAsync(IReadOnlyList<WindowsUpdateOffer> order, Dictionary<string, WindowsUpdateResult> results, WindowsUpdateBlock heldFor)
        {
            var data = SettingsStore.Data;
            var installed = new HashSet<string>();
            var records = new List<WindowsUpdateRecord>();
            lock (Gate)
                foreach (var o in order)
                {
                    if (!results.TryGetValue(o.Id, out var result) || result == WindowsUpdateResult.Declined) { Installs.Remove(o.Id); continue; }
                    Installs[o.Id] = After(result);
                    if (WindowsUpdateScripts.Counts(result)) data.WindowsUpdateFailures[o.Id] = data.WindowsUpdateFailures.GetValueOrDefault(o.Id) + 1;
                    if (result is not (WindowsUpdateResult.Installed or WindowsUpdateResult.InstalledNeedsRestart)) continue;
                    installed.Add(o.Id);
                    _done.Add(o);
                    data.WindowsUpdateFailures.Remove(o.Id);
                    if (result == WindowsUpdateResult.InstalledNeedsRestart)
                        records.Add(new() { Id = o.Id, Title = o.Title, At = DateTime.UtcNow, Boot = DriverUpdates.BootNow() });
                }
            data.WindowsUpdatesAwaitingRestart = data.WindowsUpdatesAwaitingRestart.Where(r => !installed.Contains(r.Id)).Concat(records).ToList();
            SettingsStore.Save();
            Offers = Offers.Where(o => !installed.Contains(o.Id)).Select(o => data.WindowsUpdateFailures.GetValueOrDefault(o.Id) >= 2
                ? o with { Group = WindowsUpdateGroup.InWindowsSettings, Reason = WindowsSettingsReason.FailedTwice } : o).ToList();
            if (Offers.Count == 0 && Status == State.Available) Status = State.UpToDate;
            int held = order.Count(o => !results.ContainsKey(o.Id));
            DebugLogger.Log($"[Windows updates] install done: {string.Join(", ", results.Select(r => $"{order.First(o => o.Id == r.Key).Title} {r.Value}"))}"
                + (held > 0 ? $"; {held} held back ({heldFor})" : ""));
            Volatile.Write(ref _installing, 0);
            await RefreshAsync();
            Changed?.Invoke();
            Progress?.Invoke();
            InstallEnded?.Invoke(new(order.Where(o => results.ContainsKey(o.Id)).Select(o => (o.Title, results[o.Id])).ToList(), held, heldFor, records.Count > 0));
        }

        // ── After the restart ──────────────────────────────────────────────────────────────────────────────────

        private static bool _lookingBack;

        /// <summary>
        /// The first time after the restart an update asked for: whether it is there now, from a new search and Windows' own
        /// history. Without an answer it is tried again at the next check, for a week.
        /// </summary>
        public static async Task<IReadOnlyList<WindowsUpdateAfterRestart>> AfterRestartAsync()
        {
            var none = Array.Empty<WindowsUpdateAfterRestart>();
            if (!Supported || _lookingBack) return none;
#if DEBUG
            if (Pretending) return none;
#endif
            var data = SettingsStore.Data;
            string boot = DriverUpdates.BootNow();
            var due = data.WindowsUpdatesAwaitingRestart.Where(r => r.Boot != boot).ToList();
            if (due.Count == 0) return none;
            _lookingBack = true;
            try
            {
                await CheckAsync(force: true);
                bool answered = Status is State.UpToDate or State.Available && CheckedAt is { } at && DateTime.UtcNow - at < TimeSpan.FromMinutes(5);
                var history = await Task.Run(() => History(due));
                var told = new List<WindowsUpdateAfterRestart>();
                var left = new HashSet<WindowsUpdateRecord>();
                foreach (var r in due)
                {
                    int? result = history.TryGetValue(r.Id, out int code) ? code : null;
                    var verdict = WindowsUpdateRules.AfterRestart(answered, _stillWaiting.Contains(r.Id), Offers.Any(o => o.Id.Equals(r.Id, StringComparison.OrdinalIgnoreCase)), result);
                    DebugLogger.Log($"[Windows updates] after the restart: {r.Title}: {verdict} (Windows' history says {result?.ToString() ?? "nothing"})");
                    if (verdict == UpdateVerdict.Waiting)
                    {
                        r.Boot = boot; // it goes on waiting for a real restart
                        left.Add(r);
                        continue;
                    }
                    if (verdict == UpdateVerdict.Unknown)
                    {
                        if (DateTime.UtcNow - r.At < WindowsUpdateRules.ForgetAfter) left.Add(r);
                        continue;
                    }
                    told.Add(new(r.Title, verdict == UpdateVerdict.Updated));
                    if (verdict == UpdateVerdict.Failed)
                    {
                        int failures = data.WindowsUpdateFailures[r.Id] = data.WindowsUpdateFailures.GetValueOrDefault(r.Id) + 1;
                        if (failures >= 2) Offers = Offers.Select(o => o.Id.Equals(r.Id, StringComparison.OrdinalIgnoreCase)
                            ? o with { Group = WindowsUpdateGroup.InWindowsSettings, Reason = WindowsSettingsReason.FailedTwice } : o).ToList();
                    }
                }
                data.WindowsUpdatesAwaitingRestart = data.WindowsUpdatesAwaitingRestart.Where(r => !due.Contains(r) || left.Contains(r)).ToList();
                SettingsStore.Save();
                if (told.Count > 0) AfterRestart = told;
                Changed?.Invoke();
                return told;
            }
            finally { _lookingBack = false; }
        }

        /// <summary>The last word of Windows' history on each of these updates since it was installed (Windows' OperationResultCode), by ID.</summary>
        private static IReadOnlyDictionary<string, int> History(IReadOnlyList<WindowsUpdateRecord> records)
        {
            var last = new Dictionary<string, (DateTime Date, int Result)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session")!)!;
                dynamic searcher = session.CreateUpdateSearcher();
                int total = searcher.GetTotalHistoryCount();
                if (total > 0)
                {
                    dynamic entries = searcher.QueryHistory(0, Math.Min(total, 100));
                    for (int i = 0, n = entries.Count; i < n; i++)
                    {
                        dynamic e = entries[i];
                        string id = (string)e.UpdateIdentity.UpdateID;
                        var date = DateTime.SpecifyKind((DateTime)e.Date, DateTimeKind.Utc);
                        if ((int)e.Operation != 1 || records.FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is not { } record) continue;
                        // Its entry can be a moment older than Scarlett's record of it.
                        if (date < record.At - TimeSpan.FromHours(2) || (last.TryGetValue(id, out var had) && had.Date >= date)) continue;
                        last[id] = (date, (int)e.ResultCode);
                    }
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Windows updates] Windows' history: {ex.GetType().Name} {ex.Message}"); }
            return last.ToDictionary(l => l.Key, l => l.Value.Result, StringComparer.OrdinalIgnoreCase);
        }
    }
}
