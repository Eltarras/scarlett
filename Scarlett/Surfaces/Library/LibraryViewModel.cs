using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>A section of the Library's rail, top to bottom.</summary>
    internal enum LibrarySection { Installed, AllGames, Emulated, Achievements, Apps, Downloads, Hidden }

    /// <summary>A game's tile in Library → Achievements (it opens the game's achievements rather than the game).</summary>
    internal sealed record AchievementTile(Game Game);

    /// <summary>
    /// A tile of the Library's grid. <paramref name="Tag"/> is what it opens and how the cursor finds it again after a
    /// rebuild: a <see cref="LibraryEntry"/>, a <see cref="Game"/>, an <see cref="AchievementTile"/>, or one of
    /// <see cref="LibraryViewModel"/>'s tags for Recent unlocks and the Add tiles.
    /// </summary>
    /// <param name="Achievements">For an <see cref="AchievementTile"/>: how far along the game is.</param>
    internal sealed record LibraryTile(object Tag, AchievementGameSummary? Achievements = null);

    /// <summary>What a section lists: its tiles in order, and how many games or apps matched (not counting the extra tiles).</summary>
    internal sealed record LibraryListing(IReadOnlyList<LibraryTile> Tiles, int Count)
    {
        /// <summary>
        /// The tile with this key (<see cref="LibraryViewModel.TileKey"/>), or null. Titles are grouped afresh whenever the
        /// library changes, so after a rebuild the cursor finds its tile again by key, not by the object it was on.
        /// </summary>
        public LibraryTile? Find(string? key) => key == null ? null : Tiles.FirstOrDefault(tile => LibraryViewModel.TileKey(tile.Tag) == key);
    }

    /// <summary>
    /// The Library page's model: the rail's sections (Achievements only while time played shows, Hidden only when
    /// something is hidden) with one picked, the sort and the store filter, the search, and what the picked section lists.
    /// Downloads is a section here, but its list is the downloads' own (the view keeps it).
    /// </summary>
    internal sealed class LibraryViewModel : SurfaceModel
    {
        // Data feeds
        public const string SectionsFeed = "library.sections", SectionFeed = "library.section", CountsFeed = "library.counts",
            TilesFeed = "library.tiles", SortFeed = "library.sort", StoreFeed = "library.store", StoresFeed = "library.stores";

        // Actions
        public const string SelectSection = "library.section.select", PreviousSection = "library.section.previous",
            NextSection = "library.section.next", SortBy = "library.sort.set", FilterStore = "library.store.set",
            Search = "library.search", Open = "library.open";

        /// <summary>The extra tiles' tags: Recent unlocks leads Achievements; an Add tile ends a list when nothing is searched.</summary>
        public const string RecentUnlocksTag = "achievements:recent", AddGameTag = "add:game", AddAppTag = "add:app",
            AddEmulatedTag = "add:emulated";

        /// <summary>What a tile stands for, kept across rebuilds: a title's key, a game's key (an achievement tile's game), or an extra's tag.</summary>
        public static string? TileKey(object? tag) => tag switch
        {
            LibraryEntry entry => entry.Key,
            Game game => game.Key,
            AchievementTile tile => tile.Game.Key,
            string extra => extra,
            _ => null,
        };

        /// <summary>The sorts, in the order Sort and filter lists them.</summary>
        public static readonly LibrarySort[] Sorts = { LibrarySort.Recent, LibrarySort.Alphabetical, LibrarySort.MostPlayed };

        private readonly Func<IReadOnlyList<LibraryEntry>> _entries;
        private readonly Func<IEnumerable<Game>> _apps;
        private readonly Func<IReadOnlyList<Game>> _hidden;
        private readonly Func<List<(Game Game, AchievementGameSummary Summary)>?> _achievements;
        private readonly Func<int> _downloads;
        private readonly Func<Game, long?> _secondsPlayed;
        private readonly Action<LibraryEntry> _openEntry;
        private readonly Action<Game> _openGame, _openAchievements;
        private readonly Action _openRecentUnlocks, _addEmulated;
        private readonly Action<bool> _addProgram;

        private LibrarySection? _pending;
        private List<(Game Game, AchievementGameSummary Summary)>? _achievementGames;
        /// <summary>How many games Library → Achievements showed when the rail was last laid out (the rail's count).</summary>
        private int _achievementCount;

        /// <param name="entries">Every title in the library with its copies (LibraryFeed).</param>
        /// <param name="apps">The apps that aren't hidden.</param>
        /// <param name="hidden">The hidden games and apps.</param>
        /// <param name="achievements">The games with unlocks in the record, the latest first; null while time played and achievements are hidden.</param>
        /// <param name="downloads">How many downloads there are.</param>
        /// <param name="secondsPlayed">A game's time played, for Most played.</param>
        /// <param name="openEntry">Opens a title's page.</param>
        /// <param name="openGame">Opens a game's or app's page (Apps and Hidden list games, not titles).</param>
        /// <param name="openAchievements">Opens a game's achievements.</param>
        /// <param name="openRecentUnlocks">Opens the newest unlocks across every game.</param>
        /// <param name="addProgram">Adds a game (false) or an app (true).</param>
        /// <param name="addEmulated">Adds emulated games.</param>
        public LibraryViewModel(Func<IReadOnlyList<LibraryEntry>> entries, Func<IEnumerable<Game>> apps, Func<IReadOnlyList<Game>> hidden,
            Func<List<(Game Game, AchievementGameSummary Summary)>?> achievements, Func<int> downloads, Func<Game, long?> secondsPlayed,
            Action<LibraryEntry> openEntry, Action<Game> openGame, Action<Game> openAchievements, Action openRecentUnlocks,
            Action<bool> addProgram, Action addEmulated)
        {
            _entries = entries;
            _apps = apps;
            _hidden = hidden;
            _achievements = achievements;
            _downloads = downloads;
            _secondsPlayed = secondsPlayed;
            _openEntry = openEntry;
            _openGame = openGame;
            _openAchievements = openAchievements;
            _openRecentUnlocks = openRecentUnlocks;
            _addProgram = addProgram;
            _addEmulated = addEmulated;

            AddFeed(SectionsFeed, () => Sections);
            AddFeed(SectionFeed, () => Section);
            AddFeed(CountsFeed, () => Sections.ToDictionary(section => section, section => Count(section)));
            AddFeed(TilesFeed, () => List());
            AddFeed(SortFeed, () => Sort);
            AddFeed(StoreFeed, () => StoreFilter);
            AddFeed(StoresFeed, () => Stores());

            AddAction(SelectSection, arg =>
            {
                if (arg is not int index || index < 0 || index >= Sections.Count) return false;
                Index = index;
                return true;
            });
            AddAction(PreviousSection, _ => Step(-1));
            AddAction(NextSection, _ => Step(+1));
            AddAction(SortBy, arg =>
            {
                if (arg is not LibrarySort sort) return false;
                Sort = sort;
                return true;
            });
            AddAction(FilterStore, arg =>
            {
                StoreFilter = arg as GameSource?;
                return true;
            });
            AddAction(Search, arg =>
            {
                if (arg is not string query) return false;
                Query = query;
                return true;
            });
            AddAction(Open, OpenTile);
        }

        /// <summary>The rail's sections, top to bottom, as last laid out.</summary>
        public IReadOnlyList<LibrarySection> Sections { get; private set; } = Array.Empty<LibrarySection>();

        /// <summary>The picked section's place on the rail.</summary>
        public int Index { get; private set; }

        /// <summary>The picked section; null before the rail is laid out.</summary>
        public LibrarySection? Section => Index >= 0 && Index < Sections.Count ? Sections[Index] : null;

        public LibrarySort Sort { get; private set; } = LibrarySort.Recent;

        /// <summary>The store the game lists are narrowed to, or null for every store.</summary>
        public GameSource? StoreFilter { get; private set; }

        /// <summary>What the search bar holds; empty lists the section as it is.</summary>
        public string Query { get; private set; } = "";

        /// <summary>Sorting and the store filter apply to the game lists (not Apps, Hidden or Achievements).</summary>
        public bool HasSort => Section is LibrarySection section && section is not (LibrarySection.Apps or LibrarySection.Hidden or LibrarySection.Achievements);

        /// <summary>The next time the rail is laid out, it picks this section (where something just added landed).</summary>
        public void ShowNext(LibrarySection section) => _pending = section;

        /// <summary>Lays the rail out again from the library as it is now, keeping the picked place (or the one asked for).</summary>
        public void LayOut()
        {
            // Achievements go with time played: hidden together (Settings → Home → Time played and achievements).
            _achievementGames = _achievements();
            _achievementCount = _achievementGames?.Count ?? 0;
            var sections = new List<LibrarySection> { LibrarySection.Installed, LibrarySection.AllGames, LibrarySection.Emulated };
            if (_achievementGames != null) sections.Add(LibrarySection.Achievements);
            sections.Add(LibrarySection.Apps);
            sections.Add(LibrarySection.Downloads);
            if (_hidden().Count > 0) sections.Add(LibrarySection.Hidden);
            Sections = sections;
            if (_pending is LibrarySection requested)
            {
                Index = Math.Max(0, sections.IndexOf(requested));
                _pending = null;
            }
            Index = Math.Clamp(Index, 0, sections.Count - 1);
        }

        /// <summary>The count the rail shows next to a section. Achievements counts the games as last laid out.</summary>
        public int Count(LibrarySection section) => section switch
        {
            LibrarySection.Apps => _apps().Count(),
            LibrarySection.Hidden => _hidden().Count,
            LibrarySection.Downloads => _downloads(),
            LibrarySection.Installed => _entries().Count(LibraryCatalog.InInstalledView),
            LibrarySection.AllGames => _entries().Count(e => !e.Emulated),
            LibrarySection.Emulated => _entries().Count(e => e.Emulated),
            LibrarySection.Achievements => _achievementCount,
            _ => 0,
        };

        /// <summary>The stores Sort and filter offers: every store (null) first, then each one a title in the library is from.</summary>
        public List<GameSource?> Stores()
        {
            var entries = _entries();
            var stores = new List<GameSource?> { null };
            foreach (GameSource source in Enum.GetValues<GameSource>())
                if (entries.Any(e => e.Sources.Contains(source))) stores.Add(source);
            return stores;
        }

        /// <summary>What the picked section lists now, searched, filtered and sorted. Downloads lists nothing here.</summary>
        public LibraryListing List()
        {
            string query = Query;
            var tiles = new List<LibraryTile>();
            int count;
            switch (Section)
            {
                case LibrarySection.Downloads:
                    count = 0;
                    break;
                case LibrarySection.Hidden:
                {
                    var hidden = _hidden().Where(g => LibraryCatalog.MatchesSearch(g.Name, query)).ToList();
                    tiles.AddRange(hidden.Select(g => new LibraryTile(g)));
                    count = hidden.Count;
                    break;
                }
                case LibrarySection.Apps:
                {
                    var apps = _apps().Where(g => LibraryCatalog.MatchesSearch(g.Name, query))
                        .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                    tiles.AddRange(apps.Select(g => new LibraryTile(g)));
                    if (query.Length == 0) tiles.Add(new LibraryTile(AddAppTag));
                    count = apps.Count;
                    break;
                }
                case LibrarySection.Achievements:
                    if (query.Length == 0) tiles.Add(new LibraryTile(RecentUnlocksTag));
                    count = 0;
                    foreach (var (g, s) in _achievementGames ?? new())
                    {
                        if (!LibraryCatalog.MatchesSearch(g.Name, query)) continue;
                        tiles.Add(new LibraryTile(new AchievementTile(g), s));
                        count++;
                    }
                    break;
                case LibrarySection.Emulated:
                {
                    var shown = LibraryCatalog.FilterAndSort(
                        _entries().Where(e => e.Emulated), query, true, null, Sort, _secondsPlayed).ToList();
                    tiles.AddRange(shown.Select(e => new LibraryTile(e)));
                    if (query.Length == 0) tiles.Add(new LibraryTile(AddEmulatedTag));
                    count = shown.Count;
                    break;
                }
                default:
                {
                    var shown = LibraryCatalog.FilterAndSort(
                        _entries().Where(e => !e.Emulated), query, Section == LibrarySection.AllGames, StoreFilter, Sort, _secondsPlayed).ToList();
                    tiles.AddRange(shown.Select(e => new LibraryTile(e)));
                    if (query.Length == 0 && StoreFilter is (null or GameSource.Manual)) tiles.Add(new LibraryTile(AddGameTag));
                    count = shown.Count;
                    break;
                }
            }
            return new LibraryListing(tiles, count);
        }

        /// <summary>LT and RT: the section above or below, round the ends.</summary>
        private bool Step(int delta)
        {
            if (Sections.Count == 0) return false;
            Index = (Index + delta + Sections.Count) % Sections.Count;
            return true;
        }

        private bool OpenTile(object? tag)
        {
            switch (tag)
            {
                case LibraryEntry entry: _openEntry(entry); return true;
                case Game game: _openGame(game); return true;
                case AchievementTile tile: _openAchievements(tile.Game); return true;
                case RecentUnlocksTag: _openRecentUnlocks(); return true;
                case AddEmulatedTag: _addEmulated(); return true;
                case string add when add.StartsWith("add:", StringComparison.Ordinal): _addProgram(add == AddAppTag); return true;
                default: return false;
            }
        }
    }
}
