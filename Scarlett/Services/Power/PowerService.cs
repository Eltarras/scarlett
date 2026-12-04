using Microsoft.UI.Dispatching;
using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Power
{
    public enum PowerSource { Battery, Plugged }

    /// <summary>
    /// Per-game performance, separately on battery and plugged in, in one of two modes (Settings):
    /// - Armoury Crate control: each value is one of its modes; Scarlett switches Armoury Crate's mode, nothing else.
    /// - Scarlett control (below): custom watts, with Armoury Crate's services stopped.
    /// Scarlett's own TDP controller. Scarlett decides the limit (per game, separately on battery and plugged in) and
    /// enforces it: Armoury Crate is first switched to the mode whose ceiling is high enough (Silent /
    /// Performance / Turbo, "PD" variants when charging; low modes cap power in firmware regardless of what's
    /// written), then the exact limits are written through ASUS's ACPI interface and re-applied every few
    /// seconds so Armoury Crate can't drift them back. Applies while a library game runs (in front or not);
    /// the default comes back when it closes. 0 W = leave everything to Armoury Crate.
    /// </summary>
    public static class PowerService
    {
        public const int MinWatts = AllyModel.MinWatts;
        /// <summary>Highest limit this model supports (35 W when power control is unavailable; nothing is written then).</summary>
        public static int MaxWatts => Model?.MaxWatts ?? 35;

        /// <summary>
        /// The model power limits are written for: the recognized Ally, or a newer one Scarlett doesn't know yet,
        /// with safe limits (<see cref="AllyModel.UnrecognizedMaxWatts"/>).
        /// </summary>
        internal static AllyModel? Model => AllyModel.Current ?? AllyModel.Unrecognized;
        public static readonly (string Name, int Watts)[] Presets = { ("Silent", 13), ("Performance", 17), ("Turbo", 25) };
        private static readonly TimeSpan Enforce = TimeSpan.FromSeconds(5);

        private static DispatcherQueueTimer? _timer;
        private static int _applied = -1;
        private static PowerSource _appliedSource;
        private static DateTime _lastApply;
        private static bool _switchingPlan;
        private static Guid? _planBeforeScarlett;
        private static Dictionary<string, Guid>? _plans;
        private static readonly SemaphoreSlim ControlChange = new(1, 1);

        internal static bool HardwareSupported { get; private set; }
        public static bool Supported => HardwareSupported && !DeviceProfile.IsLivingRoom;
        /// <summary>Why power control is off on this device (shown in place of the setting), or null when it's supported.</summary>
        public static string? UnavailableReason { get; private set; }
        /// <summary>The game currently running (the most recently played one if several), if any.</summary>
        public static Game? ForegroundGame { get; private set; }
        public static int AppliedWatts => _applied;
        public static event Action? Changed;
        public static event Action<bool>? ControlChanged;

        public static PowerSource Source =>
            Windows.System.Power.PowerManager.PowerSupplyStatus == Windows.System.Power.PowerSupplyStatus.NotPresent
                ? PowerSource.Battery : PowerSource.Plugged;

        public static string SourceName(PowerSource s) => s == PowerSource.Battery ? "on battery" : "plugged in";

        public static void Start(DispatcherQueue dispatcher)
        {
            // Only on ROG Ally models (known ones, or a newer one with safe limits): other ASUS machines
            // expose the same interface with different safe ranges.
            HardwareSupported = Model != null && AsusAcpi.Available;
            // ASUS's ATKACPI driver ships with every Ally; it's only missing when ASUS's software was removed.
            UnavailableReason = HardwareSupported ? null
                : Model == null ? L10n.Get("PowerUnavailableNotAnAlly")
                : L10n.Get("PowerUnavailableNoAsusDriver");
            DebugLogger.Log($"[Power] model: {Model?.Name ?? "not an Ally"}, power limits supported: {Supported}, max {MaxWatts} W");
            MigrateOldSettings();
            if (_gameDispatcher != null) return;
            _gameDispatcher = dispatcher;
            _scanTimer = dispatcher.CreateTimer();
            _scanTimer.Interval = TimeSpan.FromSeconds(15);
            _scanTimer.Tick += (_, _) => ScanRunningGames();
            _scanTimer.Start();
            ForegroundMonitor.Changed += OnForegroundChanged;
            LibraryService.Changed += () => dispatcher.TryEnqueue(RefreshGameCatalog);
            QuickResume.Changed += () => dispatcher.TryEnqueue(() => { SelectRunningGame(); OnForegroundChanged(); });
            RefreshGameCatalog();
            if (!HardwareSupported) return;
            _timer = dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(2);
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
            Windows.System.Power.PowerManager.PowerSupplyStatusChanged += (_, _) =>
                dispatcher.TryEnqueue(() => { _applied = -1; Tick(); });
            Tick();
        }

        /// <summary>Earlier versions had one limit per game; use it for both power sources.</summary>
        private static void MigrateOldSettings()
        {
            var d = SettingsStore.Data;
            if (d.GameWatts.Count == 0 && d.DefaultWatts == 0) return;
            foreach (var (k, w) in d.GameWatts)
            {
                d.GameWattsBattery.TryAdd(k, w);
                d.GameWattsPlugged.TryAdd(k, w);
            }
            if (d.DefaultWattsBattery == 0) d.DefaultWattsBattery = d.DefaultWatts;
            if (d.DefaultWattsPlugged == 0) d.DefaultWattsPlugged = d.DefaultWatts;
            d.GameWatts.Clear();
            d.DefaultWatts = 0;
            SettingsStore.Save();
        }

        /// <summary>True when Scarlett owns power (custom watts); false when it only switches Armoury Crate's modes.</summary>
        public static bool ScarlettControl => SettingsStore.Data.ScarlettPowerControl;

        /// <summary>Armoury Crate mode for a value (values are stored as watts; modes map to their wattage).</summary>
        public static string ModeFor(int watts) => watts <= 13 ? "Silent" : watts <= 17 ? "Performance" : "Turbo";

        /// <summary>Switch who controls power. Taking over stops Armoury Crate's services (admin prompt); handing back restarts them.</summary>
        public static async Task<bool> SetScarlettControlAsync(bool scarlett)
        {
            await ControlChange.WaitAsync();
            try
            {
                // A living-room PC leaves power to Windows: taking control is blocked, handing it back is not.
                if (scarlett && DeviceProfile.IsLivingRoom) return false;
                if (scarlett == ScarlettControl) return true;
                // Taking over would switch Armoury Crate off with nothing in its place. Handing back is always allowed.
                if (scarlett && !Supported)
                {
                    DebugLogger.Log($"[Power] not taking control: {UnavailableReason}");
                    return false;
                }
                if (!await ArmouryCrateServices.SetEnabledAsync(!scarlett)) return false;
                SettingsStore.Data.ScarlettPowerControl = scarlett;
                SettingsStore.Save();
                _planBeforeScarlett = null;
                Reapply();
                ControlChanged?.Invoke(scarlett);
                return true;
            }
            finally { ControlChange.Release(); }
        }

        /// <summary>
        /// Scarlett is still in control but something switched Armoury Crate back on: switch it off again (admin prompt),
        /// the same way taking control does.
        /// </summary>
        public static async Task<bool> RetakeControlAsync()
        {
            await ControlChange.WaitAsync();
            try
            {
                if (!Supported) return false;
                if (!ScarlettControl) return true;
                if (!await ArmouryCrateServices.SetEnabledAsync(false)) return false;
                Reapply();
                return true;
            }
            finally { ControlChange.Release(); }
        }

        private static string ManualKey(Game? g, PowerSource s) => (g?.Key ?? "default") + "|" + (s == PowerSource.Plugged ? "plugged" : "battery");

        /// <summary>The profile is in Manual mode (watts chosen by hand, even if they match a preset).</summary>
        public static bool IsManual(Game? g, PowerSource s) => SettingsStore.Data.ManualPower.Contains(ManualKey(g, s));

        public static void SetManual(Game? g, PowerSource s, bool manual)
        {
            var key = ManualKey(g, s);
            var list = SettingsStore.Data.ManualPower;
            if (manual == list.Contains(key)) return;
            if (manual) list.Add(key); else list.Remove(key);
            SettingsStore.Save();
        }

        /// <summary>The watts last chosen in Manual for this profile (0 if never).</summary>
        public static int LastManual(Game? g, PowerSource s) =>
            SettingsStore.Data.LastManualWatts.TryGetValue(ManualKey(g, s), out var w) ? w : 0;

        public static void RememberManual(Game? g, PowerSource s, int watts)
        {
            if (watts <= 0 || LastManual(g, s) == watts) return;
            SettingsStore.Data.LastManualWatts[ManualKey(g, s)] = watts;
            SettingsStore.Save();
        }

        /// <summary>"Armoury Crate", "Silent · 13 W", "21 W"… (in Armoury Crate mode: just the mode name).</summary>
        public static string Describe(int watts)
        {
            if (watts <= 0) return ScarlettControl ? "Not set" : "Don't change";
            if (!ScarlettControl) return ModeFor(watts);
            foreach (var (name, w) in Presets) if (w == watts) return $"{name} · {w} W";
            return $"{watts} W";
        }

        /// <summary>Step through 0 (not set), 7…35 W — or, in Armoury Crate mode, its modes (Silent / Performance / Turbo).</summary>
        public static int Step(int watts, int dir)
        {
            if (!ScarlettControl)
            {
                int[] modes = { 0, 13, 17, 25 };
                int i = Array.FindLastIndex(modes, m => m <= Math.Max(0, watts));
                return modes[Math.Clamp(i + dir, 0, modes.Length - 1)];
            }
            if (watts <= 0) return dir > 0 ? MinWatts : 0;
            int next = watts + dir;
            return next < MinWatts ? 0 : Math.Min(next, MaxWatts);
        }

        /// <summary>Step a per-game value: -1 (use default) → 0 (Armoury Crate) → 7…35 W.</summary>
        public static int StepGame(int watts, int dir) =>
            watts < 0 ? (dir > 0 ? 0 : -1) : watts == 0 ? (dir > 0 ? Step(0, 1) : -1) : Step(watts, dir);

        private static Dictionary<string, int> GameMap(PowerSource s) =>
            s == PowerSource.Battery ? SettingsStore.Data.GameWattsBattery : SettingsStore.Data.GameWattsPlugged;

        /// <summary>The game's own limit for a power source, or -1 to use the default.</summary>
        public static int GameWatts(Game g, PowerSource s) => GameMap(s).TryGetValue(g.Key, out var w) ? w : -1;

        public static int DefaultWatts(PowerSource s) =>
            s == PowerSource.Battery ? SettingsStore.Data.DefaultWattsBattery : SettingsStore.Data.DefaultWattsPlugged;

        /// <summary>What actually applies for this game on this power source.</summary>
        public static int EffectiveWatts(Game? g, PowerSource s) =>
            g != null && GameWatts(g, s) is int w && w >= 0 ? w : DefaultWatts(s);

        public static void SetGameWatts(Game g, PowerSource s, int watts)
        {
            if (watts < 0) GameMap(s).Remove(g.Key);
            else GameMap(s)[g.Key] = watts;
            SettingsStore.Save();
            Reapply();
        }

        public static void SetDefaultWatts(PowerSource s, int watts)
        {
            if (s == PowerSource.Battery) SettingsStore.Data.DefaultWattsBattery = watts;
            else SettingsStore.Data.DefaultWattsPlugged = watts;
            SettingsStore.Save();
            Reapply();
        }

        /// <summary>"15 W · 25 W plugged in", "Default", …</summary>
        public static string Summary(Game g)
        {
            if (!ScarlettControl) return "Armoury Crate";
            int b = GameWatts(g, PowerSource.Battery), p = GameWatts(g, PowerSource.Plugged);
            if (b < 0 && p < 0) return "Default";
            string B(int w) => w < 0 ? "default" : Describe(w);
            return b == p ? Describe(b) : $"{B(b)} on battery · {B(p)} plugged in";
        }

        /// <summary>Whole-device power draw from the battery sensor (only while on battery).</summary>
        public static double? SystemDrawWatts
        {
            get
            {
                try
                {
                    var r = Windows.Devices.Power.Battery.AggregateBattery.GetReport();
                    return r.ChargeRateInMilliwatts is int mw && mw < 0 ? -mw / 1000.0 : null;
                }
                catch { return null; }
            }
        }

        public static void Reapply()
        {
            _applied = -1;
            Tick();
        }

        private static void Tick()
        {
            if (_switchingPlan) return;
            if (!Supported)
            {
                if (_planBeforeScarlett != null) RestorePlan();
                _applied = -1;
                return;
            }
            var source = Source;
            if (!ScarlettControl)
            {
                // Armoury Crate is in charge. It can't be switched from outside (it ignores power-plan changes and
                // its settings), so Scarlett doesn't touch power at all here; per-game limits need Scarlett control.
                if (_applied > 0) { DebugLogger.Log("[Power] Armoury Crate in charge"); RestorePlan(); }
                _applied = -1;
                return;
            }
            int target = EffectiveWatts(ForegroundGame, source);
            // A suspended game no longer owns its per-game limit. Keep the handheld at idle power while
            // Scarlett is in front, and go back to the normal profile when another app takes the screen.
            if (ForegroundGame == null && GameSession.IsForeground(App.MainHwnd) && QuickResume.HasSuspendedGames)
                target = MinWatts;
            bool changed = target != _applied || source != _appliedSource;
            if (!changed && (target <= 0 || DateTime.UtcNow - _lastApply < Enforce)) return;

            if (target > 0)
            {
                if (changed) _ = SwitchModeThenApplyAsync(target, source, writeLimits: ScarlettControl);
                else if (ScarlettControl) WriteLimits(target); // enforce exact limits
            }
            else if (_applied > 0)
            {
                DebugLogger.Log("[Power] back to Armoury Crate");
                RestorePlan();
            }
            _applied = target;
            _appliedSource = source;
            _lastApply = DateTime.UtcNow;
            if (changed)
            {
                DebugLogger.Log($"[Power] {(ForegroundGame?.Name ?? "default")} {SourceName(source)}: {Describe(target)}");
                Changed?.Invoke();
            }
        }

        private static void WriteLimits(int watts)
        {
            if (!Supported || Model is not { } model) return;
            // Keep boost limits at the sustained target unless the firmware requires a higher minimum.
            var (sustained, slowBoost, fastBoost) = model.PowerLimits(watts);
            AsusAcpi.Set(AsusAcpi.SustainedLimit, sustained);
            AsusAcpi.Set(AsusAcpi.SlowBoostLimit, slowBoost);
            AsusAcpi.Set(AsusAcpi.FastBoostLimit, fastBoost);
        }

        /// <summary>
        /// Low Armoury Crate modes cap power in firmware, so first pick the mode whose ceiling covers the target,
        /// give Armoury Crate a moment to apply it, then write our exact limits on top.
        /// </summary>
        private static async System.Threading.Tasks.Task SwitchModeThenApplyAsync(int watts, PowerSource source, bool writeLimits)
        {
            var mode = ModeFor(watts);
            var found = PlanFor(mode, source);
            if (found is { } plan && ActivePlan() is Guid current && current != plan.Plan)
            {
                _planBeforeScarlett ??= current;
                _switchingPlan = true;
                try
                {
                    var t = plan.Plan;
                    PowerSetActiveScheme(IntPtr.Zero, ref t);
                    DebugLogger.Log($"[Power] Armoury Crate mode → {plan.Name}");
                    await System.Threading.Tasks.Task.Delay(1500);
                }
                finally { _switchingPlan = false; }
            }
            // Armoury Crate control: its own mode is the setting (so it always matches what Armoury Crate shows).
            // Scarlett control: write the exact limits on top of that mode's headroom.
            if (writeLimits) WriteLimits(watts);
            _lastApply = DateTime.UtcNow;
        }

        private static void RestorePlan()
        {
            if (_planBeforeScarlett is Guid g)
            {
                PowerSetActiveScheme(IntPtr.Zero, ref g);
                _planBeforeScarlett = null;
            }
            else ReassertArmouryCratePlan();
        }

        /// <summary>Power plans by name (Armoury Crate creates Silent / Performance / Turbo and "PD" variants).</summary>
        private static Dictionary<string, Guid> Plans()
        {
            if (_plans != null) return _plans;
            var result = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("powercfg.exe", "/list") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                using var p = System.Diagnostics.Process.Start(psi)!;
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(3000);
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(output, @"([0-9a-fA-F\-]{36})\s+\(([^)]+)\)"))
                    if (Guid.TryParse(m.Groups[1].Value, out var guid)) result[m.Groups[2].Value.Trim()] = guid;
            }
            catch (Exception ex) { DebugLogger.Log($"[Power] can't list power plans: {ex.Message}"); }
            DebugLogger.Log($"[Power] power plans: {string.Join(", ", result.Keys)}");
            return _plans = result;
        }

        // Windows' own plans: "High performance" and "Ultimate Performance" must never stand in for Armoury Crate's Performance.
        private static readonly HashSet<Guid> WindowsPlans = new()
        {
            new("381b4222-f694-41f0-9685-ff5bb260df2e"), // Balanced
            new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"), // High performance
            new("a1841308-3541-4fab-bc81-f71556f20b4a"), // Power saver
            new("e9a42b02-d5df-448d-aa00-03f14749eb61"), // Ultimate Performance
        };

        private static readonly HashSet<string> _missingPlans = new();

        /// <summary>
        /// The Armoury Crate plan for a mode. Exact names first ("PD Turbo" plugged in, then "Turbo"); otherwise any
        /// non-Windows plan with the mode as a whole word (e.g. "ROG Turbo"), so a model that names them a little
        /// differently still gets its mode switched. Logged once per mode when none fits.
        /// </summary>
        internal static (string Name, Guid Plan)? PlanFor(string mode, PowerSource source)
        {
            var plans = Plans();
            bool plugged = source == PowerSource.Plugged;
            if (plugged && plans.TryGetValue("PD " + mode, out var pd)) return ("PD " + mode, pd);
            if (plans.TryGetValue(mode, out var exact)) return (mode, exact);

            bool HasWord(string name, string word) =>
                System.Text.RegularExpressions.Regex.IsMatch(name, $@"\b{System.Text.RegularExpressions.Regex.Escape(word)}\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var candidates = plans.Where(p => !WindowsPlans.Contains(p.Value) && HasWord(p.Key, mode)).ToList();
            foreach (var (name, guid) in candidates)
                if (plugged && HasWord(name, "PD")) return (name, guid);
            foreach (var (name, guid) in candidates)
                if (!HasWord(name, "PD")) return (name, guid);

            if (_missingPlans.Add(mode + "/" + source))
                DebugLogger.Log($"[Power] no Armoury Crate plan for {mode} {SourceName(source)}; mode not switched (plans: {string.Join(", ", plans.Keys)})");
            return null;
        }

        private static Guid? ActivePlan()
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out var ptr) != 0) return null;
            var g = Marshal.PtrToStructure<Guid>(ptr);
            LocalFree(ptr);
            return g;
        }

        /// <summary>Restores a temporary Windows plan left by a previous living-room preview.</summary>
        internal static void RestoreDesktopPreviewPlan()
        {
            const string key = "DesktopPowerPlanRestore";
            try
            {
                var values = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
                if (!values.TryGetValue(key, out var saved) || saved is not string text) return;
                var ids = text.Split('/');
                if (ids.Length == 2 && Guid.TryParse(ids[0], out var previous) && Guid.TryParse(ids[1], out var applied))
                {
                    if (ActivePlan() is not Guid current) return;
                    if (current == applied && PowerSetActiveScheme(IntPtr.Zero, ref previous) != 0) return;
                }
                values.Remove(key);
            }
            catch (Exception ex) { DebugLogger.Log($"[Power] Desktop preview plan recovery failed: {ex.Message}"); }
        }

        /// <summary>Re-activating the current power plan makes Armoury Crate re-apply its own mode limits.</summary>
        private static void ReassertArmouryCratePlan()
        {
            try
            {
                if (ActivePlan() is Guid g) PowerSetActiveScheme(IntPtr.Zero, ref g);
            }
            catch (Exception ex) { DebugLogger.Log($"[Power] reassert plan failed: {ex.Message}"); }
        }

        // ── Which game is running? ──────────────────────────────────────

        private static DispatcherQueue? _gameDispatcher;
        private static DispatcherQueueTimer? _scanTimer;
        private static (Game Game, string? Directory)[] _gameCatalog = Array.Empty<(Game, string?)>();
        private static HashSet<string> _gameKeys = new();
        private static readonly Dictionary<int, (Process Process, Game[] Games)> Running = new();
        internal static Game[] RunningGames() => Running.Values.SelectMany(entry => entry.Games)
            .Where(game => _gameKeys.Contains(game.Key) && !QuickResume.IsSuspended(game.Key))
            .DistinctBy(game => game.Key).OrderByDescending(game => game.LastPlayed).ToArray();
        private static readonly ConcurrentDictionary<int, ProcessDescription> Descriptions = new();
        private readonly record struct ProcessDescription(string Name, string? Path, string? Family, long Expires);
        private static bool _scanning, _scanAgain;
        private static int _foregroundProbe;

        private static void RefreshGameCatalog()
        {
            _gameCatalog = LibraryService.Games.Select(game => (game, InstallDir(game))).ToArray();
            _gameKeys = _gameCatalog.Select(entry => entry.Game.Key).ToHashSet();
            SelectRunningGame();
            ScanRunningGames();
            OnForegroundChanged();
        }

        private static async void ScanRunningGames()
        {
            if (_scanning) { _scanAgain = true; return; }
            _scanning = true;
            var catalog = _gameCatalog;
            try
            {
                if (catalog.Length == 0) return;
                var found = await Task.Run(() =>
                {
                    var matches = new Dictionary<int, Game[]>();
                    var alive = new HashSet<int>();
                    foreach (var process in Process.GetProcesses())
                    {
                        using (process)
                        {
                            int pid = process.Id;
                            if (pid <= 4 || pid == Environment.ProcessId) continue;
                            alive.Add(pid);
                            var (path, family) = DescribeCached(process);
                            var games = MatchGames(path, family, catalog);
                            if (games.Length > 0) matches.Add(pid, games);
                        }
                    }
                    foreach (var pid in Descriptions.Keys)
                        if (!alive.Contains(pid)) Descriptions.TryRemove(pid, out _);
                    return matches;
                });
                if (catalog != _gameCatalog) return;
                // Exited handlers remove dead processes. A foreground probe may have added a newer
                // process during this scan, so an absent PID is only removed if its handle has exited.
                foreach (var pid in Running.Keys.Where(pid => !found.ContainsKey(pid)).ToArray())
                    if (Running[pid].Process.HasExited) RemoveRunning(pid);
                foreach (var (pid, games) in found) WatchGame(pid, games, catalog);
                SelectRunningGame();
            }
            catch (Exception ex) { DebugLogger.Log($"[Power] game scan failed: {ex.Message}"); }
            finally
            {
                _scanning = false;
                if (_scanAgain) { _scanAgain = false; ScanRunningGames(); }
            }
        }

        private static async void OnForegroundChanged()
        {
            Tick(); // also covers entering or leaving Scarlett while all games are suspended
            int request = ++_foregroundProbe;
            int pid = GameSession.ForegroundProcessId;
            if (pid <= 4 || pid == Environment.ProcessId || Running.ContainsKey(pid) || _gameCatalog.Length == 0) return;
            var catalog = _gameCatalog;
            try
            {
                var games = await Task.Run(() =>
                {
                    var (path, family) = DescribeProcess(pid);
                    return MatchGames(path, family, catalog);
                });
                if (request != _foregroundProbe || pid != GameSession.ForegroundProcessId || games.Length == 0) return;
                WatchGame(pid, games, catalog);
                SelectRunningGame();
            }
            catch (Exception ex) { DebugLogger.Log($"[Power] foreground lookup failed: {ex.Message}"); }
        }

        private static Game[] MatchGames(string? path, string? family, (Game Game, string? Directory)[] catalog)
        {
            if (path == null && family == null) return Array.Empty<Game>();
            return catalog.Where(entry => MatchesInstall(entry.Game, entry.Directory, path, family, exactManual: true))
                .Select(entry => entry.Game).ToArray();
        }

        private static bool MatchesInstall(Game game, string? directory, string? path, string? family, bool exactManual = false) =>
            (family != null && game.Source == GameSource.Xbox && game.SourceId.Equals(family, StringComparison.OrdinalIgnoreCase)) ||
            (path != null && (exactManual && game.Source == GameSource.Manual
                ? game.LaunchKind == LaunchKind.Exe && path.Equals(game.LaunchTarget, StringComparison.OrdinalIgnoreCase)
                : directory != null && path.StartsWith(directory, StringComparison.OrdinalIgnoreCase)));

        private static void WatchGame(int pid, Game[] games, (Game Game, string? Directory)[] catalog)
        {
            if (Running.TryGetValue(pid, out var existing))
            {
                if (!existing.Process.HasExited) { Running[pid] = (existing.Process, games); return; }
                RemoveRunning(pid);
            }
            Process? process = null;
            try
            {
                var watched = process = Process.GetProcessById(pid);
                watched.Exited += (_, _) => _gameDispatcher?.TryEnqueue(() =>
                {
                    if (!Running.TryGetValue(pid, out var entry) || entry.Process != watched) return;
                    RemoveRunning(pid);
                    SelectRunningGame();
                });
                watched.EnableRaisingEvents = true;
                // A PID from an earlier scan may already have been reused. Verify it after opening the handle.
                var (path, family) = DescribeProcess(pid);
                var confirmed = MatchGames(path, family, catalog);
                if (!watched.HasExited && confirmed.Length > 0)
                {
                    Running.Add(pid, (watched, confirmed));
                    process = null;
                }
            }
            catch (InvalidOperationException) { } // exited before the handle could be acquired
            catch (ArgumentException) { }
            catch (System.ComponentModel.Win32Exception) { }
            finally { process?.Dispose(); }
        }

        private static void RemoveRunning(int pid)
        {
            if (Running.Remove(pid, out var entry)) entry.Process.Dispose();
        }

        private static void SelectRunningGame()
        {
            var before = ForegroundGame?.Key;
            ForegroundGame = Running.Values.SelectMany(entry => entry.Games)
                .Where(game => _gameKeys.Contains(game.Key) && !QuickResume.IsSuspended(game.Key))
                .MaxBy(game => game.LastPlayed);
            if (ForegroundGame?.Key != before) Changed?.Invoke();
            Tick();
        }

        /// <summary>Processes that belong to this game (by install folder, or package family for Xbox games).</summary>
        public static List<int> GameProcessIds(Game g, bool exactManual = false)
        {
            var ids = new List<int>();
            var dir = InstallDir(g);
            foreach (var proc in Process.GetProcesses())
            {
                using (proc)
                {
                    int pid = proc.Id;
                    if (pid <= 4 || pid == Environment.ProcessId) continue;
                    var (path, family) = DescribeCached(proc);
                    if (!MatchesInstall(g, dir, path, family, exactManual)) continue;
                    (path, family) = DescribeProcess(pid);
                    if (MatchesInstall(g, dir, path, family, exactManual)) ids.Add(pid);
                }
            }
            return ids;
        }

        internal static Game? GameForForegroundProcess(int pid)
        {
            if (pid <= 4 || pid == Environment.ProcessId) return null;
            var (path, family) = DescribeProcess(pid);
            return LibraryService.Games
                .Where(game => !game.IsApp && !QuickResume.IsSuspended(game.Key))
                .Select(game => (game, directory: InstallDir(game)))
                .Where(entry => family != null && entry.game.Source == GameSource.Xbox &&
                                    entry.game.SourceId.Equals(family, StringComparison.OrdinalIgnoreCase)
                    || (path != null && (entry.game.Source == GameSource.Manual
                        ? entry.game.LaunchKind == LaunchKind.Exe && path.Equals(entry.game.LaunchTarget, StringComparison.OrdinalIgnoreCase)
                        : entry.directory != null && path.StartsWith(entry.directory, StringComparison.OrdinalIgnoreCase))))
                .OrderByDescending(entry => entry.directory?.Length ?? 0)
                .Select(entry => entry.game)
                .FirstOrDefault();
        }

        private static string? InstallDir(Game g)
        {
            var dir = g.InstallDir ?? (g.LaunchKind == LaunchKind.Exe ? Path.GetDirectoryName(g.LaunchTarget) : null);
            // Ignore drive roots and other too-broad folders.
            return string.IsNullOrEmpty(dir) || dir.TrimEnd('\\').Length <= 3 ? null : dir.TrimEnd('\\') + "\\";
        }

        private static (string? Path, string? Family) DescribeCached(Process process)
        {
            string name;
            try { name = process.ProcessName; }
            catch (InvalidOperationException) { return default; }
            int pid = process.Id;
            long now = Environment.TickCount64;
            if (Descriptions.TryGetValue(pid, out var cached) && cached.Name == name && cached.Expires > now)
                return (cached.Path, cached.Family);
            var (path, family) = DescribeProcess(pid);
            Descriptions[pid] = new(name, path, family, now + 30_000);
            return (path, family);
        }

        private static (string? Path, string? Family) DescribeProcess(int pid)
        {
            var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)pid);
            if (h == IntPtr.Zero) return (null, null);
            try
            {
                string? path = null, family = null;
                var sb = new StringBuilder(1024);
                int len = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref len)) path = sb.ToString();
                uint flen = 256;
                var fsb = new StringBuilder((int)flen);
                if (GetPackageFamilyName(h, ref flen, fsb) == 0) family = fsb.ToString();
                return (path, family);
            }
            finally { CloseHandle(h); }
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetPackageFamilyName(IntPtr h, ref uint len, StringBuilder name);
        [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
        [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr root, ref Guid guid);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr mem);
    }
}
