using System;

namespace Scarlett.Services.Sleep
{
    /// <summary>The decisions of <see cref="SuspendCatch"/>, kept free of Windows so they can be tested.</summary>
    internal static class SuspendCatchRules
    {
        /// <summary>
        /// Input this long after Windows' notice still belongs to going to sleep (the sleep key let go, the mouse moved after
        /// choosing Sleep in Start): Windows gives apps up to two seconds before it suspends.
        /// </summary>
        public static readonly TimeSpan StillGoingDown = TimeSpan.FromSeconds(2);

        /// <summary>
        /// Whether a sleep Windows starts is caught here: Enhanced sleep is on, on a PC whose power button stays with Windows.
        /// Where Scarlett has the button (<paramref name="ownsButton"/>) the game sleeps as it is, as before: the controller
        /// would have to go off first, and there is no time for that. A sleep of Scarlett's own has suspended the games already.
        /// </summary>
        public static bool Catches(bool enabled, bool ownsButton, bool suspendsGames, bool ownSleep) =>
            enabled && !ownsButton && suspendsGames && !ownSleep;

        /// <summary>Why no sleep Windows starts is caught on this PC, for the log; null when they are.</summary>
        /// <param name="offered">Enhanced sleep is there on this PC and update channel (SleepGate.CanRun).</param>
        public static string? WhyNotWatched(bool ownsButton, bool offered, bool enhancedSleep, bool suspendsGames) =>
            ownsButton ? "Scarlett has the power button here"
            : !offered ? "Enhanced sleep isn't offered on this PC and update channel"
            : !enhancedSleep ? "Enhanced sleep is off"
            : !suspendsGames ? "Suspend when switching games is off"
            : null;

        /// <summary>
        /// Whether the screen was off too shortly for a sleep, with no word from Windows that it suspends. Stopwatch timestamps;
        /// 0 is never.
        /// </summary>
        public static bool OnlyBlinked(long screenOffTicks, long windowsTicks, long screenOnTicks, long ticksPerSecond) =>
            screenOffTicks != 0 && windowsTicks == 0 && screenOnTicks - screenOffTicks < Blink.TotalSeconds * ticksPerSecond;

        private static readonly TimeSpan Blink = TimeSpan.FromSeconds(1.5);

        /// <summary>Whether Scarlett stood still between two looks a second apart: Windows stopped it, so the PC slept.</summary>
        public static bool StoodStill(long lookTicks, long nowTicks, long ticksPerSecond) =>
            nowTicks - lookTicks >= 5 * ticksPerSecond;

        /// <summary>
        /// The input that brings the game back is any after this Stopwatch timestamp: once the PC is awake, or the press that
        /// woke it, but not what sent it to sleep.
        /// </summary>
        public static long InputCountsFrom(long noticeTicks, long resumedTicks, long ticksPerSecond) =>
            Math.Min(resumedTicks, noticeTicks + (long)(StillGoingDown.TotalSeconds * ticksPerSecond));

        /// <summary>
        /// Whether Windows' second notice after waking means that a person woke the PC. Only documented for S3; on Modern
        /// Standby the game waits for input.
        /// </summary>
        public static bool WokenByPerson(SleepWay way) => way == SleepWay.Suspend;
    }
}
