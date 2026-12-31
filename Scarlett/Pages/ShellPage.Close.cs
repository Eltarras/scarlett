using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Scarlett.Services;
using Scarlett.Surfaces;
using Scarlett.Surfaces.Recovery;
using Scarlett.Surfaces.Themes;
using System;
using System.Collections.Generic;

namespace Scarlett.Pages
{
    // "Close Scarlett?", asked when Scarlett's window is closed (Alt + F4, its card in Task View, the taskbar): close it, or
    // keep it running on the desktop. MainWindow holds the close meanwhile and does what is chosen
    // (DesktopModeRules.ForClose). Scarlett's own card (RecoveryCard), as it can come up over anything the launcher shows and
    // leaves it as it was on Cancel.
    public sealed partial class ShellPage
    {
        private RecoveryCard? _closeCard;

        /// <summary>"Close Scarlett?" is up.</summary>
        internal bool CloseQuestionOpen => _closeCard?.IsOpen == true;

        /// <summary>Safe mode's page, the recovery panel or "Close Scarlett?" is up: nothing behind it takes a key.</summary>
        private bool OwnCardOpen => _recoveryCard?.IsOpen == true || CloseQuestionOpen;

        /// <summary>
        /// The question can be seen and answered: the launcher is shown, and nothing that must finish or that would cover
        /// it is up (a game starting, a menu over a game, the controls being switched, the sleep screen, a rebuild, a theme
        /// preview or the Keep theme prompt, safe mode's page or the recovery panel).
        /// </summary>
        internal bool CanAskToClose =>
            _shellActive && Visibility == Visibility.Visible && !_inputHeld && _recoveryCard?.IsOpen != true
            && !LaunchUnderWay && !GameMenuOverGame && !QuickMenuOpen && _controlSwitch.Window == null
            && !Services.Sleep.SleepCoordinator.Active && !ThemeChange.TrialOn;

        /// <summary>
        /// Asks, the cursor on Close Scarlett. Cancel, B and a tap beside the card leave everything as it is. In Xbox mode
        /// (<paramref name="xboxMode"/>) either way leaves that; on the desktop Scarlett can be minimized instead. What closing
        /// means is said as in the menu and in Settings, and where Armoury Crate would stay off it can be turned back on first.
        /// </summary>
        /// <param name="giveBackAndClose">Closes with Armoury Crate back on. It is given the switch to run, which takes how to close once that is done.</param>
        internal void AskToClose(bool xboxMode, Action close, Action<Action<Action>> giveBackAndClose, Action toDesktop)
        {
            // From a text field (or a store's sign-in page) the keys would keep going there.
            if (FocusManager.GetFocusedElement(XamlRoot) is TextBox or PasswordBox or WebView2) LeaveTextBox();
            UiSound.Play(ElementSoundKind.Show);
            var app = ControlSwitchFlow.BackOnClose;
            var choices = new List<RecoveryChoice> { new(L10n.Get("CloseScarlett"), ControlSwitchFlow.CloseText(app), () => Answer("close", close)) };
            if (app is { } back)
                choices.Add(new(ControlSwitchFlow.CloseAndTurnOnText(back), null, () => Answer($"close and turn {back.Id} back on", () => giveBackAndClose(_controlSwitchFlow.GiveBackAndClose))));
            choices.Add(xboxMode
                ? new(L10n.Get("SwitchToDesktopMode"), L10n.Get("DesktopModeKeepsScarlettRunning2"), () => Answer("desktop mode", toDesktop))
                : new(L10n.Get("MinimizeScarlett"), L10n.Get("MinimizeScarlettDescription"), () => Answer("minimize", toDesktop)));
            choices.Add(new(L10n.Get("Cancel"), null, () => Answer("cancel", null)));
            (_closeCard ??= new RecoveryCard(Root, RecoveryCard.CloseLayer)).Show(fullScreen: false,
                L10n.Get("CloseScarlettQuestion"), L10n.Get(xboxMode ? "CloseScarlettInXboxMode" : "CloseScarlettOnDesktop"), choices, back: () => Answer("cancel", null));

            void Answer(string what, Action? then)
            {
                DebugLogger.Log($"[App] Close Scarlett?: {what}");
                DropCloseQuestion();
                then?.Invoke();
            }
        }

        /// <summary>Takes the question down unanswered: the window hides, a jump to a tab, the page goes.</summary>
        internal void DropCloseQuestion()
        {
            if (!CloseQuestionOpen) return;
            _closeCard!.Close();
            RefreshFocusVisuals();
        }
    }
}
