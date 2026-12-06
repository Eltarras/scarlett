using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Library
{
    internal enum LibrarySort { Recent, Alphabetical, MostPlayed }

    /// <summary>One title with its installed copies and owned copies from other stores.</summary>
    internal sealed class LibraryEntry
    {
        public required string Key { get; init; }
        public required string Name { get; set; }
        public required string MatchName { get; init; }
        public List<Game> Games { get; } = new();
        public List<StoreItem> Owned { get; } = new();
        public bool Installed => Games.Count > 0;
        /// <summary>An emulated game (a ROM): its own entry, never grouped with store copies.</summary>
        public bool Emulated => Games.Count > 0 && Games.All(g => g.Source == GameSource.Emulated);
        public Game? Primary => Games.OrderByDescending(g => g.LastPlayed).FirstOrDefault();
        public long LastPlayed => Games.Count > 0 ? Games.Max(g => g.LastPlayed) : 0;
        public IEnumerable<GameSource> Sources => Games.Select(g => g.Source).Concat(Owned.Select(o => o.Source)).Distinct();
    }

    internal static class LibraryCatalog
    {
        public static List<LibraryEntry> Build(
            IEnumerable<Game> visibleGames, IEnumerable<Game> hidden, IReadOnlyDictionary<GameSource, List<StoreItem>> owned)
        {
            var entries = new Dictionary<string, LibraryEntry>();
            LibraryEntry GetOrAdd(string title, string key)
            {
                if (!entries.TryGetValue(key, out var entry))
                {
                    entry = new LibraryEntry { Key = key, Name = title, MatchName = title };
                    entries.Add(key, entry);
                }
                return entry;
            }

            var hiddenKeys = hidden.Select(g => TitleKey(g.MatchName)).ToHashSet();
            // Group by the store title so renamed copies still appear together. An emulated game stays on its own: the
            // same title on another system, or on a store, is a different game.
            foreach (var game in visibleGames)
            {
                var title = game.MatchName;
                var entry = GetOrAdd(title, game.Source == GameSource.Emulated ? game.Key : TitleKey(title));
                entry.Games.Add(game);
                if (game.Name != title) entry.Name = game.Name;
            }

            foreach (var (source, items) in owned)
            {
                foreach (var item in items)
                {
                    var key = TitleKey(item.Title);
                    // A hidden title also stays out of the owned list across stores.
                    if (hiddenKeys.Contains(key)) continue;

                    var entry = GetOrAdd(item.Title, key);
                    bool installedHere = entry.Games.Any(g => g.Source == source && g.SourceId == item.Id);
                    if (!installedHere && !entry.Owned.Any(o => o.Source == source)) entry.Owned.Add(item);
                }
            }

            return entries.Values.ToList();
        }

        public static LibraryEntry? FindByTitle(IEnumerable<LibraryEntry> entries, string title)
        {
            var key = TitleKey(title);
            return entries.FirstOrDefault(e => e.Key == key);
        }

        public static LibraryEntry FindOrCreate(IEnumerable<LibraryEntry> entries, Game game) =>
            entries.FirstOrDefault(e => e.Games.Contains(game))
            ?? (game.Source == GameSource.Emulated ? null : FindByTitle(entries, game.MatchName))
            ?? new LibraryEntry
            {
                Key = game.Source == GameSource.Emulated ? game.Key : TitleKey(game.MatchName),
                Name = game.Name, MatchName = game.MatchName, Games = { game },
            };

        /// <summary>
        /// Whether a title is listed under Library → Installed. Emulated games have their own Emulated list and stay out
        /// of this one; they still count as installed everywhere else (All games, Home, launching).
        /// </summary>
        public static bool InInstalledView(LibraryEntry entry) => entry.Installed && !entry.Emulated;

        public static IEnumerable<LibraryEntry> FilterAndSort(
            IEnumerable<LibraryEntry> entries, string query, bool showAllGames, GameSource? source, LibrarySort sort,
            Func<Game, long?> secondsPlayed)
        {
            // Search includes owned games even when the Installed view is selected.
            var matches = entries.Where(e => query.Length > 0
                ? MatchesSearch(e.Name, query) || MatchesSearch(e.MatchName, query)
                : showAllGames || InInstalledView(e));
            if (source is GameSource filter) matches = matches.Where(e => e.Sources.Contains(filter));

            var installedFirst = matches.OrderByDescending(e => e.Installed);
            var ordered = sort switch
            {
                LibrarySort.Recent => installedFirst.ThenByDescending(e => e.LastPlayed),
                LibrarySort.MostPlayed => installedFirst
                    .ThenByDescending(e => e.Games.Select(g => secondsPlayed(g) ?? 0).DefaultIfEmpty(0).Max())
                    .ThenByDescending(e => e.LastPlayed),
                _ => installedFirst,
            };
            return ordered.ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase);
        }

        public static bool MatchesSearch(string title, string query) =>
            title.Contains(query, StringComparison.CurrentCultureIgnoreCase);

        // "Hades II" and "HADES II™" represent the same Library entry.
        private static string TitleKey(string title) =>
            new string(title.ToLowerInvariant().Replace("™", "").Replace("®", "").Where(char.IsLetterOrDigit).ToArray());
    }
}
