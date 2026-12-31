using System;

namespace Scarlett.Services
{
    /// <summary>What a press of "Switch to desktop mode" does (<see cref="DesktopModeRules.ForSwitch"/>).</summary>
    internal enum DesktopSwitch
    {
        /// <summary>Leave Xbox mode and stay running on the taskbar, for the buttons and Quick access on the desktop.</summary>
        Background,
        /// <summary>Xbox mode is off already: straight to the taskbar, and stay running just the same.</summary>
        Minimize,
        /// <summary>The old way: leave Xbox mode if it is on, then close Scarlett.</summary>
        Quit,
    }

    /// <summary>What Scarlett does when its window went to the taskbar or came back from it, by whatever route (<see cref="DesktopModeRules.ForWindow"/>).</summary>
    internal enum DesktopWindowStep
    {
        /// <summary>Nothing: it already knows, or the window's place says nothing here.</summary>
        Nothing,
        /// <summary>Minimized on the desktop: keep running in the background.</summary>
        EnterBackground,
        /// <summary>Opened again from the taskbar, Alt + Tab or Task View: Back to Scarlett.</summary>
        ComeBack,
        /// <summary>Windows put the window back by itself as it left Xbox mode: to the taskbar once more.</summary>
        MinimizeAgain,
    }

    /// <summary>What closing Scarlett's window (Alt + F4, its card in Task View) does (<see cref="DesktopModeRules.ForClose"/>).</summary>
    internal enum DesktopClose
    {
        /// <summary>Scarlett closes at once, as any app does.</summary>
        Close,
        /// <summary>The window stays and Scarlett asks: close, keep running on the desktop, or neither.</summary>
        Ask,
        /// <summary>The window stays until Windows has left Xbox mode, then Scarlett closes.</summary>
        LeaveAndClose,
        /// <summary>Nothing: a switch is under way already, or it is the same press held down.</summary>
        Ignore,
    }

    /// <summary>How closing Scarlett in Xbox mode goes on once Windows was asked to leave that (<see cref="DesktopModeRules.OnceXboxModeWasAsked"/>).</summary>
    internal enum DesktopCloseNext
    {
        /// <summary>The player stayed in Xbox mode: Scarlett stays open, and in control of the device.</summary>
        StayOpen,
        /// <summary>Scarlett closes.</summary>
        Close,
        /// <summary>To the taskbar, then Armoury Crate back on (an admin prompt), then Scarlett closes. Declined, it stays there.</summary>
        GiveBackFromTheTaskbar,
        /// <summary>Xbox mode couldn't be left: Armoury Crate back on from where Scarlett is, then it closes.</summary>
        GiveBackHere,
    }

    /// <summary>What Scarlett does when Windows says Xbox mode turned on or off (<see cref="DesktopModeRules.ForXboxModeChange"/>).</summary>
    internal enum DesktopChange
    {
        /// <summary>Nothing: Scarlett's own switch is under way, or the state already matches.</summary>
        Nothing,
        /// <summary>Xbox mode went off with Scarlett up: hide the window and keep running in the background.</summary>
        EnterBackground,
        /// <summary>Xbox mode came back on while in the background: show Scarlett again.</summary>
        LeaveBackground,
    }

    /// <summary>What a redirect (Scarlett started again, a link, Game Bar's or the device's Library button) does (<see cref="DesktopModeRules.ForRedirect"/>).</summary>
    internal enum DesktopRedirect
    {
        /// <summary>As always: Scarlett's window on the tab asked for.</summary>
        Show,
        /// <summary>In the background: Back to Scarlett first (Windows asks), then that tab.</summary>
        Return,
        /// <summary>A Back to Scarlett is under way already: it carries on with what it was asked for.</summary>
        Ignore,
        /// <summary>
        /// Just back from the desktop: Windows starting the home app again (the plain launch it makes on entering Xbox
        /// mode) only brings the window forward, so it doesn't close what the return just opened.
        /// </summary>
        FrontOnly,
    }

    /// <summary>A Quick access action, as far as desktop mode cares (<see cref="DesktopModeRules.ForCardAction"/>).</summary>
    internal enum DesktopCardAction
    {
        /// <summary>A Resume list row that is running: it comes to the front.</summary>
        SwitchToRunning,
        /// <summary>Closing a game or app (Close game, X on a running row): it closes where it is.</summary>
        CloseProgram,
        /// <summary>A Resume list row that is suspended: the resume screen is Scarlett's.</summary>
        ResumeSuspended,
        /// <summary>A Recent row: the loading screen is Scarlett's.</summary>
        StartRecent,
        /// <summary>One of Scarlett's pages (Settings, a controller map, Home).</summary>
        OpenScarlettPage,
        /// <summary>Suspend: the game goes into Quick Resume, which lives on Scarlett's Home.</summary>
        Suspend,
    }

