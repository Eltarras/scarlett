using Scarlett.Models;
using Scarlett.Services.Library;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>When a game came into the library: the first date noted, kept.</summary>
    public sealed class AddedDatesTests
    {
        private const long Now = 1_800_000_000;

        private static Game Found(string key, long added) => new() { Key = key, Name = key, Added = added };

        [Fact]
        public void GamesFromBeforeTheRecordGetTheirInstallDates()
        {
            var record = new Dictionary<string, long>();
            var games = new[] { Found("steam:1", 1_600_000_000), Found("xbox:2", 1_700_000_000) };

            Assert.True(AddedDates.Note(record, games, Now));
            Assert.Equal(new[] { 1_600_000_000L, 1_700_000_000L }, games.Select(AddedDates.Of));
            Assert.Equal(1_600_000_000, record["steam:1"]);
        }

        [Fact]
        public void TheFirstDateStaysThroughUpdatesMovesAndReinstalls()
        {
            var record = new Dictionary<string, long>();
            AddedDates.Note(record, new[] { Found("steam:1", 1_600_000_000) }, Now);
            AddedDates.Note(record, new Game[0], Now + 10); // its SD card is out

            var again = Found("steam:1", Now + 20);
            Assert.False(AddedDates.Note(record, new[] { again }, Now + 30)); // nothing new to save
            Assert.Equal(1_600_000_000, AddedDates.Of(again));
            Assert.Equal(Now + 20, again.Added); // Home's own order still goes by the install
        }

        [Theory]
        [InlineData(0)]          // no folder to ask
        [InlineData(Now + 1000)] // a clock that was wrong
        public void WithoutAnInstallDateItIsWhenScarlettFirstSawTheGame(long added)
        {
            var record = new Dictionary<string, long>();
            var game = Found("gog:1", added);

            Assert.True(AddedDates.Note(record, new[] { game }, Now));
            Assert.Equal(Now, AddedDates.Of(game));
        }

        [Fact]
        public void AGameYouAddedYourselfGoesByThatDay() =>
            Assert.Equal(123, AddedDates.Of(new Game { Key = "manual:1", Source = GameSource.Manual, Added = 123 }));
    }
}
