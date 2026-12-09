using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class LibraryViewModelTests
    {
        private static Game Game(string name, GameSource source = GameSource.Steam, long lastPlayed = 0, bool app = false) => new()
        {
            Key = $"{source}:{name}".ToLowerInvariant(), Source = source, SourceId = name, Name = name, LastPlayed = lastPlayed, IsApp = app,
        };

        private static StoreItem Owned(string title, GameSource source) => new() { Id = title, Title = title, Source = source };

        private static AchievementGameSummary Summary(Game game, int unlocked, int total) =>
            new("me", game.Key, game.Name, unlocked, total, null);

        private sealed class Harness
        {
            public readonly List<Game> Games = new();
            public readonly List<Game> Apps = new();
            public readonly List<Game> Hidden = new();
            public readonly Dictionary<GameSource, List<StoreItem>> Owned = new();
            public List<(Game Game, AchievementGameSummary Summary)>? Achievements = new();
            public int Downloads;
            public readonly Dictionary<Game, long> Played = new();
            public readonly List<string> Opened = new();
            public readonly LibraryViewModel Model;

            public Harness()
            {
                Model = new LibraryViewModel(() => LibraryCatalog.Build(Games, Hidden, Owned), () => Apps, () => Hidden, () => Achievements,
                    () => Downloads, game => Played.TryGetValue(game, out var seconds) ? seconds : null,
                    entry => Opened.Add("entry:" + entry.Name), game => Opened.Add("game:" + game.Name),
                    game => Opened.Add("achievements:" + game.Name), () => Opened.Add("recent"),
                    isApp => Opened.Add(isApp ? "add app" : "add game"), () => Opened.Add("add emulated"));
            }

            /// <summary>Lays the rail out and picks a section.</summary>
            public void Show(LibrarySection section)
            {
                Model.LayOut();
                Assert.True(Model.Run(LibraryViewModel.SelectSection, Model.Sections.ToList().IndexOf(section)));
            }

            /// <summary>The picked section's tiles: a title or game by name, an achievement tile as "★ name", an extra by its tag.</summary>
            public string[] Tiles() => Model.List().Tiles.Select(tile => tile.Tag switch
            {
                LibraryEntry entry => entry.Name,
                Game game => game.Name,
                AchievementTile achievement => "★ " + achievement.Game.Name,
                _ => tile.Tag.ToString()!,
            }).ToArray();
        }

        /// <summary>
        /// Installed: Alpha (Steam, played 30), Bravo (Epic, played 10), Charlie (Manual, never played). Owned only: Delta
        /// (GOG). Emulated: Mario (played 20), Zelda. Apps: Discord, Browser. Hidden: Old Game.
        /// </summary>
        private static Harness Library()
        {
            var h = new Harness();
            h.Games.Add(Game("Alpha", GameSource.Steam, lastPlayed: 30));
            h.Games.Add(Game("Bravo", GameSource.Epic, lastPlayed: 10));
            h.Games.Add(Game("Charlie", GameSource.Manual));
            h.Games.Add(Game("Mario", GameSource.Emulated, lastPlayed: 20));
            h.Games.Add(Game("Zelda", GameSource.Emulated));
            h.Owned[GameSource.Gog] = new() { Owned("Delta", GameSource.Gog) };
            h.Apps.Add(Game("Discord", GameSource.Manual, app: true));
            h.Apps.Add(Game("Browser", GameSource.Manual, app: true));
            h.Hidden.Add(Game("Old Game", GameSource.Steam));
            return h;
        }

        [Fact]
        public void TheContractIdsNeverChange()
        {
            // A theme's layout binds to these (phase 4): a renamed ID would break every theme that uses it.
            var model = new Harness().Model;
            Assert.Equal(
                new[] { "library.counts", "library.section", "library.sections", "library.sort", "library.store", "library.stores", "library.tiles" },
                model.FeedIds.OrderBy(id => id, StringComparer.Ordinal));
            Assert.Equal(
                new[] { "library.open", "library.search", "library.section.next", "library.section.previous", "library.section.select",
                    "library.sort.set", "library.store.set" },
                model.ActionIds.OrderBy(id => id, StringComparer.Ordinal));
            Assert.Equal("achievements:recent", LibraryViewModel.RecentUnlocksTag);
            Assert.Equal("add:game", LibraryViewModel.AddGameTag);
            Assert.Equal("add:app", LibraryViewModel.AddAppTag);
            Assert.Equal("add:emulated", LibraryViewModel.AddEmulatedTag);
        }

        [Fact]
        public void TheRailListsEverySectionInOrder()
        {
            var h = Library();
            h.Model.LayOut();
            Assert.Equal(new[] { LibrarySection.Installed, LibrarySection.AllGames, LibrarySection.Emulated, LibrarySection.Achievements,
                LibrarySection.Apps, LibrarySection.Downloads, LibrarySection.Hidden }, h.Model.Sections);
            Assert.Equal(LibrarySection.Installed, h.Model.Section);
            Assert.Same(h.Model.Sections, h.Model.Read(LibraryViewModel.SectionsFeed));
        }

        [Fact]
        public void AchievementsGoWithTimePlayedAndHiddenOnlyWhenSomethingIs()
        {
            var h = Library();
            h.Achievements = null;
            h.Hidden.Clear();
            h.Model.LayOut();
            Assert.Equal(new[] { LibrarySection.Installed, LibrarySection.AllGames, LibrarySection.Emulated,
                LibrarySection.Apps, LibrarySection.Downloads }, h.Model.Sections);
        }

        [Fact]
        public void ThePickedSectionIsKeptAcrossALayOutAndClampedAtTheEnd()
        {
            var h = Library();
            h.Show(LibrarySection.Apps);
            h.Model.LayOut();
            Assert.Equal(LibrarySection.Apps, h.Model.Section);

            h.Show(LibrarySection.Hidden);
            h.Hidden.Clear();
            h.Model.LayOut();
            Assert.Equal(LibrarySection.Downloads, h.Model.Section);
        }

        [Fact]
        public void ASectionAskedForIsPickedAtTheNextLayOutOnly()
        {
            var h = Library();
            h.Model.LayOut();
            h.Model.ShowNext(LibrarySection.Emulated);
            Assert.Equal(LibrarySection.Installed, h.Model.Section);
            h.Model.LayOut();
            Assert.Equal(LibrarySection.Emulated, h.Model.Section);

            // Asked for once: picking another section afterwards sticks.
            h.Model.Run(LibraryViewModel.NextSection);
            h.Model.LayOut();
            Assert.Equal(LibrarySection.Achievements, h.Model.Section);

            // A section that isn't on the rail falls back to the top.
            h.Achievements = null;
            h.Model.ShowNext(LibrarySection.Achievements);
            h.Model.LayOut();
            Assert.Equal(LibrarySection.Installed, h.Model.Section);
        }

        [Fact]
        public void PreviousAndNextGoRoundTheEnds()
        {
            var h = Library();
            Assert.False(h.Model.Run(LibraryViewModel.NextSection)); // nothing laid out yet
            h.Model.LayOut();
            Assert.True(h.Model.Run(LibraryViewModel.PreviousSection));
            Assert.Equal(LibrarySection.Hidden, h.Model.Section);
            Assert.True(h.Model.Run(LibraryViewModel.NextSection));
            Assert.Equal(LibrarySection.Installed, h.Model.Section);
            Assert.True(h.Model.Run(LibraryViewModel.NextSection));
            Assert.Equal(LibrarySection.AllGames, h.Model.Section);
        }

        [Fact]
        public void SelectingASectionOffTheRailDoesNothing()
        {
            var h = Library();
            h.Model.LayOut();
            Assert.False(h.Model.Run(LibraryViewModel.SelectSection, 7));
            Assert.False(h.Model.Run(LibraryViewModel.SelectSection, -1));
            Assert.False(h.Model.Run(LibraryViewModel.SelectSection, "Apps"));
            Assert.Equal(0, h.Model.Index);
        }

        [Fact]
        public void InstalledListsInstalledGamesMostRecentFirstThenAdd()
        {
            var h = Library();
            h.Show(LibrarySection.Installed);
            Assert.Equal(new[] { "Alpha", "Bravo", "Charlie", "add:game" }, h.Tiles());
            Assert.Equal(3, h.Model.List().Count);
        }

        [Fact]
        public void AllGamesAddsTheOnesOwnedOnOtherStoresAfterTheInstalledOnes()
        {
            var h = Library();
            h.Show(LibrarySection.AllGames);
            Assert.Equal(new[] { "Alpha", "Bravo", "Charlie", "Delta", "add:game" }, h.Tiles());
            Assert.Equal(4, h.Model.List().Count);
        }

        [Fact]
        public void SearchFindsOwnedGamesFromInstalledAndDropsTheAddTile()
        {
            var h = Library();
            h.Show(LibrarySection.Installed);
            Assert.True(h.Model.Run(LibraryViewModel.Search, "delt"));
            Assert.Equal(new[] { "Delta" }, h.Tiles());
            Assert.True(h.Model.Run(LibraryViewModel.Search, "nothing like it"));
            Assert.Empty(h.Tiles());
            Assert.Equal(0, h.Model.List().Count);
            Assert.False(h.Model.Run(LibraryViewModel.Search, 3));
        }

        [Fact]
        public void TheStoreFilterNarrowsTheGamesAndKeepsAddOnlyForGamesAddedByHand()
        {
            var h = Library();
            h.Show(LibrarySection.AllGames);
            Assert.True(h.Model.Run(LibraryViewModel.FilterStore, GameSource.Epic));
            Assert.Equal(GameSource.Epic, h.Model.Read(LibraryViewModel.StoreFeed));
            Assert.Equal(new[] { "Bravo" }, h.Tiles());

            h.Model.Run(LibraryViewModel.FilterStore, GameSource.Manual);
            Assert.Equal(new[] { "Charlie", "add:game" }, h.Tiles());

            h.Model.Run(LibraryViewModel.FilterStore, null);
            Assert.Null(h.Model.StoreFilter);
            Assert.Equal(5, h.Tiles().Length);
        }

        [Fact]
        public void SortsByNameOrByTimePlayed()
        {
            var h = Library();
            h.Show(LibrarySection.Installed);
            h.Played[h.Games[2]] = 5000; // Charlie
            h.Played[h.Games[0]] = 100;  // Alpha

            Assert.True(h.Model.Run(LibraryViewModel.SortBy, LibrarySort.MostPlayed));
            Assert.Equal(new[] { "Charlie", "Alpha", "Bravo", "add:game" }, h.Tiles());
            h.Model.Run(LibraryViewModel.SortBy, LibrarySort.Alphabetical);
            Assert.Equal(new[] { "Alpha", "Bravo", "Charlie", "add:game" }, h.Tiles());
            Assert.Equal(LibrarySort.Alphabetical, h.Model.Read(LibraryViewModel.SortFeed));
            Assert.False(h.Model.Run(LibraryViewModel.SortBy, "A-Z"));
            Assert.Equal(new[] { LibrarySort.Recent, LibrarySort.Alphabetical, LibrarySort.MostPlayed }, LibraryViewModel.Sorts);
        }

        [Fact]
        public void EmulatedListsOnlyEmulatedGamesWhateverTheStoreFilter()
        {
            var h = Library();
            h.Show(LibrarySection.Emulated);
            h.Model.Run(LibraryViewModel.FilterStore, GameSource.Steam);
            Assert.Equal(new[] { "Mario", "Zelda", "add:emulated" }, h.Tiles());
            Assert.Equal(2, h.Model.List().Count);
        }

        [Fact]
        public void AppsAreListedByNameThenAdd()
        {
            var h = Library();
            h.Show(LibrarySection.Apps);
            Assert.Equal(new[] { "Browser", "Discord", "add:app" }, h.Tiles());
            h.Model.Run(LibraryViewModel.Search, "disc");
            Assert.Equal(new[] { "Discord" }, h.Tiles());
        }

        [Fact]
        public void HiddenListsTheHiddenGamesWithoutAnAddTile()
        {
            var h = Library();
            h.Show(LibrarySection.Hidden);
            Assert.Equal(new[] { "Old Game" }, h.Tiles());
            Assert.Equal(1, h.Model.List().Count);
        }

        [Fact]
        public void AchievementsLeadWithRecentUnlocksAndCarryEachGamesProgress()
        {
            var h = Library();
            h.Achievements!.Add((h.Games[1], Summary(h.Games[1], 3, 10)));
            h.Achievements.Add((h.Games[0], Summary(h.Games[0], 1, 0)));
            h.Show(LibrarySection.Achievements);
            Assert.Equal(new[] { "achievements:recent", "★ Bravo", "★ Alpha" }, h.Tiles());
            var listing = h.Model.List();
            Assert.Equal(2, listing.Count);
            Assert.Null(listing.Tiles[0].Achievements);
            Assert.Equal(3, listing.Tiles[1].Achievements!.Unlocked);

            h.Model.Run(LibraryViewModel.Search, "alp");
            Assert.Equal(new[] { "★ Alpha" }, h.Tiles());
        }

        [Fact]
        public void DownloadsListsNothingHere()
        {
            var h = Library();
            h.Show(LibrarySection.Downloads);
            Assert.Empty(h.Tiles());
            Assert.Equal(0, h.Model.List().Count);
        }

        [Fact]
        public void TheRailCountsEachSection()
        {
            var h = Library();
            h.Downloads = 2;
            h.Achievements!.Add((h.Games[0], Summary(h.Games[0], 1, 4)));
            h.Model.LayOut();
            var counts = (Dictionary<LibrarySection, int>)h.Model.Read(LibraryViewModel.CountsFeed)!;
            Assert.Equal(3, counts[LibrarySection.Installed]);
            Assert.Equal(4, counts[LibrarySection.AllGames]);
            Assert.Equal(2, counts[LibrarySection.Emulated]);
            Assert.Equal(1, counts[LibrarySection.Achievements]);
            Assert.Equal(2, counts[LibrarySection.Apps]);
            Assert.Equal(2, counts[LibrarySection.Downloads]);
            Assert.Equal(1, counts[LibrarySection.Hidden]);

            // Achievements counts the games as last laid out.
            h.Achievements.Add((h.Games[1], Summary(h.Games[1], 1, 4)));
            Assert.Equal(1, h.Model.Count(LibrarySection.Achievements));
            h.Model.LayOut();
            Assert.Equal(2, h.Model.Count(LibrarySection.Achievements));
        }

        [Fact]
        public void SortAndFilterIsForTheGameListsOnly()
        {
            var h = Library();
            Assert.False(h.Model.HasSort); // nothing laid out yet
            foreach (var section in new[] { LibrarySection.Installed, LibrarySection.AllGames, LibrarySection.Emulated, LibrarySection.Downloads })
            {
                h.Show(section);
                Assert.True(h.Model.HasSort, section.ToString());
            }
            foreach (var section in new[] { LibrarySection.Achievements, LibrarySection.Apps, LibrarySection.Hidden })
            {
                h.Show(section);
                Assert.False(h.Model.HasSort, section.ToString());
            }
        }

        [Fact]
        public void TheStoresOfferedAreEveryStoreThenTheLibrarysInStoreOrder()
        {
            var h = Library();
            Assert.Equal(new GameSource?[] { null, GameSource.Steam, GameSource.Epic, GameSource.Gog, GameSource.Manual, GameSource.Emulated },
                h.Model.Stores());
        }

        [Fact]
        public void OpeningATileGoesWhereItsTagSays()
        {
            var h = Library();
            var entry = LibraryCatalog.Build(h.Games, h.Hidden, h.Owned).First(e => e.Name == "Alpha");
            Assert.True(h.Model.Run(LibraryViewModel.Open, entry));
            Assert.True(h.Model.Run(LibraryViewModel.Open, h.Apps[0]));
            Assert.True(h.Model.Run(LibraryViewModel.Open, new AchievementTile(h.Games[1])));
            Assert.True(h.Model.Run(LibraryViewModel.Open, LibraryViewModel.RecentUnlocksTag));
            Assert.True(h.Model.Run(LibraryViewModel.Open, LibraryViewModel.AddGameTag));
            Assert.True(h.Model.Run(LibraryViewModel.Open, LibraryViewModel.AddAppTag));
            Assert.True(h.Model.Run(LibraryViewModel.Open, LibraryViewModel.AddEmulatedTag));
            Assert.False(h.Model.Run(LibraryViewModel.Open, "something else"));
            Assert.False(h.Model.Run(LibraryViewModel.Open));
            Assert.Equal(new[] { "entry:Alpha", "game:Discord", "achievements:Bravo", "recent", "add game", "add app", "add emulated" }, h.Opened);
        }

        [Fact]
        public void AfterARebuildTheCursorFindsItsTileByKey()
        {
            // Changing a game's artwork (or renaming or hiding one) groups the titles again: every title is a new object,
            // so the tile the cursor was on is found by its key, not by the object (#89).
            var h = Library();
            h.Show(LibrarySection.Installed);
            var before = h.Model.List().Tiles.First(t => t.Tag is LibraryEntry { Name: "Bravo" });
            var after = h.Model.List();
            Assert.NotSame(before.Tag, after.Tiles.First(t => t.Tag is LibraryEntry { Name: "Bravo" }).Tag);
            var found = after.Find(LibraryViewModel.TileKey(before.Tag));
            Assert.NotNull(found);
            Assert.Equal("Bravo", Assert.IsType<LibraryEntry>(found.Tag).Name);

            Assert.Equal(LibraryViewModel.AddGameTag, after.Find(LibraryViewModel.AddGameTag)?.Tag);
            Assert.Null(after.Find(null));
            Assert.Null(after.Find("steam:gone"));
            Assert.Null(LibraryViewModel.TileKey(42));

            // Apps, Hidden and Achievements list games: found by the game's key too.
            h.Show(LibrarySection.Apps);
            Assert.Same(h.Apps[1], h.Model.List().Find(LibraryViewModel.TileKey(h.Apps[1]))?.Tag);
            h.Show(LibrarySection.Achievements);
            h.Achievements!.Add((h.Games[0], Summary(h.Games[0], 1, 2)));
            h.Model.LayOut();
            var tile = Assert.IsType<AchievementTile>(h.Model.List().Find(LibraryViewModel.TileKey(new AchievementTile(h.Games[0])))?.Tag);
            Assert.Same(h.Games[0], tile.Game);
        }

        [Fact]
        public void AnEmptyLibraryOffersOnlyAdding()
        {
            var h = new Harness();
            h.Show(LibrarySection.Installed);
            Assert.Equal(new[] { "add:game" }, h.Tiles());
            Assert.Equal(0, h.Model.List().Count);
            Assert.Equal(new GameSource?[] { null }, h.Model.Stores());
        }
    }
}