    /// <summary>Where a Quick access action runs (<see cref="DesktopModeRules.ForCardAction"/>).</summary>
    internal enum DesktopCardRoute
    {
        /// <summary>Where it is, as everywhere else.</summary>
        Here,
        /// <summary>Back to Scarlett first, the action waiting until Scarlett's window is back (nothing if the user stays on the desktop).</summary>
        BackToScarlettFirst,
    }

    /// <summary>What the System tab's Power card offers in place of the plain desktop mode row (<see cref="DesktopModeRules.PowerRow"/>).</summary>
    internal enum DesktopPowerRow
    {
        /// <summary>In Xbox mode, "Switch to desktop mode": Scarlett stays in the background.</summary>
        SwitchToDesktop,
        /// <summary>Open on the desktop: "Minimize Scarlett", then "Close Scarlett".</summary>
        MinimizeAndClose,
        /// <summary>In desktop mode: "Back to Scarlett", then "Close Scarlett".</summary>
        BackAndClose,
        /// <summary>Where the background state doesn't apply (a living-room PC, the dev modes): the row only closes Scarlett, and says so.</summary>
        CloseOnly,
    }

    /// <summary>
    /// Desktop mode's decisions, free of Windows calls so they can be tested: whether Scarlett may stay in the background
    /// when Xbox mode is left, what a change of Xbox mode, a redirect, a Quick access press or a menu request does while
    /// it is there, and what Quick access opens over on the bare desktop. DesktopMode holds the state and does the work.
    /// </summary>
    internal static class DesktopModeRules
    {
        /// <summary>How long after Back to Scarlett a plain launch only brings the window forward (<see cref="DesktopRedirect.FrontOnly"/>).</summary>
        public static readonly TimeSpan ReturnGrace = TimeSpan.FromSeconds(10);

        /// <summary>
        /// A close this soon after the one before is the same press: Alt + F4 held down closes again with every key repeat,
        /// which must not answer the question the first one brought up. Longer than the longest wait Windows can be set to
        /// before the first repeat (a second).
        /// </summary>
        public static readonly TimeSpan CloseRepeat = TimeSpan.FromMilliseconds(1200);

        /// <summary>
        /// The window coming back this soon after Scarlett left Xbox mode is Windows putting the desktop back, not the
        /// player, and must not lead straight into Xbox mode again (<see cref="ForWindow"/>).
        /// </summary>
        public static readonly TimeSpan LeaveSettle = TimeSpan.FromSeconds(2);

        /// <summary>
        /// Whether Scarlett may stay running in the background, its window on the taskbar: only after first-run setup, not
        /// while the update page or Xbox mode setup is showing, not on a living-room PC (a normal app there, with Xbox mode
        /// off), and not in the development modes that skip Xbox mode.
        /// </summary>
        public static bool MayRunInBackground(bool onboarded, bool updateShowing, bool setupShowing, bool livingRoom, bool devMode) =>
            MayHideForDesktop(onboarded, updateShowing, setupShowing, devMode) && !livingRoom;

        /// <summary>
        /// Whether Scarlett's window goes away when Xbox mode is left outside Scarlett (Windows' own switch, a shortcut). A
        /// living-room PC too: its full-screen window would otherwise stay over the desktop the player just asked for. Only
        /// Scarlett's own row there still closes it (<see cref="MayRunInBackground"/>), and Leave Xbox mode in Settings
        /// keeps it up.
        /// </summary>
        public static bool MayHideForDesktop(bool onboarded, bool updateShowing, bool setupShowing, bool devMode) =>
            onboarded && !updateShowing && !setupShowing && !devMode;

        /// <summary>
        /// Whether Back to Scarlett turns Xbox mode on first: not on a living-room PC, where Scarlett opens on the desktop
        /// as a normal app when it is started there.
        /// </summary>
        public static bool ReturnEntersXboxMode(bool livingRoom) => !livingRoom;

        /// <summary>
        /// Whether a menu button press over anything but a library game opens Quick access rather than Scarlett's Home. A
        /// living-room PC goes Home, but not from the background: there Quick access opens over the game or the desktop, as
        /// on a handheld, with Back to Scarlett on it.
        /// </summary>
        public static bool QuickMenuOutside(bool livingRoom, bool active) => !livingRoom || active;

