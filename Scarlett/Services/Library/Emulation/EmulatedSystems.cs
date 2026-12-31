using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>A system's tile in Library → Emulated: what it opens, its name, and how many games it has.</summary>
    /// <param name="Id">The system's <see cref="EmuPlatform.Id"/>, "other" for the games of no known system, or <see cref="EmulatedSystems.All"/>.</param>
    internal sealed record EmulatedSystem(string Id, string Name, int Count);

    /// <summary>
    /// The emulated games by their system, for Library → Emulated shown by system: which systems have games, how many, and
    /// in which order their tiles come.
    /// </summary>
    internal static class EmulatedSystems
    {
        /// <summary>The first tile: every emulated game in one list.</summary>
        public const string All = "all";

        /// <summary>The system a title belongs to; "other" when Scarlett doesn't know it.</summary>
        public static string Of(LibraryEntry entry) => EmuPlatforms.Get(entry.Primary?.Platform).Id;

        /// <summary>
        /// The systems of these titles, each with its number of games: the known ones as the games are sorted, and the
        /// games of no known system last. Recently played puts the system played last first, A–Z goes by the systems'
        /// names, Most played by all their games' time together; any other sort keeps the order the systems' first games
        /// come in.
        /// </summary>
        /// <param name="sorted">The titles as their one list sorts them.</param>
        /// <param name="other">The name for the games of no known system.</param>
        public static List<EmulatedSystem> Group(IEnumerable<LibraryEntry> sorted, LibrarySort sort, Func<Models.Game, long?> secondsPlayed, string other)
        {
            var found = new Dictionary<string, Tally>(StringComparer.Ordinal);
            var order = new List<Tally>();
            foreach (var entry in sorted)
            {
                var platform = EmuPlatforms.Get(entry.Primary?.Platform);
                if (!found.TryGetValue(platform.Id, out var tally))
                {
                    found[platform.Id] = tally = new Tally(platform);
                    order.Add(tally);
                }
                tally.Count++;
                if (sort == LibrarySort.Recent) tally.LastPlayed = Math.Max(tally.LastPlayed, entry.LastPlayed);
                else if (sort == LibrarySort.MostPlayed) foreach (var game in entry.Games) tally.Seconds += secondsPlayed(game) ?? 0;
            }

            var known = order.Where(t => !IsOther(t));
            known = sort switch
            {
                LibrarySort.Recent => known.OrderByDescending(t => t.LastPlayed).ThenBy(Name, NameOrder.Comparer),
                LibrarySort.MostPlayed => known.OrderByDescending(t => t.Seconds).ThenBy(Name, NameOrder.Comparer),
                LibrarySort.Alphabetical => known.OrderBy(Name, NameOrder.Comparer),
                _ => known,
            };
            return known.Concat(order.Where(IsOther))
                .Select(t => new EmulatedSystem(t.Platform.Id, IsOther(t) ? other : t.Platform.Name, t.Count)).ToList();

            static bool IsOther(Tally tally) => ReferenceEquals(tally.Platform, EmuPlatforms.Other);
            static System.Globalization.SortKey Name(Tally tally) => NameOrder.Key(tally.Platform.Name);
        }

        private sealed class Tally(EmuPlatform platform)
        {
            public EmuPlatform Platform { get; } = platform;
            public int Count;
            public long LastPlayed, Seconds;
        }
    }
}
