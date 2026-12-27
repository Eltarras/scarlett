using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class UbisoftInstallsTests
    {
        private static readonly WindowsApp[] Apps =
        {
            new("Uplay Install 4553", "Anno 1800", "C:/Games/Anno 1800/", null),
            new("Uplay", "Ubisoft Connect", @"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher", null),
            new("Steam App 4553", "Another game", @"C:\Steam\Another game", null),
        };

        private static UbisoftInstalls.Install? Resolve(UbisoftInstalls.Entry entry, Func<string, bool>? exists = null) =>
            UbisoftInstalls.Resolve(entry, exists ?? (_ => true), out _);

        [Fact]
        public void ReadsAGameWithItsNameFromWindowsInstalledApps()
        {
            var install = Resolve(UbisoftInstalls.Describe("4553", "C:/Games/Anno 1800/", Apps))!;
            Assert.Equal(new UbisoftInstalls.Install("4553", "Anno 1800", @"C:\Games\Anno 1800"), install);
        }

        [Fact]
        public void WithoutAnEntryTheFolderNamesIt() =>
            Assert.Equal("Far Cry 6", Resolve(UbisoftInstalls.Describe("920", "D:/Ubisoft/Far Cry 6/", Apps))!.Name);

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("D:/")]
        public void AMissingFolderIsTakenFromTheEntry(string? installDir) =>
            Assert.Equal(@"C:\Games\Anno 1800", Resolve(UbisoftInstalls.Describe("4553", installDir, Apps))!.Folder);

        [Theory]
        [InlineData("4553", null, "no folder")]
        [InlineData("4553", "D:/Gone/", "its folder is gone")]
        [InlineData("", "C:/Games/X/", "not a game's number")]
        [InlineData("12/../7", "C:/Games/X/", "not a game's number")]
        [InlineData("12345678901", "C:/Games/X/", "not a game's number")]
        public void ADamagedOrStaleRecordIsLeftOutWithTheReason(string id, string? installDir, string why)
        {
            Assert.Null(UbisoftInstalls.Resolve(new UbisoftInstalls.Entry(id, installDir), folder => folder != @"D:\Gone", out string? skipped));
            Assert.Equal(why, skipped);
        }

        [Fact]
        public void TheRecordWithANameComesFirst()
        {
            var order = UbisoftInstalls.Order(new UbisoftInstalls.Entry[] { new("100", "C:/G/X"), new("20", "C:/G/X"), new("3000", "C:/G/X", "X") });
            Assert.Equal(new[] { "3000", "20", "100" }, order.Select(entry => entry.Id));
        }

        [Fact]
        public void StartsAndUninstallsThroughTheLauncher()
        {
            Assert.Equal("uplay://launch/4553/0", UbisoftInstalls.LaunchLink("4553"));
            Assert.Equal("uplay://uninstall/4553", UbisoftInstalls.UninstallLink("4553"));
        }

        [Theory]
        [InlineData("uplay://launch/4553/0", "4553")]
        [InlineData("UPLAY://launch/4553", "4553")]
        [InlineData("uplay://uninstall/4553", null)]
        [InlineData("uplay://launch/", null)]
        [InlineData("steam://rungameid/4553", null)]
        public void KnowsTheGameALinkStarts(string link, string? id) => Assert.Equal(id, UbisoftInstalls.IdFromLink(link));

        [Fact]
        public void AShortcutAddedByHandIsThatGame()
        {
            var game = new Game { Key = "ubisoft:4553", Source = GameSource.Ubisoft, SourceId = "4553", InstallDir = @"C:\Games\Anno 1800" };
            var other = new Game { Key = "ubisoft:45", Source = GameSource.Ubisoft, SourceId = "45", InstallDir = @"C:\Games\Y" };
            var own = new OwnTitle("manual:a", Array.Empty<string>(), new[] { "uplay://launch/4553/0" }, "");
            Assert.Same(game, LauncherGames.AddedByHand(new[] { other, game }, new[] { own })["manual:a"]);
        }
    }
}