        /// <summary>
        /// Whether Windows' start at sign-in (the startup task) opens Scarlett: only on a living-room PC, and only when
        /// Scarlett hasn't run since the player signed in. When a PC starts in Xbox mode, Windows holds startup apps back
        /// until the first switch to the desktop, so the start arrives just as the player has left Scarlett.
        /// </summary>
        public static bool OpensAtSignIn(bool livingRoom, bool ranSinceSignIn) => livingRoom && !ranSinceSignIn;

        /// <summary>
        /// "Switch to desktop mode", or "Minimize Scarlett" with Xbox mode off: the background state where it may be had;
        /// otherwise the old way, closing.
        /// </summary>
        public static DesktopSwitch ForSwitch(bool mayRunInBackground, bool xboxModeOn) =>
            !mayRunInBackground ? DesktopSwitch.Quit : xboxModeOn ? DesktopSwitch.Background : DesktopSwitch.Minimize;

        /// <summary>
        /// Whether a start turns Xbox mode on, which Windows then starts Scarlett in as its home app: a plain start with it
        /// off, unless "Scarlett opens in" says the desktop (<paramref name="opensOnDesktop"/>). Never for a link or a file
        /// (<paramref name="fromLink"/>: Scarlett opens where it is), the development modes, or a living-room PC.
        /// </summary>
        public static bool StartTurnsXboxModeOn(bool xboxModeOn, bool fromLink, bool devSkip, bool livingRoom, bool opensOnDesktop) =>
            !xboxModeOn && !fromLink && !devSkip && !livingRoom && !opensOnDesktop;

        /// <summary>
        /// Whether Back to Scarlett turns Xbox mode on again: only when Scarlett went to the background by leaving it
        /// (<paramref name="leftXboxMode"/>), and "Scarlett opens in" doesn't say the desktop. A Scarlett minimized on the
        /// desktop comes back there, as any app does.
        /// </summary>
        public static bool ReturnsToXboxMode(bool leftXboxMode, bool opensOnDesktop) => leftXboxMode && !opensOnDesktop;

        /// <summary>
        /// Scarlett's window went to the taskbar (<paramref name="minimized"/>) or came back from it, by its own doing or by
        /// Windows' (the taskbar, Win + D, Alt + Tab, Task View). With Xbox mode off, going there is the background state and
        /// coming back is Back to Scarlett. In Xbox mode, and where Scarlett may not stay in the background, it means nothing.
        /// </summary>
        /// <param name="active">Scarlett is in the background already.</param>
        /// <param name="switching">Scarlett is leaving or entering Xbox mode, or coming back, which moves the window itself.</param>
        /// <param name="sinceLeftXboxMode">How long ago Scarlett went to the background by leaving Xbox mode (<see cref="LeaveSettle"/>).</param>
        public static DesktopWindowStep ForWindow(bool minimized, bool active, bool xboxModeOn, bool switching, bool mayRunInBackground,
            TimeSpan sinceLeftXboxMode)
        {
            if (switching || xboxModeOn) return DesktopWindowStep.Nothing;
            if (minimized) return !active && mayRunInBackground ? DesktopWindowStep.EnterBackground : DesktopWindowStep.Nothing;
            if (!active) return DesktopWindowStep.Nothing;
            return sinceLeftXboxMode < LeaveSettle ? DesktopWindowStep.MinimizeAgain : DesktopWindowStep.ComeBack;
        }

        /// <summary>
        /// A click on the taskbar gave the window the focus but left it minimized: Windows does that to a full-screen window
        /// (the second click opens it), so Scarlett opens it itself. Only after the taskbar (<paramref name="fromTaskbar"/>):
        /// a minimized window that gets the focus any other way, as another one closes, stays where the player put it.
        /// </summary>
        /// <param name="active">Scarlett is in the background, on the taskbar.</param>
        /// <param name="switching">Scarlett is leaving or entering Xbox mode, or coming back, which moves the window itself.</param>
        public static bool OpensFromTaskbar(bool minimized, bool inFront, bool fromTaskbar, bool active, bool switching) =>
            minimized && inFront && fromTaskbar && active && !switching;

