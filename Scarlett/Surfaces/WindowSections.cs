using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>A line on the window's left: a section by its ID, or a heading (its words' resource key) with no ID.</summary>
    internal readonly record struct WindowSectionLine(string Id, string? Heading);

    /// <summary>What the window lists on its left, and under which heading. No XAML, so it can be tested.</summary>
    internal static class WindowSections
    {
        /// <summary>The suspended games: the window's own section, there while a game is suspended.</summary>
        internal const string Suspended = "suspended";

        /// <summary>
        /// "Games" with the Library's collections of games (a plugin's too) and Suspended after All games, then "More" with apps, hidden
        /// games and the downloads. The collections keep the Library's order.
        /// </summary>
        internal static List<WindowSectionLine> Lines(IEnumerable<string> collections, bool suspended)
        {
            var ids = collections.ToList();
            var lines = new List<WindowSectionLine> { new("", "Games") };
            lines.AddRange(ids.Where(id => !UnderMore(id)).Select(id => new WindowSectionLine(id, null)));
            if (suspended)
            {
                int all = lines.FindIndex(line => line.Id == LibraryViewModel.AllGames);
                lines.Insert(all < 0 ? lines.Count : all + 1, new(Suspended, null));
            }
            lines.Add(new("", "WindowMore"));
            lines.AddRange(ids.Where(UnderMore).Select(id => new WindowSectionLine(id, null)));
            lines.Add(new(LibraryViewModel.Downloads, null));
            return lines;
        }

        private static bool UnderMore(string id) => id is LibraryViewModel.Apps or LibraryViewModel.Hidden;
    }
}
