namespace Scarlett.Services
{
    /// <summary>What happens when one of Scarlett's pages opened from Quick access beside a game or app closes.</summary>
    internal enum CardPageReturn
    {
        /// <summary>Scarlett stays as it is: it isn't in front any more, or something else of it is open now (a panel, the game page, a menu, a launch).</summary>
        Stay,
        /// <summary>The game or app the card was beside is still there: it comes back to the front.</summary>
        BackToWindow,
        /// <summary>It is gone: Scarlett stays at Home, as before.</summary>
        Home,
    }

    /// <summary>
    /// Whether what Scarlett lists as open (running games and apps, games suspended by Quick Resume) still is, checked when
    /// it is read for display or pressed rather than on a timer; and where Quick access's pages lead back to. Free of
    /// Windows calls so they can be tested: PowerService, QuickResume and GameMenuSurface ask Windows and decide here.
    /// </summary>
    internal static class OpenNowRules
    {
        /// <summary>GetExitCodeProcess's answer for a process that hasn't ended (STILL_ACTIVE).</summary>
        public const uint StillActive = 259;

        /// <summary>
        /// A process opened by its ID has ended: Windows gave its exit code and it isn't <see cref="StillActive"/>. An ended
        /// process stays readable (its path, its start time) while anything holds a handle to it, so being able to open
        /// and read it says nothing. When the code couldn't be read (<paramref name="codeRead"/> false) it counts as
        /// running, as before. (A process that ended with exit code 259 reads as running: Windows can't tell them apart.)
        /// </summary>
        public static bool Ended(bool codeRead, uint exitCode) => codeRead && exitCode != StillActive;

        /// <summary>
        /// A game frozen by Quick Resume is still there. When Scarlett knows which of its processes had the game's window
        /// (<paramref name="windowProcessKnown"/>), that one decides: with it gone (ended from outside, as it can't end by
        /// itself while frozen) the game is gone, even if a helper of it (a crash handler, frozen too) is still there.
        /// Otherwise (an entry from an older build, or a game with no window when it was frozen) any of its processes counts.
        /// </summary>
        public static bool SuspendedAlive(bool windowProcessKnown, bool windowProcessAlive, bool anyProcessAlive) =>
            windowProcessKnown ? windowProcessAlive : anyProcessAlive;

        /// <summary>
        /// A press on a game or app listed as running (Quick access's Resume list, Home's Return to game, Play on its page):
        /// with a window to bring up it is switched to; with none it is started as if it weren't running, so the press
        /// never ends at "couldn't find its window" for something that has closed since it was listed.
        /// </summary>
        public static bool SwitchTo(bool hasWindow) => hasWindow;

        /// <summary>
        /// One of Scarlett's pages (Settings, a controller map, quick settings) opened from Quick access beside a game or
        /// app has closed (B at its top level, or closed). With Scarlett still in front and nothing else of it open, the game
        /// or app comes back if it is still there (<paramref name="windowThere"/>); otherwise Scarlett stays at Home.
        /// </summary>
        public static CardPageReturn AfterCardPage(bool scarlettInFront, bool somethingElseOpen, bool windowThere)
        {
            if (!scarlettInFront || somethingElseOpen) return CardPageReturn.Stay;
            return windowThere ? CardPageReturn.BackToWindow : CardPageReturn.Home;
        }
    }
}
