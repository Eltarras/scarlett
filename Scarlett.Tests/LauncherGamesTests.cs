using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>What the launchers' games share: the switches, and which record of one install is listed.</summary>
    public sealed class LauncherGamesTests
    {
        private static Game Installed(GameSource source, string id, string? folder, string name = "A Game") =>
            new() { Key = $"{source}:{id}", Source = source, SourceId = id, Name = name, InstallDir = folder };

        private static OwnTitle Own(string key, string? program = null, string? link = null, string arguments = "") =>
            new(key, program == null ? Array.Empty<string>() : new[] { program }, link == null ? Array.Empty<string>() : new[] { link }, arguments);

        // ── The switches ────────────────────────────────────────────────────

        [Fact]
        public void EachIsOnByDefaultAndHasItsOwnSwitch()
        {
            foreach (var launcher in LauncherGames.All)
            {
                Assert.True(LauncherGames.IsOn(launcher, Array.Empty<string>()));
                Assert.False(LauncherGames.IsOn(launcher, new[] { launcher.Name }));
                Assert.All(LauncherGames.All.Where(other => other != launcher),
                    other => Assert.True(LauncherGames.IsOn(other, new[] { launcher.Name })));
            }
        }

        [Fact]
        public void TheSavedListLosesTheGamesOfALauncherThatIsOff()
        {
            var steam = Installed(GameSource.Steam, "1", @"C:\Steam\A");
            var games = LauncherGames.All.Select(launcher => Installed(launcher.Source, "1", null)).Prepend(steam).ToList();

            Assert.Equal(games, LauncherGames.Allowed(games, Array.Empty<string>()));
            Assert.Same(steam, Assert.Single(LauncherGames.Allowed(games, LauncherGames.All.Select(launcher => launcher.Name).ToArray())));
        }

        [Fact]
        public void ATileIsForALauncherThatIsInstalledAndOnAndHasMore()
        {
            GameSource[] Tiles(UpdateChannel channel, string[] off, params GameSource[] installed) =>
                LauncherGames.WithTile(channel, off, launcher => installed.Contains(launcher.Source)).ToArray();
            var all = LauncherGames.All.Select(launcher => launcher.Source).ToArray();

            // RecompLauncher has none: it isn't an account with games that wait to be installed.
            Assert.Equal(new[] { GameSource.Ubisoft, GameSource.Ea, GameSource.BattleNet }, Tiles(UpdateChannel.Experimental, Array.Empty<string>(), all));
            Assert.Equal(new[] { GameSource.Ea }, Tiles(UpdateChannel.Experimental, Array.Empty<string>(), GameSource.Ea));
            Assert.Equal(new[] { GameSource.Ubisoft, GameSource.BattleNet }, Tiles(UpdateChannel.Experimental, new[] { "EA app" }, all));
            Assert.Empty(Tiles(UpdateChannel.Experimental, Array.Empty<string>()));
            Assert.Empty(Tiles(UpdateChannel.Stable, Array.Empty<string>(), all));
        }

        /// <summary>A launcher Scarlett started ahead is put behind Home again unless the player asked for it.</summary>
        [Fact]
        public void PressingATileCountsAsThePlayerOpeningTheLauncher()
        {
            string library = System.IO.File.ReadAllText(System.IO.Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett", "Surfaces", "Library", "LibrarySurface.cs"));
            string open = library[library.IndexOf("void OpenLauncher(GameSource source)", StringComparison.Ordinal)..];
            int says = open.IndexOf("PreloadLaunchers.PlayerOpens();", StringComparison.Ordinal);
            Assert.InRange(says, 0, open.IndexOf("LauncherGames.OpenAsync(launcher)", StringComparison.Ordinal));
        }

        [Fact]
        public void EveryLauncherHasANameThatIsItsLabel()
        {
            Assert.All(LauncherGames.All, launcher => Assert.Equal(launcher.Name, new Game { Source = launcher.Source }.SourceLabel));
            Assert.Null(LauncherGames.Of(GameSource.Steam));
            Assert.Null(LauncherGames.Of(GameSource.Manual));
        }

        // ── Folders ─────────────────────────────────────────────────────────

        [Theory]
        [InlineData("C:/Games/Anno 1800/", @"C:\Games\Anno 1800")]
        [InlineData(" \"D:\\Games\\X\\\" ", @"D:\Games\X")]
        [InlineData(@"\\nas\games\X", @"\\nas\games\X")]
        [InlineData("C:/", null)]
        [InlineData("C:", null)]
        [InlineData("Games/X", null)]
        [InlineData(@"C:\Games\..\Windows", null)]
        [InlineData("   ", null)]
        [InlineData(null, null)]
        public void ReadsAFolderAsWindowsWritesIt(string? written, string? folder) => Assert.Equal(folder, LauncherGames.Folder(written));

        // ── A store's game ──────────────────────────────────────────────────

        [Theory]
        [InlineData(GameSource.Steam)]
        [InlineData(GameSource.Epic)]
        [InlineData(GameSource.Xbox)]
        [InlineData(GameSource.Gog)]
        public void AGameInAStoresFolderIsTheStoresAlone(GameSource store)
        {
            var theirs = Installed(store, "242050", @"C:\Steam\steamapps\common\Assassin's Creed IV Black Flag");
            var again = Installed(GameSource.Ubisoft, "273", @"c:\steam\steamapps\common\assassin's creed iv black flag");
            var other = Installed(GameSource.Ubisoft, "274", @"C:\Ubisoft\Far Cry");

            Assert.Equal(new[] { theirs, other }, LauncherGames.WithoutDoubles(new[] { theirs, again, other }));
        }

        [Fact]
        public void AFolderInsideTheStoresIsTheSameInstall()
        {
            var xbox = Installed(GameSource.Xbox, "x", @"C:\XboxGames\Far Cry 6");
            Assert.Same(xbox, Assert.Single(LauncherGames.WithoutDoubles(new[] { xbox, Installed(GameSource.Ubisoft, "1", @"C:\XboxGames\Far Cry 6\Content") })));
        }

        [Fact]
        public void AFolderThatOnlyStartsTheSameIsAnotherGame()
        {
            var games = new[] { Installed(GameSource.Steam, "1", @"C:\Games\Far Cry"), Installed(GameSource.Ubisoft, "2", @"C:\Games\Far Cry 6") };
            Assert.Equal(games, LauncherGames.WithoutDoubles(games));
        }

        [Fact]
        public void TwoInstallsOfOneTitleBothStay()
        {
            // The library puts them on one tile (LibraryCatalog), with both copies to choose from.
            var steam = Installed(GameSource.Steam, "1", @"C:\Steam\Far Cry 6", "Far Cry 6");
            var ubisoft = Installed(GameSource.Ubisoft, "2", @"D:\Ubisoft\Far Cry 6", "Far Cry 6");
            var games = LauncherGames.WithoutDoubles(new[] { steam, ubisoft });

            Assert.Equal(new[] { steam, ubisoft }, games);
            var entry = Assert.Single(LibraryCatalog.Build(games, Array.Empty<Game>(), new Dictionary<GameSource, List<StoreItem>>()));
            Assert.Equal(new[] { steam, ubisoft }, entry.Games);
        }

        [Fact]
        public void OfALaunchersRecordsForOneFolderTheFirstStays()
        {
            var game = Installed(GameSource.Ubisoft, "1", @"C:\U\Anno");
            Assert.Same(game, Assert.Single(LauncherGames.WithoutDoubles(new[] { game, Installed(GameSource.Ubisoft, "2", @"C:\U\anno") })));
        }

        // ── Added by hand ───────────────────────────────────────────────────

        [Fact]
        public void AProgramInTheGamesFolderIsThatGame()
        {
            var anno = Installed(GameSource.Ubisoft, "1", @"C:\U\Anno 1800");
            var other = Installed(GameSource.Ubisoft, "2", @"C:\U\Anno");
            var same = LauncherGames.AddedByHand(new[] { anno, other }, new[] { Own("manual:a", @"c:\u\anno 1800\Bin\Win64\Anno1800.exe") });

            Assert.Same(anno, Assert.Single(same).Value);
            Assert.True(same.ContainsKey("manual:a"));
        }

        [Fact]
        public void OtherProgramsAndStoreGamesAreLeftAlone()
        {
            var games = new[] { Installed(GameSource.Steam, "1", @"C:\Steam\X"), Installed(GameSource.Ubisoft, "2", @"C:\Ubisoft Game Launcher\games\Y") };
            Assert.Empty(LauncherGames.AddedByHand(games, new[]
            {
                Own("manual:a", @"C:\Steam\X\x.exe"),                       // a store's game: as before
                Own("manual:b", @"C:\Ubisoft Game Launcher\upc.exe"),       // the launcher itself
                Own("manual:c", link: "steam://rungameid/2"),
                Own("manual:d"),
            }));
        }

        [Fact]
        public void NothingAddedByHandHidesAnythingWithoutLaunchers()
        {
            Assert.Empty(LauncherGames.AddedByHand(new[] { Installed(GameSource.Steam, "1", @"C:\S\X") }, new[] { Own("manual:a", @"C:\S\X\x.exe") }));
        }

        // ── How the library knows them ──────────────────────────────────────

        [Fact]
        public void TheLauncherIsNotTheGame()
        {
            foreach (var launcher in LauncherGames.All)
            {
                var game = Installed(launcher.Source, "1", @"C:\Games\X");
                game.LaunchKind = LaunchKind.Exe;
                game.LaunchTarget = @"C:\Program Files (x86)\Launcher\launcher.exe";
                Assert.Empty(LaunchIdentity.Programs(game));
                Assert.True(LaunchIdentity.Matches(game, LaunchIdentity.InstallDir(game), LaunchIdentity.Programs(game), @"C:\Games\X\bin\x.exe", null));
                Assert.False(LaunchIdentity.Matches(game, LaunchIdentity.InstallDir(game), LaunchIdentity.Programs(game), game.LaunchTarget, null));
            }
        }
    }
}
