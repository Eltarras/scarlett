namespace Scarlett.Services
{
    /// <summary>What a Command Center press does next to get Scarlett's widget on screen.</summary>
    internal enum WidgetPressStep
    {
        /// <summary>An earlier press is still being settled: another Win+G now would close what it opened.</summary>
        Ignore,
        /// <summary>Scarlett's widget is on screen: nothing to do, but check that it really still is.</summary>
        KeepOpen,
        /// <summary>Game Bar is showing something else: its link moves it to Scarlett's widget.</summary>
        SendLink,
        /// <summary>Game Bar isn't showing: open it with Win+G.</summary>
        OpenGameBar,
    }

    /// <summary>
    /// How the Command Center button opens Scarlett's widget. Game Bar's link (ms-gamebar:activate/…) only starts the
    /// widget inside Game Bar: it does not bring Game Bar itself on screen (Microsoft documents link activation as
    /// widget-to-widget only, and on an Xbox Ally X the widget's own log showed it activated within 20 ms of every press
    /// while nothing appeared). Win+G is what shows Game Bar, and there it opened straight onto Scarlett's widget, but
    /// it is a toggle, so it is only sent while the widget is not on screen, and never twice for one opening.
    /// Whether the widget is on screen comes from the widget itself: it reports every second while it is visible.
    /// Windows' foreground window is no help: in Xbox mode it stayed Scarlett's while Game Bar was open over it.
    /// </summary>
    internal static class WidgetPress
    {
        /// <summary>
        /// How long the widget gets to report after Win+G before the link is sent as well, in case Game Bar opened on
        /// something else. A cold Game Bar start on the Xbox Ally X took about 1.7 s.
        /// </summary>
        internal const int GameBarWaitMs = 3000;

        /// <summary>The widget reports every second while visible: a report this recent means it is on screen.</summary>
        internal const int WidgetFreshMs = 1500;

        /// <summary>
        /// How long after a press over a visible widget to look for a newer report. None means the last one was from
        /// just before Game Bar closed, and the press should open it after all.
        /// </summary>
        internal const int KeepOpenCheckMs = 1500;

        /// <summary>Whether a foreground process is Game Bar or one of the widgets it hosts.</summary>
        internal static bool IsGameBar(string? processName) =>
            processName is "GameBar" or "GameBarFTServer" or "XboxGameBarWidgets" or "ScarlettWidget";

        /// <summary>Whether the widget's last report is recent enough to mean it is on screen.</summary>
        internal static bool WidgetShowing(double msSinceReport) => msSinceReport >= 0 && msSinceReport < WidgetFreshMs;

        /// <summary>The next step for a press.</summary>
        internal static WidgetPressStep Decide(bool busy, bool widgetShowing, bool gameBarInFront)
        {
            if (busy) return WidgetPressStep.Ignore;
            if (widgetShowing) return WidgetPressStep.KeepOpen;
            return gameBarInFront ? WidgetPressStep.SendLink : WidgetPressStep.OpenGameBar;
        }

        /// <summary>While waiting after Win+G: whether the wait is over (the widget reported, or it took too long).</summary>
        internal static bool WaitOver(bool widgetReported, int waitedMs) => widgetReported || waitedMs >= GameBarWaitMs;
    }
}
