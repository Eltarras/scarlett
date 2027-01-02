using Microsoft.UI.Dispatching;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Devices;
using Scarlett.Surfaces.Themes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Settings → In game, under "Open Quick access instead of Game Bar", on a device whose system button Scarlett can set
    /// up (ISystemButton.Setup: today the Xbox Allys' Xbox button, through HidHide): "Use the Xbox button for Scarlett",
    /// experimental. Its value and A follow the set-up's state; Set up and Remove each ask first and take one admin
    /// prompt, then offer Restart now or Restart later (never a restart without the press; after a removal only when the
    /// removed set-up was in effect). A set-up turns "Open Quick access instead of Game Bar" on. The rows are built again
    /// only when the state, whether the start-up repair failed, or what a refusal names changes (<see cref="OnSystemButtonSetupChanged"/>), as
    /// the screen-off set-up's are.
    /// </summary>
    internal sealed partial class InGameSettingsRows
    {
        /// <summary>The shell's thread, where a finished set-up's toast, question and rows are shown.</summary>
        private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

        /// <summary>The set-up the rows follow (the device's, as the shell starts); null where there is none.</summary>
        private ISystemButtonSetup? _systemButtonSetup;

        /// <summary>The state the rows were last built with, so only a change builds them again.</summary>
        private SystemButtonSetupState? _systemButtonShown;

        /// <summary>Whether the start-up repair had failed when the rows were last built (the Remove row then shows).</summary>
        private bool _systemButtonRepairFailedShown;

        /// <summary>What the refusal named when the rows were last built.</summary>
        private IReadOnlyList<string> _systemButtonInTheWayShown = Array.Empty<string>();

        /// <summary>When the state was last read again for the rows (Environment.TickCount64), so a rebuild doesn't read it every time.</summary>
        private long _systemButtonReadAt = long.MinValue;

        /// <summary>The state is read again when the rows are built at least this long after the last read (Settings opening).</summary>
        private const long SystemButtonReadAgainMs = 10_000;

        /// <summary>
        /// Subscribes to the device's set-up, if it offers one now (Experimental channel); otherwise the rows subscribe
        /// when they first show it (<see cref="WatchSystemButtonSetup"/>). The rows live as long as the shell page.
        /// </summary>
        private void RegisterSystemButtonSetup()
        {
            ISystemButtonSetup? setup = null;
            try { setup = ControllerMap.SystemButton?.Setup; }
            catch (Exception ex) { DebugLogger.Log("[SystemButton] couldn't find the system button's set-up: " + ex.Message); }
            if (setup != null) WatchSystemButtonSetup(setup);
        }

        /// <summary>Once per shell page: follows the set-up's state, and says a repair made at start.</summary>
        private void WatchSystemButtonSetup(ISystemButtonSetup setup)
        {
            if (_systemButtonSetup != null) return;
            _systemButtonSetup = setup;
            Host.Lifetime.On(() => setup.Changed += OnSystemButtonSetupChanged, () => setup.Changed -= OnSystemButtonSetupChanged,
                "ISystemButtonSetup.Changed");
            // A repair at start may have come before this subscription.
            _dispatcher.TryEnqueue(SayRepairOnce);
        }

        /// <summary>The repair's toast, and the failed repair's, were shown this session (each once, whichever shell page saw it first).</summary>
        private static bool s_repairSaid, s_repairFailedSaid;

        /// <summary>
        /// Scarlett found its set-up turned dangerous (something switched the driver's mode, hiding the controller from
        /// games) and gave the controller back by itself (ISystemButtonSetup.Repaired), or couldn't (RepairFailed, said in
        /// red with where to remove the set-up): each said once, in a toast.
        /// </summary>
        private void SayRepairOnce()
        {
            if (_systemButtonSetup is not { } setup) return;
            if (!s_repairFailedSaid && RepairFailed(setup))
            {
                s_repairFailedSaid = true;
                Host.ShowToast(L10n.Format("SystemButtonSetupRepairFailed0",
                    SettingsPlaces.Path(L10n.Get("Settings"), L10n.Get("InGame"))), NoticeKind.Error);
                return;
            }
            if (s_repairSaid) return;
            bool repaired;
            try { repaired = setup.Repaired; }
            catch { return; }
            if (!repaired) return;
            s_repairSaid = true;
            Host.ShowToast(L10n.Get("SystemButtonSetupRepaired"));
        }

        /// <summary>What is in the way of the set-up (ISystemButtonSetup.InTheWay); nothing when it can't be read.</summary>
        internal static IReadOnlyList<string> InTheWay(ISystemButtonSetup setup)
        {
            try { return setup.InTheWay; }
            catch { return Array.Empty<string>(); }
        }

        /// <summary>Why the set-up is refused, naming up to three of the entries in the way (then "+2" for the rest).</summary>
        private static string SystemButtonInUse(string name, IReadOnlyList<string>? inTheWay)
        {
            if (inTheWay is not { Count: > 0 }) return L10n.Format("SystemButtonSetupInUse0", name);
            const int most = 3;
            var shown = inTheWay.Take(most).Select(entry => entry.Length == 0 ? L10n.Get("SystemButtonSetupInUseMissingDrive") : entry);
            if (inTheWay.Count > most) shown = shown.Append($"+{inTheWay.Count - most}");
            return L10n.Format("SystemButtonSetupInUse01", name, string.Join(", ", shown));
        }

        /// <summary>The start-up repair was needed and didn't take (ISystemButtonSetup.RepairFailed); false when it can't be read.</summary>
        private static bool RepairFailed(ISystemButtonSetup setup)
        {
            try { return setup.RepairFailed; }
            catch { return false; }
        }

        private static SystemButtonSetupState SetupState(ISystemButtonSetup setup)
        {
            try { return setup.State; }
            catch (Exception ex)
            {
                DebugLogger.Log("[SystemButton] couldn't tell where the set-up stands: " + ex.Message);
                return SystemButtonSetupState.Unknown;
            }
        }

        /// <summary>
        /// The rows for the system button's set-up (none where it can't be set up from Scarlett). Built with the page:
        /// the state is read again in the background when Settings opens, and the rows follow when it changes. Remove
        /// Scarlett's set-up also shows whenever the start-up repair failed, whatever the state.
        /// </summary>
        private IEnumerable<PadRow> SystemButtonRows(ISystemButton? button)
        {
            // Null on the Stable channel (ExperimentalFeature.XboxButtonSetup): no row, and nothing to set up.
            if (button?.Setup is not { } setup) yield break;
            WatchSystemButtonSetup(setup);
            var state = SetupState(setup);
            bool repairFailed = RepairFailed(setup);
            _systemButtonShown = state;
            _systemButtonRepairFailedShown = repairFailed;
            _systemButtonInTheWayShown = InTheWay(setup);
            ReadSystemButtonAgain(setup);

            string name = L10n.Get(button.NameKey);
            string label = L10n.Format("SystemButtonSetupRow0", name);
            const string glyph = "\uE7FC";
            switch (state)
            {
                case SystemButtonSetupState.NotInstalled:
                case SystemButtonSetupState.NotSetUp:
                    yield return new()
                    {
                        Label = label, Glyph = glyph,
                        Detail = L10n.Format("SystemButtonSetupRowDescription0", name),
                        Value = () => L10n.Get("Off"),
                        Busy = () => setup.Running,
                        Invoke = () => AskSystemButtonSetUp(setup, name),
                        ExtraLabel = () => L10n.Get("SystemButtonSetUp"),
                        ExtraAction = () => AskSystemButtonSetUp(setup, name),
                    };
                    break;
                case SystemButtonSetupState.SetUpPendingRestart:
                    yield return new()
                    {
                        Label = label, Glyph = glyph,
                        Detail = L10n.Format("SystemButtonSetupPendingDescription0", name),
                        Value = () => L10n.Get("SystemButtonSetupStatePending"),
                        Busy = () => setup.Running,
                        Invoke = () => ConfirmSystemButtonRestart(L10n.Format("SystemButtonSetupRestartQuestion0", name)),
                        ExtraLabel = () => L10n.Get("RestartNow"),
                        ExtraAction = () => ConfirmSystemButtonRestart(L10n.Format("SystemButtonSetupRestartQuestion0", name)),
                    };
                    yield return SystemButtonRemoveRow(setup, name);
                    break;
                case SystemButtonSetupState.SetUp:
                    yield return new()
                    {
                        Label = label, Glyph = glyph, Fact = true,
                        Detail = L10n.Format("SystemButtonSetupOnDescription01", name,
                            SettingsPlaces.Path(L10n.Get("Settings"), L10n.Get("Controller"))),
                        Value = () => L10n.Get("On"),
                    };
                    yield return SystemButtonRemoveRow(setup, name);
                    break;
                case SystemButtonSetupState.RemovedPendingRestart:
                    yield return new()
                    {
                        Label = label, Glyph = glyph,
                        Detail = L10n.Format("SystemButtonSetupRemovedDescription0", name),
                        Value = () => L10n.Get("SystemButtonSetupStateRemoved"),
                        Busy = () => setup.Running,
                        Invoke = () => ConfirmSystemButtonRestart(L10n.Format("SystemButtonSetupRestartRemovedQuestion0", name)),
                        ExtraLabel = () => L10n.Get("RestartNow"),
                        ExtraAction = () => ConfirmSystemButtonRestart(L10n.Format("SystemButtonSetupRestartRemovedQuestion0", name)),
                    };
                    break;
                case SystemButtonSetupState.SetUpElsewhere:
                    yield return new()
                    {
                        Label = label, Glyph = glyph, Fact = true,
                        Detail = L10n.Get("SystemButtonSetupElsewhereDescription"),
                        Value = () => L10n.Get("SystemButtonSetupStateElsewhere"),
                    };
                    break;
                case SystemButtonSetupState.InUseByAnotherApp:
                    yield return new()
                    {
                        Label = label, Glyph = glyph, Fact = true,
                        Detail = SystemButtonInUse(name, InTheWay(setup)),
                        Value = () => L10n.Get("SystemButtonSetupStateUnavailable"),
                    };
                    break;
                case SystemButtonSetupState.NoController:
                    yield return new()
                    {
                        Label = label, Glyph = glyph, Fact = true,
                        Detail = L10n.Get("SystemButtonSetupNoController"),
                        Value = () => L10n.Get("SystemButtonSetupStateUnavailable"),
                    };
                    break;
                default:
                    yield return new()
                    {
                        Label = label, Glyph = glyph, Fact = true,
                        Detail = L10n.Format("SystemButtonSetupRowDescription0", name),
                        Value = () => L10n.Get("Checking"),
                    };
                    break;
            }
            // The repair failed: the controller may still be hidden from games, so the way out is always there.
            if (repairFailed && state is not (SystemButtonSetupState.SetUpPendingRestart or SystemButtonSetupState.SetUp))
                yield return SystemButtonRemoveRow(setup, name);
        }

        /// <summary>Remove Scarlett's set-up, indented under the row: asks first, then one admin prompt and the restart question.</summary>
        private PadRow SystemButtonRemoveRow(ISystemButtonSetup setup, string name) => new()
        {
            Label = L10n.Get("SystemButtonSetupRemove"), Glyph = "\uE74D", Indent = true,
            Detail = L10n.Format("SystemButtonSetupRemoveDescription0", name),
            Busy = () => setup.Running,
            Invoke = () => Host.Confirm(PanelSide.Full, L10n.Format("SystemButtonSetupRemoveQuestion0", name), L10n.Get("Remove"),
                () => _ = RunSystemButtonRemovalAsync(setup, name)),
        };

        /// <summary>
        /// Settings opened (or the rows were built after a while): the state is read again in the background, unless a
        /// set-up or removal is running. Not on every rebuild: a change of state builds the rows again.
        /// </summary>
        private void ReadSystemButtonAgain(ISystemButtonSetup setup)
        {
            long now = Environment.TickCount64;
            if (_systemButtonReadAt != long.MinValue && now - _systemButtonReadAt < SystemButtonReadAgainMs) return;
            _systemButtonReadAt = now;
            try { if (!setup.Running) setup.Refresh(); }
            catch (Exception ex) { DebugLogger.Log("[SystemButton] couldn't read the set-up again: " + ex.Message); }
        }

        /// <summary>
        /// The set-up's state changed (raised on any thread): Settings is built again when it shows something else now
        /// (another state, another name in a refusal, or the repair failed or no longer has); otherwise the rows read their values again, so the
        /// spinner follows a set-up starting or ending. Rows that weren't built since the last change are left alone.
        /// </summary>
        private void OnSystemButtonSetupChanged() => _dispatcher.TryEnqueue(() =>
        {
            SayRepairOnce();
            if (_systemButtonShown is not { } shown || _systemButtonSetup is not { } setup) return;
            if (shown == SetupState(setup) && _systemButtonRepairFailedShown == RepairFailed(setup)
                && _systemButtonInTheWayShown.SequenceEqual(InTheWay(setup))) Settings.Refresh();
            else Settings.Rebuild();
        });

        /// <summary>
        /// A on the row while it is off: not while a game is frozen in Quick Resume (the restart that finishes it would
        /// close it); otherwise asks first, saying what gets installed (when it isn't yet), the one admin prompt and the
        /// restart, and warns about the Xbox Synthetic Gamepad Bus where Windows has it.
        /// </summary>
        private void AskSystemButtonSetUp(ISystemButtonSetup setup, string name)
        {
            if (setup.Running)
            {
                Host.ShowToast(SystemButtonSetUpMessage(SystemButtonSetupResult.AlreadyRunning, name, removal: false));
                return;
            }
            if (QuickResume.HasSuspendedGames)
            {
                Host.ShowToast(L10n.Get("SystemButtonSetupCloseSuspendedGames"));
                return;
            }
            bool install = SetupState(setup) == SystemButtonSetupState.NotInstalled;
            string question = L10n.Format(install ? "SystemButtonSetupQuestionInstall0" : "SystemButtonSetupQuestion0", name);
            if (install && SyntheticBus(setup)) question += "\n\n" + L10n.Get("SystemButtonSetupSyntheticBus");
            Host.Confirm(PanelSide.Full, question, L10n.Get("SystemButtonSetUp"), () => _ = RunSystemButtonSetUpAsync(setup, name));
        }

        /// <summary>Windows' "XBOX Synthetic Gamepad Bus" is present (only meaningful before HidHide is installed).</summary>
        internal static bool SyntheticBus(ISystemButtonSetup setup)
        {
            try { return setup.SyntheticBusPresent; }
            catch { return false; }
        }

        /// <summary>
        /// The set-up, once confirmed: one admin prompt; done turns Quick access in place of Game Bar on and asks Restart
        /// now or Restart later, anything else says why in a toast.
        /// </summary>
        private async Task RunSystemButtonSetUpAsync(ISystemButtonSetup setup, string name)
        {
            if (setup.Running)
            {
                Host.ShowToast(SystemButtonSetUpMessage(SystemButtonSetupResult.AlreadyRunning, name, removal: false));
                return;
            }
            Host.ShowToast(L10n.Get("SystemButtonSetupApprovePrompt"), NoticeKind.Working);
            SystemButtonSetupResult result;
            try { result = await setup.SetUpAsync(); }
            catch (Exception ex)
            {
                DebugLogger.Log("[SystemButton] set-up crashed: " + ex.Message);
                result = SystemButtonSetupResult.Failed;
            }
            DebugLogger.Log($"[SystemButton] set-up from Settings: {result}");
            ShowSystemButtonResult(setup, result, name, removal: false);
        }

        /// <summary>
        /// The removal, once confirmed: one admin prompt; done asks Restart now or Restart later when the removed set-up
        /// was in effect, or says it is removed; anything else says why in a toast.
        /// </summary>
        private async Task RunSystemButtonRemovalAsync(ISystemButtonSetup setup, string name)
        {
            if (setup.Running)
            {
                Host.ShowToast(SystemButtonSetUpMessage(SystemButtonSetupResult.AlreadyRunning, name, removal: true));
                return;
            }
            Host.ShowToast(L10n.Get("SystemButtonSetupRemoveApprovePrompt"), NoticeKind.Working);
            SystemButtonSetupResult result;
            try { result = await setup.RemoveAsync(); }
            catch (Exception ex)
            {
                DebugLogger.Log("[SystemButton] removal crashed: " + ex.Message);
                result = SystemButtonSetupResult.Failed;
            }
            DebugLogger.Log($"[SystemButton] removal from Settings: {result}");
            ShowSystemButtonResult(setup, result, name, removal: true);
        }

        /// <summary>
        /// Done: the working toast goes and the restart question comes; a set-up turns Quick access in place of Game Bar
        /// on first. A removal asks only when a restart is needed (RemoveAsync reads the state again before it returns:
        /// RemovedPendingRestart); a set-up removed before it ever took effect just says so. Anything else: why, in a
        /// toast (errors in red).
        /// </summary>
        private void ShowSystemButtonResult(ISystemButtonSetup setup, SystemButtonSetupResult result, string name, bool removal)
        {
            if (result == SystemButtonSetupResult.Done && removal && SetupState(setup) != SystemButtonSetupState.RemovedPendingRestart)
            {
                Host.ShowToast(L10n.Format("SystemButtonSetupRemovedNoRestart0", name));
                return;
            }
            if (result == SystemButtonSetupResult.Done)
            {
                Host.HideToast();
                AskSystemButtonRestart(Host, removal ? SystemButtonSetUpMessage(result, name, removal)
                    : SystemButtonDoneMessage(name, TurnOnQuickAccessForSystemButton()));
                return;
            }
            Host.ShowToast(SystemButtonSetUpMessage(result, name, removal, InTheWay(setup)),
                result is SystemButtonSetupResult.Declined or SystemButtonSetupResult.AlreadyRunning ? NoticeKind.Info : NoticeKind.Error);
        }

        /// <summary>
        /// After a set-up or removal: Restart now or Restart later (the default, and B). Only Restart now restarts. Over
        /// a game, or with Scarlett not in front, it is a toast instead: the row offers Restart now until the restart.
        /// </summary>
        internal static void AskSystemButtonRestart(IShellHost host, string question)
        {
            question = WithSuspendedGames(question);
            if (!host.LauncherIsActive)
            {
                host.ShowToast(question);
                return;
            }
            var page = new PadPanel(PanelSide.Full, L10n.Get("Restart"), question, 360, settingsRows: true);
            page.List.SetRows(new[]
            {
                new PadRow { Label = L10n.Get("RestartNow"), Glyph = "\uE777", Invoke = () =>
                    {
                        page.Back?.Invoke();
                        DebugLogger.Log("[SystemButton] restart now, to finish the set-up's change");
                        PowerActions.Restart();
                    } },
                new PadRow { Label = L10n.Get("RestartLater"), Glyph = "\uE711", Invoke = () => page.Back?.Invoke() },
            }, 1);
            // The question beside the rows, as a confirmation shows it.
            host.OpenSettingsPage(page, L10n.Get("Restart"), question);
        }

        /// <summary>A on the row while a change waits for the restart: asks, then restarts.</summary>
        private void ConfirmSystemButtonRestart(string question) =>
            Host.Confirm(PanelSide.Full, WithSuspendedGames(question), L10n.Get("RestartNow"), PowerActions.Restart);

        /// <summary>The question, with "Your suspended games will close." when a game is frozen in Quick Resume.</summary>
        internal static string WithSuspendedGames(string question) =>
            QuickResume.HasSuspendedGames ? question + "\n\n" + L10n.Get("SystemButtonSetupSuspendedGamesClose") : question;

        /// <summary>
        /// After a set-up is done (here or on the update screen's page): "Open Quick access instead of Game Bar" is turned
        /// on when it is off, saved as its switch saves it (so setting.changed is raised), because the freed button's
        /// "Windows" action would otherwise still open Game Bar (DeviceButtons.EffectiveAction). True when it was turned
        /// on now; never during a theme preview, which holds saves back. A removal leaves the switch as it is.
        /// </summary>
        internal static bool TurnOnQuickAccessForSystemButton()
        {
            var d = SettingsStore.Data;
            if (d.QuickAccessReplacesGameBar) return false;
            // A theme preview holds every save back (Saved), so the switch would only look on until the preview ends:
            // left as it is, and not claimed.
            if (ThemePreview.Holds(PreviewGate.SaveSetting))
            {
                DebugLogger.Log("[SystemButton] set-up done during a theme preview: Quick access in place of Game Bar left off (saves are held back)");
                return false;
            }
            d.QuickAccessReplacesGameBar = true;
            Saved(nameof(d.QuickAccessReplacesGameBar));
            DebugLogger.Log("[SystemButton] set-up done: Quick access in place of Game Bar turned on");
            return true;
        }

        /// <summary>
        /// A set-up is done: restart to finish, and "Quick access instead of Game Bar is turned on." when
        /// <paramref name="quickAccessTurnedOn"/> (also the update screen's page hint).
        /// </summary>
        internal static string SystemButtonDoneMessage(string name, bool quickAccessTurnedOn)
        {
            string done = SystemButtonSetUpMessage(SystemButtonSetupResult.Done, name, removal: false);
            if (!quickAccessTurnedOn) return done;
            // No space after a full-width full stop (Chinese).
            return done + (done.EndsWith('。') ? "" : " ") + L10n.Get("SystemButtonSetupQuickAccessOn");
        }

        /// <summary>
        /// What a set-up or removal came to, in words (also the update screen's page, FeatureSteps.SystemButton.cs).
        /// <paramref name="name"/> is the button's name, <paramref name="inTheWay"/> what a refusal names.
        /// </summary>
        internal static string SystemButtonSetUpMessage(SystemButtonSetupResult result, string name, bool removal, IReadOnlyList<string>? inTheWay = null) => result switch
        {
            SystemButtonSetupResult.Done => L10n.Format(removal ? "SystemButtonSetupRemoved0" : "SystemButtonSetupDone0", name),
            SystemButtonSetupResult.Declined => L10n.Get("SystemButtonSetupDeclined"),
            SystemButtonSetupResult.AlreadyRunning => L10n.Get("SystemButtonSetupAlreadyRunning"),
            SystemButtonSetupResult.InUseByAnotherApp => SystemButtonInUse(name, inTheWay),
            SystemButtonSetupResult.InstallerFailed => L10n.Get(removal ? "SystemButtonSetupUninstallFailed" : "SystemButtonSetupInstallerFailed"),
            SystemButtonSetupResult.FileCheckFailed => L10n.Get("SystemButtonSetupFileCheckFailed"),
            SystemButtonSetupResult.InstalledNotReady => L10n.Get("SystemButtonSetupInstalledNotReady"),
            _ => L10n.Get(removal ? "SystemButtonSetupRemoveFailed" : "SystemButtonSetupFailed"),
        };
    }
}
