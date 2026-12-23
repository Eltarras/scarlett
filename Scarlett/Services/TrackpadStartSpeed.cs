namespace Scarlett.Services
{
    /// <summary>
    /// How many steps Scarlett sends for one of Windows' own, so that the pointer goes as far with either: Windows moves the
    /// pointer by the touchpad's speed for its own movement, and by the mouse's for what a program sends. Only for the
    /// speeds this was measured at; at any other nothing is sent. No Windows calls.
    /// </summary>
    internal static class TrackpadStartSpeed
    {
        /// <param name="touchpad">Settings → Touchpad → Cursor speed (1 to 20).</param>
        /// <param name="mouse">Settings → Mouse → Mouse pointer speed (1 to 20).</param>
        /// <param name="enhanced">Enhance pointer precision is on.</param>
        /// <returns>Null: not measured.</returns>
        internal static double? Factor(int touchpad, int mouse, bool enhanced) =>
            touchpad == 10 && mouse == 10 && enhanced ? 1 : null;
    }
}
