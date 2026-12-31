using Scarlett.Models;
using Scarlett.Services.Library;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class LibraryCatalogTests
    {
        [Fact]
        public void GroupsStoreCopiesUnderTheRenamedTitle()
        {
            var steam = Installed("My Hades", GameSource.Steam, "123", lastPlayed: 10);
            steam.StoreName = "Hades II";
            var xbox = Installed("HADES II™", GameSource.Xbox, "xbox-id", lastPlayed: 20);
            var epic = Owned("Hades-II®", GameSource.Epic, "epic-id");
            var duplicate = Owned("Hades II", GameSource.Epic, "epic-id");
            var installed = Owned("Hades II", GameSource.Steam, "123");

            var entries = Build(new[] { steam, xbox }, owned: new[] { epic, duplicate, installed });

            var entry = Assert.Single(entries);
            Assert.Equal("My Hades", entry.Name);
            Assert.Equal("Hades II", entry.MatchName);
            Assert.Equal(new[] { steam, xbox }, entry.Games);
            Assert.Same(epic, Assert.Single(entry.Owned));
            Assert.Equal(new[] { GameSource.Steam, GameSource.Xbox, GameSource.Epic }, entry.Sources);
            Assert.Same(xbox, entry.Primary);
            Assert.Equal(20L, entry.LastPlayed);
            Assert.Same(entry, LibraryCatalog.FindByTitle(entries, "HADES-II™"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ADemoAndItsFullGameStayApartWhenSteamNamesThemAlike(bool fullInstalled)
        {
            var known = new Dictionary<string, SteamAppInfo.App>
            {
                ["2711590"] = new("Goodbye Seoul", "Demo", Parent: "2551550"), ["2551550"] = new("Goodbye Seoul", "Game"),
            };
            Game Scanned(string id)
            {
                var app = SteamManifest.Read($"\"AppState\" {{ \"appid\" \"{id}\" \"name\" \"Goodbye Seoul\" \"StateFlags\" \"4\" }}", known);
                return Installed(app!.Name, GameSource.Steam, app.AppId);
            }
            var full = Owned("Goodbye Seoul", GameSource.Steam, "2551550");
            var games = fullInstalled ? new[] { Scanned("2711590"), Scanned("2551550") } : new[] { Scanned("2711590") };

            var entries = Build(games, owned: new[] { full });

            Assert.Equal(2, entries.Count);
            var demo = Assert.Single(entries, e => e.Name == "Goodbye Seoul Demo");
            Assert.Equal("2711590", Assert.Single(demo.Games).SourceId);
            Assert.Empty(demo.Owned); // the full game isn't offered as another copy of the demo
            Assert.Equal(fullInstalled, Assert.Single(entries, e => e.Name == "Goodbye Seoul").Installed);
        }

        [Fact]
        public void KeepsAnOwnedCopyWithADifferentStoreId()
        {
            var game = Installed("Hades II", GameSource.Steam, "installed-edition");
            var owned = Owned("Hades II", GameSource.Steam, "other-edition");

            var entry = Assert.Single(Build(new[] { game }, owned: new[] { owned }));

            Assert.Same(game, Assert.Single(entry.Games));
            Assert.Same(owned, Assert.Single(entry.Owned));
        }

        [Fact]
        public void SuppressesOwnedCopiesOfHiddenTitlesAcrossStores()
        {
            var hidden = Installed("Hidden Game", GameSource.Steam, "hidden");
            hidden.StoreName = "Hades II";
            var visible = Installed("Hades II", GameSource.Xbox, "visible");
            var owned = Owned("HADES-II™", GameSource.Epic, "owned");

            Assert.Empty(Build(hidden: new[] { hidden }, owned: new[] { owned }));
            var entry = Assert.Single(Build(new[] { visible }, new[] { hidden }, new[] { owned }));
            Assert.Same(visible, Assert.Single(entry.Games));
            Assert.Empty(entry.Owned);
        }

        [Fact]
        public void FindsTheExistingGameAfterARenameAndCanOpenAGameOutsideTheCatalog()
        {
            var manual = Installed("Old Name", GameSource.Manual, "manual");
            var entries = Build(new[] { manual });
            manual.Name = "New Name";
            var missing = Installed("Missing", GameSource.Steam, "missing");

            Assert.Same(Assert.Single(entries), LibraryCatalog.FindOrCreate(entries, manual));
            var fallback = LibraryCatalog.FindOrCreate(entries, missing);
            Assert.Same(missing, Assert.Single(fallback.Games));
            Assert.Equal("Missing", fallback.Name);
            Assert.Single(entries);
        }

        [Theory]
        [InlineData("", false, null, "Custom Name")]
        [InlineData("", true, null, "Custom Name|Hades II")]
        [InlineData("hades", false, null, "Custom Name|Hades II")]
        [InlineData("CUSTOM", false, null, "Custom Name")]
        [InlineData("hades", false, GameSource.Epic, "Custom Name|Hades II")]
        [InlineData("hades", false, GameSource.Steam, "Custom Name")]
        [InlineData("hades", false, GameSource.Gog, "")]
        public void FiltersInstalledAndOwnedTitles(string query, bool showAllGames, GameSource? source, string names)
        {
            var game = Installed("Custom Name", GameSource.Steam, "123");
            game.StoreName = "Hades";
            var entries = Build(new[] { game }, owned: new[]
            {
                Owned("Hades™", GameSource.Epic, "epic-1"),
                Owned("Hades II", GameSource.Epic, "epic-2"),
            });

            var matches = LibraryCatalog.FilterAndSort(entries, query, showAllGames, source, LibrarySort.Alphabetical, _ => null);

            Assert.Equal(names, string.Join("|", matches.Select(e => e.Name)));
        }

        [Theory]
        [InlineData("", false, "Hades II")]
        [InlineData("", true, "Hades II|Super Mario World")]
        [InlineData("mario", false, "Super Mario World")]
        public void LeavesEmulatedGamesOutOfTheInstalledView(string query, bool showAllGames, string names)
        {
            var store = Installed("Hades II", GameSource.Steam, "123");
            var rom = Installed("Super Mario World", GameSource.Emulated, @"C:\Roms\smw.sfc");
            rom.Key = "emulated:smw";
            var entries = Build(new[] { store, rom });

            var matches = LibraryCatalog.FilterAndSort(entries, query, showAllGames, null, LibrarySort.Alphabetical, _ => null);

            Assert.Equal(names, string.Join("|", matches.Select(e => e.Name)));
            var emulated = Assert.Single(entries, e => e.Emulated);
            Assert.True(emulated.Installed);
            Assert.False(LibraryCatalog.InInstalledView(emulated));
            Assert.True(LibraryCatalog.InInstalledView(Assert.Single(entries, e => !e.Emulated)));
        }

        [Theory]
        [InlineData((int)LibrarySort.Recent, "Zeta|Beta|Delta|Gamma|Alpha|Aardvark")]
        [InlineData((int)LibrarySort.Alphabetical, "Alpha|Beta|Delta|Gamma|Zeta|Aardvark")]
        [InlineData((int)LibrarySort.MostPlayed, "Delta|Gamma|Alpha|Beta|Zeta|Aardvark")]
        public void SortsInstalledGamesFirstWithTheExpectedTieBreakers(int mode, string names)
        {
            var alpha = Installed("Alpha", GameSource.Steam, "alpha", lastPlayed: 10);
            var beta = Installed("Beta", GameSource.Steam, "beta", lastPlayed: 50);
            var betaXbox = Installed("Beta", GameSource.Xbox, "beta-xbox", lastPlayed: 40);
            var delta = Installed("Delta", GameSource.Steam, "delta", lastPlayed: 20);
            var gamma = Installed("Gamma", GameSource.Steam, "gamma", lastPlayed: 20);
            var zeta = Installed("Zeta", GameSource.Steam, "zeta", lastPlayed: 60);
            var entries = Build(new[] { gamma, betaXbox, delta, zeta, beta, alpha },
                owned: new[] { Owned("Aardvark", GameSource.Steam, "aardvark") });
            var seconds = new Dictionary<Game, long> { [alpha] = 90, [beta] = 50, [betaXbox] = 70, [delta] = 90, [gamma] = 90 };

            var matches = LibraryCatalog.FilterAndSort(entries, "", true, null, (LibrarySort)mode,
                game => seconds.TryGetValue(game, out long value) ? value : null);

            Assert.Equal(names, string.Join("|", matches.Select(e => e.Name)));
        }

        [Fact]
        public void RecentlyPlayedCountsWhatSteamSaysOfOtherDevicesAndNeverMakesAGameOlder()
        {
            StoreItem Steam(string title, long played, string? id = null)
            {
                var item = Owned(title, GameSource.Steam, id ?? title);
                item.LastPlayed = played;
                return item;
            }
            var renamed = Installed("My own name", GameSource.Steam, "123", lastPlayed: 5);
            renamed.StoreName = "Store name";
            Game[] games =
            [
                Installed("Here", GameSource.Steam, "Here", lastPlayed: 50),
                Installed("There", GameSource.Steam, "There", lastPlayed: 10),
                Installed("Epic here, Steam there", GameSource.Epic, "epic", lastPlayed: 1),
                Installed("No store says", GameSource.Gog, "gog", lastPlayed: 40),
                renamed,
            ];
            StoreItem[] owned =
            [
                Steam("Here", 20), Steam("There", 60), Steam("Epic here, Steam there", 45), Steam("My own name", 70, "123"),
                Steam("Away, older", 80), Steam("Away, newer", 90), Steam("Away, never", 0),
            ];

            string Recent(StoreItem[] steam) => string.Join("|", LibraryCatalog.FilterAndSort(
                Build(games, owned: steam).Where(e => e.Installed || e.Name.StartsWith("Away")), "", true, null, LibrarySort.Recent, _ => null).Select(e => e.Name));

            Assert.Equal("My own name|There|Here|Epic here, Steam there|No store says|Away, newer|Away, older|Away, never", Recent(owned));
            Assert.Equal("Here|No store says|There|My own name|Epic here, Steam there", Recent([])); // no sign-in: this device alone
            Assert.Equal(new long[] { 50, 10, 1, 40, 5 }, games.Select(g => g.LastPlayed)); // Home goes by these
        }

        [Fact]
        public void SortsByTheDateAddedNewestFirst()
        {
            Game Added(string name, GameSource source, long added, long first = 0)
            {
                var g = Installed(name, source, name + source);
                (g.Added, g.FirstAdded) = (added, first);
                return g;
            }
            var entries = Build(new[]
            {
                Added("Unknown", GameSource.Steam, 0),
                Added("Old, updated today", GameSource.Xbox, 900, first: 100), // the record's date, not the install date
                Added("By hand", GameSource.Manual, 300),
                Added("Newest", GameSource.Steam, 500, first: 500),
                Added("Twice", GameSource.Steam, 800, first: 800), Added("Twice", GameSource.Epic, 200, first: 200), // since its first copy
                Added("Tie B", GameSource.Steam, 400, first: 400), Added("Tie A", GameSource.Steam, 400, first: 400),
            }, owned: new[] { Owned("Aardvark", GameSource.Steam, "aardvark") });

            var matches = LibraryCatalog.FilterAndSort(entries, "", true, null, LibrarySort.DateAdded, _ => null);

            Assert.Equal("Newest|Tie A|Tie B|By hand|Twice|Old, updated today|Unknown|Aardvark", string.Join("|", matches.Select(e => e.Name)));
        }

        private static List<LibraryEntry> Build(Game[]? visible = null, Game[]? hidden = null, StoreItem[]? owned = null) =>
            LibraryCatalog.Build(visible ?? [], hidden ?? [],
                (owned ?? []).GroupBy(item => item.Source).ToDictionary(group => group.Key, group => group.ToList()));

        private static Game Installed(string name, GameSource source, string id, long lastPlayed = 0) =>
            new() { Key = $"{source}:{id}".ToLowerInvariant(), Name = name, Source = source, SourceId = id, LastPlayed = lastPlayed };

        [Fact]
        public void AGameStartedFromAPageThatHoldsAnOlderCopyLeadsRecentlyPlayed()
        {
            // The page's copy is from before the last scan, which found nothing new and so didn't have the page built again.
            var onThePage = Installed("The Witcher 3", GameSource.Xbox, "witcher", lastPlayed: 10);
            var library = new List<Game>
            {
                Installed("Hades II", GameSource.Steam, "hades", lastPlayed: 500),
                Installed("The Witcher 3", GameSource.Xbox, "witcher", lastPlayed: 10),
            };
            var home = HomeRow(library);
            Assert.Equal(new[] { "Hades II" }, home());

            LibraryCatalog.MarkPlayed(onThePage, library, 900);

            Assert.Equal(new[] { "The Witcher 3" }, home());
            Assert.Equal((900L, 900L, 500L), (onThePage.LastPlayed, library[1].LastPlayed, library[0].LastPlayed));
        }

        /// <summary>Home's row with room for one game, over the library's own copies (LibraryService.Recent).</summary>
        private static System.Func<string[]> HomeRow(List<Game> library) => () =>
            library.OrderByDescending(g => g.LastPlayed).ThenByDescending(g => g.Added).Take(1).Select(g => g.Name).ToArray();

        [Fact]
        public void SoftwareStaysUnderAppsWhenSteamCantSayWhatItIs()
        {
            var software = Installed("Lossless Scaling", GameSource.Steam, "993090");
            software.IsApp = true;
            var before = new[] { software, Installed("Hades II", GameSource.Steam, "1145350") };

            Assert.True(LibraryCatalog.IsApp(null, software.Key, before));
            Assert.False(LibraryCatalog.IsApp(null, before[1].Key, before));
            Assert.False(LibraryCatalog.IsApp(null, "steam:1", before)); // never seen: a game, as most are
            // What Steam says counts over what was listed before.
            Assert.False(LibraryCatalog.IsApp(false, software.Key, before));
            Assert.True(LibraryCatalog.IsApp(true, before[1].Key, before));
        }

        [Fact]
        public void AScanThatOnlyMovesATitleToAppsIsAChange()
        {
            // Listed as a game by a scan that couldn't read Steam's file, and kept that way in the cache: the next scan has
            // to be saved and shown, or it stays among the games at every start.
            Game Listed(bool app) { var g = Installed("Lossless Scaling", GameSource.Steam, "993090"); g.IsApp = app; return g; }

            Assert.False(LibraryCatalog.SameScan(new[] { Listed(false) }, new[] { Listed(true) }));
            Assert.True(LibraryCatalog.SameScan(new[] { Listed(true) }, new[] { Listed(true) }));
        }

        [Fact]
        public void AScanThatFindsAGameElsewhereIsAChange()
        {
            Game At(string folder) { var g = Installed("Hades II", GameSource.Gog, "1"); g.InstallDir = folder; g.LaunchTarget = folder + @"\Hades.exe"; return g; }
            var other = Installed("Celeste", GameSource.Steam, "504230");

            Assert.False(LibraryCatalog.SameScan(new[] { At(@"C:\Games"), other }, new[] { At(@"D:\Games"), other }));
            Assert.True(LibraryCatalog.SameScan(new[] { At(@"C:\Games"), other }, new[] { other, At(@"C:\Games") })); // the order says nothing
            Assert.False(LibraryCatalog.SameScan(new[] { other }, new[] { other, At(@"C:\Games") }));
        }

        [Fact]
        public void AGameIsFamilyOnlyUntilItIsOwnedOrInstalled()
        {
            var entry = new LibraryEntry { Key = "hades", Name = "Hades", MatchName = "Hades" };
            Assert.False(entry.FamilyOnly);
            entry.Owned.Add(new StoreItem { Title = "Hades", Source = GameSource.Steam, Id = "1145360", FamilyShared = true });
            Assert.True(entry.FamilyOnly);
            entry.Owned.Add(Owned("Hades", GameSource.Epic, "epic-1"));
            Assert.False(entry.FamilyOnly);
            entry.Owned.RemoveAt(1);
            entry.Games.Add(new Game { Key = "steam:1145360", Source = GameSource.Steam, SourceId = "1145360", Name = "Hades" });
            Assert.False(entry.FamilyOnly);
        }

        [Fact]
        public void YourOwnCopyCountsBeforeOneTheFamilyShares()
        {
            static StoreItem Shared(string title, string id) => new() { Title = title, Source = GameSource.Steam, Id = id, FamilyShared = true };
            var entries = LibraryCatalog.Build([], [], new Dictionary<GameSource, List<StoreItem>>
            {
                [GameSource.Steam] = [Shared("Alpha", "1"), Shared("BETA", "2"), Owned("Beta", GameSource.Steam, "3")],
                [GameSource.Epic] = [Owned("Alpha", GameSource.Epic, "e1")],
            });
            Assert.Equal(new[] { "e1", "1" }, entries.Single(e => e.MatchName == "Alpha").Owned.Select(o => o.Id)); // Epic's is yours
            Assert.Equal("3", Assert.Single(entries.Single(e => e.MatchName == "Beta").Owned).Id);          // so is this Steam copy
        }

        [Fact]
        public void WithoutFamilyGamesOnlyInstalledOnesAndYourOwnAreListed()
        {
            static StoreItem Shared(string title, string id) => new() { Title = title, Source = GameSource.Steam, Id = id, FamilyShared = true };
            var installed = new Game { Key = "steam:2", Source = GameSource.Steam, SourceId = "2", Name = "Beta" };
            var owned = new Dictionary<GameSource, List<StoreItem>>
            {
                [GameSource.Steam] = [Shared("Alpha", "1"), Shared("Beta", "2"), Owned("Gamma", GameSource.Steam, "3")],
                [GameSource.Epic] = [Owned("Delta", GameSource.Epic, "e1")],
            };
            Assert.Equal(new[] { "Alpha", "Beta", "Delta", "Gamma" }, Names(owned));
            Assert.Equal(new[] { "Beta", "Delta", "Gamma" }, Names(LibraryCatalog.WithoutFamily(owned)));
            Assert.Equal(3, owned[GameSource.Steam].Count); // kept for when they are shown again

            string[] Names(Dictionary<GameSource, List<StoreItem>> lists) =>
                LibraryCatalog.Build([installed], [], lists).Select(e => e.Name).Order().ToArray();
        }

        private static StoreItem Owned(string title, GameSource source, string id) =>
            new() { Title = title, Source = source, Id = id };
    }
}
