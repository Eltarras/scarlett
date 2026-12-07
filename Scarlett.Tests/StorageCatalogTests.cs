using Scarlett.Models;
using Scarlett.Services.Library;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Settings → Storage: the game order, the drive filter, how much of each drive is games, and drive names.</summary>
    public sealed class StorageCatalogTests
    {
        [Fact]
        public void SizeSortsLargestFirstWithUnknownSizesLast()
        {
            var small = Installed("Small", @"C:\Games\Small");
            var big = Installed("Big", @"C:\Games\Big");
            var unknown = Installed("Unknown", @"C:\Games\Unknown");
            var zero = Installed("Zero", @"C:\Games\Zero");
            var sizes = Sizes((small, 10), (big, 500), (zero, 0));

            var sorted = StorageCatalog.Sort(new[] { unknown, small, zero, big }, StorageSort.Size, sizes);

            Assert.Equal(new[] { big, small, unknown, zero }, sorted);
        }

        [Fact]
        public void SizeTiesAreInNameOrder()
        {
            var b = Installed("Bravo", @"C:\B");
            var a = Installed("alpha", @"C:\A");

            Assert.Equal(new[] { a, b }, StorageCatalog.Sort(new[] { b, a }, StorageSort.Size, Sizes((a, 7), (b, 7))));
        }

        [Fact]
        public void LastPlayedPutsNeverPlayedFirstThenTheLeastRecent()
        {
            var recent = Installed("Recent", @"C:\R", lastPlayed: 3000);
            var old = Installed("Old", @"C:\O", lastPlayed: 1000);
            var never = Installed("Never", @"C:\N");
            var middle = Installed("Middle", @"C:\M", lastPlayed: 2000);

            var sorted = StorageCatalog.Sort(new[] { recent, old, never, middle }, StorageSort.LastPlayed, Sizes());

            Assert.Equal(new[] { never, old, middle, recent }, sorted);
        }

        [Fact]
        public void LastPlayedTiesAreLargestFirstThenUnknown()
        {
            var smallNever = Installed("A small", @"C:\S");
            var bigNever = Installed("B big", @"C:\B");
            var unknownNever = Installed("C unknown", @"C:\U");
            var played = Installed("Played", @"C:\P", lastPlayed: 50);

            var sorted = StorageCatalog.Sort(new[] { played, smallNever, unknownNever, bigNever }, StorageSort.LastPlayed,
                Sizes((smallNever, 1), (bigNever, 900), (played, 5000)));

            Assert.Equal(new[] { bigNever, smallNever, unknownNever, played }, sorted);
        }

        [Fact]
        public void NameSortsAToZIgnoringCase()
        {
            var zelda = Installed("zelda", @"C:\Z");
            var alan = Installed("Alan Wake", @"C:\A");
            var hades = Installed("HADES", @"C:\H");

            var sorted = StorageCatalog.Sort(new[] { zelda, hades, alan }, StorageSort.Name, Sizes((zelda, 999)));

            Assert.Equal(new[] { alan, hades, zelda }, sorted);
        }

        [Theory]
        [InlineData(@"C:\Games\Hades", "C:")]
        [InlineData(@"d:\SteamLibrary\steamapps\common\Hades", "D:")]
        [InlineData(@"\\server\share\Hades", null)]
        [InlineData("Games", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void TheDriveIsTheLetterOfTheInstallFolder(string? folder, string? drive) =>
            Assert.Equal(drive, StorageCatalog.DriveOf(folder));

        [Fact]
        public void TheDriveFilterKeepsOnlyThatDrivesGames()
        {
            var internalGame = Installed("Internal", @"C:\Games\A");
            var cardGame = Installed("Card", @"d:\Games\B");
            var nowhere = Installed("Nowhere", null);
            var games = new[] { internalGame, cardGame, nowhere };

            Assert.Equal(new[] { cardGame }, StorageCatalog.OnDrive(games, "D:"));
            Assert.Equal(new[] { cardGame }, StorageCatalog.OnDrive(games, "d:"));
            Assert.Equal(new[] { internalGame }, StorageCatalog.OnDrive(games, "C:"));
            Assert.Equal(games, StorageCatalog.OnDrive(games, null));
            Assert.Empty(StorageCatalog.OnDrive(games, "E:"));
            Assert.Equal(new[] { "C:", "D:" }, StorageCatalog.Drives(new[] { cardGame, internalGame, nowhere, Installed("Other", @"c:\X") }));
        }

        [Fact]
        public void DriveTotalsCountOnlyKnownSizes()
        {
            var a = Installed("A", @"C:\A");
            var b = Installed("B", @"C:\B");
            var unknown = Installed("Unknown", @"C:\U");
            var card = Installed("Card", @"D:\C");
            var nowhere = Installed("Nowhere", null);

            var totals = StorageCatalog.TotalsByDrive(new[] { a, b, unknown, card, nowhere },
                Sizes((a, 100), (b, 50), (card, 7), (nowhere, 1000)));

            Assert.Equal(2, totals.Count);
            Assert.Equal(150L, totals["C:"]);
            Assert.Equal(7L, totals["d:"]);
            Assert.Empty(StorageCatalog.TotalsByDrive(new[] { unknown }, Sizes()));
        }

        [Theory]
        // system, microSD, removable, label, living room
        [InlineData(true, false, false, "Windows", false, DriveNameKind.InternalSsd)]
        [InlineData(true, false, false, null, true, DriveNameKind.SystemDrive)]
        [InlineData(false, true, true, "SD", false, DriveNameKind.MicroSd)]
        [InlineData(false, true, false, null, true, DriveNameKind.MicroSd)]
        [InlineData(false, false, true, "USB", false, DriveNameKind.Removable)]
        [InlineData(false, false, false, "Games", false, DriveNameKind.Label)]
        [InlineData(false, false, false, " ", false, DriveNameKind.Plain)]
        [InlineData(false, false, false, null, true, DriveNameKind.Plain)]
        public void DrivesAreNamedByWhatTheyAre(bool system, bool microSd, bool removable, string? label, bool livingRoom, DriveNameKind kind) =>
            Assert.Equal(kind, StorageCatalog.NameKind(system, microSd, removable, label, livingRoom));

        [Fact]
        public void TheSummaryCountsTheSystemDriveAndTheMicroSdCard()
        {
            var system = Drive("C:", system: true, free: 212);
            var card = Drive("D:", microSd: true, free: 98);
            var usb = Drive("E:", free: 5);

            var (both, withCard) = StorageCatalog.SummaryFigures(new[] { usb, card, system });
            Assert.Equal(212L, both);
            Assert.Equal(98L, withCard);
            var (alone, noCard) = StorageCatalog.SummaryFigures(new[] { system, usb });
            Assert.Equal(212L, alone);
            Assert.Null(noCard);
            var (none, nothing) = StorageCatalog.SummaryFigures(new StorageDrive[0]);
            Assert.Null(none);
            Assert.Null(nothing);
        }

        [Fact]
        public void ADriveIsAsFullAsItsUsedSpace()
        {
            Assert.Equal(0.75, Drive("C:", free: 25, total: 100).Used, 3);
            Assert.Equal(0.0, Drive("C:", free: 0, total: 0).Used);
        }

        [Fact]
        public void ASizeBelongsToTheGameInItsFolder()
        {
            var game = Installed("Hades", @"C:\Games\Hades");
            var moved = Installed("Hades", @"D:\Games\Hades");

            Assert.NotEqual(StorageCatalog.SizeKey(game), StorageCatalog.SizeKey(moved));
            Assert.Equal(StorageCatalog.SizeKey(game), StorageCatalog.SizeKey(Installed("Hades", @"C:\Games\Hades")));
        }

        private static Game Installed(string name, string? folder, long lastPlayed = 0) =>
            new() { Name = name, Key = "steam:" + name, Source = GameSource.Steam, SourceId = name, InstallDir = folder, LastPlayed = lastPlayed };

        private static System.Func<Game, long?> Sizes(params (Game Game, long Bytes)[] sizes)
        {
            var known = sizes.ToDictionary(s => s.Game, s => s.Bytes);
            return game => known.TryGetValue(game, out var bytes) ? bytes : null;
        }

        private static StorageDrive Drive(string letter, bool system = false, bool microSd = false, long free = 0, long total = 1000) =>
            new(letter, null, system, Removable: microSd, microSd, free, total);
    }
}