        /// <summary>
        /// Scarlett's window is being closed. Where it can, it asks first: closed, the controller buttons, the overlay and
        /// Quick access stop, and it can keep running on the desktop instead. In Xbox mode Windows also starts its home app
        /// again once it is gone, so there Scarlett leaves Xbox mode before it closes. Closing at once: while Windows signs
        /// out, restarts, shuts down or installs an update (<paramref name="windowsEnding"/>), which must never be held up
        /// or turn Xbox mode off; with another app as Xbox mode's home (<paramref name="homeApp"/> false: Xbox mode isn't
        /// Scarlett's to leave); and on the desktop from the taskbar while minimized (<paramref name="inBackground"/>:
        /// opening full screen only to ask would be in the way) or where it can't ask.
        /// </summary>
        /// <param name="switching">Scarlett is leaving or entering Xbox mode already: that goes on.</param>
        /// <param name="asking">The question is up. Closing again is the answer: close.</param>
        /// <param name="sinceLastClose">How long ago the window was last told to close (<see cref="CloseRepeat"/>).</param>
        /// <param name="canAsk">The launcher is there to show the question over.</param>
        /// <param name="mayRunInBackground">Keeping it running is there to offer (<see cref="MayRunInBackground"/>); without it there is nothing to ask.</param>
        public static DesktopClose ForClose(bool windowsEnding, bool xboxModeOn, bool homeApp, bool switching, bool asking,
            TimeSpan sinceLastClose, bool canAsk, bool mayRunInBackground, bool inBackground)
        {
            if (windowsEnding) return DesktopClose.Close;
            if (xboxModeOn ? !homeApp : inBackground || !mayRunInBackground) return DesktopClose.Close;
            if (switching) return DesktopClose.Ignore;
            var close = xboxModeOn ? DesktopClose.LeaveAndClose : DesktopClose.Close;
            if (asking) return sinceLastClose < CloseRepeat ? DesktopClose.Ignore : close;
            return canAsk && mayRunInBackground ? DesktopClose.Ask : close;
        }

        /// <summary>
        /// Closing Scarlett in Xbox mode, once Windows was asked to leave it. The device goes back to Armoury Crate
        /// (<paramref name="givesBack"/>) only after that: the other way round, a player who then stays in Xbox mode would have
        /// Scarlett open and no longer in control.
        /// </summary>
        /// <param name="left">Xbox mode is off now.</param>
        /// <param name="stayed">The player answered Windows with staying in it. Any other failure never keeps Scarlett open.</param>
        public static DesktopCloseNext OnceXboxModeWasAsked(bool left, bool stayed, bool givesBack)
        {
            if (!left && stayed) return DesktopCloseNext.StayOpen;
            if (!givesBack) return DesktopCloseNext.Close;
            return left ? DesktopCloseNext.GiveBackFromTheTaskbar : DesktopCloseNext.GiveBackHere;
        }

        /// <summary>
        /// Windows says Xbox mode changed (by any route: Scarlett's own switch, Windows' own, a shortcut).
        /// <paramref name="switching"/>: Scarlett's own Leave or Enter is under way, which finishes the job itself, so the
        /// change is left to it and nothing happens twice. Otherwise: from on to off (<paramref name="wasOn"/>) while
        /// Scarlett is up and may hide (<paramref name="mayHide"/>, <see cref="MayHideForDesktop"/>) → the background; on
        /// while in the background → Scarlett shows again. Anything else already matches (a repeated "off" never hides a Scarlett that was shown on the desktop).
        /// </summary>
        public static DesktopChange ForXboxModeChange(bool wasOn, bool xboxModeOn, bool active, bool switching, bool mayHide)
        {
            if (switching) return DesktopChange.Nothing;
            if (xboxModeOn) return active ? DesktopChange.LeaveBackground : DesktopChange.Nothing;
            return wasOn && !active && mayHide ? DesktopChange.EnterBackground : DesktopChange.Nothing;
        }

        /// <summary>
        /// Quick access's header names the bare desktop "Desktop": over explorer's desktop or a taskbar
        /// (<paramref name="bareDesktopWindow"/>), or in desktop mode over a window whose program has no name to show.
        /// Over a library game or app (<paramref name="libraryItem"/>) its name, as always.
        /// </summary>
        public static bool HeaderIsDesktop(bool libraryItem, bool bareDesktopWindow, bool active, bool hasProgramName) =>
            !libraryItem && (bareDesktopWindow || (active && !hasProgramName));

