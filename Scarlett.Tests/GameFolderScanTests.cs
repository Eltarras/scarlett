using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Scarlett.Services.Library;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class GameFolderScanTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "scarlett-scan-" + Guid.NewGuid().ToString("N"), "Games");

        public GameFolderScanTests() => Directory.CreateDirectory(_root);

        public void Dispose() => Directory.Delete(Path.GetDirectoryName(_root)!, recursive: true);

        private string Put(string path, int size = 1)
        {
            string file = Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, new byte[size]);
            return file;
        }

        private List<(string Name, string Program)> Scan(string? folder = null)
        {
            string root = folder == null ? _root : Path.Combine(_root, folder);
            return GameFolderScan.Run(root).Select(g => (g.Name, Path.GetRelativePath(root, g.Program).Replace('\\', '/'))).ToList();
        }

        [Fact]
        public void EachGameFolderIsOneGame()
        {
            Put("Hades/Hades.exe");
            Put("Celeste/Celeste.exe");
            Put("Celeste/unins000.exe", 50);
            Assert.Equal(new[] { ("Celeste", "Celeste/Celeste.exe"), ("Hades", "Hades/Hades.exe") }, Scan());
        }

        [Fact]
        public void LeavesOutWhatIsNeverTheGame()
        {
            Put("Hollow Knight/hollow_knight.exe");
            Put("Hollow Knight/UnityCrashHandler64.exe", 90);
            Put("Hollow Knight/_CommonRedist/vcredist/anything.exe", 90);
            Put("Setups/setup.exe");
            Put("Setups/vc_redist.x64.exe");
            Assert.Equal(new[] { ("Hollow Knight", "Hollow Knight/hollow_knight.exe") }, Scan());
        }

        [Fact]
        public void FindsAProgramDeepInsideTheGame()
        {
            Put("The Witcher 3/bin/x64/witcher3.exe");
            Put("The Witcher 3/bin/x64_dx12/witcher3.exe");
            Put("The Witcher 3/tools/anything.exe", 90);
            Assert.Equal(new[] { ("The Witcher 3", "The Witcher 3/bin/x64/witcher3.exe") }, Scan());
        }

        [Fact]
        public void AGameIsPreferredToItsLauncher()
        {
            Put("Cyberpunk 2077/REDprelauncher.exe", 90);
            Put("Cyberpunk 2077/bin/x64/Cyberpunk2077.exe");
            Put("Only/Launcher.exe");
            Assert.Equal(new[] { ("Cyberpunk 2077", "Cyberpunk 2077/bin/x64/Cyberpunk2077.exe"), ("Only", "Only/Launcher.exe") }, Scan());
        }

        [Fact]
        public void AnUnrealGameStartsWithTheProgramAtItsTop()
        {
            Put("Stray/Stray.exe");
            Put("Stray/Hk_project/Binaries/Win64/Stray-Win64-Shipping.exe", 90);
            Put("Stray/Engine/Binaries/Win64/CrashReportClient.exe", 90);
            Assert.Equal(new[] { ("Stray", "Stray/Stray.exe") }, Scan());
        }

        [Fact]
        public void LooksThroughFoldersThatOnlyHoldGames()
        {
            Put("RPG/Old/Gothic/System/Gothic.exe");
            Put("RPG/Fable/Fable.exe");
            Assert.Equal(new[] { "Fable", "Gothic" }, Scan().Select(g => g.Name));
        }

        [Fact]
        public void AStoresOwnFolderIsNotAGame()
        {
            Put("Steam/steam.exe");
            Put("Steam/steamerrorreporter.exe", 90);
            Put("Steam/bin/cef/anything.exe", 90);
            Put("Steam/steamapps/common/Hades/x64/Hades.exe");
            Put("Epic Games/Launcher/Portal/Binaries/Win64/EpicGamesLauncher.exe");
            Put("GOG Galaxy/GalaxyClient.exe");
            Put("Celeste/Celeste.exe");
            Assert.Equal(new[] { "Celeste", "Hades" }, Scan().Select(g => g.Name));
            Assert.Equal(new[] { "Hades" }, Scan("Steam").Select(g => g.Name));
        }

        [Fact]
        public void LooseProgramsAreEachAGame()
        {
            Put("doom.exe");
            Put("Quake.lnk");
            Put("notes.txt");
            Put("uninstall.exe");
            var games = GameFolderScan.Run(_root, p => p.EndsWith("doom.exe") ? " DOOM " : null);
            Assert.Equal(new[] { "DOOM", "Quake" }, games.Select(g => g.Name));
            Assert.All(games, g => Assert.Null(g.Folder));
        }

        [Fact]
        public void TheGamesOwnFolderCanBePicked()
        {
            Put("Elden Ring/Game/eldenring.exe");
            Put("Elden Ring/Game/start_protected_game.exe", 90);
            Assert.Equal(new[] { ("Elden Ring", "Game/eldenring.exe") }, Scan("Elden Ring"));
        }

        [Fact]
        public void AnEmptyFolderHasNoGamesAndAMissingOneThrows()
        {
            Assert.Empty(Scan());
            Assert.ThrowsAny<IOException>(() => GameFolderScan.Run(Path.Combine(_root, "gone")));
        }

        [Theory]
        [InlineData("The Witcher 3", "witcher3", true)]
        [InlineData("Red Dead Redemption 2", "RDR2", true)]
        [InlineData("Stray", "Stray-Win64-Shipping", true)]
        [InlineData("Hades", "modviewer", false)]
        [InlineData("Hades", "x", false)]
        public void KnowsAProgramNamedAfterItsGame(string game, string program, bool named) =>
            Assert.Equal(named, GameFolderScan.NamedAfter(game, program));

        [Fact]
        public void KnowsWhatTheLibraryHas()
        {
            var game = new FoundGame("Hades", @"D:\Games\Hades\x64\Hades.exe", @"D:\Games\Hades");
            var loose = new FoundGame("doom", @"D:\Games\doom.exe", null);
            string[] none = [];
            Assert.False(GameFolderScan.InLibrary(game, none, none));
            Assert.True(GameFolderScan.InLibrary(game, [@"d:\games\hades\x64\hades.exe"], none));
            Assert.True(GameFolderScan.InLibrary(game, [@"D:\Games\Hades\x86\Hades.exe"], none));
            Assert.True(GameFolderScan.InLibrary(game, none, [@"D:/Games/Hades/"]));
            Assert.False(GameFolderScan.InLibrary(game, [@"D:\Games\Hades II\Hades2.exe"], [@"D:\Games\Had", ""]));
            Assert.False(GameFolderScan.InLibrary(loose, [@"D:\Games\quake.exe"], none));
        }
    }
}
