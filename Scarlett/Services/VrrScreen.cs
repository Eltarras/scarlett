using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>A screen as AMD's driver lists it: its three-letter maker as a number, its own resolution and, where the driver gives it, its EDID as text.</summary>
    internal sealed record DriverScreen(uint Maker, int Width, int Height, string? Edid);

    /// <summary>
    /// What a screen says of itself in its EDID: the refresh rates VRR covers, and which of the driver's screens it is.
    /// No Windows calls. Linked into the tests.
    /// </summary>
    internal static class VrrScreen
    {
        private const int Block = 128;

        /// <summary>
        /// The refresh rates VRR covers (Hz), or null when the EDID doesn't say. AMD's own block comes first: a monitor's
        /// general range can be wider than what FreeSync uses. A laptop panel may have only the general one.
        /// </summary>
        public static (int Min, int Max)? Range(byte[]? edid)
        {
            if (!Valid(edid)) return null;
            var amd = AmdRange(edid!);
            var general = GeneralRange(edid!);
            // One byte holds the highest rate in AMD's block: 255 can stand for more.
            if (amd is { Max: 255 } a && general is { } g && g.Max > 255) return (a.Min, g.Max);
            return amd ?? general;
        }

        /// <summary>The screen's own resolution: the first timing in the EDID. Null when there is none.</summary>
        public static (int W, int H)? Native(byte[]? edid)
        {
            if (!Valid(edid) || (edid![54] == 0 && edid[55] == 0)) return null;
            int w = edid[56] | (edid[58] & 0xF0) << 4, h = edid[59] | (edid[61] & 0xF0) << 4;
            return w > 0 && h > 0 ? (w, h) : null;
        }

        /// <summary>
        /// Which of the driver's screens is the one Windows shows on: its index, or -1 when that isn't certain (FreeSync is
        /// then left alone). The only one the driver has, while Windows uses no other either; otherwise the one with the
        /// same EDID, or, as the driver doesn't always give it, the only one of the same maker and resolution.
        /// </summary>
        /// <param name="edid">The EDID of Windows' main screen.</param>
        /// <param name="active">How many screens Windows uses now.</param>
        public static int Match(byte[]? edid, int active, IReadOnlyList<DriverScreen> screens)
        {
            if (screens.Count == 1 && active == 1) return 0;
            if (!Valid(edid)) return -1;

            string hex = Convert.ToHexString(edid!, 0, Block);
            var same = Where(screens, s => Hex(s.Edid).StartsWith(hex, StringComparison.OrdinalIgnoreCase));
            if (same.Count > 0) return same.Count == 1 ? same[0] : -1;

            if (Native(edid) is not { } native) return -1;
            uint maker = (uint)(edid![8] << 8 | edid[9]), swapped = (uint)(edid[9] << 8 | edid[8]);
            var alike = Where(screens, s => (s.Maker == maker || s.Maker == swapped) && s.Width == native.W && s.Height == native.H);
            return alike.Count == 1 ? alike[0] : -1;
        }

        private static List<int> Where(IReadOnlyList<DriverScreen> screens, Func<DriverScreen, bool> fits) =>
            Enumerable.Range(0, screens.Count).Where(i => fits(screens[i])).ToList();

        private static string Hex(string? text) => text == null ? "" : string.Concat(text.Where(Uri.IsHexDigit));

        private static bool Valid(byte[]? edid) =>
            edid is { Length: >= Block } && edid[0] == 0 && edid[7] == 0 && edid.AsSpan(1, 6).IndexOfAnyExcept((byte)0xFF) < 0;

        private static (int Min, int Max)? Sane(int min, int max) => min > 0 && max > min ? (min, max) : null;

        /// <summary>The "display range limits" descriptor (tag FD) of the base block.</summary>
        private static (int Min, int Max)? GeneralRange(byte[] edid)
        {
            for (int at = 54; at <= 108; at += 18)
            {
                if (edid[at] != 0 || edid[at + 1] != 0 || edid[at + 2] != 0 || edid[at + 3] != 0xFD) continue;
                int over = edid[at + 4] & 3; // 2: the highest rate has 255 added to it, 3: the lowest too
                return Sane(edid[at + 5] + (over == 3 ? 255 : 0), edid[at + 6] + (over >= 2 ? 255 : 0));
            }
            return null;
        }

        /// <summary>AMD's vendor block (OUI 00-00-1A) in a CTA-861 extension: version, features, lowest rate, highest rate.</summary>
        private static (int Min, int Max)? AmdRange(byte[] edid)
        {
            for (int ext = Block; ext + Block <= edid.Length; ext += Block)
            {
                if (edid[ext] != 0x02) continue;
                int end = ext + Math.Min((int)edid[ext + 2], Block - 1); // where the timings start, after the data blocks
                for (int at = ext + 4; at < end;)
                {
                    int tag = edid[at] >> 5, length = edid[at] & 0x1F, data = at + 1;
                    if (data + length > end) break;
                    if (tag == 3 && length >= 7 && edid[data] == 0x1A && edid[data + 1] == 0 && edid[data + 2] == 0)
                        return Sane(edid[data + 5], edid[data + 6]);
                    at = data + length;
                }
            }
            return null;
        }
    }
}
