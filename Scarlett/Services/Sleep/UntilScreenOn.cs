using System;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// <see cref="ScreenOnWait"/> with the real screen (OverlayService's notices). Whether Windows always says that the screen is
    /// on after a hibernate isn't known, so it is asked every few seconds while something waits: the controller must never
    /// stay missing for want of a notice. Any thread.
    /// </summary>
    internal static class UntilScreenOn
    {
        private static readonly TimeSpan AskAgain = TimeSpan.FromSeconds(3);
        private static readonly ScreenOnWait Waiting = new(() => OverlayService.ScreenOff);
        private static readonly Timer Ask = new(_ =>
        {
            if (!Waiting.Any) return;
            // The answer "on" comes like the notice would have, and only when it is news.
            OverlayService.AskDisplayState();
            AskSoon();
        });

        private static void AskSoon() => Ask.Change(AskAgain, Timeout.InfiniteTimeSpan);

        /// <summary>True while the screen is off: do nothing now; <paramref name="then"/> runs (on a pool thread) once it is on.</summary>
        public static bool Hold(string what, Action then)
        {
            if (!Waiting.Hold(what, then, out bool first)) return false;
            if (first)
            {
                DebugLogger.Log($"[Sleep] the screen is off: {what} waits until it is on");
                AskSoon();
            }
            return true;
        }

        /// <summary>The screen turned on (OverlayService, the notice's own thread). Returns at once.</summary>
        public static void ScreenOn()
        {
            foreach (var then in Waiting.TakeAll())
                Task.Run(() =>
                {
                    try { then(); }
                    catch (Exception ex) { DebugLogger.Log($"[Sleep] what waited for the screen failed: {ex.Message}"); }
                });
        }
    }
}
