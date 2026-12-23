namespace Scarlett.Services
{
    /// <summary>
    /// Windows' own palm rejection on touchpads is its touchpad sensitivity: at 0, "most sensitive", nothing is held back
    /// after a key press. What to write there and what to remember of the player's own value. No Windows calls.
    /// </summary>
    internal static class WindowsPalmRules
    {
        internal const int Off = 0, Highest = 3;

        /// <param name="off">Scarlett wants it off now.</param>
        /// <param name="current">What Windows has.</param>
        /// <param name="kept">The player's own value, noted when Scarlett switched it off; null: nothing noted.</param>
        /// <param name="ours">This run of Scarlett switched it off already.</param>
        /// <returns>The value to write (null: none), and what to go on remembering.</returns>
        internal static (int? Write, int? Keep) Next(bool off, int current, int? kept, bool ours)
        {
            // Changed since by the player, in Windows' settings: theirs now. (Or by signing in again after a crash, which
            // undoes what Scarlett set: then a new run just notes it afresh.)
            if (current != Off && kept != null && (!off || ours)) return (null, null);
            if (off) return current == Off ? (null, kept) : (Off, current);
            return (kept, null);
        }

        internal static int? Read(string? noted) => int.TryParse(noted?.Trim(), out int value) && value is > Off and <= Highest ? value : null;
    }
}
