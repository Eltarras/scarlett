using Scarlett.Extensions;
using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class DesktopModeRulesTests
    {
        private static readonly IntPtr Game = new(0x1234), Shell = new(0x10010), Nothing = IntPtr.Zero;
        private const int OwnPid = 4242, GamePid = 777;

        [Fact]
        public void TheBackgroundStateNeedsSetupDoneAndAnXboxModeHome()
        {
            Assert.True(DesktopModeRules.MayRunInBackground(onboarded: true, updateShowing: false, setupShowing: false, livingRoom: false, devMode: false));
            Assert.False(DesktopModeRules.MayRunInBackground(onboarded: false, updateShowing: false, setupShowing: false, livingRoom: false, devMode: false));
            Assert.False(DesktopModeRules.MayRunInBackground(onboarded: true, updateShowing: true, setupShowing: false, livingRoom: false, devMode: false));
            Assert.False(DesktopModeRules.MayRunInBackground(onboarded: true, updateShowing: false, setupShowing: true, livingRoom: false, devMode: false));
            Assert.False(DesktopModeRules.MayRunInBackground(onboarded: true, updateShowing: false, setupShowing: false, livingRoom: true, devMode: false));
            Assert.False(DesktopModeRules.MayRunInBackground(onboarded: true, updateShowing: false, setupShowing: false, livingRoom: false, devMode: true));
        }

        [Fact]
        public void AStartHeldBackUntilTheSwitchToTheDesktopDoesNotReopenScarlett()
        {
            Assert.True(DesktopModeRules.OpensAtSignIn(livingRoom: true, ranSinceSignIn: false));
            Assert.False(DesktopModeRules.OpensAtSignIn(livingRoom: true, ranSinceSignIn: true));
            Assert.False(DesktopModeRules.OpensAtSignIn(livingRoom: false, ranSinceSignIn: false));
        }

        [Fact]
        public void SwitchToDesktopStaysInTheBackgroundWhetherOrNotXboxModeIsOn()
        {
            Assert.Equal(DesktopSwitch.Background, DesktopModeRules.ForSwitch(mayRunInBackground: true, xboxModeOn: true));
            // Xbox mode already off, or a device without it: to the taskbar, with nothing to ask Windows.
            Assert.Equal(DesktopSwitch.Minimize, DesktopModeRules.ForSwitch(mayRunInBackground: true, xboxModeOn: false));
            // A living-room PC, the dev modes, setup: closing, as before.
            Assert.Equal(DesktopSwitch.Quit, DesktopModeRules.ForSwitch(mayRunInBackground: false, xboxModeOn: true));
            Assert.Equal(DesktopSwitch.Quit, DesktopModeRules.ForSwitch(mayRunInBackground: false, xboxModeOn: false));
        }

        private static readonly TimeSpan LongAgo = TimeSpan.FromHours(1);

        [Fact]
        public void APlainStartTurnsXboxModeOnUnlessScarlettOpensOnTheDesktop()
        {
            Assert.True(DesktopModeRules.StartTurnsXboxModeOn(xboxModeOn: false, fromLink: false, devSkip: false, livingRoom: false, opensOnDesktop: false));
            Assert.False(DesktopModeRules.StartTurnsXboxModeOn(xboxModeOn: false, fromLink: false, devSkip: false, livingRoom: false, opensOnDesktop: true));
            // As before: in Xbox mode already (whatever the setting says), a link or a file, the dev modes, a living-room PC.
            Assert.False(DesktopModeRules.StartTurnsXboxModeOn(xboxModeOn: true, fromLink: false, devSkip: false, livingRoom: false, opensOnDesktop: false));
            Assert.False(DesktopModeRules.StartTurnsXboxModeOn(xboxModeOn: true, fromLink: false, devSkip: false, livingRoom: false, opensOnDesktop: true));
            Assert.False(DesktopModeRules.StartTurnsXboxModeOn(xboxModeOn: false, fromLink: true, devSkip: false, livingRoom: false, opensOnDesktop: false));
            Assert.False(DesktopModeRules.StartTurnsXboxModeOn(xboxModeOn: false, fromLink: false, devSkip: true, livingRoom: false, opensOnDesktop: false));
            Assert.False(DesktopModeRules.StartTurnsXboxModeOn(xboxModeOn: false, fromLink: false, devSkip: false, livingRoom: true, opensOnDesktop: false));
        }

        [Fact]
        public void ComingBackLeadsWhereScarlettLeftFrom()
        {
            Assert.True(DesktopModeRules.ReturnsToXboxMode(leftXboxMode: true, opensOnDesktop: false));
            // Minimized on the desktop: back there, also when Scarlett usually opens in Xbox mode (it was opened by a link).
            Assert.False(DesktopModeRules.ReturnsToXboxMode(leftXboxMode: false, opensOnDesktop: false));
            Assert.False(DesktopModeRules.ReturnsToXboxMode(leftXboxMode: true, opensOnDesktop: true));
            Assert.False(DesktopModeRules.ReturnsToXboxMode(leftXboxMode: false, opensOnDesktop: true));
        }

        /// <summary>The window going to the taskbar or coming back on the desktop, but for what a test changes.</summary>
        private static DesktopWindowStep Window(bool minimized, bool active, bool xboxModeOn = false, bool switching = false,
            bool mayRunInBackground = true, TimeSpan? sinceLeftXboxMode = null) =>
            DesktopModeRules.ForWindow(minimized, active, xboxModeOn, switching, mayRunInBackground, sinceLeftXboxMode ?? LongAgo);

        [Fact]
        public void MinimizedOnTheDesktopItKeepsRunningAndOpenedAgainItIsBack()
        {
            Assert.Equal(DesktopWindowStep.EnterBackground, Window(minimized: true, active: false));
            Assert.Equal(DesktopWindowStep.ComeBack, Window(minimized: false, active: true));
            // Its own minimize and restore, seen once more: it knows.
            Assert.Equal(DesktopWindowStep.Nothing, Window(minimized: true, active: true));
            Assert.Equal(DesktopWindowStep.Nothing, Window(minimized: false, active: false));
        }

        [Fact]
        public void TheWindowSaysNothingInXboxModeDuringASwitchOrWithoutABackground()
        {
            foreach (bool minimized in new[] { true, false })
                foreach (bool active in new[] { true, false })
                {
                    Assert.Equal(DesktopWindowStep.Nothing, Window(minimized, active, xboxModeOn: true));
                    Assert.Equal(DesktopWindowStep.Nothing, Window(minimized, active, switching: true));
                }
            // A living-room PC, setup: an app minimized, as before.
            Assert.Equal(DesktopWindowStep.Nothing, Window(minimized: true, active: false, mayRunInBackground: false));
        }

        [Fact]
        public void WindowsPuttingTheDesktopBackDoesNotReturnToXboxMode()
        {
            Assert.Equal(DesktopWindowStep.MinimizeAgain, Window(minimized: false, active: true, sinceLeftXboxMode: TimeSpan.Zero));
            Assert.Equal(DesktopWindowStep.MinimizeAgain, Window(minimized: false, active: true, sinceLeftXboxMode: DesktopModeRules.LeaveSettle - TimeSpan.FromMilliseconds(1)));
            Assert.Equal(DesktopWindowStep.ComeBack, Window(minimized: false, active: true, sinceLeftXboxMode: DesktopModeRules.LeaveSettle));
        }

        /// <summary>A close in Xbox mode with Scarlett as its home and the launcher on screen, but for what a test changes.</summary>
        private static DesktopClose CloseInXboxMode(bool windowsEnding = false, bool xboxModeOn = true, bool homeApp = true, bool switching = false,
            bool asking = false, TimeSpan? sinceLastClose = null, bool canAsk = true, bool mayRunInBackground = true, bool inBackground = false) =>
            DesktopModeRules.ForClose(windowsEnding, xboxModeOn, homeApp, switching, asking, sinceLastClose ?? LongAgo, canAsk, mayRunInBackground, inBackground);

        /// <summary>The same on the desktop, Xbox mode off (which has no home app then).</summary>
        private static DesktopClose CloseOnTheDesktop(bool switching = false, bool asking = false, TimeSpan? sinceLastClose = null,
            bool canAsk = true, bool mayRunInBackground = true, bool inBackground = false) =>
            CloseInXboxMode(xboxModeOn: false, homeApp: false, switching: switching, asking: asking, sinceLastClose: sinceLastClose,
                canAsk: canAsk, mayRunInBackground: mayRunInBackground, inBackground: inBackground);

        [Fact]
        public void ClosingInXboxModeAsksFirst()
        {
            Assert.Equal(DesktopClose.Ask, CloseInXboxMode());
            // Again soon after a Cancel: a new question, not an answer.
            Assert.Equal(DesktopClose.Ask, CloseInXboxMode(sinceLastClose: TimeSpan.Zero));
        }

        [Fact]
        public void ClosingWithAnotherAppAsXboxModesHomeClosesAtOnce() =>
            // Nothing starts Scarlett again, and Xbox mode isn't Scarlett's to leave.
            Assert.Equal(DesktopClose.Close, CloseInXboxMode(homeApp: false));

        [Fact]
        public void ClosingOnTheDesktopAsksTooAndThenJustCloses()
        {
            Assert.Equal(DesktopClose.Ask, CloseOnTheDesktop());
            Assert.Equal(DesktopClose.Ask, CloseOnTheDesktop(sinceLastClose: TimeSpan.Zero));
            // Closing again is the answer, a held press isn't; there is no Xbox mode to leave.
            Assert.Equal(DesktopClose.Close, CloseOnTheDesktop(asking: true));
            Assert.Equal(DesktopClose.Ignore, CloseOnTheDesktop(asking: true, sinceLastClose: TimeSpan.FromMilliseconds(1050)));
            // A game starting, the sleep screen…: at once, as before.
            Assert.Equal(DesktopClose.Close, CloseOnTheDesktop(canAsk: false));
            Assert.Equal(DesktopClose.Ignore, CloseOnTheDesktop(switching: true));
        }

        [Fact]
        public void ClosedFromTheTaskbarWhileMinimizedItClosesWithoutOpening()
        {
            Assert.Equal(DesktopClose.Close, CloseOnTheDesktop(inBackground: true));
            Assert.Equal(DesktopClose.Close, CloseOnTheDesktop(inBackground: true, canAsk: false));
            // Also while Back to Scarlett is under way.
            Assert.Equal(DesktopClose.Close, CloseOnTheDesktop(inBackground: true, switching: true));
        }

        [Fact]
        public void OnALivingRoomPCOrInSetupTheDesktopCloseIsAsBefore()
        {
            foreach (bool switching in new[] { true, false })
                foreach (bool asking in new[] { true, false })
                    Assert.Equal(DesktopClose.Close, CloseOnTheDesktop(switching: switching, asking: asking, sinceLastClose: TimeSpan.Zero, mayRunInBackground: false));
        }

        [Fact]
        public void WindowsEndingTheSessionIsNeverHeldUp()
        {
            foreach (bool xboxModeOn in new[] { true, false })
                foreach (bool switching in new[] { true, false })
                    foreach (bool asking in new[] { true, false })
                        foreach (bool canAsk in new[] { true, false })
                            Assert.Equal(DesktopClose.Close, CloseInXboxMode(windowsEnding: true, xboxModeOn: xboxModeOn, switching: switching,
                                asking: asking, sinceLastClose: TimeSpan.Zero, canAsk: canAsk));
        }

        [Fact]
        public void ClosingAgainAnswersTheQuestionButAHeldPressDoesNot()
        {
            Assert.Equal(DesktopClose.LeaveAndClose, CloseInXboxMode(asking: true));
            Assert.Equal(DesktopClose.LeaveAndClose, CloseInXboxMode(asking: true, sinceLastClose: DesktopModeRules.CloseRepeat));
            // Alt + F4 held down: Windows waits up to a second before the first repeat, then sends one every few hundredths.
            Assert.Equal(DesktopClose.Ignore, CloseInXboxMode(asking: true, sinceLastClose: TimeSpan.FromMilliseconds(1050)));
            Assert.Equal(DesktopClose.Ignore, CloseInXboxMode(asking: true, sinceLastClose: TimeSpan.FromMilliseconds(30)));
            Assert.Equal(DesktopClose.Ignore, CloseInXboxMode(asking: true, sinceLastClose: DesktopModeRules.CloseRepeat - TimeSpan.FromMilliseconds(1)));
        }

        [Fact]
        public void WhereItCantAskItLeavesXboxModeAndCloses()
        {
            // A game starting, the sleep screen, a menu over a game…
            Assert.Equal(DesktopClose.LeaveAndClose, CloseInXboxMode(canAsk: false));
            // First-run setup, the update page, a living-room PC: no desktop mode to offer.
            Assert.Equal(DesktopClose.LeaveAndClose, CloseInXboxMode(mayRunInBackground: false));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void StayingInXboxModeKeepsScarlettOpenAndInControl(bool givesBack) =>
            // Windows asked, and the player stayed: nothing was given back, and nothing closes.
            Assert.Equal(DesktopCloseNext.StayOpen, DesktopModeRules.OnceXboxModeWasAsked(left: false, stayed: true, givesBack));

        [Fact]
        public void ArmouryCrateComesBackOnOnlyOnceXboxModeIsLeft()
        {
            Assert.Equal(DesktopCloseNext.GiveBackFromTheTaskbar, DesktopModeRules.OnceXboxModeWasAsked(left: true, stayed: false, givesBack: true));
            Assert.Equal(DesktopCloseNext.Close, DesktopModeRules.OnceXboxModeWasAsked(left: true, stayed: false, givesBack: false));
            // Windows couldn't leave it, and nobody chose that: the close still goes on.
            Assert.Equal(DesktopCloseNext.GiveBackHere, DesktopModeRules.OnceXboxModeWasAsked(left: false, stayed: false, givesBack: true));
            Assert.Equal(DesktopCloseNext.Close, DesktopModeRules.OnceXboxModeWasAsked(left: false, stayed: false, givesBack: false));
        }

        [Fact]
        public void ACloseDuringASwitchChangesNothing()
        {
            Assert.Equal(DesktopClose.Ignore, CloseInXboxMode(switching: true));
            Assert.Equal(DesktopClose.Ignore, CloseInXboxMode(switching: true, asking: true));
            Assert.Equal(DesktopClose.Ignore, CloseInXboxMode(switching: true, canAsk: false));
        }

        [Fact]
        public void XboxModeTurnedOffOutsideScarlettPutsItInTheBackground()
        {
            Assert.Equal(DesktopChange.EnterBackground,
                DesktopModeRules.ForXboxModeChange(wasOn: true, xboxModeOn: false, active: false, switching: false, mayHide: true));
            // Not during first-run setup, an update or the dev modes (it stays as it is).
            Assert.Equal(DesktopChange.Nothing,
                DesktopModeRules.ForXboxModeChange(wasOn: true, xboxModeOn: false, active: false, switching: false, mayHide: false));
            // Not twice, and not on a repeated "off" (a Scarlett shown on the desktop isn't hidden).
            Assert.Equal(DesktopChange.Nothing,
                DesktopModeRules.ForXboxModeChange(wasOn: true, xboxModeOn: false, active: true, switching: false, mayHide: true));
            Assert.Equal(DesktopChange.Nothing,
                DesktopModeRules.ForXboxModeChange(wasOn: false, xboxModeOn: false, active: false, switching: false, mayHide: true));
        }

        [Fact]
        public void ALivingRoomPcHidesWhenWindowsLeavesXboxMode()
        {
            // Its own "Close Scarlett" still closes it rather than hiding it...
            Assert.False(DesktopModeRules.MayRunInBackground(onboarded: true, updateShowing: false, setupShowing: false, livingRoom: true, devMode: false));
            // ...but Windows' own switch doesn't leave the full-screen window over the desktop.
            bool mayHide = DesktopModeRules.MayHideForDesktop(onboarded: true, updateShowing: false, setupShowing: false, devMode: false);
            Assert.Equal(DesktopChange.EnterBackground,
                DesktopModeRules.ForXboxModeChange(wasOn: true, xboxModeOn: false, active: false, switching: false, mayHide: mayHide));
            Assert.False(DesktopModeRules.MayHideForDesktop(onboarded: false, updateShowing: false, setupShowing: false, devMode: false));
            Assert.False(DesktopModeRules.MayHideForDesktop(onboarded: true, updateShowing: true, setupShowing: false, devMode: false));
            Assert.False(DesktopModeRules.MayHideForDesktop(onboarded: true, updateShowing: false, setupShowing: true, devMode: false));
            Assert.False(DesktopModeRules.MayHideForDesktop(onboarded: true, updateShowing: false, setupShowing: false, devMode: true));
        }

        [Fact]
        public void ALivingRoomPcComesBackOnTheDesktop()
        {
            Assert.False(DesktopModeRules.ReturnEntersXboxMode(livingRoom: true));
            Assert.True(DesktopModeRules.ReturnEntersXboxMode(livingRoom: false));
        }

        [Fact]
        public void HiddenOnTheDesktopTheMenuButtonOpensQuickAccess()
        {
            Assert.True(DesktopModeRules.QuickMenuOutside(livingRoom: true, active: true));
            Assert.False(DesktopModeRules.QuickMenuOutside(livingRoom: true, active: false)); // Scarlett's Home, as before
            Assert.True(DesktopModeRules.QuickMenuOutside(livingRoom: false, active: false));
            Assert.True(DesktopModeRules.QuickMenuOutside(livingRoom: false, active: true));
        }

        [Fact]
        public void XboxModeTurnedOnOutsideScarlettBringsItBack()
        {
            Assert.Equal(DesktopChange.LeaveBackground,
                DesktopModeRules.ForXboxModeChange(wasOn: false, xboxModeOn: true, active: true, switching: false, mayHide: true));
            // Already up: nothing to do.
            Assert.Equal(DesktopChange.Nothing,
                DesktopModeRules.ForXboxModeChange(wasOn: false, xboxModeOn: true, active: false, switching: false, mayHide: true));
        }

        [Fact]
        public void ScarlettsOwnSwitchIsLeftToFinishItself()
        {
            foreach (bool on in new[] { true, false })
                foreach (bool active in new[] { true, false })
                    Assert.Equal(DesktopChange.Nothing,
                        DesktopModeRules.ForXboxModeChange(wasOn: !on, xboxModeOn: on, active: active, switching: true, mayHide: true));
        }

        [Fact]
        public void RedirectsInTheBackgroundGoBackToScarlettOnce()
        {
            Assert.Equal(DesktopRedirect.Show, DesktopModeRules.ForRedirect(active: false, returning: false, justReturned: false, plainHome: true));
            Assert.Equal(DesktopRedirect.Show, DesktopModeRules.ForRedirect(active: false, returning: false, justReturned: false, plainHome: false));
            Assert.Equal(DesktopRedirect.Return, DesktopModeRules.ForRedirect(active: true, returning: false, justReturned: false, plainHome: false));
            Assert.Equal(DesktopRedirect.Return, DesktopModeRules.ForRedirect(active: true, returning: false, justReturned: true, plainHome: true));
            // While one is under way (Windows relaunching the home app, the Library button's second try): left to it.
            Assert.Equal(DesktopRedirect.Ignore, DesktopModeRules.ForRedirect(active: true, returning: true, justReturned: false, plainHome: true));
            Assert.Equal(DesktopRedirect.Ignore, DesktopModeRules.ForRedirect(active: false, returning: true, justReturned: false, plainHome: true));
        }

        [Fact]
        public void JustBackAPlainLaunchOnlyBringsTheWindowForward()
        {
            Assert.Equal(DesktopRedirect.FrontOnly, DesktopModeRules.ForRedirect(active: false, returning: false, justReturned: true, plainHome: true));
            // A tab asked for (the Library button) or a link is shown as always.
            Assert.Equal(DesktopRedirect.Show, DesktopModeRules.ForRedirect(active: false, returning: false, justReturned: true, plainHome: false));
            Assert.True(DesktopModeRules.ReturnGrace > TimeSpan.Zero);
        }

        [Fact]
        public void InDesktopModeWhatNeedsScarlettsWindowGoesBackFirst()
        {
            var routes = new (DesktopCardAction Action, DesktopCardRoute Route)[]
            {
                (DesktopCardAction.SwitchToRunning, DesktopCardRoute.Here),
                (DesktopCardAction.CloseProgram, DesktopCardRoute.Here),
                (DesktopCardAction.ResumeSuspended, DesktopCardRoute.BackToScarlettFirst),
                (DesktopCardAction.StartRecent, DesktopCardRoute.BackToScarlettFirst),
                (DesktopCardAction.OpenScarlettPage, DesktopCardRoute.BackToScarlettFirst),
                (DesktopCardAction.Suspend, DesktopCardRoute.BackToScarlettFirst),
            };
            Assert.Equal(Enum.GetValues<DesktopCardAction>().Length, routes.Length);
            foreach (var (action, route) in routes)
            {
                Assert.Equal(route, DesktopModeRules.ForCardAction(active: true, action));
                // Outside desktop mode everything runs where it is.
                Assert.Equal(DesktopCardRoute.Here, DesktopModeRules.ForCardAction(active: false, action));
            }
        }

        [Fact]
        public void TheFullMenuWaitsForXboxMode()
        {
            Assert.True(DesktopModeRules.FullMenuAllowed(active: false));
            Assert.False(DesktopModeRules.FullMenuAllowed(active: true));
        }

        [Fact]
        public void OutsideDesktopModeQuickAccessOpensOverTheWindowInFrontAsBefore()
        {
            Assert.Equal(Game, DesktopModeRules.QuickMenuTarget(active: false, Game, GamePid, OwnPid, Shell));
            // Nothing in front, or Scarlett's own window: the widget (zero), whatever the shell has.
            Assert.Equal(Nothing, DesktopModeRules.QuickMenuTarget(active: false, Nothing, 0, OwnPid, Shell));
            Assert.Equal(Nothing, DesktopModeRules.QuickMenuTarget(active: false, Game, OwnPid, OwnPid, Shell));
        }

        [Fact]
        public void InDesktopModeTheDesktopStandsInForNothingInFront()
        {
            Assert.Equal(Game, DesktopModeRules.QuickMenuTarget(active: true, Game, GamePid, OwnPid, Shell));
            Assert.Equal(Shell, DesktopModeRules.QuickMenuTarget(active: true, Nothing, 0, OwnPid, Shell));
            Assert.Equal(Shell, DesktopModeRules.QuickMenuTarget(active: true, Game, 0, OwnPid, Shell));
            Assert.Equal(Shell, DesktopModeRules.QuickMenuTarget(active: true, Game, OwnPid, OwnPid, Shell));
            // No shell (explorer not running): the widget, as before.
            Assert.Equal(Nothing, DesktopModeRules.QuickMenuTarget(active: true, Nothing, 0, OwnPid, Nothing));
        }

        [Fact]
        public void AFailedCardTriesTheDesktopOnceInDesktopMode()
        {
            Assert.Equal(Shell, DesktopModeRules.FallbackTarget(active: true, failedOver: Game, Shell));
            // Failed over the desktop already, no shell, or not in desktop mode: the widget.
            Assert.Equal(Nothing, DesktopModeRules.FallbackTarget(active: true, failedOver: Shell, Shell));
            Assert.Equal(Nothing, DesktopModeRules.FallbackTarget(active: true, failedOver: Game, Nothing));
            Assert.Equal(Nothing, DesktopModeRules.FallbackTarget(active: false, failedOver: Game, Shell));
        }

        [Theory]
        [InlineData("windows.gaming:///home", "home")]
        [InlineData("windows.gaming:///library", "library")]
        [InlineData("WINDOWS.GAMING:///Home/", "home")]
        [InlineData("windows.gaming:///store", null)]
        [InlineData("scarlett://home", null)]
        public void GameBarsButtonsNameTheirTab(string link, string? tab) =>
            Assert.Equal(tab, StartArguments.GameBarTab(new Uri(link)));

        [Theory]
        [InlineData("windows.gaming:///home")]
        [InlineData("windows.gaming:///library")]
        public void StartedByAGameBarButtonScarlettComesToTheFront(string link) =>
            Assert.True(DesktopModeRules.StartsInFront(fromLink: false, StartArguments.GameBarTab(new Uri(link)), onDesktop: false));

        [Fact]
        public void APlainStartLeavesTheFrontToWindows()
        {
            // Also the restart after a crash, which may come behind the game being played.
            Assert.False(DesktopModeRules.StartsInFront(fromLink: false, gameBarTab: null, onDesktop: false));
            // As before: a link or an opened file. And any start on the desktop: a living-room PC, or where Scarlett opens there.
            Assert.True(DesktopModeRules.StartsInFront(fromLink: true, gameBarTab: null, onDesktop: false));
            Assert.True(DesktopModeRules.StartsInFront(fromLink: false, gameBarTab: null, onDesktop: true));
        }

        [Theory]
        [InlineData("Progman", true)]
        [InlineData("WorkerW", true)]
        [InlineData("Shell_TrayWnd", true)]
        [InlineData("Shell_SecondaryTrayWnd", true)]
        [InlineData("CabinetWClass", false)] // a File Explorer window is a program
        [InlineData("Chrome_WidgetWin_1", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void TheBareDesktopIsExplorersDesktopAndTaskbars(string? windowClass, bool bare) =>
            Assert.Equal(bare, DesktopModeRules.IsBareDesktop(windowClass));

        [Fact]
        public void AClickOnTheTaskbarOpensAScarlettWindowsLeftMinimized()
        {
            Assert.True(DesktopModeRules.OpensFromTaskbar(minimized: true, inFront: true, fromTaskbar: true, active: true, switching: false));
            // Windows opened it itself, or something else took the focus meanwhile.
            Assert.False(DesktopModeRules.OpensFromTaskbar(minimized: false, inFront: true, fromTaskbar: true, active: true, switching: false));
            Assert.False(DesktopModeRules.OpensFromTaskbar(minimized: true, inFront: false, fromTaskbar: true, active: true, switching: false));
            // The focus came another way, as another window closed: it stays on the taskbar.
            Assert.False(DesktopModeRules.OpensFromTaskbar(minimized: true, inFront: true, fromTaskbar: false, active: true, switching: false));
            // Not in the background (its frame pace reset), or a switch that moves the window itself is under way.
            Assert.False(DesktopModeRules.OpensFromTaskbar(minimized: true, inFront: true, fromTaskbar: true, active: false, switching: false));
            Assert.False(DesktopModeRules.OpensFromTaskbar(minimized: true, inFront: true, fromTaskbar: true, active: true, switching: true));
        }

        [Fact]
        public void TheHeaderSaysDesktopOverTheBareDesktop()
        {
            Assert.True(DesktopModeRules.HeaderIsDesktop(libraryItem: false, bareDesktopWindow: true, active: true, hasProgramName: true));
            Assert.True(DesktopModeRules.HeaderIsDesktop(libraryItem: false, bareDesktopWindow: true, active: false, hasProgramName: true));
            // In desktop mode a window with no program name to show is the desktop too; outside it, "not a game" as before.
            Assert.True(DesktopModeRules.HeaderIsDesktop(libraryItem: false, bareDesktopWindow: false, active: true, hasProgramName: false));
            Assert.False(DesktopModeRules.HeaderIsDesktop(libraryItem: false, bareDesktopWindow: false, active: false, hasProgramName: false));
            // A named program, or anything from the library, keeps its name.
            Assert.False(DesktopModeRules.HeaderIsDesktop(libraryItem: false, bareDesktopWindow: false, active: true, hasProgramName: true));
            Assert.False(DesktopModeRules.HeaderIsDesktop(libraryItem: true, bareDesktopWindow: true, active: true, hasProgramName: false));
        }

        [Fact]
        public void ThePowerCardNamesWhatTheRowDoes()
        {
            Assert.Equal(DesktopPowerRow.SwitchToDesktop, DesktopModeRules.PowerRow(active: false, mayRunInBackground: true, xboxModeOn: true));
            Assert.Equal(DesktopPowerRow.MinimizeAndClose, DesktopModeRules.PowerRow(active: false, mayRunInBackground: true, xboxModeOn: false));
            foreach (bool xboxModeOn in new[] { true, false })
            {
                Assert.Equal(DesktopPowerRow.BackAndClose, DesktopModeRules.PowerRow(active: true, mayRunInBackground: false, xboxModeOn));
                Assert.Equal(DesktopPowerRow.BackAndClose, DesktopModeRules.PowerRow(active: true, mayRunInBackground: true, xboxModeOn));
                // A living-room PC, the dev modes: the row only ever closed Scarlett.
                Assert.Equal(DesktopPowerRow.CloseOnly, DesktopModeRules.PowerRow(active: false, mayRunInBackground: false, xboxModeOn));
            }
        }
    }
}
