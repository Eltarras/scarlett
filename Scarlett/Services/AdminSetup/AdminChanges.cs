using Scarlett.Models;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using Scarlett.Services.Sleep;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.AdminSetup
{
    /// <summary>
    /// What Scarlett changed in Windows with an administrator's approval, as Settings → System → Administrator set-up shows
    /// it: where each item stands, and taking it back. The services that made each change also undo it; several at once
    /// share one admin prompt (<see cref="ElevatedBatch"/>).
    /// </summary>
    internal static class AdminChanges
    {
        /// <summary>Something here may stand differently now. Raised on any thread.</summary>
        public static event Action? Changed;

        private static int _running;

        /// <summary>A run is waiting on its prompt or working.</summary>
        public static bool Running => Volatile.Read(ref _running) != 0;

        private static ISystemButtonSetup? SystemButtonSetup => Handheld.Current.DeviceButtons?.SystemButton?.SetupMade;

        /// <summary>The power button is only seen through Windows' power events here, so the access covers it too.</summary>
        public static bool AccessHasPowerButton => PreviewStates != null || PowerButtonAccessService.NeedsTrace;

        /// <summary>Where an item stands, from what its service last read: cheap but for the first look at the trace.</summary>
        public static AdminItemState StateOf(AdminItem item)
        {
            if (PreviewStates is { } preview) return preview.TryGetValue(item, out var shown) ? shown : AdminItemState.NotOffered;
            try
            {
                switch (item)
                {
                    case AdminItem.Control:
                        return AdminItems.Control(PowerService.ScarlettControl, PowerService.Supported, DeviceProfile.IsLivingRoom);
                    case AdminItem.Access:
                        var d = SettingsStore.Data;
                        bool needsPowerButton = PowerButtonAccessService.State == PowerButtonAccessState.NeedsSetup;
                        // Taking control has given the access too since 0.2.1, without a word of its own at first.
                        bool traces = d.FpsSetupDone || PowerService.ScarlettControl || FpsService.AddedByScarlett
                            || FpsService.Machine(FpsSetup.ReportKey, FpsSetup.ReportValue) != null
                            || FpsService.Machine(FpsSetup.ReportKey, PowerButtonAccess.SavedValue) != null;
                        return AdminItems.Access(d.AccessTakenBack, FpsService.Status, needsPowerButton, traces);
                    case AdminItem.ScreenOff:
                        return AdminItems.ScreenOff(PanelOffSetup.State);
                    case AdminItem.GamepadOnly:
                        return Handheld.Current.ControllerPower is not { } power ? AdminItemState.NotOffered
                            : AdminItems.GamepadOnly(power.RestartTasksInstalled, power.RestartTasksAvailable, power.OffersGamepadOnly);
                    case AdminItem.SystemButton:
                        return SystemButtonSetup is not { } setup ? AdminItemState.NotOffered
                            : AdminItems.SystemButton(setup.State, Handheld.Current.DeviceButtons?.SystemButton?.Setup != null, setup.RepairFailed);
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Admin] couldn't tell where {item} stands: {ex.Message}"); }
            return AdminItemState.NotOffered;
        }

        /// <summary>The items this device has, in order, with where each stands.</summary>
        public static IReadOnlyList<(AdminItem Item, AdminItemState State)> Listed() =>
            AdminItems.All.Select(item => (item, StateOf(item))).Where(listed => listed.Item2 != AdminItemState.NotOffered).ToList();

        /// <summary>Read again in the background what the services keep from earlier (the page opens); <see cref="Changed"/> follows.</summary>
        public static void Refresh()
        {
            if (PreviewStates != null) return;
            try
            {
                if (!PanelOffSetup.Running) PanelOffSetup.Refresh();
                if (SystemButtonSetup is { Running: false } setup) setup.Refresh();
                _ = ControlApps.RefreshAsync();
            }
            catch (Exception ex) { DebugLogger.Log("[Admin] reading the set-ups again: " + ex.Message); }
        }

        /// <summary>Follow (or no longer follow) the services' own changes with <see cref="Changed"/>. In pairs, by the page that shows them.</summary>
        public static void Watch(bool on)
        {
            PanelOffSetup.Changed -= Raise;
            PowerService.ControlStatusChanged -= Raise;
            if (SystemButtonSetup is { } setup) setup.Changed -= Raise;
            if (!on) return;
            PanelOffSetup.Changed += Raise;
            PowerService.ControlStatusChanged += Raise;
            if (SystemButtonSetup is { } now) now.Changed += Raise;
        }

        private static void Raise()
        {
            try { Changed?.Invoke(); }
            catch (Exception ex) { DebugLogger.Log("[Admin] a Changed handler failed: " + ex.Message); }
        }

        // ── Setting up ────────────────────────────────────────────────────

        /// <summary>
        /// The item isn't there (or not all of it) and could be set up here now: it belongs on the list before the one prompt.
        /// The Xbox button's needs a restart, which would close a game frozen in Quick Resume, so it waits while there is one.
        /// </summary>
        public static bool Missing(AdminItem item)
        {
            var state = StateOf(item);
            if (PreviewStates != null) return state == AdminItemState.NotSetUp;
            try
            {
                return item switch
                {
                    AdminItem.Access => state == AdminItemState.NotSetUp || PowerButtonAccessService.State == PowerButtonAccessState.NeedsSetup,
                    AdminItem.ScreenOff => PanelOffSetupRules.Wanted(PanelOffSetup.State),
                    AdminItem.SystemButton => state == AdminItemState.NotSetUp && !QuickResume.HasSuspendedGames,
                    _ => state == AdminItemState.NotSetUp,
                };
            }
            catch (Exception ex) { DebugLogger.Log($"[Admin] couldn't tell whether {item} is missing: {ex.Message}"); return false; }
        }

        /// <summary>Everything that isn't there. Reads the registry and the account's group: not for every frame.</summary>
        public static IReadOnlyList<AdminItem> AllMissing() => AdminItems.All.Where(Missing).ToList();

        /// <summary>
        /// Sets <paramref name="items"/> up behind one admin prompt, each by its own service, and says how each went; null when
        /// a run is already going. One failing takes back what it added itself and leaves the others alone. UI thread.
        /// </summary>
        /// <param name="progress">Hears the steps of taking control (<see cref="PowerService.SwitchControlAsync"/>).</param>
        /// <param name="again">As for <see cref="PowerService.SwitchControlAsync"/>.</param>
        public static Task<IReadOnlyDictionary<AdminItem, AdminOutcome>?> SetUpAsync(IReadOnlyCollection<AdminItem> items,
            IProgress<ControlSwitchStep>? progress = null, bool again = false) =>
            RunAsync(items, item => SetUpOneAsync(item, progress, again), "setting up");

        private static async Task<AdminOutcome> SetUpOneAsync(AdminItem item, IProgress<ControlSwitchStep>? progress, bool again)
        {
            switch (item)
            {
                case AdminItem.Control:
                    if (await PowerService.SwitchBlockedByAsync(null) is { } blocking)
                    {
                        DebugLogger.Log($"[Admin] control not taken: {blocking} has to be closed first");
                        return AdminOutcome.Failed;
                    }
                    ArmouryCrateServices.StartBlocked = ArmouryCrateServices.PromptDeclined = false;
                    return Handoff(await PowerService.SwitchControlAsync(null, progress, again));
                case AdminItem.Access:
                    if (PowerButtonAccessService.GrantWanted)
                        return await PowerButtonAccessService.SetupAsync(announce: false) is not { } access ? AdminOutcome.Failed : access.Result switch
                        {
                            PowerButtonAccessResult.Done => AdminOutcome.Done,
                            PowerButtonAccessResult.Declined => AdminOutcome.Declined,
                            _ => AdminOutcome.Failed,
                        };
                    return await FpsService.SetupAsync() is not { } counter ? AdminOutcome.Failed : counter switch
                    {
                        { Result: FpsSetupResult.Ready or FpsSetupResult.NeedsSignOut } => AdminOutcome.Done,
                        { Result: FpsSetupResult.Declined } => AdminOutcome.Declined,
                        { Problem: FpsSetupProblem.Stopped } => AdminOutcome.Blocked,
                        _ => AdminOutcome.Failed,
                    };
                case AdminItem.ScreenOff:
                    return await PanelOffSetup.SetUpAsync() switch
                    {
                        PanelOffSetupResult.Done => AdminOutcome.Done,
                        PanelOffSetupResult.Declined => AdminOutcome.Declined,
                        PanelOffSetupResult.CouldNotStart => AdminOutcome.Blocked,
                        _ => AdminOutcome.Failed,
                    };
                case AdminItem.GamepadOnly:
                    return await GamepadRestart.SetUpAsync() switch
                    {
                        GamepadRestart.SetupResult.Done => AdminOutcome.Done,
                        GamepadRestart.SetupResult.Declined => AdminOutcome.Declined,
                        _ => ArmouryCrateServices.StartBlocked ? AdminOutcome.Blocked : AdminOutcome.Failed,
                    };
                default:
                    if (Handheld.Current.DeviceButtons?.SystemButton?.Setup is not { } setup) return AdminOutcome.Failed;
                    return await setup.SetUpAsync() switch
                    {
                        SystemButtonSetupResult.Done => AdminOutcome.Done,
                        SystemButtonSetupResult.Declined => AdminOutcome.Declined,
                        _ => AdminOutcome.Failed,
                    };
            }
        }

        /// <summary>The access was given and counts from the next sign-in.</summary>
        public static bool AccessNeedsSignOut => PreviewStates == null
            && (PowerButtonAccessService.State == PowerButtonAccessState.NeedsSignOut || FpsService.Status == "signin");

        // ── Taking back ───────────────────────────────────────────────────

        /// <summary>
        /// Takes <paramref name="items"/> back behind one admin prompt, each by the service that set it up, and says how each
        /// went; null when a run is already going. One failing leaves the others alone. UI thread.
        /// </summary>
        public static Task<IReadOnlyDictionary<AdminItem, AdminOutcome>?> RemoveAsync(IReadOnlyCollection<AdminItem> items) =>
            RunAsync(items, RemoveOneAsync, "removing");

        private static async Task<AdminOutcome> RemoveOneAsync(AdminItem item)
        {
            switch (item)
            {
                case AdminItem.Control:
                    string target = PowerService.HandBackTarget;
                    if (await PowerService.SwitchBlockedByAsync(target) is { } blocking)
                    {
                        DebugLogger.Log($"[Admin] control not given back: {blocking} has to be closed first");
                        return AdminOutcome.Failed;
                    }
                    ArmouryCrateServices.StartBlocked = ArmouryCrateServices.PromptDeclined = false;
                    return Handoff(await PowerService.SwitchControlAsync(target));
                case AdminItem.Access:
                    if (await FpsService.RemoveAccessAsync() is not { } ended) return AdminOutcome.Failed;
                    if (ended.StartError == FpsSetup.PromptDeclined) return AdminOutcome.Declined;
                    if (ElevatedCommand.Blocked(ended.StartError, ended.ExitCode)) return AdminOutcome.Blocked;
                    if (ended is not { StartError: null, ExitCode: 0 }) return AdminOutcome.Failed;
                    // The daemon that follows the button is told no from now on, and Windows has the button again.
                    PowerButtonService.Restart("its access to Windows' power events was taken back");
                    return AdminOutcome.Done;
                case AdminItem.ScreenOff:
                    return await PanelOffSetup.RemoveAsync() switch
                    {
                        PanelOffSetupResult.Done => AdminOutcome.Done,
                        PanelOffSetupResult.Declined => AdminOutcome.Declined,
                        PanelOffSetupResult.CouldNotStart => AdminOutcome.Blocked,
                        _ => AdminOutcome.Failed,
                    };
                case AdminItem.GamepadOnly:
                    return Handoff(await GamepadRestart.RemoveAsync());
                default:
                    if (SystemButtonSetup is not { } setup) return AdminOutcome.Failed;
                    return await setup.RemoveAsync() switch
                    {
                        SystemButtonSetupResult.Done => AdminOutcome.Done,
                        SystemButtonSetupResult.Declined => AdminOutcome.Declined,
                        _ => AdminOutcome.Failed,
                    };
            }
        }

        /// <summary>What a run of ArmouryCrateServices.RunElevatedAsync came to, right after it.</summary>
        private static AdminOutcome Handoff(bool ok) =>
            ok ? AdminOutcome.Done
            : ArmouryCrateServices.StartBlocked ? AdminOutcome.Blocked
            : ArmouryCrateServices.PromptDeclined ? AdminOutcome.Declined
            : AdminOutcome.Failed;

        // ── Runs ──────────────────────────────────────────────────────────

        /// <summary>
        /// Each of <paramref name="items"/> through <paramref name="one"/>, in order. One alone asks Windows itself, as it does
        /// everywhere else in Settings; several share a prompt. UI thread.
        /// </summary>
        private static async Task<IReadOnlyDictionary<AdminItem, AdminOutcome>?> RunAsync(IReadOnlyCollection<AdminItem> items,
            Func<AdminItem, Task<AdminOutcome>> one, string what)
        {
            if (Interlocked.Exchange(ref _running, 1) != 0) return null;
            var outcomes = new Dictionary<AdminItem, AdminOutcome>();
            try
            {
                var ordered = AdminItems.All.Where(items.Contains).ToList();
                DebugLogger.Log($"[Admin] {what}: {string.Join(", ", ordered)}");
                if (PreviewStates != null)
                {
                    await Task.Delay(1500);
                    foreach (var item in ordered) outcomes[item] = PreviewRun(item);
                    return outcomes;
                }
                async Task Run(AdminItem item)
                {
                    try { outcomes[item] = await one(item); }
                    catch (Exception ex)
                    {
                        DebugLogger.Log($"[Admin] {what} {item} crashed: {ex.Message}");
                        outcomes[item] = AdminOutcome.Failed;
                    }
                }
                var shared = ElevatedBatchEnd.NotAsked;
                if (ordered.Count == 1) await Run(ordered[0]);
                else shared = await ElevatedBatch.RunAsync(ordered.Select(item => (AdminItems.Name(item), (Func<Task>)(() => Run(item)))).ToList(),
                    StartAsync, () => FpsService.Machine(ElevatedBatch.ReportKey, ElevatedBatch.ReportValue) as string);
                foreach (var item in ordered) outcomes[item] = AdminItems.Outcome(outcomes[item], shared);
                DebugLogger.Log($"[Admin] {what} ended: {string.Join(", ", outcomes.Select(o => $"{o.Key} {o.Value}"))}");
                return outcomes;
            }
            finally
            {
                Volatile.Write(ref _running, 0);
                Raise();
            }
        }

        /// <summary>The shared script as administrator: powershell.exe, hidden, from a checked file as every other one.</summary>
        private static async Task<(int? StartError, int? ExitCode)> StartAsync(string script)
        {
            using var staged = ElevatedScripts.Stage(script, "[Admin] shared prompt");
            if (staged == null) return (-1, null);
            try
            {
                // Off the UI thread: Process.Start waits for the admin prompt.
                using var p = await Task.Run(() => Process.Start(new ProcessStartInfo(ElevatedCommand.PowerShell, staged.Arguments)
                {
                    UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
                }));
                if (p == null) return (-1, null);
                await p.WaitForExitAsync();
                return (null, p.ExitCode);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                DebugLogger.Log($"[Admin] the shared script didn't start ({ex.NativeErrorCode}: {ex.Message})");
                return (ex.NativeErrorCode, null);
            }
        }

        // ── Development preview ───────────────────────────────────────────

        private static Dictionary<AdminItem, AdminItemState>? _previewStates;
        private static bool _previewRead;

        /// <summary>The states of the dev-admin-setup file (Debug builds), or null: what this device really has.</summary>
        private static Dictionary<AdminItem, AdminItemState>? PreviewStates
        {
            get
            {
                if (_previewRead) return _previewStates;
                _previewStates = DevPreview.AdminSetup is { } text ? AdminItems.Preview(text) : null;
                _previewRead = true;
                return _previewStates;
            }
        }

        private static AdminOutcome PreviewRun(AdminItem item)
        {
            string words = " " + DevPreview.AdminSetup + " ";
            if (words.Contains(" decline ", StringComparison.Ordinal)) return AdminOutcome.Declined;
            if (words.Contains(" block ", StringComparison.Ordinal)) return AdminOutcome.Blocked;
            if (words.Contains($" fail:{AdminItems.Name(item)} ", StringComparison.Ordinal)) return AdminOutcome.Failed;
            bool removed = AdminItems.Removable(_previewStates![item]);
            _previewStates[item] = removed
                ? item == AdminItem.SystemButton ? AdminItemState.RemovedAtRestart : AdminItemState.NotSetUp
                : item == AdminItem.SystemButton ? AdminItemState.SetUpAtRestart : AdminItemState.SetUp;
            return AdminOutcome.Done;
        }
    }
}
