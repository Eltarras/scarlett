using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Library → Emulated by system: which tiles there are and in which order, what opens and closes a system, what the
    /// search looks through, and that nothing changes while the option is off. The games are made up.
    /// </summary>
    public sealed class EmulatedSystemsTests
    {
        private const string All = "AllEmulatedGames", Other = "OtherSystems", Add = LibraryViewModel.AddEmulatedTag;

        private sealed class Harness
        {
            public readonly List<Game> Games = new();
            public readonly Dictionary<string, long> Played = new();
            public readonly List<string> Opened = new();
            public readonly List<string> Announced = new();
            public readonly LibraryViewModel Model;
            public bool BySystem = true;

            public Harness(LibrarySort sort = LibrarySort.Recent)
            {
                var registry = new ContributionRegistry();
                List<LibraryEntry> Entries() => LibraryCatalog.Build(Games, Array.Empty<Game>(), new Dictionary<GameSource, List<StoreItem>>());
                LibraryCollections.Register(registry, LibraryCollections.Point, Entries, Array.Empty<Game>, Array.Empty<Game>,
                    game => Played.TryGetValue(game.Name, out var seconds) ? seconds : null, key => key);
                Model = new LibraryViewModel(registry, LibraryCollections.Point, Entries, Array.Empty<Game>, () => null, () => 0, () => 0,
                    entry => Opened.Add(entry.Name), game => { }, game => { }, () => { }, _ => { }, () => Opened.Add("add"), sort, null,
                    () => BySystem, () => Opened.Add("system"));
            }

            public Harness With(string name, string? platform, long lastPlayed = 0, long seconds = 0)
            {
                Games.Add(new Game { Key = "emulated:" + name, Source = GameSource.Emulated, SourceId = name, Name = name, Platform = platform, LastPlayed = lastPlayed });
                if (seconds > 0) Played[name] = seconds;
                return this;
            }

            public Harness Emulated()
            {
                Model.LayOut();
                Pick(LibraryViewModel.Emulated);
                return this;
            }

            public void Pick(string section) => Assert.True(Model.Run(LibraryViewModel.SelectSection, Model.Sections.ToList().IndexOf(section)));

            public void Open(string system) => Assert.True(Model.Run(LibraryViewModel.Open,
                Model.List().Tiles.First(tile => LibraryViewModel.TileKey(tile.Tag) == LibraryViewModel.SystemKey(system)).Tag));

            public string[] Tiles() => Model.List().Tiles.Select(tile => tile.Tag switch
            {
                LibraryEntry entry => entry.Name,
                EmulatedSystem system => $"{system.Name} {system.Count}",
                _ => tile.Tag.ToString()!,
            }).ToArray();
        }

        /// <summary>Three systems and a game of none: Super Nintendo played last, PlayStation 2 played most in one game, Game Boy never.</summary>
        private static Harness Library(LibrarySort sort = LibrarySort.Recent) => new Harness(sort)
            .With("Copper Canyon", "snes", lastPlayed: 50, seconds: 40)
            .With("Lantern Lake", "snes", lastPlayed: 10, seconds: 70)
            .With("Night Tram", "ps2", lastPlayed: 40, seconds: 100)
            .With("Pocket Orchard", "gb")
            .With("Unmarked", "something-new", lastPlayed: 90, seconds: 900)
            .Emulated();

        [Fact]
        public void OffEmulatedIsTheOneListItWas()
        {
            var h = Library();
            h.BySystem = false;
            h.Model.LayOut();
            Assert.Equal(new[] { "Unmarked", "Copper Canyon", "Night Tram", "Lantern Lake", "Pocket Orchard", Add }, h.Tiles());
            Assert.Equal(LibraryTileShape.Cover, h.Model.List().Shape);
            Assert.False(h.Model.BySystem);
            Assert.False(h.Model.CloseSystem());
            Assert.Null(h.Model.OpenSystem);
        }

        [Theory]
        [InlineData(LibrarySort.Recent, "Super Nintendo 2", "PlayStation 2 1", "Game Boy 1")]
        [InlineData(LibrarySort.Alphabetical, "Game Boy 1", "PlayStation 2 1", "Super Nintendo 2")]
        [InlineData(LibrarySort.MostPlayed, "Super Nintendo 2", "PlayStation 2 1", "Game Boy 1")]
        internal void TheSystemsFollowTheSortBetweenAllAndOther(LibrarySort sort, string first, string second, string third)
        {
            var h = Library(sort);
            Assert.Equal(new[] { All + " 5", first, second, third, Other + " 1", Add }, h.Tiles());
            Assert.Equal(LibraryTileShape.System, h.Model.List().Shape);
            Assert.Equal(5, h.Model.List().Count);
        }

        [Fact]
        public void MostPlayedAddsUpASystemsGames()
        {
            // The one game played most is on the PlayStation 2 (100); the Super Nintendo's two have more together (110).
            var groups = EmulatedSystems.Group(LibraryCatalog.Build(Library().Games, Array.Empty<Game>(), new Dictionary<GameSource, List<StoreItem>>()),
                LibrarySort.MostPlayed, game => game.Name switch { "Night Tram" => 100, "Copper Canyon" => 40, "Lantern Lake" => 70, _ => null }, "Other");
            Assert.Equal(new[] { "snes", "ps2", "gb", "other" }, groups.Select(g => g.Id));
        }

        [Fact]
        public void AnotherSortPutsTheSystemsInTheirFirstGamesOrder()
        {
            // A sort added later (by date added) needs nothing here: the systems come as the sorted games bring them.
            var entries = LibraryCatalog.Build(Library().Games, Array.Empty<Game>(), new Dictionary<GameSource, List<StoreItem>>());
            entries.Reverse();
            Assert.Equal(new[] { "gb", "ps2", "snes", "other" }, EmulatedSystems.Group(entries, (LibrarySort)99, _ => null, "Other").Select(g => g.Id));
        }

        [Fact]
        public void ByDateAddedTheSystemWithTheNewestGameComesFirst()
        {
            var h = Library(LibrarySort.DateAdded);
            foreach (var (name, added) in new[] { ("Copper Canyon", 100), ("Lantern Lake", 500), ("Night Tram", 300), ("Pocket Orchard", 400), ("Unmarked", 900) })
                h.Games.Single(g => g.Name == name).Added = added;
            Assert.Equal(new[] { All + " 5", "Super Nintendo 2", "Game Boy 1", "PlayStation 2 1", Other + " 1", Add }, h.Tiles());
            h.Open("snes");
            Assert.Equal(new[] { "Lantern Lake", "Copper Canyon" }, h.Tiles().Take(2));
        }

        [Fact]
        public void SystemsNeverPlayedComeByName()
        {
            var h = new Harness().With("A", "snes").With("B", "gb").With("C", "dreamcast").Emulated();
            Assert.Equal(new[] { All + " 3", "Game Boy 1", "Sega Dreamcast 1", "Super Nintendo 1", Add }, h.Tiles());
        }

        [Fact]
        public void OneSystemNeedsNoTiles()
        {
            var h = new Harness().With("Copper Canyon", "snes").With("Lantern Lake", "snes").Emulated();
            Assert.Equal(new[] { "Copper Canyon", "Lantern Lake", Add }, h.Tiles());
            Assert.Equal(LibraryTileShape.Cover, h.Model.List().Shape);
            Assert.Empty(h.Model.Systems());
            Assert.Equal(new[] { Add }, new Harness().Emulated().Tiles());
        }

        [Fact]
        public void ASystemOpensAndClosesAgain()
        {
            var h = Library();
            h.Open("snes");
            Assert.Equal("snes", h.Model.OpenSystem);
            Assert.Equal(new[] { "Copper Canyon", "Lantern Lake" }, h.Tiles()); // no Add tile among one system's games
            Assert.Equal(new[] { "system" }, h.Opened);
            h.Model.LayOut();
            Assert.Equal("snes", h.Model.OpenSystem);

            Assert.True(h.Model.CloseSystem());
            Assert.Equal(LibraryTileShape.System, h.Model.List().Shape);
            Assert.False(h.Model.CloseSystem());

            h.Open(EmulatedSystems.All);
            Assert.Equal(new[] { "Unmarked", "Copper Canyon", "Night Tram", "Lantern Lake", "Pocket Orchard", Add }, h.Tiles());
            h.Model.CloseSystem();
            h.Open("other");
            Assert.Equal(new[] { "Unmarked" }, h.Tiles());
        }

        [Fact]
        public void ALayoutsTileOpensTheSystemToo()
        {
            var h = Library();
            Assert.True(h.Model.Run(LibraryViewModel.Open, h.Model.List().Tiles[1]));
            Assert.Equal("snes", h.Model.OpenSystem);
        }

        [Fact]
        public void TheSearchLooksThroughWhatIsOpen()
        {
            var h = Library();
            h.Model.Run(LibraryViewModel.Search, "an"); // on the tiles: every emulated game
            Assert.Equal(new[] { "Copper Canyon", "Lantern Lake" }, h.Tiles());
            h.Model.Run(LibraryViewModel.Search, "n");
            Assert.Equal(4, h.Model.List().Count);
            Assert.Equal(LibraryTileShape.Cover, h.Model.List().Shape);
            h.Model.Run(LibraryViewModel.Search, "");
            Assert.Equal(LibraryTileShape.System, h.Model.List().Shape);

            h.Open("ps2");
            h.Model.Run(LibraryViewModel.Search, "n");
            Assert.Equal(new[] { "Night Tram" }, h.Tiles());
        }

        [Fact]
        public void MovingAlongTheRailClosesTheSystem()
        {
            var h = Library();
            h.Open("snes");
            h.Model.Run(LibraryViewModel.NextSection);
            h.Model.Run(LibraryViewModel.PreviousSection);
            Assert.Equal(LibraryTileShape.System, h.Model.List().Shape);

            h.Open("snes");
            h.Pick(LibraryViewModel.Emulated); // Emulated again
            Assert.Null(h.Model.OpenSystem);
        }

        [Fact]
        public void ASystemClosesWhenItCanNoLongerBeShown()
        {
            var h = Library();
            h.Open("gb");
            h.Games.RemoveAll(game => game.Platform == "gb");
            h.Model.LayOut();
            Assert.Null(h.Model.OpenSystem); // its last game went

            h.Open("snes");
            h.Games.RemoveAll(game => game.Platform != "snes");
            h.Model.LayOut();
            Assert.Null(h.Model.OpenSystem); // the only system left
            Assert.Equal(new[] { "Copper Canyon", "Lantern Lake", Add }, h.Tiles());

            h = Library();
            h.Open("snes");
            h.BySystem = false;
            h.Model.LayOut();
            Assert.Null(h.Model.OpenSystem); // turned off
        }

        [Fact]
        public void AGameJustAddedShowsInItsSystem()
        {
            var h = Library();
            h.Pick(LibraryViewModel.Installed);
            h.Model.ShowNext(LibraryViewModel.Emulated, "ps2");
            h.Model.LayOut();
            Assert.Equal(new[] { "Night Tram" }, h.Tiles());

            h.Model.ShowNext(LibraryViewModel.Emulated);
            h.Model.LayOut();
            Assert.Equal(LibraryTileShape.System, h.Model.List().Shape);

            // Not by system: the list, as before.
            h.BySystem = false;
            h.Model.ShowNext(LibraryViewModel.Emulated, "ps2");
            h.Model.LayOut();
            Assert.Null(h.Model.OpenSystem);
            Assert.Equal(6, h.Tiles().Length);
        }

        [Fact]
        public void TheTilesAreAnnouncedWhenASystemOpensClosesOrChanges()
        {
            var h = Library();
            h.Model.FeedChanged += feed => h.Announced.Add(feed);
            h.Model.LayOut();
            h.Announced.Clear();
            h.Open("snes");
            Assert.Equal(new[] { LibraryViewModel.TilesFeed }, h.Announced);
            h.Announced.Clear();
            h.Model.CloseSystem();
            Assert.Equal(new[] { LibraryViewModel.TilesFeed }, h.Announced);

            // A game given another system: the same tiles, with other counts.
            h.Announced.Clear();
            h.Games.Single(game => game.Name == "Lantern Lake").Platform = "gb";
            h.Model.LayOut();
            Assert.Equal(new[] { LibraryViewModel.TilesFeed }, h.Announced);
        }

        [Fact]
        public void EverySystemHasItsPicture()
        {
            var folder = Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett", "Assets", "Systems");
            var wanted = EmuPlatforms.All.Select(p => p.Id).Append(EmuPlatforms.Other.Id).Append(EmulatedSystems.All).Order(StringComparer.Ordinal);
            Assert.Equal(wanted, Directory.EnumerateFiles(folder, "*.png").Select(file => Path.GetFileNameWithoutExtension(file)).Order(StringComparer.Ordinal));
        }

        [Fact]
        public void NoSystemsIdIsATilesWord()
        {
            var ids = EmuPlatforms.All.Select(p => p.Id).Append(EmuPlatforms.Other.Id).ToList();
            Assert.DoesNotContain(EmulatedSystems.All, ids);
            Assert.DoesNotContain(LibraryViewModel.SystemTiles, ids);
        }
    }
}
