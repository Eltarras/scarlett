using Microsoft.UI.Dispatching;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Devices;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Settings → In game, under "Open Quick access instead of Game Bar", on a device whose system button Scarlett can set
    /// up (ISystemButton.Setup: today the Xbox Allys' Xbox button, through HidHide): "Use the Xbox button for Scarlett",
    /// experimental. Its value and A follow the set-up's state; Set up and Remove each ask first and take one admin
    /// prompt, then offer Restart now or Restart later (never a restart without the press). The rows are built again
    /// only when the state changes (<see cref="OnSystemButtonSetupChanged"/>), as the screen-off set-up's are.
    /// </summary>
    internal sealed partial class InGameSettingsRows
    {
        /// <summary>The shell's thread, where a finished set-up's toast, question and rows are shown.</summary>
        private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

        /// <summary>The set-up the rows follow (the device's, as the shell starts); null where there is none.</summary>
        private ISystemButtonSetup? _systemButtonSetup;

        /// <summary>The state the rows were last built with, so only a change builds them again.</summary>
        private SystemButtonSetupState? _systemButtonShown;

        /// <summary>When the state was last read again for the rows (Environment.TickCount64), so a rebuild doesn't read it every time.</summary>
        private long _systemButtonReadAt = long.MinValue;

        /// <summary>The state is read again when the rows are built at least this long after the last read (Settings opening).</summary>
        private const long SystemButtonReadAgainMs = 10_000;

        /// <summary>Subscribes to the device's set-up, if it has one; the rows live as long as the shell page.</summary>
        private void RegisterSystemButtonSetup()
        {
            try { _systemButtonSetup = ControllerMap.SystemButton?.Setup; }
            catch (Exception ex) { DebugLogger.Log("[SystemButton] couldn't find the system button's set-up: " + ex.Message); }
            if (_systemButtonSetup is not { } setup) return;
            Host.Lifetime.On(() => setup.Changed += OnSystemButtonSetupChanged, () => setup.Changed -= OnSystemButtonSetupChanged,
                "ISystemButtonSetup.Changed");
            // A repair at start may have come before this subscription.
            _dispatcher.TryEnqueue(SayRepairedOnce);
        }

        /// <summary>The repair's toast was shown this session (once, whichever shell page saw it first).</summary>
        private static bool s_repairSaid;

        /// <summary>
        /// Scarlett found its set-up turned dangerous (something switched the driver's mode, hiding the controller from
        /// games) and gave the controller back by itself (ISystemButtonSetup.Repaired): said once, in a toast.
        /// </summary>
        private void SayRepairedOnce()
        {
            if (s_repairSaid || _systemButtonSetup is not { } setup) return;
            bool repaired;
            try { repaired = setup.Repaired; }
            catch { return; }
            if (!repaired) return;
            s_repairSaid = true;
            Host.ShowToast(L10n.Get("SystemButtonSetupRepaired"));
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
        /// the state is read again in the background when Settings opens, and the rows follow when it changes.
        /// </summary>
        private IEnumerable<PadRow> SystemButtonRows(ISystemButton? button)
        {
            if (button?.Setup is not { } setup) yield break;
            var state = SetupState(setup);
            _systemButtonShown = state;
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
                        Detail = L10n.Format("SystemButtonSetupInUse0", name),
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
        /// The set-up's state changed (raised on any thread): Settings is built again when it shows something else now;
        /// otherwise the rows read their values again, so the spinner follows a set-up starting or ending. Rows that
        /// weren't built since the last change are left alone.
        /// </summary>
        private void OnSystemButtonSetupChanged() => _dispatcher.TryEnqueue(() =>
        {
            SayRepairedOnce();
            if (_systemButtonShown is not { } shown || _systemButtonSetup is not { } setup) return;
            if (shown == SetupState(setup)) Settings.Refresh();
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

        /// <summary>The set-up, once confirmed: one admin prompt; done asks Restart now or Restart later, anything else says why in a toast.</summary>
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
            ShowSystemButtonResult(result, name, removal: false);
        }

        /// <summary>The removal, once confirmed: one admin prompt; done asks Restart now or Restart later, anything else says why in a toast.</summary>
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
            ShowSystemButtonResult(result, name, removal: true);
        }

        /// <summary>Done: the working toast goes and the restart question comes. Anything else: why, in a toast (errors in red).</summary>
        private void ShowSystemButtonResult(SystemButtonSetupResult result, string name, bool removal)
        {
            if (result == SystemButtonSetupResult.Done)
            {
                Host.HideToast();
                AskSystemButtonRestart(SystemButtonSetUpMessage(result, name, removal));
                return;
            }
            Host.ShowToast(SystemButtonSetUpMessage(result, name, removal),
                result is SystemButtonSetupResult.Declined or SystemButtonSetupResult.AlreadyRunning ? NoticeKind.Info : NoticeKind.Error);
        }

        /// <summary>
        /// After a set-up or removal: Restart now or Restart later (the default, and B). Only Restart now restarts. Over
        /// a game, or with Scarlett not in front, it is a toast instead: the row offers Restart now until the restart.
        /// </summary>
        private void AskSystemButtonRestart(string question)
        {
            question = WithSuspendedGames(question);
            if (!Host.LauncherIsActive)
            {
                Host.ShowToast(question);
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
            Host.OpenSettingsPage(page, L10n.Get("Restart"));
        }

        /// <summary>A on the row while a change waits for the restart: asks, then restarts.</summary>
        private void ConfirmSystemButtonRestart(string question) =>
            Host.Confirm(PanelSide.Full, WithSuspendedGames(question), L10n.Get("RestartNow"), PowerActions.Restart);

        /// <summary>The question, with "Your suspended games will close." when a game is frozen in Quick Resume.</summary>
        internal static string WithSuspendedGames(string question) =>
            QuickResume.HasSuspendedGames ? question + "\n\n" + L10n.Get("SystemButtonSetupSuspendedGamesClose") : question;

        /// <summary>
        /// What a set-up or removal came to, in words (also the update screen's page, FeatureSteps.SystemButton.cs).
        /// <paramref name="name"/> is the button's name.
        /// </summary>
        internal static string SystemButtonSetUpMessage(SystemButtonSetupResult result, string name, bool removal) => result switch
        {
            SystemButtonSetupResult.Done => L10n.Format(removal ? "SystemButtonSetupRemoved0" : "SystemButtonSetupDone0", name),
            SystemButtonSetupResult.Declined => L10n.Get("SystemButtonSetupDeclined"),
            SystemButtonSetupResult.AlreadyRunning => L10n.Get("SystemButtonSetupAlreadyRunning"),
            SystemButtonSetupResult.InUseByAnotherApp => L10n.Format("SystemButtonSetupInUse0", name),
            SystemButtonSetupResult.InstallerFailed => L10n.Get("SystemButtonSetupInstallerFailed"),
            SystemButtonSetupResult.FileCheckFailed => L10n.Get("SystemButtonSetupFileCheckFailed"),
            _ => L10n.Get(removal ? "SystemButtonSetupRemoveFailed" : "SystemButtonSetupFailed"),
        };
    }
}
