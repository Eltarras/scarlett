using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Devices;
using Scarlett.Surfaces;
using Scarlett.Theming;
using System;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    // The update screen's page for the system button's set-up (0.2.8, experimental): on a device whose system button
    // Windows' shell takes (the Xbox Allys' Xbox button, ISystemButton.Setup), keep it from Windows so it opens Quick
    // access, or what Settings → Controller sets, instead of Game Bar. Update screen only, never first-run setup, and only
    // once the set-up's state is known and it can run (not installed, or installed with nothing of anyone's in it). Set up
    // now runs the set-up on A (one admin prompt); once done, "Open Quick access instead of Game Bar" is on (the Quick
    // access page's answer can't turn it off again: ApplyQuickAccess) and the page offers Restart now or Restart later.
    // Restart now finishes the screen (the Discord invitation waits for the next update) and Apply restarts the device.

    internal sealed partial class FeatureSteps
    {
        private bool _systemButtonRunning;
        /// <summary>The set-up ran here and is done: the page's buttons are Restart now and Restart later.</summary>
        private bool _systemButtonDone;
        /// <summary>Restart now was pressed: the screen finishes at once, and Apply restarts the device.</summary>
        private bool _systemButtonRestart;
        /// <summary>The page was put on screen since the screen opened.</summary>
        private bool _systemButtonShown;
        /// <summary>Why the last set-up didn't finish (shown as the hint until the next try); null for the usual hint.</summary>
        private string? _systemButtonHint;
        /// <summary>The set-up done here turned Quick access in place of Game Bar on (the done hint says so).</summary>
        private bool _systemButtonQuickAccessOn;
        private Button? _systemButtonPrimary, _systemButtonSecondary;
        /// <summary>The set-up being watched while the screen is up, and the handler on its Changed.</summary>
        private ISystemButtonSetup? _systemButtonWatched;
        private Action? _systemButtonChanged;

        /// <summary>Back to the start, as the screen opens (Load).</summary>
        private void LoadSystemButton()
        {
            _systemButtonRunning = _systemButtonDone = _systemButtonRestart = _systemButtonShown = _systemButtonQuickAccessOn = false;
            _systemButtonHint = null;
        }

        /// <summary>The device's system button, or null where it has none (or the device profile has no buttons).</summary>
        private static ISystemButton? SystemButtonHere()
        {
            try { return ControllerMap.SystemButton; }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Update] couldn't find the system button: {ex.Message}");
                return null;
            }
        }

        /// <summary>The set-up of the device's system button, or null where it can't be set up from Scarlett.</summary>
        private static ISystemButtonSetup? SystemButtonSetupHere() => SystemButtonHere()?.Setup;

        /// <summary>The button's name ("Xbox button"); the Xbox Allys' in a dev preview on a device without one.</summary>
        private static string SystemButtonName() => L10n.Get(SystemButtonHere()?.NameKey ?? "DeviceButtonXbox");

        /// <summary>The update screen, on a handheld whose system button can be set up from Scarlett.</summary>
        internal bool SystemButtonCanRun(bool livingRoom) => !_setup && !livingRoom && SystemButtonSetupHere() != null;

        /// <summary>
        /// The page belongs in the update screen: the set-up's state is known and it can run (NotInstalled, NotSetUp), or
        /// it was done here (the page then offers the restart). Always in the dev preview; never in first-run setup.
        /// </summary>
        internal bool WantsSystemButton
        {
            get
            {
                if (_setup) return false;
                if (_preview || _systemButtonDone) return true;
                try
                {
                    return SystemButtonSetupHere() is { Known: true } setup
                        && setup.State is SystemButtonSetupState.NotInstalled or SystemButtonSetupState.NotSetUp;
                }
                catch (Exception ex)
                {
                    DebugLogger.Log($"{_log} couldn't tell where the system button's set-up stands: {ex.Message}");
                    return false;
                }
            }
        }

        /// <summary>The Discord invitation ends the screen, unless Restart now on the system button's page ends it first.</summary>
        internal bool WantsDiscord => !_systemButtonRestart;

        /// <summary>
        /// The update screen may record the page as offered: always where the set-up can't run here; otherwise only once
        /// its state is known, and the page was shown if it was wanted. Until then it stays unseen and comes after the
        /// next update.
        /// </summary>
        internal bool SystemButtonSettled
        {
            get
            {
                if (_setup || _preview || _host.LivingRoom) return true;
                try
                {
                    if (SystemButtonSetupHere() is not { } setup) return true;
                    return setup.Known && (!WantsSystemButton || _systemButtonShown);
                }
                catch { return true; }
            }
        }

        /// <summary>
        /// Reads the set-up's state again and counts the pages again each time it changes, so the page comes once the
        /// state is known. Started and stopped with <see cref="WatchPanelOff"/>, as the update screen opens and goes.
        /// </summary>
        private void WatchSystemButton()
        {
            StopWatchingSystemButton();
            if (_setup || _preview || SystemButtonSetupHere() is not { } setup) return;
            var ui = DispatcherQueue.GetForCurrentThread();
            if (ui == null) return;
            _systemButtonWatched = setup;
            // Raised on any thread.
            _systemButtonChanged = () => ui.TryEnqueue(() =>
            {
                _host.PagesChanged();
                DrawSystemButton();
            });
            setup.Changed += _systemButtonChanged;
            try { setup.Refresh(); }
            catch (Exception ex) { DebugLogger.Log($"{_log} couldn't read the system button's set-up again: {ex.Message}"); }
        }

        private void StopWatchingSystemButton()
        {
            if (_systemButtonWatched != null && _systemButtonChanged != null) _systemButtonWatched.Changed -= _systemButtonChanged;
            _systemButtonWatched = null;
            _systemButtonChanged = null;
        }

        /// <summary>Settings → In game, where the row is, for the hints and the text.</summary>
        private static string InGameSettingsPlace() => SettingsPlaces.Path(L10n.Get("Settings"), L10n.Get("InGame"));

        /// <summary>
        /// What Windows does with the button now and what Scarlett can do instead, what gets installed (or set up, when
        /// HidHide is there already) and what it hides from whom, and the one approval and the restart; the warning about
        /// the Xbox Synthetic Gamepad Bus where Windows has it. Set up now runs the set-up here; Not now goes on.
        /// </summary>
        private UIElement RenderSystemButton()
        {
            _systemButtonShown = true;
            var setup = SystemButtonSetupHere();
            string name = SystemButtonName();
            var state = setup?.State ?? SystemButtonSetupState.NotInstalled;
            var page = Heading(L10n.Format("SystemButtonSetupRow0", name),
                L10n.Format("SystemButtonPageBody01", name, SettingsPlaces.Path(L10n.Get("Settings"), L10n.Get("Controller"))));
            page.Children.Add(OnboardingPage.Benefit(L10n.Get("SystemButtonPageWhat"),
                L10n.Format(state == SystemButtonSetupState.NotSetUp ? "SystemButtonPageWhatInstalledDescription0" : "SystemButtonPageWhatDescription0",
                    InGameSettingsPlace())));
            page.Children.Add(OnboardingPage.Benefit(L10n.Get("PanelOffApproval"), L10n.Get("SystemButtonPageApprovalDescription")));
            if (state == SystemButtonSetupState.NotInstalled && setup != null && InGameSettingsRows.SyntheticBus(setup))
                page.Children.Add(OnboardingPage.Text(L10n.Get("SystemButtonSetupSyntheticBus"), TypeRamp.Body, OnboardingPage.Muted));

            _systemButtonPrimary = _host.AddAction("", SystemButtonPrimary, primary: true);
            _systemButtonSecondary = _host.AddAction("", SystemButtonSecondary);
            _host.InitialFocus = _systemButtonPrimary;
            _host.AddBack();
            DrawSystemButton();
            return OnboardingPage.Split(page, ShellPreview.Device(ShellPreview.OverGame(true), padding: 24));
        }

        /// <summary>The buttons' words and the hint, as things stand: Set up now / Not now, then Restart now / Restart later.</summary>
        private void DrawSystemButton()
        {
            if (!_host.IsOnScreen(SystemButtonId)) return;
            if (_systemButtonPrimary != null) _systemButtonPrimary.Content = L10n.Get(_systemButtonDone ? "RestartNow" : "SetUpNow");
            if (_systemButtonSecondary != null) _systemButtonSecondary.Content = L10n.Get(_systemButtonDone ? "RestartLater" : "NotNow");
            string name = SystemButtonName();
            _host.SetHint(_systemButtonRunning ? L10n.Get("SystemButtonSetupApprovePrompt")
                : _systemButtonDone ? InGameSettingsRows.WithSuspendedGames(InGameSettingsRows.SystemButtonDoneMessage(name, _systemButtonQuickAccessOn))
                : _systemButtonHint ?? L10n.Format("SystemButtonPageLater0", InGameSettingsPlace()));
        }

        /// <summary>A: set up, or once it is done, restart now.</summary>
        private void SystemButtonPrimary()
        {
            if (_systemButtonRunning) return;
            if (!_systemButtonDone)
            {
                _ = SetUpSystemButtonAsync();
                return;
            }
            DebugLogger.Log($"{_log} system button set-up: restart now");
            _systemButtonRestart = true;
            _host.PagesChanged();
            _host.Next();
        }

        /// <summary>Not now (before the set-up) or Restart later (after it): on to the next page.</summary>
        private void SystemButtonSecondary()
        {
            if (_systemButtonRunning) return;
            DebugLogger.Log($"{_log} system button set-up: {(_systemButtonDone ? "restart later" : "not now")}");
            _host.Next();
        }

        /// <summary>
        /// The set-up, not while a game is frozen in Quick Resume (the restart that finishes it would close it): one admin
        /// prompt; done turns Quick access in place of Game Bar on and offers the restart, anything else stays and says
        /// why. Either way the page's first button has the focus again (the admin prompt took it). Never a prompt, or a
        /// setting changed, from the dev preview.
        /// </summary>
        private async Task SetUpSystemButtonAsync()
        {
            if (_systemButtonRunning) return;
            if (QuickResume.HasSuspendedGames)
            {
                _systemButtonHint = L10n.Get("SystemButtonSetupCloseSuspendedGames");
                DrawSystemButton();
                return;
            }
            _systemButtonRunning = true;
            _systemButtonHint = null;
            try
            {
                if (_preview)
                {
                    // Only ever seen by a developer: never an admin prompt or a driver install from a preview.
                    DebugLogger.Log($"{_log} dev preview: would ask for admin to set up the system button");
                    _systemButtonDone = true;
                    _systemButtonQuickAccessOn = !SettingsStore.Data.QuickAccessReplacesGameBar;
                    return;
                }
                if (SystemButtonSetupHere() is not { } setup)
                {
                    _systemButtonHint = L10n.Get("SystemButtonSetupFailed");
                    return;
                }
                DrawSystemButton();
                DebugLogger.Log($"{_log} system button set-up: asking for admin");
                var result = await setup.SetUpAsync();
                DebugLogger.Log($"{_log} system button set-up: {result}");
                if (result == SystemButtonSetupResult.Done)
                {
                    _systemButtonDone = true;
                    _systemButtonQuickAccessOn = InGameSettingsRows.TurnOnQuickAccessForSystemButton();
                    // The Quick access page, before or after this one, shows the answer the set-up gave (only when it is on).
                    if (SettingsStore.Data.QuickAccessReplacesGameBar) _quickAccess = true;
                }
                else _systemButtonHint = InGameSettingsRows.SystemButtonSetUpMessage(result, SystemButtonName(), removal: false, InGameSettingsRows.InTheWay(setup));
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"{_log} system button set-up crashed: {ex.Message}");
                _systemButtonHint = L10n.Get("SystemButtonSetupFailed");
            }
            finally
            {
                _systemButtonRunning = false;
                _host.PagesChanged();
                DrawSystemButton();
                FocusSystemButtonPrimary();
            }
        }

        /// <summary>
        /// The page's first button (Restart now once the set-up is done) takes the focus again once the set-up has
        /// finished: the admin prompt took it, and the page isn't drawn again. After the page's own layout pass.
        /// </summary>
        private void FocusSystemButtonPrimary()
        {
            if (_systemButtonPrimary is not { } primary || !_host.IsOnScreen(SystemButtonId)) return;
            primary.DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (_host.IsOnScreen(SystemButtonId) && ReferenceEquals(primary, _systemButtonPrimary)) primary.Focus(FocusState.Keyboard);
            });
        }

        /// <summary>
        /// Restart now was pressed: the device restarts once the screen has finished and saved what was seen (queued
        /// behind it on the UI thread). Never from the dev preview.
        /// </summary>
        private void ApplySystemButton()
        {
            if (!_systemButtonRestart) return;
            if (_preview)
            {
                DebugLogger.Log($"{_log} dev preview: would restart the device to finish the system button's set-up");
                return;
            }
            DebugLogger.Log($"{_log} restarting the device to finish the system button's set-up");
            if (DispatcherQueue.GetForCurrentThread() is { } ui) ui.TryEnqueue(PowerActions.Restart);
            else PowerActions.Restart();
        }
    }
}
