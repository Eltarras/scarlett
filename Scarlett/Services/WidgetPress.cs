namespace Scarlett.Services
{
    /// <summary>What a Command Center press does next to get Scarlett's widget on screen.</summary>
    internal enum WidgetPressStep
    {
        /// <summary>An earlier press is still being settled: another Win+G now would close what it opened.</summary>
        Ignore,
        /// <summary>Game Bar is on screen: its link moves it to Scarlett's widget. Win+G now would close it.</summary>
        SendLink,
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
    /// So a press sends Win+G only while Game Bar is not on screen, never twice for one opening, and sends the link
    /// whenever Game Bar is up. Whether Game Bar is up comes from Scarlett's widget: it reports every second while
    /// Game Bar is on screen, whichever of its tabs is showing. Windows itself is no help: in Xbox mode the foreground
    /// window stayed Scarlett's while Game Bar was open over it, and Game Bar's own windows never counted as visible.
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

        /// <summary>
        /// How long after a press over an open Game Bar to look for a newer report. None means the last one was from
        /// just before Game Bar closed, and the press should open it after all.
        /// </summary>
        internal const int StillShowingCheckMs = 1500;

        /// <summary>
        /// At Scarlett's home the link goes out first, so Game Bar has the widget picked before Win+G shows it: this
        /// long before. Only there, where the link is known to leave Game Bar off screen; should it ever show Game Bar
        /// by itself over a game, a Win+G right behind it would close it again.
        /// </summary>
        internal const int LinkLeadMs = 150;

        /// <summary>Whether a foreground process is Game Bar or one of the widgets it hosts.</summary>
        internal static bool IsGameBar(string? processName) =>
            processName is "GameBar" or "GameBarFTServer" or "XboxGameBarWidgets" or "ScarlettWidget";

        /// <summary>Whether the widget's last report is recent enough to mean Game Bar is on screen.</summary>
        internal static bool GameBarShowing(double msSinceReport) => msSinceReport >= 0 && msSinceReport < ReportFreshMs;

        /// <summary>The next step for a press.</summary>
        internal static WidgetPressStep Decide(bool busy, bool gameBarShowing)
        {
            if (busy) return WidgetPressStep.Ignore;
            return gameBarShowing ? WidgetPressStep.SendLink : WidgetPressStep.OpenGameBar;
        }

        /// <summary>While waiting after Win+G: whether the wait is over (the widget reported, or it took too long).</summary>
        internal static bool WaitOver(bool widgetReported, int waitedMs) => widgetReported || waitedMs >= GameBarWaitMs;
    }
}
