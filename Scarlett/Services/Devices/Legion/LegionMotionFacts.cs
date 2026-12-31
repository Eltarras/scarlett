namespace Scarlett.Services.Devices
{
    /// <summary>
    /// How one controller's three gyroscope values turn into the tablet's frame (x right, y up along the screen, z out of
    /// the screen): for each axis, which value (0, 1 or 2) it is and its sign.
    /// </summary>
    internal readonly record struct LegionMotionAxes(int X, int SignX, int Y, int SignY, int Z, int SignZ);

    /// <summary>
    /// What only a Legion Go 2 can tell about the motion in its controllers' reports, kept apart from the code that uses
    /// it. Still open: the check on the maintainer's Go 2 (December 2026) compares the controllers with the tablet's own
    /// gyroscope. Until <see cref="Left"/> and <see cref="Right"/> are filled in, Scarlett doesn't offer the controllers
    /// as a gyro source for the mouse and never sends the command that switches their motion data on.
    /// </summary>
    internal static class LegionMotionFacts
    {
        /// <summary>The axes of each controller's gyroscope. Null: not known yet.</summary>
        internal static LegionMotionAxes? Left => null;
        internal static LegionMotionAxes? Right => null;

        /// <summary>
        /// Automatic takes the right controller's motion while it is attached too, in place of the tablet's: only if the
        /// check shows that it reports more often than the tablet (48 to 49 times a second there).
        /// </summary>
        internal static bool AttachedToo => false;

        internal static bool Known => Left != null && Right != null;
    }
}
