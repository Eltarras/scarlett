using System;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Corrections to an app's own icon, applied where Scarlett reads it (ArtworkService.AppIconAsync), so the tiles drawn
    /// from it and the bare icon both have them. One for now: the Xbox app. Its package (Microsoft.GamingApp, seen at
    /// version 2701.1001.33.0) ships every icon variant as the same opaque picture, a bright pure green sphere on a
    /// near-black rounded square, although its manifest still names Xbox green as the background. The owner asked for the
    /// classic look, white on Xbox green, so its colours are turned round here. Pure, so the tests check the sums.
    /// </summary>
    internal static class AppIconCorrections
    {
        /// <summary>The Xbox app's package family.</summary>
        internal const string XboxAppFamily = "Microsoft.GamingApp_8wekyb3d8bbwe";

        /// <summary>Xbox green, #107C10: the Xbox app's brand colour (its manifest's BackgroundColor), the plate it is put back on.</summary>
        internal const byte XboxGreenRed = 0x10, XboxGreenGreen = 0x7C, XboxGreenBlue = 0x10;

        /// <summary>
        /// Goes into the names of the art drawn from a corrected icon, so art drawn before (or with an older correction)
        /// isn't used: raise it when a correction changes.
        /// </summary>
        internal const int Version = 1;

        /// <summary>Whether the icon of the app in this package family is corrected.</summary>
        internal static bool AppliesTo(string? packageFamily) =>
            string.Equals(packageFamily, XboxAppFamily, StringComparison.OrdinalIgnoreCase);

        /// <summary>Corrects an icon's pixels in place when its app has a correction (<see cref="AppliesTo"/>).</summary>
        /// <param name="bgra">Four bytes a pixel, alpha last, straight (not premultiplied).</param>
        internal static void Apply(string? packageFamily, Span<byte> bgra)
        {
            if (AppliesTo(packageFamily)) WhiteOnXboxGreen(bgra);
        }

        /// <summary>
        /// The Xbox app's icon as white on Xbox green: each pixel by how green it is, t = green / 255, from Xbox green at
        /// t = 0 (the near-black plate) to white at t = 1 (the sphere), the anti-aliased edges in between. Alpha is kept.
        /// </summary>
        internal static void WhiteOnXboxGreen(Span<byte> bgra)
        {
            for (int i = 0; i + 3 < bgra.Length; i += 4)
            {
                var (blue, green, red) = WhiteOnXboxGreen(bgra[i + 1]);
                bgra[i] = blue;
                bgra[i + 1] = green;
                bgra[i + 2] = red;
            }
        }

        /// <summary>One pixel of <see cref="WhiteOnXboxGreen(Span{byte})"/>: its colour for how green it was.</summary>
        internal static (byte Blue, byte Green, byte Red) WhiteOnXboxGreen(byte green) =>
            (TowardsWhite(XboxGreenBlue, green), TowardsWhite(XboxGreenGreen, green), TowardsWhite(XboxGreenRed, green));

        /// <summary>A channel from <paramref name="from"/> (t = 0) to 255 (t = 1), t = <paramref name="t"/> / 255, rounded.</summary>
        private static byte TowardsWhite(byte from, byte t) => (byte)((from * (255 - t) + 255 * t + 127) / 255);
    }
}
