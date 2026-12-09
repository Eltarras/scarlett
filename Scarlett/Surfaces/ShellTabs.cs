using System;
using System.Collections.Generic;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The tabs along the header, by their screens' IDs (<see cref="ISurface.Id"/>), in the header's order: LB / RB step
    /// through the ones shown and wrap round at the ends. Game Pass, the Store and Friends can be hidden (their Hide*
    /// settings); Home and the Library always show. No XAML here, so the tests hold the order to it.
    /// </summary>
    internal static class ShellTabs
    {
        public const string Home = "home", Library = "library", GamePass = "game-pass", Store = "store", Friends = "friends";

        /// <summary>Left to right along the header.</summary>
        public static readonly IReadOnlyList<string> Order = new[] { Home, Library, GamePass, Store, Friends };

        /// <summary>Whether the tab shows, from the settings that hide it.</summary>
        public static bool IsVisible(string id, bool hideGamePass, bool hideStore, bool hideFriends) => id switch
        {
            GamePass => !hideGamePass,
            Store => !hideStore,
            Friends => !hideFriends,
            _ => true,
        };

        /// <summary>The next tab shown that way from <paramref name="from"/> (+1 right, -1 left), round from the ends.</summary>
        public static string Step(string from, int delta, Func<string, bool> visible)
        {
            int count = Order.Count;
            int index = 0;
            for (int i = 0; i < count; i++) if (Order[i] == from) index = i;
            do { index = (index + delta + count) % count; }
            while (!visible(Order[index]));
            return Order[index];
        }
    }
}
