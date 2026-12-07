namespace Scarlett.Services
{
    /// <summary>What a Command Center press does next to get Scarlett's widget on screen.</summary>
    internal enum WidgetPressStep
    {
        /// <summary>An earlier press is still bringing Game Bar up: another Win+G now would close it again.</summary>
        Ignore,
        /// <summary>Game Bar is showing: its link moves it to Scarlett's widget.</summary>
        SendLink,
        /// <summary>Game Bar isn't showing: open it with Win+G, then send the link once it is in front.</summary>
        OpenGameBar,
    }

    /// <summary>
    /// How the Command Center button opens Scarlett's widget. Game Bar's link (ms-gamebar:activate/…) only starts the
    /// widget inside Game Bar: it does not bring Game Bar itself on screen (Microsoft documents link activation as
    /// widget-to-widget only, and on an Xbox Ally X the widget's own log showed it activated within 20 ms of every press
    /// while nothing appeared). Win+G is what shows Game Bar, but it is a toggle, so it is only sent while Game Bar is
    /// not showing, and never twice for one opening. The link itself never closes anything, and the widget ignores a
    /// repeated activation.
    /// </summary>
    internal static class WidgetPress
    {
        /// <summary>
        /// How long Game Bar gets to come in front after Win+G before the link is sent anyway. A cold Game Bar start
        /// on the Xbox Ally X took about 1.7 s.
        /// </summary>
        internal const int GameBarWaitMs = 3000;

        /// <summary>Whether a foreground process is Game Bar or one of the widgets it hosts.</summary>
        internal static bool IsGameBar(string? processName) =>
            processName is "GameBar" or "GameBarFTServer" or "XboxGameBarWidgets" or "ScarlettWidget";

        /// <summary>
        /// The next step for a press. Game Bar counts as showing when it is in front, or when Scarlett's widget is
        /// alive while Scarlett's own window is not in front: the widget only reports while Game Bar shows it, but its
        /// last report is still fresh for a moment after Game Bar closes, when Scarlett is back in front.
        /// </summary>
        internal static WidgetPressStep Decide(bool opening, bool gameBarInFront, bool widgetAlive, bool scarlettInFront)
        {
            if (opening) return WidgetPressStep.Ignore;
            if (gameBarInFront || (widgetAlive && !scarlettInFront)) return WidgetPressStep.SendLink;
            return WidgetPressStep.OpenGameBar;
        }

        /// <summary>While waiting after Win+G: whether the wait is over (Game Bar is showing, or it took too long).</summary>
        internal static bool WaitOver(bool gameBarInFront, bool widgetReported, int waitedMs) =>
            gameBarInFront || widgetReported || waitedMs >= GameBarWaitMs;
    }
}
