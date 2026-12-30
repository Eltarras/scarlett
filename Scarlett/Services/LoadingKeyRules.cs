using Scarlett.Models;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>A key of the keyboard that is a button of the loading screen's.</summary>
    internal readonly record struct LoadingKey(uint Key, PadButton Button);

    /// <summary>Which keys are the loading screen's, and when.</summary>
    internal static class LoadingKeyRules
    {
        private const uint Enter = 0x0D, Escape = 0x1B, Up = 0x26, Down = 0x28, M = 0x4D, Y = 0x59;

        private static readonly LoadingKey[] Always = { new(Y, PadButton.Y), new(Escape, PadButton.B) };
        private static readonly LoadingKey[] WithOptions =
            Always.Concat(new[] { new LoadingKey(Enter, PadButton.A), new LoadingKey(Up, PadButton.Up), new LoadingKey(Down, PadButton.Down) }).ToArray();

        /// <summary>
        /// Keys reach Scarlett by themselves: one of its windows is in front, and not the loading screen's own, which a tap or
        /// click puts there and which passes none on.
        /// </summary>
        public static bool Arrive(IntPtr front, IntPtr loadingScreen, bool scarlettInFront) =>
            scarlettInFront && (front != loadingScreen || loadingScreen == IntPtr.Zero);

        /// <summary>
        /// Only while the loading screen covers everything and another program has the keyboard under it: over a launcher's own
        /// window every key is the launcher's (a password has a Y in it), and with Scarlett in front they arrive by themselves.
        /// </summary>
        /// <param name="options">A card with options shows. Without one, Enter and the arrows stay with whatever has the keyboard.</param>
        /// <param name="details">☰ opens Details: M, as everywhere in Scarlett.</param>
        public static IReadOnlyList<LoadingKey> For(LaunchPlace place, bool scarlettInFront, bool options, bool details = false)
        {
            if (place != LaunchPlace.Shown || scarlettInFront) return Array.Empty<LoadingKey>();
            var keys = options ? WithOptions : Always;
            return details ? keys.Append(new LoadingKey(M, PadButton.Menu)).ToArray() : keys;
        }
    }
}
