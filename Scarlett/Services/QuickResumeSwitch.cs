using Scarlett.Models;

namespace Scarlett.Services
{
    /// <summary>
    /// "Suspend when switching games" (Settings → Quick Resume): which game goes into Quick Resume when another is
    /// started or woken from Scarlett. Starting a game (LaunchSurface) and waking one (ResumeTransition, whichever screen
    /// asked: Home, the game's page, Library, Quick access after Back to Scarlett) ask this first, through
    /// HomeFeed.SuspendRunningOtherThan.
    /// </summary>
    internal static class QuickResumeSwitch
    {
        /// <summary>
        /// The game running behind Scarlett that is suspended before <paramref name="next"/> comes up, or null: the
        /// setting is off, nothing runs, it is that same game, or it is an app (Quick Resume holds games).
        /// </summary>
        internal static Game? ToSuspend(bool suspendOnSwitch, Game? running, Game next) =>
            suspendOnSwitch && running != null && running.Key != next.Key && !running.IsApp ? running : null;

        /// <summary>
        /// Why <see cref="ToSuspend"/> names no game, for the log: a report that "it doesn't suspend" could not be told
        /// from the log before, since the step said nothing unless a suspend was tried and failed. Null when a game is
        /// suspended, and when the game coming up is the one running (nothing to say). With nothing running, the likely
        /// cause is a game Scarlett doesn't know as running: one not in the Library, or whose process it couldn't match.
        /// </summary>
        internal static string? WhyNot(bool suspendOnSwitch, Game? running, Game next)
        {
            if (!suspendOnSwitch) return "\"Suspend when switching games\" is off";
            if (running == null) return "no game of the Library is known to be running";
            if (running.Key == next.Key) return null;
            return running.IsApp ? $"{running.Name} is an app, and Quick Resume holds games" : null;
        }
    }
}
