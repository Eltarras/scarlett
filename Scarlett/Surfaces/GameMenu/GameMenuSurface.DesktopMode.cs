using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Quick access in desktop mode (DesktopMode: Xbox mode is off and Scarlett runs in the background with its window on
    /// the taskbar). The card is the same; what differs is decided by DesktopModeRules and reached through the shell
    /// (<see cref="IShellHost.InDesktopMode"/>, <see cref="IShellHost.BackToScarlett"/>, <see cref="IShellHost.CloseScarlett"/>):
    /// Back to Scarlett stands where Home does, the header names the bare desktop, and anything that needs Scarlett's
    /// window goes Back to Scarlett first with that action waiting.
    /// </summary>
    internal sealed partial class GameMenuSurface
    {
        /// <summary>The card is open beside the desktop or an app in desktop mode (the model's Desktop fact).</summary>
        private bool _menuOnDesktop => _model.Desktop;

        /// <summary>The card's header names the bare desktop ("Desktop") rather than a program (DesktopModeRules.HeaderIsDesktop).</summary>
        private bool _menuDesktopHeader;

        /// <summary>
        /// In desktop mode, an action that needs Scarlett's window (DesktopModeRules.ForCardAction) goes Back to Scarlett
        /// first: the card closes at once, Windows asks to enter Xbox mode where Scarlett left it, and
        /// <paramref name="then"/> runs once Scarlett's window is back (nothing happens if the user stays on the desktop).
        /// True when it went that way; false when the action runs where it is, as everywhere else.
        /// </summary>
        private bool BackToScarlettFirst(DesktopCardAction action, Action? then)
        {
            if (!_menuInQuickWindow || DesktopModeRules.ForCardAction(_host.InDesktopMode, action) != DesktopCardRoute.BackToScarlettFirst) return false;
            DebugLogger.Log($"[DesktopMode] Quick access: {action} needs Scarlett's window, going Back to Scarlett first");
            CloseQuickMenu("back to Scarlett", giveBack: false, atOnce: true);
            _host.BackToScarlett(then);
            return true;
        }

        /// <summary>
        /// Minimize Scarlett, on the desktop: to the taskbar at once, with nothing to ask, as coming back is one press. A
        /// game under the menu goes on: it is what the player minimizes Scarlett for, or is behind it either way.
        /// </summary>
        private void MenuMinimize()
        {
            if (_menuHome) HideGameMenu();
            else ResumeFromMenu();
            _host.ExitToDesktop();
        }

        /// <summary>The Back to Scarlett tile (and the Power card's row): the card closes and Scarlett comes back, at Home in Xbox mode.</summary>
        private void DesktopBackToScarlett()
        {
            DebugLogger.Log("[DesktopMode] Quick access: Back to Scarlett");
            if (_menuInQuickWindow) CloseQuickMenu("back to Scarlett", giveBack: false, atOnce: true);
            else HideGameMenu();
            _host.BackToScarlett(null);
        }

        /// <summary>
        /// Close Scarlett, after the menu's question: on the desktop, in the background or open, it closes for good
        /// (<paramref name="desktopMode"/>), elsewhere (a living-room PC, the dev modes) the old desktop mode path, which
        /// only ever closed it. With games in Quick Resume the question says what becomes of them
        /// (<see cref="DesktopQuestions.Close"/>).
        /// </summary>
        private void MenuAskCloseScarlett(bool desktopMode)
        {
            Action close = desktopMode ? _host.CloseScarlett : _host.ExitToDesktop;
            void Leave(Action then)
            {
                if (_menuHome) HideGameMenu();
                else ResumeFromMenu(unpause: false);
                then();
            }
            // Scarlett has the device from Armoury Crate, which stays off when Scarlett closes: say so, and offer it back.
            var app = ControlSwitchFlow.BackOnClose;
            AskInMenu(L10n.Get("CloseScarlettQuestion"), ControlSwitchFlow.CloseText(app), L10n.Get("CloseScarlett"), () => Leave(close),
                other: app is { } back ? (ControlSwitchFlow.CloseAndTurnOnText(back), () => Leave(() => _host.GiveBackAndClose(close))) : null);
        }

        /// <summary>
        /// A suspended row of the Resume list after Back to Scarlett: woken behind the resume screen as Home's Resume does (a game
        /// running behind Home suspended first when Settings say so).
        /// </summary>
        private void ResumeAfterDesktop(string key)
        {
            if (LibraryService.Games.FirstOrDefault(x => x.Key == key) is not { } next)
            {
                // It left the library while it was frozen: no resume screen, as that shows the library's art.
                _ = ResumeOrSayAsync(key, QuickResume.Games.FirstOrDefault(x => x.Key == key)?.Name, TimeSpan.Zero);
                return;
            }
            _ = _host.ResumeSuspendedAsync(next); // suspends a game running behind Home first, when Settings say so
        }

        /// <summary>Suspend after Back to Scarlett: the game goes into Quick Resume and Home shows it, as Suspend from the menu does.</summary>
        private void SuspendAfterDesktop(Game game)
        {
            var error = QuickResume.Suspend(game, paused: false);
            if (error != null) ShowToast(L10n.Format("CantSuspend0", error), NoticeKind.Error);
            else ShowSuspendedOnHome(game);
        }
    }
}
