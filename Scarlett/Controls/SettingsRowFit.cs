using System;

namespace Scarlett.Controls
{
    /// <summary>
    /// Where the control of a settings row goes: at the right of the row's words, or on a line of its own under them. The
    /// control takes what it asks for before the words do, so a wide one (two long choices beside each other, a long value
    /// between its arrows) left the name and the description a column one word wide. Linked into the tests.
    /// </summary>
    internal static class SettingsRowFit
    {
        /// <summary>With this much room beside a control a row's name and description always fit: nothing is measured for them.</summary>
        internal const double Roomy = 260;
        /// <summary>With less room than this beside a control, a long description is squeezed.</summary>
        internal const double Narrow = 130;
        /// <summary>A description of more lines than this is long.</summary>
        internal const double FewLines = 5;
        /// <summary>A name this many times as wide as its room is cut off after its three lines (words don't fill a line to its end).</summary>
        internal const double ThreeLines = 2.7;

        /// <summary>What a row's words ask for, each on one line: its name, the name's longest word, its chips, and its description or note.</summary>
        internal readonly record struct Words(double Name, double LongestWord, double Chips, double Description);

        /// <summary>The room a control this wide leaves the words beside it, with a gap on either side of them.</summary>
        internal static double Beside(double row, double lead, double control, double gap) => Math.Max(0, row - lead - control - 2 * gap);

        /// <summary>
        /// The control goes under the words: beside it the name, a word of it or the chips would be cut off, or a name of
        /// three lines or a long description would stand in a narrow column. Whether the description shows now doesn't
        /// matter, so the row keeps its shape as the cursor comes and goes.
        /// </summary>
        internal static bool Under(double beside, Words words) =>
            words.Name > ThreeLines * beside || words.LongestWord > beside || words.Chips > beside
            || (beside < Narrow && (words.Name > 2 * beside || words.Description > FewLines * beside));

        /// <summary>
        /// The widths of two choices beside each other in <paramref name="room"/>: what they ask for while that fits, else
        /// the narrower one keeps its own up to half and the other wraps in the rest.
        /// </summary>
        internal static (double First, double Second) Choices(double first, double second, double room)
        {
            if (first + second <= room) return (first, second);
            double half = Math.Max(0, room / 2);
            if (first <= half) return (first, Math.Max(0, room - first));
            if (second <= half) return (Math.Max(0, room - second), second);
            return (half, half);
        }
    }
}
