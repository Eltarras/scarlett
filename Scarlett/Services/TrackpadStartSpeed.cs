using System;

namespace Scarlett.Services
{
    /// <summary>
    /// How many steps Scarlett sends for one of Windows' own, so that the pointer goes about as far with either: Windows
    /// moves the pointer by the touchpad's speed for its own movement, and by the mouse's for what a program sends. Only for
    /// the speeds this was measured at; at any other nothing is sent. No Windows calls.
    /// </summary>
    internal static class TrackpadStartSpeed
    {
        // Pointer precision makes more of a faster movement: the pointer goes about 1.56 times as far, as a power, for more
        // steps in the same time. 1 / 1.56 undoes that.
        private const double Power = 0.64;
        private const int Slowest = 5, Fastest = 20;
        // Below this the pointer went more than a third too far.
        private const double Least = 0.5;

        /// <summary>
        /// Measured in a virtual machine for touchpad speeds 3 to 20 and mouse speeds 5 to 20, for strokes of three lengths of
        /// time: within what is let through here, the pointer went 85 to 135 % as far as with Windows' own movement.
        /// </summary>
        /// <param name="touchpad">Settings → Touchpad → Cursor speed (1 to 20).</param>
        /// <param name="mouse">Settings → Mouse → Mouse pointer speed (1 to 20).</param>
        /// <param name="enhanced">Enhance pointer precision is on. Without it no one factor fits: only Windows' own movement speeds up.</param>
        /// <param name="plain">Windows' own movement doesn't speed up either (<see cref="Plain"/>): both go by the mouse's speed, step for step.</param>
        /// <param name="steps">What is in front takes the steps themselves, which Windows' speeds don't change: a game that hides the pointer.</param>
        /// <returns>Null: nothing is sent.</returns>
        internal static double? Factor(int touchpad, int mouse, bool enhanced, bool plain = false, bool steps = false)
        {
            if (plain || steps) return 1;
            if (!enhanced || touchpad is < Slowest or > Fastest || mouse is < Slowest or > Fastest) return null;
            double factor = Math.Pow((double)touchpad / mouse, Power);
            return factor < Least ? null : factor;
        }

        /// <summary>That hidden switch, in the touchpad's options (TOUCHPAD_PARAMETERS_V1): mouseAccelSettingHonored.</summary>
        internal const int FollowsPrecision = 0x40;

        /// <summary>
        /// Windows moves the pointer without acceleration for the trackpad: that takes both, the hidden switch that makes the
        /// trackpad follow Enhance pointer precision, and that off. The touchpad's own speed then does nothing.
        /// </summary>
        internal static bool Plain(bool followsPrecision, bool enhanced) => followsPrecision && !enhanced;

        /// <summary>
        /// How many pixels a step goes at a mouse speed (1 to 20) without acceleration. 1, 3, 5, 8, 10, 12, 14, 17 and 20
        /// were measured with 200 steps (6, 25, 75, 150, 200, 300, 400, 550 and 700 pixels); the others lie evenly between.
        /// </summary>
        internal static double MouseShare(int mouse) => Math.Clamp(mouse, 1, 20) switch
        {
            1 => 1 / 32.0,
            2 => 1 / 16.0,
            var speed when speed <= 10 => (speed - 2) / 8.0,
            var speed => 1 + (speed - 10) / 4.0,
        };
    }
}
