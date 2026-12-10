using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The Library rail's built-in collections (<c>library.collection</c>): Installed, All games, Emulated, Apps and Hidden,
    /// with what each lists, how it searches, filters and sorts, the Add tile it ends with when nothing is searched, and
    /// its tiles' shape (Apps as icons, the rest as covers). No
    /// XAML: the app and the tests register them through it.
    /// </summary>
    internal static class LibraryCollections
    {
        /// <summary>The point the Library's rail is filled from. Visible for the rail's context (how many games and apps are hidden).</summary>
        public static readonly ContributionPoint<LibraryCollection, LibraryRailContext> Point = new(LibraryViewModel.PointId);

        /// <summary>
        /// Registers the built-in collections on <paramref name="point"/>, a hundred apart with room for the fixed pages
        /// (Achievements at 300, Downloads at 500): Installed (0), All games (100), Emulated (200), Apps (400) and Hidden
        /// (600, only while something is hidden).
        /// </summary>
        /// <param name="entries">Every title in the library with its copies (LibraryFeed).</param>
        /// <param name="apps">The apps that aren't hidden.</param>
        /// <param name="hidden">The hidden games and apps.</param>
        /// <param name="secondsPlayed">A game's time played, for Most played.</param>
        /// <param name="text">The name for a resource key (the rail's names).</param>
        public static void Register(ContributionRegistry registry, ContributionPoint<LibraryCollection, LibraryRailContext> point,
            Func<IReadOnlyList<LibraryEntry>> entries, Func<IEnumerable<Game>> apps, Func<IReadOnlyList<Game>> hidden,
            Func<Game, long?> secondsPlayed, Func<string, string> text)
        {
            // The game lists: the titles that aren't emulated, Installed's only those installed unless something is searched.
            LibraryListing Games(LibraryQuery query, bool allGames)
            {
                var shown = LibraryCatalog.FilterAndSort(
                    entries().Where(e => !e.Emulated), query.Search, allGames, query.Store, query.Sort, secondsPlayed).ToList();
                var tiles = shown.Select(e => new LibraryTile(e)).ToList();
                if (query.Search.Length == 0 && query.Store is (null or GameSource.Manual)) tiles.Add(new LibraryTile(LibraryViewModel.AddGameTag));
                return new LibraryListing(tiles, shown.Count);
            }

            registry.Add(point, LibraryViewModel.Installed, new LibraryCollection(() => text("Installed"),
                query => Games(query, false), () => entries().Count(LibraryCatalog.InInstalledView), Sorted: true), order: 0);

            registry.Add(point, LibraryViewModel.AllGames, new LibraryCollection(() => text("AllGames"),
                query => Games(query, true), () => entries().Count(e => !e.Emulated), Sorted: true), order: 100);

            // Emulated games come from no store: the store filter doesn't narrow them.
            registry.Add(point, LibraryViewModel.Emulated, new LibraryCollection(() => text("Emulated"),
                query =>
                {
                    var shown = LibraryCatalog.FilterAndSort(
                        entries().Where(e => e.Emulated), query.Search, true, null, query.Sort, secondsPlayed).ToList();
                    var tiles = shown.Select(e => new LibraryTile(e)).ToList();
                    if (query.Search.Length == 0) tiles.Add(new LibraryTile(LibraryViewModel.AddEmulatedTag));
                    return new LibraryListing(tiles, shown.Count);
                },
                () => entries().Count(e => e.Emulated), Sorted: true), order: 200);

            // Apps by name, whatever the sort, each shown as its own icon.
            registry.Add(point, LibraryViewModel.Apps, new LibraryCollection(() => text("AllApps"),
                query =>
                {
                    var shown = apps().Where(g => LibraryCatalog.MatchesSearch(g.Name, query.Search))
                        .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                    var tiles = shown.Select(g => new LibraryTile(g)).ToList();
                    if (query.Search.Length == 0) tiles.Add(new LibraryTile(LibraryViewModel.AddAppTag));
                    return new LibraryListing(tiles, shown.Count);
                },
                () => apps().Count(), Shape: LibraryTileShape.Icon), order: 400);

            // The hidden games and apps, with nothing to add.
            registry.Add(point, LibraryViewModel.Hidden, new LibraryCollection(() => text("Hidden"),
                query =>
                {
                    var shown = hidden().Where(g => LibraryCatalog.MatchesSearch(g.Name, query.Search)).ToList();
                    return new LibraryListing(shown.Select(g => new LibraryTile(g)).ToList(), shown.Count);
                },
                () => hidden().Count), order: 600, visible: rail => rail.Hidden > 0);
        }
    }
}
