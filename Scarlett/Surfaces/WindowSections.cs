using System;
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

        /// <summary>The Store and Game Pass, under full screen's own names for the tabs.</summary>
        internal const string Store = "store", GamePass = "game-pass";

        /// <summary>Friends and their messages, under "More", as full screen's tab is named.</summary>
        internal const string Friends = "friends";

        /// <summary>
        /// "Games" with the Library's collections of games (a plugin's too) and Suspended after All games, then "Discover" with the
        /// Store and Game Pass, those that aren't switched off in Settings, then "More" with friends, apps, hidden games and the downloads.
        /// The collections keep the Library's order.
        /// </summary>
        internal static List<WindowSectionLine> Lines(IEnumerable<string> collections, bool suspended, bool store = false, bool gamePass = false, bool friends = false)
        {
            var ids = collections.ToList();
            var lines = new List<WindowSectionLine> { new("", "Games") };
            lines.AddRange(ids.Where(id => !UnderMore(id)).Select(id => new WindowSectionLine(id, null)));
            if (suspended)
            {
                int all = lines.FindIndex(line => line.Id == LibraryViewModel.AllGames);
                lines.Insert(all < 0 ? lines.Count : all + 1, new(Suspended, null));
            }
            if (store || gamePass) lines.Add(new("", "WindowDiscover"));
            if (store) lines.Add(new(Store, null));
            if (gamePass) lines.Add(new(GamePass, null));
            lines.Add(new("", "WindowMore"));
            if (friends) lines.Add(new(Friends, null));
            lines.AddRange(ids.Where(UnderMore).Select(id => new WindowSectionLine(id, null)));
            lines.Add(new(LibraryViewModel.Downloads, null));
            return lines;
        }

        /// <summary>The least room a cover gets, the space around it included.</summary>
        internal const double LeastCover = 124;

        /// <summary>The room each cover gets when they share <paramref name="room"/> evenly, as many beside each other as fit. Whole pixels, so the last one never wraps.</summary>
        internal static double CoverWidth(double room) => room < LeastCover ? LeastCover : Math.Floor(room / Math.Floor(room / LeastCover));

        private static bool UnderMore(string id) => id is LibraryViewModel.Apps or LibraryViewModel.Hidden;
    }
}
