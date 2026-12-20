using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>#335: a game launched from the Library moves to the front of Home.</summary>
    public sealed class PlayedTimesTests
    {
        private static Game Game(string key, long lastPlayed = 0) => new() { Key = key, Name = key, LastPlayed = lastPlayed };

        [Fact]
        public void MarkUpdatesEveryCopyWithTheSameKey()
        {
            // The game page holds the previous scan's object; the library now holds a new one with the same key.
            var stale = Game("xbox:witcher3", 10);
            var current = Game("xbox:witcher3", 10);
            var other = Game("steam:hades", 50);

            PlayedTimes.Mark(new[] { current, other }, stale, 100);

            Assert.Equal(100, stale.LastPlayed);
            Assert.Equal(100, current.LastPlayed);
            Assert.Equal(50, other.LastPlayed);
        }

        [Fact]
        public void MarkLeavesTheSameTitleOnAnotherStoreAlone()
        {
            var steam = Game("steam:witcher3", 10);
            var xbox = Game("xbox:witcher3", 10);

            PlayedTimes.Mark(new[] { steam, xbox }, xbox, 100);

            Assert.Equal(10, steam.LastPlayed);
            Assert.Equal(100, xbox.LastPlayed);
        }

        [Fact]
        public void MergeKeepsTheNewerTime()
        {
            var older = Game("a", 10);
            var newer = Game("b", 500);
            var unknown = Game("c", 7);

            PlayedTimes.Merge(new[] { older, newer, unknown }, new Dictionary<string, long> { ["a"] = 100, ["b"] = 200 });

            Assert.Equal(100, older.LastPlayed);
            Assert.Equal(500, newer.LastPlayed);
            Assert.Equal(7, unknown.LastPlayed);
        }

        [Fact]
        public void ALaunchThroughAStaleCopyPutsTheGameFirstOnHome()
        {
            var current = new List<Game> { Game("steam:alpha", 30), Game("steam:bravo", 20), Game("xbox:witcher3", 10) };
            var stale = Game("xbox:witcher3", 10); // the Library's copy from a scan that changed nothing

            var shelves = new ContributionRegistry();
            HomeShelves.Register(shelves);
            var home = new HomeViewModel(() => new List<Game>(), () => current.OrderByDescending(g => g.LastPlayed), () => 10,
                () => QuickResumePlacement.Row, shelves, _ => { }, _ => { }, _ => { }, () => { });
            home.Refresh();
            Assert.Equal("steam:alpha", home.Games.First().Name);

            PlayedTimes.Mark(current, stale, 100);
            home.Refresh();

            Assert.Equal("xbox:witcher3", home.Games.First().Name);
        }
    }
}
