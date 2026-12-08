namespace Scarlett.Services
{
    /// <summary>What a Command Center press does next to get Scarlett's widget on screen.</summary>
    internal enum WidgetPressStep
    {
        /// <summary>An earlier press is still being settled: another Win+G now would close what it opened.</summary>
        Ignore,
        /// <summary>Game Bar is on screen: the press closes it, as a second press closes the in-game menu.</summary>
        CloseGameBar,
        /// <summary>Game Bar isn't on screen: open it with Win+G, with the link before and after.</summary>
        OpenGameBar,
    }

    /// <summary>
    /// How the Command Center button opens Scarlett's widget. Two things are needed, and neither does both:
    ///   - Game Bar's link (ms-gamebar:activate/…) picks the widget but does not bring Game Bar on screen. Microsoft
    ///     documents link activation as widget-to-widget only, and on an Xbox Ally X the widget's own log showed it
    ///     activated within 20 ms of every press while nothing appeared.
    ///   - Win+G brings Game Bar on screen, but on whatever it showed last (its Home, on that Ally), and it is a
    ///     toggle: sent while Game Bar is up it closes it.
    /// So a press that opens Game Bar sends both, and never Win+G twice for one opening; a press while Game Bar is up
    /// closes it with Win+G alone, the way a second press closes the in-game menu. Whether Game Bar is up comes from
    /// Scarlett's widget: it reports every second while Game Bar is on screen, whichever of its tabs is showing (so the
    /// press closes Game Bar from any tab). Windows itself is no help: in Xbox mode the foreground window stayed
    /// Scarlett's while Game Bar was open over it, and Game Bar's own windows never counted as visible.
    /// </summary>
    internal static class WidgetPress
    {
        /// <summary>
        /// How long the widget gets to report after Win+G before the link is sent regardless. A cold Game Bar start
        /// on the Xbox Ally X took about 1.7 s.
        /// </summary>
        internal const int GameBarWaitMs = 3000;

        /// <summary>The widget reports every second while Game Bar is up: a report this recent means it is on screen.</summary>
        internal const int ReportFreshMs = 1500;

        /// <summary>How long Game Bar gets to leave the screen after a closing Win+G; presses meanwhile are ignored.</summary>
        internal const int CloseSettleMs = 700;

        /// <summary>
        /// How long after a closing press to look at the widget's reports again. One from after <see cref="CloseSettleMs"/>
        /// means Game Bar is up: it had already been closed some other way (B, the Xbox button) while the widget's last
        /// report was still fresh, so the Win+G opened it, and the link is still owed.
        /// </summary>
        internal const int CloseCheckMs = CloseSettleMs + 1100;

        /// <summary>
        /// At Scarlett's home the link goes out first, so Game Bar has the widget picked before Win+G shows it: this
        /// long before. Only there, where the link is known to leave Game Bar off screen; should it ever show Game Bar
        /// by itself over a game, a Win+G right behind it would close it again.
        /// </summary>
        internal const int LinkLeadMs = 150;

        /// <summary>Whether a foreground process is Game Bar or one of the widgets it hosts.</summary>
        internal static bool IsGameBar(string? processName) =>
            processName is "GameBar" or "GameBarFTServer" or "XboxGameBarWidgets" or "ScarlettWidget";

        /// <summary>
        /// Whether Game Bar is on screen: the widget's last report is recent, and it is not from before Scarlett's own
        /// last closing press had settled (such a report says nothing about now).
        /// </summary>
        internal static bool GameBarShowing(double msSinceReport, bool reportedSinceOwnClose = true) =>
            reportedSinceOwnClose && msSinceReport >= 0 && msSinceReport < ReportFreshMs;

        /// <summary>The next step for a press.</summary>
        internal static WidgetPressStep Decide(bool busy, bool gameBarShowing)
        {
            if (busy) return WidgetPressStep.Ignore;
            return gameBarShowing ? WidgetPressStep.CloseGameBar : WidgetPressStep.OpenGameBar;
        }

        /// <summary>While waiting after Win+G: whether the wait is over (the widget reported, or it took too long).</summary>
        internal static bool WaitOver(bool widgetReported, int waitedMs) => widgetReported || waitedMs >= GameBarWaitMs;
    }
}
