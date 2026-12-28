using Scarlett.Models;
using Scarlett.Services.Library;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Titles moved between Games and Apps by hand (≡ Options).</summary>
    public sealed class TitleKindsTests
    {
        private static Game Title(string name, bool app = false, GameSource source = GameSource.Steam, string? id = null) =>
            new() { Key = $"{source}:{id ?? name}".ToLowerInvariant(), Source = source, SourceId = id ?? name, Name = name, IsApp = app };

        private static readonly Dictionary<string, bool> None = new();

        /// <summary>The player moves these: the choices kept, and the titles as they are then listed.</summary>
        private static Dictionary<string, bool> Move(IReadOnlyDictionary<string, bool> moved, bool toApps, params Game[] games)
        {
            var next = TitleKinds.Move(moved, games, toApps);
            TitleKinds.Apply(games, next);
            return next;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AMovedTitleStaysMovedAfterEveryScan(bool foundAsApp)
        {
            var moved = Move(None, !foundAsApp, Title("Aseprite", foundAsApp));

            for (int scan = 0; scan < 3; scan++)
            {
                var found = Title("Aseprite", foundAsApp); // each scan makes new ones, listed as their store says
                TitleKinds.Apply(found, moved);
                TitleKinds.Apply(found, moved); // and the lists apply it again
                Assert.Equal(!foundAsApp, found.IsApp);
                Assert.True(TitleKinds.IsMoved(found));
            }
        }

        [Fact]
        public void MovedBackThereIsNoChoiceLeftAndScarlettDecidesAgain()
        {
            var game = Title("Aseprite");
            var moved = Move(None, true, game);
            Assert.True(game.IsApp);

            moved = Move(moved, false, game);

            Assert.Empty(moved);
            Assert.False(game.IsApp);
            Assert.False(TitleKinds.IsMoved(game));
            var later = Title("Aseprite", app: true); // Steam calls it software from now on
            TitleKinds.Apply(later, moved);
            Assert.True(later.IsApp);
        }

        [Fact]
        public void TheChoiceIsKeptWhenTheStoreChangesItsMindToTheSame()
        {
            var moved = Move(None, true, Title("Aseprite"));

            var software = Title("Aseprite", app: true);
            TitleKinds.Apply(software, moved);

            Assert.True(software.IsApp);
            Assert.False(TitleKinds.IsMoved(software)); // it is where it was found, so it isn't "moved by you"
            Assert.Empty(TitleKinds.Move(moved, new[] { software }, toApps: true));
            Assert.False(TitleKinds.Move(moved, new[] { software }, toApps: false)[software.Key]);
        }

        [Fact]
        public void OtherChoicesAndTheOldListAreLeftAsTheyWere()
        {
            var before = new Dictionary<string, bool> { ["steam:other"] = true };

            var after = TitleKinds.Move(before, new[] { Title("Aseprite") }, toApps: true);

            Assert.Equal(new[] { "steam:other" }, before.Keys);
            Assert.True(after["steam:other"]);
            Assert.True(after["steam:aseprite"]);
        }

        [Fact]
        public void TheLibraryCacheKeepsWhatWasFoundApartFromTheChoice()
        {
            var game = Title("Aseprite");
            var moved = Move(None, true, game);

            var cached = JsonSerializer.Deserialize(JsonSerializer.Serialize(new List<Game> { game }, ScarlettJsonContext.Default.ListGame), ScarlettJsonContext.Default.ListGame)!;

            // The next scan can't read Steam's file: the title is what it was found to be, not what the player chose.
            Assert.False(LibraryCatalog.IsApp(null, game.Key, cached));
            // A choice that is gone from the settings leaves nothing behind.
            TitleKinds.Apply(cached, None);
            Assert.False(cached[0].IsApp);
            TitleKinds.Apply(cached, moved);
            Assert.True(cached[0].IsApp);
        }

        [Fact]
        public void AScanWhereTheStoreChangedItsMindIsSavedAlthoughTheTitleStaysWhereItIs()
        {
            var moved = new Dictionary<string, bool> { ["steam:aseprite"] = true };
            Game Scanned(bool app) { var g = Title("Aseprite", app); TitleKinds.Apply(g, moved); return g; }

            Assert.False(LibraryCatalog.SameScan(new[] { Scanned(false) }, new[] { Scanned(true) }));
            Assert.True(LibraryCatalog.SameScan(new[] { Scanned(false) }, new[] { Scanned(false) }));
        }

        [Fact]
        public void AnEmulatedGameIsNeverAnApp()
        {
            var rom = Title("Metroid Fusion", source: GameSource.Emulated);

            Assert.False(TitleKinds.CanMove(rom));
            Assert.Empty(Move(None, true, rom));
            TitleKinds.Apply(rom, new Dictionary<string, bool> { [rom.Key] = true });
            Assert.False(rom.IsApp);
        }

        [Fact]
        public void AStoresGameMovedToAppsIsStillItsStoresGameWithItsArt()
        {
            var game = Title("Wallpaper Game", source: GameSource.Xbox);
            Move(None, true, game);
            Assert.True(TitleKinds.IsGameAtHeart(game)); // so it can still be uninstalled
            Assert.False(TitleKinds.ShownByIcon(game));
            Assert.True(TitleKinds.ArtStandsInForIcon(game)); // no program found: the game's art, not an empty tile

            var software = Title("Lossless Scaling", app: true);
            Assert.False(TitleKinds.IsGameAtHeart(software));
            Assert.True(TitleKinds.ShownByIcon(software));
            Assert.False(TitleKinds.ArtStandsInForIcon(software));
            Move(None, false, software);
            Assert.True(TitleKinds.IsGameAtHeart(software));
            Assert.False(TitleKinds.ShownByIcon(software));
            Assert.False(TitleKinds.ArtStandsInForIcon(software));

            var byHand = Title("Spotify", source: GameSource.Manual);
            Move(None, true, byHand);
            Assert.True(TitleKinds.ShownByIcon(byHand)); // any art it had was only looked up by its name
            Assert.False(TitleKinds.ArtStandsInForIcon(byHand));
        }

        [Fact]
        public void AMovedGameDoesNotComeUpAsOneStillToDownload()
        {
            var game = Title("Aseprite", id: "431730");
            var owned = new Dictionary<GameSource, List<StoreItem>>
            {
                [GameSource.Steam] = new() { new StoreItem { Source = GameSource.Steam, Id = "431730", Title = "Aseprite" }, new StoreItem { Source = GameSource.Steam, Id = "1", Title = "Hades" } },
            };
            string[] Titles(params Game[] apps) =>
                LibraryCatalog.Build(new List<Game>(), LibraryCatalog.NotListedAsOwned(new List<Game>(), apps), owned).Select(e => e.Name).ToArray();
            Assert.Equal(new[] { "Aseprite", "Hades" }, Titles());

            Move(None, true, game);

            Assert.Equal(new[] { "Hades" }, Titles(game));
            // An app added by hand only has the name: the store's game of that name is still to be had.
            Assert.Equal(new[] { "Aseprite", "Hades" }, Titles(Title("Aseprite", app: true, source: GameSource.Manual)));
        }

        [Fact]
        public void EveryCopyOfAGameMovesAndComesBackTogether()
        {
            Game steam = Title("Hades™"), epic = Title("HADES", source: GameSource.Epic), other = Title("Celeste"), software = Title("Hades", app: true, id: "tool");

            var together = LibraryCatalog.MovedTogether(steam, new[] { software }, _ => new[] { steam, epic });
            Assert.Equal(new[] { steam, epic }, together);
            Move(None, true, steam, epic, other);

            var apps = new[] { steam, epic, other, software };
            Assert.Equal(new[] { steam, epic }, LibraryCatalog.MovedTogether(epic, apps, _ => new Game[0]));
            // What was an app to begin with moves by itself.
            Assert.Equal(new[] { software }, LibraryCatalog.MovedTogether(software, apps, _ => new Game[0]));
        }

        [Fact]
        public void ATitleThatIsNotInTheListsAnyMoreStillMoves()
        {
            // The page's copy from before the last scan, by another object with the same key.
            Game onThePage = Title("Hades"), inTheLibrary = Title("Hades");
            Assert.Equal(new[] { inTheLibrary }, LibraryCatalog.MovedTogether(onThePage, new Game[0], _ => new[] { inTheLibrary }));
            Assert.Equal(new[] { onThePage }, LibraryCatalog.MovedTogether(onThePage, new Game[0], _ => new Game[0]));
        }
    }
}
