namespace Scarlett.Surfaces
{
    /// <summary>What a press does while the Quick Resume screen is up (<see cref="ResumeTransition"/>).</summary>
    internal static class ResumeScreenRules
    {
        /// <summary>
        /// Longer than a resume waits for the game's window (30 s, QuickResume.ResumeAsync) and brings it up: past this
        /// something is stuck.
        /// </summary>
        internal const long StuckAfterMs = 40_000;

        /// <summary>
        /// The page under the screen can't be seen, so a press does nothing. True when it takes a screen that has been up
        /// too long away instead, so the player always gets Scarlett back.
        /// </summary>
        internal static bool PressCloses(long upForMs) => upForMs >= StuckAfterMs;
    }
}
