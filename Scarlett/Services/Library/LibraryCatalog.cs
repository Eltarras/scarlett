using Scarlett.Models;
using Scarlett.Services.Streaming;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Scarlett.Services.Library
{
    internal enum LibrarySort { Recent, Alphabetical, MostPlayed, DateAdded }

    /// <summary>One title with its installed copies and owned copies from other stores.</summary>
    internal sealed class LibraryEntry
    {
        public required string Key { get; init; }
        public required string Name { get; set; }
        public required string MatchName { get; init; }
        public List<Game> Games { get; } = new();
        public List<StoreItem> Owned { get; } = new();
        public bool Installed => Games.Count > 0;
        /// <summary>The same title on the player's own Xbox (Experimental: Streaming); null when it isn't on one. It is never a copy of this device's.</summary>
        public ConsoleGame? OnConsole { get; set; }
        /// <summary>There is nothing to play or install here: the title is listed for the player's Xbox alone.</summary>
        public bool OnConsoleOnly => OnConsole != null && Games.Count == 0 && Owned.Count == 0;
        /// <summary>The store's record a title that isn't installed has its art from: the first copy owned, or the player's Xbox's.</summary>
        public StoreItem? StoreArt => Owned.Count > 0 ? Owned[0] : OnConsoleOnly ? OnConsole!.Item : null;
        /// <summary>Not installed, and only there because someone in your Steam Family shares it.</summary>
        public bool FamilyOnly => !Installed && Owned.Count > 0 && Owned.All(o => o.FamilyShared);
        /// <summary>An emulated game (a ROM): its own entry, never grouped with store copies.</summary>
        public bool Emulated => Games.Count > 0 && Games.All(g => g.Source == GameSource.Emulated);
        /// <summary>The copy played last; on a tie, the first of them.</summary>
        public Game? Primary
        {
            get
            {
                // As Games.OrderByDescending(LastPlayed).FirstOrDefault(), which keeps the first of equals, without sorting.
                Game? primary = null;
                foreach (var g in Games)
                    if (primary == null || g.LastPlayed > primary.LastPlayed) primary = g;
                return primary;
            }
        }
        public long LastPlayed => Games.Count > 0 ? Games.Max(g => g.LastPlayed) : 0;
        /// <summary>When a store says you last played it, on any device (unix seconds); 0 when none says (<see cref="StoreItem.LastPlayed"/>).</summary>
        public long PlayedByStore { get; set; }
        /// <summary>Last played on this device or, where the store says, on another: the later of the two. For the Library's Recently played.</summary>
        public long PlayedAnywhere => Math.Max(LastPlayed, PlayedByStore);
        /// <summary>When the first of its installed copies came into the library (unix seconds); 0 when none says, or none is installed.</summary>
        public long DateAdded => Games.Select(AddedDates.Of).Where(at => at > 0).DefaultIfEmpty(0).Min();
        public IEnumerable<GameSource> Sources => Games.Select(g => g.Source).Concat(Owned.Select(o => o.Source))
            .Concat(OnConsoleOnly ? new[] { GameSource.Xbox } : Array.Empty<GameSource>()).Distinct();
    }

    /// <summary>
    /// Sorting by name as <see cref="StringComparer.CurrentCultureIgnoreCase"/> does, from sort keys worked out once per
    /// name: a sort then compares bytes instead of asking the culture for every pair. A culture's sort keys compare as its
    /// own comparisons do, so the order is the same. The keys are kept by name for the culture in use; another culture
    /// starts afresh, and so does a cache grown past its limit (names are only ever added by new games and renames).
    /// </summary>
    internal static class NameOrder
    {
        private const int Limit = 20_000;
        private static readonly object Gate = new();
        private static string? _culture;
        private static readonly Dictionary<string, SortKey> Keys = new(StringComparer.Ordinal);

        /// <summary>Compares two keys from <see cref="Key"/>.</summary>
        public static readonly IComparer<SortKey> Comparer = System.Collections.Generic.Comparer<SortKey>.Create(SortKey.Compare);

        /// <summary>The name's sort key in the current culture, case ignored.</summary>
        public static SortKey Key(string name)
        {
            var culture = CultureInfo.CurrentCulture;
            lock (Gate)
            {
                if (_culture != culture.Name || Keys.Count >= Limit)
                {
                    Keys.Clear();
                    _culture = culture.Name;
                }
                if (!Keys.TryGetValue(name, out var key))
                    Keys[name] = key = culture.CompareInfo.GetSortKey(name, CompareOptions.IgnoreCase);
                return key;
            }
        }
    }

    internal static class LibraryCatalog
    {
        /// <param name="onConsoles">The games on the player's own Xbox: one that is also here stays that one title, which keeps its copies.</param>
        public static List<LibraryEntry> Build(
            IEnumerable<Game> visibleGames, IEnumerable<Game> hidden, IReadOnlyDictionary<GameSource, List<StoreItem>> owned,
            IReadOnlyList<ConsoleGame>? onConsoles = null)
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

            // By the store's own ID: an installed copy can go by another name than the store's list has.
            var played = new Dictionary<(GameSource, string), long>();
            foreach (var (source, items) in owned)
                foreach (var item in items)
                    if (item.LastPlayed > 0) played[(source, item.Id)] = item.LastPlayed;

            var hiddenKeys = hidden.Select(g => TitleKey(g.MatchName)).ToHashSet();
            // Group by the store title so renamed copies still appear together. An emulated game stays on its own: the
            // same title on another system, or on a store, is a different game.
            foreach (var game in visibleGames)
            {
                var title = game.MatchName;
                var entry = GetOrAdd(title, game.Source == GameSource.Emulated ? game.Key : TitleKey(title));
                entry.Games.Add(game);
                entry.PlayedByStore = Math.Max(entry.PlayedByStore, played.GetValueOrDefault((game.Source, game.SourceId)));
                if (game.Name != title) entry.Name = game.Name;
            }

            foreach (var (source, items) in owned)
            {
                // Your own copy of a title counts before one your Steam Family shares, also when another store has it.
                foreach (var item in items.OrderBy(i => i.FamilyShared))
                {
                    var key = TitleKey(item.Title);
                    // A hidden title also stays out of the owned list across stores.
                    if (hiddenKeys.Contains(key)) continue;

                    var entry = GetOrAdd(item.Title, key);
                    entry.PlayedByStore = Math.Max(entry.PlayedByStore, item.LastPlayed);
                    bool installedHere = entry.Games.Any(g => g.Source == source && g.SourceId == item.Id);
                    if (!installedHere && !entry.Owned.Any(o => o.Source == source))
                    {
                        int shared = item.FamilyShared ? -1 : entry.Owned.FindIndex(o => o.FamilyShared);
                        entry.Owned.Insert(shared < 0 ? entry.Owned.Count : shared, item);
                    }
                }
            }

            if (onConsoles is { Count: > 0 }) AddConsoleGames(entries, hiddenKeys, onConsoles);
            return entries.Values.ToList();
        }

        private static void AddConsoleGames(Dictionary<string, LibraryEntry> entries, HashSet<string> hidden, IReadOnlyList<ConsoleGame> games)
        {
            // An Xbox game here and on the console has the same product ID, whatever the two are called.
            var byProduct = new Dictionary<string, LibraryEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries.Values)
                foreach (var id in entry.Games.Where(g => g.Source == GameSource.Xbox).Select(g => g.StoreId)
                             .Concat(entry.Owned.Where(o => o.Source == GameSource.Xbox).Select(o => o.Id)))
                    if (id is { Length: > 0 }) byProduct.TryAdd(id, entry);
            foreach (var game in games)
            {
                string key = TitleKey(game.Item.Title), consoleKey = TitleKey(game.ConsoleName);
                if (key.Length == 0 || hidden.Contains(key) || hidden.Contains(consoleKey)) continue;
                var entry = (game.Item.Id.Length > 0 ? byProduct.GetValueOrDefault(game.Item.Id) : null)
                            ?? entries.GetValueOrDefault(key) ?? entries.GetValueOrDefault(consoleKey);
                if (entry == null) entries.Add(key, entry = new LibraryEntry { Key = key, Name = game.Item.Title, MatchName = game.Item.Title });
                entry.OnConsole ??= game;
            }
        }

        /// <summary>
        /// The stores' games without those that are only there because someone in the Steam Family shares them. An installed
        /// one isn't touched: it is a game of this PC, not of these lists.
        /// </summary>
        public static Dictionary<GameSource, List<StoreItem>> WithoutFamily(IReadOnlyDictionary<GameSource, List<StoreItem>> owned) =>
            owned.ToDictionary(store => store.Key, store => store.Value.Where(item => !item.FamilyShared).ToList());

        /// <summary>
        /// A game was started: played now, in the library's own copy as well as the one it was started from. They can be two
        /// objects: every scan makes new ones, and a scan that found nothing new doesn't have the screens built again, so a
        /// page goes on holding the game from before it. Home and Recently played order by the library's copy.
        /// </summary>
        public static void MarkPlayed(Game launched, IEnumerable<Game> library, long at)
        {
            launched.LastPlayed = at;
            foreach (var game in library)
                if (game.Key == launched.Key) game.LastPlayed = at;
        }

        /// <summary>
        /// Whether a Steam title goes under Apps: as Steam's app cache says, or as it was listed before when the cache
        /// can't say (Steam is writing the file, or doesn't have the app in it yet). Without that, software moved to the
        /// games whenever the file couldn't be read. Where the player moved it is applied afterwards (<see cref="TitleKinds"/>).
        /// </summary>
        public static bool IsApp(bool? software, string key, IEnumerable<Game> before) =>
            software ?? before.Any(g => g.Key == key && TitleKinds.FoundAsApp(g));

        /// <summary>
        /// Whether a scan found what the library already has, so nothing is saved or shown again. What the screens show
        /// and how a title starts count, also whether it is an app and where it is installed.
        /// </summary>
        public static bool SameScan(IReadOnlyCollection<Game> before, IReadOnlyCollection<Game> found)
        {
            return before.Count == found.Count && Lines(before).SequenceEqual(Lines(found));

            static IEnumerable<string> Lines(IEnumerable<Game> games) => games
                .Select(g => string.Join('|', g.Key, g.Name, g.StoreName, g.OriginalName, g.IsApp, g.FoundAsApp, g.LastPlayed, g.StoreId, g.InstallDir,
                    g.LaunchKind, g.LaunchTarget, g.LaunchArgs, g.WorkingDir,
                    g.LocalCover, g.LocalLandscape, g.LocalHero, g.LocalLogo))
                .OrderBy(line => line, StringComparer.Ordinal);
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
        /// Whether a title is listed under Library → Installed. Emulated games have their own Library section.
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

            // What the player's Xbox has can be played at once: before what has to be installed first.
            var installedFirst = matches.OrderByDescending(e => e.Installed).ThenByDescending(e => e.OnConsoleOnly);
            var ordered = sort switch
            {
                LibrarySort.Recent => installedFirst.ThenByDescending(e => e.PlayedAnywhere),
                LibrarySort.MostPlayed => installedFirst
                    .ThenByDescending(e => e.Games.Select(g => secondsPlayed(g) ?? 0).DefaultIfEmpty(0).Max())
                    .ThenByDescending(e => e.LastPlayed),
                LibrarySort.DateAdded => installedFirst.ThenByDescending(e => e.DateAdded),
                _ => installedFirst,
            };
            return ordered.ThenBy(e => NameOrder.Key(e.Name), NameOrder.Comparer);
        }

        public static bool MatchesSearch(string title, string query) =>
            title.Contains(query, StringComparison.CurrentCultureIgnoreCase);

        /// <summary>
        /// The titles whose owned copies stay out of the list of owned games: the hidden ones, and the games moved to Apps. Those
        /// are installed, so their store's copy would come up as one still to download.
        /// </summary>
        public static IEnumerable<Game> NotListedAsOwned(IEnumerable<Game> hidden, IEnumerable<Game> apps) =>
            hidden.Concat(apps.Where(a => a.Source != GameSource.Manual && TitleKinds.IsMoved(a)));

        /// <summary>
        /// The installed copies that move between Games and Apps together with <paramref name="g"/>: a game is one title however
        /// many stores it is installed from, and comes back as one.
        /// </summary>
        public static List<Game> MovedTogether(Game g, IEnumerable<Game> apps, Func<Game, IEnumerable<Game>> copiesOfGame)
        {
            var copies = (g.IsApp ? apps.Where(a => TitleKinds.IsMoved(g) && TitleKinds.IsMoved(a) && TitleKey(a.MatchName) == TitleKey(g.MatchName))
                : copiesOfGame(g)).Where(TitleKinds.CanMove).ToList();
            if (copies.All(c => c.Key != g.Key)) copies.Add(g);
            return copies;
        }

        // "Hades II" and "HADES II™" represent the same Library entry.
        internal static string TitleKey(string title) =>
            new string(title.ToLowerInvariant().Replace("™", "").Replace("®", "").Where(char.IsLetterOrDigit).ToArray());
    }
}
