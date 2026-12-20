using Scarlett.Models;
using System.Collections.Generic;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// When each game was last played, kept on every copy of it. A scan replaces every <see cref="Game"/> object, and
    /// the lists may still hand out the previous scan's objects (a scan that changed nothing doesn't tell them), so a
    /// launch writes its time to every object with the launched game's key, not only to the one it was given.
    /// </summary>
    internal static class PlayedTimes
    {
        /// <summary>Set <paramref name="now"/> as the last-played time on <paramref name="launched"/> and on every game in
        /// <paramref name="all"/> with the same key.</summary>
        public static void Mark(IEnumerable<Game> all, Game launched, long now)
        {
            launched.LastPlayed = now;
            foreach (var g in all)
                if (g.Key == launched.Key) g.LastPlayed = now;
        }

        /// <summary>Give each game our own launch time when it's newer than the store's record.</summary>
        public static void Merge(IEnumerable<Game> games, IReadOnlyDictionary<string, long> played)
        {
            foreach (var g in games)
                if (played.TryGetValue(g.Key, out var ours) && ours > g.LastPlayed) g.LastPlayed = ours;
        }
    }
}