        /// <summary>
        /// A redirect to the running Scarlett. Not in the background: as always. In the background: Back to Scarlett
        /// first, unless one is under way (<paramref name="returning"/>, it carries on with its own tab). Just back
        /// (<paramref name="justReturned"/>, within <see cref="ReturnGrace"/>): a plain launch to Home
        /// (<paramref name="plainHome"/>, as Windows makes when it starts the home app) only brings the window forward.
        /// </summary>
        public static DesktopRedirect ForRedirect(bool active, bool returning, bool justReturned, bool plainHome)
        {
            if (active) return returning ? DesktopRedirect.Ignore : DesktopRedirect.Return;
            if (returning) return DesktopRedirect.Ignore;
            return justReturned && plainHome ? DesktopRedirect.FrontOnly : DesktopRedirect.Show;
        }

        /// <summary>
        /// Whether a Scarlett that has just started asks Windows for the front: opened by a link or a file
        /// (<paramref name="fromLink"/>), by Game Bar's Home or Library button (<paramref name="gameBarTab"/>, the tab it
        /// asks for), as those bring a running Scarlett forward too, or on the desktop, where it is an app the player just
        /// opened (<paramref name="onDesktop"/>: a living-room PC, or "Scarlett opens in" the desktop). Any other start
        /// leaves it to Windows: the restart after a crash is a plain one, and may come behind the game being played.
        /// </summary>
        public static bool StartsInFront(bool fromLink, string? gameBarTab, bool onDesktop) =>
            fromLink || gameBarTab != null || onDesktop;

        /// <summary>
        /// Where a Quick access action runs. Outside desktop mode always where it is. In desktop mode, switching to a
        /// running game or app, or closing one, stays on the desktop; anything that needs Scarlett's window (the resume
        /// screen, the loading screen, one of its pages, Quick Resume) goes Back to Scarlett first.
        /// </summary>
        public static DesktopCardRoute ForCardAction(bool active, DesktopCardAction action)
        {
            if (!active) return DesktopCardRoute.Here;
            return action is DesktopCardAction.SwitchToRunning or DesktopCardAction.CloseProgram
                ? DesktopCardRoute.Here : DesktopCardRoute.BackToScarlettFirst;
        }

        /// <summary>
        /// The full in-game menu (and Quick access's Full menu row) may open: not in desktop mode, where its Home, Suspend,
        /// Switch to and in-Scarlett presentation would all need Scarlett's hidden window. The card opens instead.
        /// </summary>
        public static bool FullMenuAllowed(bool active) => !active;

        /// <summary>
        /// What Quick access opens over. Outside desktop mode the window in front, or nothing (zero: the Command Center
        /// widget) when there is none or it is Scarlett's own, as before. In desktop mode the shell's desktop window
        /// stands in for nothing in front, so the card opens on the desktop's display (zero again when there is no shell).
        /// </summary>
        public static IntPtr QuickMenuTarget(bool active, IntPtr foreground, int foregroundPid, int ownPid, IntPtr shellWindow)
        {
            bool nothing = foreground == IntPtr.Zero || foregroundPid == ownPid;
            if (!active) return nothing ? IntPtr.Zero : foreground;
            return nothing || foregroundPid == 0 ? shellWindow : foreground;
        }

        /// <summary>
        /// Quick access couldn't take the focus over <paramref name="failedOver"/>: in desktop mode it tries once more over
        /// the shell's desktop window (zero: the widget, as before; also when that is where it just failed).
        /// </summary>
        public static IntPtr FallbackTarget(bool active, IntPtr failedOver, IntPtr shellWindow) =>
            active && shellWindow != IntPtr.Zero && failedOver != shellWindow ? shellWindow : IntPtr.Zero;

        /// <summary>
        /// A window of the bare desktop, by its class: explorer's desktop (Progman, WorkerW) or a taskbar. Quick access's
        /// header names it "Desktop" rather than the program (explorer) it belongs to.
        /// </summary>
        public static bool IsBareDesktop(string? windowClass) =>
            windowClass is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

        /// <summary>
        /// The Power card's desktop mode rows: in the background Back to Scarlett and Close Scarlett; where Scarlett may
        /// stay in the background, Switch to desktop mode in Xbox mode, and Minimize Scarlett and Close Scarlett on the
        /// desktop; elsewhere (a living-room PC, the dev modes) it only ever closed Scarlett, and is named for that.
        /// </summary>
        public static DesktopPowerRow PowerRow(bool active, bool mayRunInBackground, bool xboxModeOn) =>
            active ? DesktopPowerRow.BackAndClose : !mayRunInBackground ? DesktopPowerRow.CloseOnly
            : xboxModeOn ? DesktopPowerRow.SwitchToDesktop : DesktopPowerRow.MinimizeAndClose;
    }
}
