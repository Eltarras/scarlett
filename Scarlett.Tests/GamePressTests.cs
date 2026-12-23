using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class GamePressTests
    {
        private static readonly ScarlettSettingsData OpensPage = new(), StartsIt = new() { StartGamesWithA = true };

        private static Game Game(string name, long lastPlayed = 0, bool app = false) => new()
        {
            Key = "steam:" + name, Source = GameSource.Steam, SourceId = name, Name = name, LastPlayed = lastPlayed, IsApp = app,
        };

        private static LibraryEntry Entry(params Game[] games)
        {
            var entry = new LibraryEntry { Key = "title", Name = "Title", MatchName = "Title" };
            entry.Games.AddRange(games);
            return entry;
        }

        [Fact]
        public void AClosedGameIsStartedOnlyWhenTheSettingSaysSo()
        {
            Assert.False(GamePress.Starts(GameRunState.Closed, OpensPage));
            Assert.True(GamePress.Starts(GameRunState.Closed, StartsIt));
        }

        [Theory]
        [InlineData(GameRunState.Running, "ReturnToGame")]
        [InlineData(GameRunState.Suspended, "Resume")]
        public void ARunningOrSuspendedGameStaysAsItIs(object state, string label)
        {
            var run = (GameRunState)state;
            foreach (var settings in new[] { OpensPage, StartsIt })
            {
                Assert.False(GamePress.Starts(run, settings));
                Assert.Equal(label, GamePress.Label(Game("a"), run, settings));
            }
        }

        [Fact]
        public void TheLabelSaysWhatADoes()
        {
            Assert.Equal("Open", GamePress.Label(Game("a"), GameRunState.Closed, OpensPage));
            Assert.Equal("Play", GamePress.Label(Game("a"), GameRunState.Closed, StartsIt));
            Assert.Equal("Open", GamePress.Label(Game("a", app: true), GameRunState.Closed, StartsIt));
        }

        [Fact]
        public void OptionsSaysResumeForASuspendedGame()
        {
            Assert.Equal("Resume", GamePress.OptionsLabel(Game("a"), GameRunState.Suspended));
            Assert.Equal("Resume", GamePress.OptionsLabel(Game("a", app: true), GameRunState.Suspended));
            Assert.Equal("Play", GamePress.OptionsLabel(Game("a"), GameRunState.Closed));
            Assert.Equal("Open", GamePress.OptionsLabel(Game("a", app: true), GameRunState.Closed));
        }

        [Fact]
        public void TheLibraryStartsTheCopyPlayedLast()
        {
            var older = Game("older", 10);
            var newer = Game("newer", 20);
            Assert.Same(newer, GamePress.Starting(Entry(older, newer), _ => GameRunState.Closed, StartsIt));
            Assert.Null(GamePress.Starting(Entry(older, newer), _ => GameRunState.Closed, OpensPage));
        }

        [Fact]
        public void ATitleThatIsNotInstalledOpensItsPage() =>
            Assert.Null(GamePress.Starting(Entry(), _ => GameRunState.Closed, StartsIt));

        [Theory]
        [InlineData(GameRunState.Running)]
        [InlineData(GameRunState.Suspended)]
        public void ATitleWithACopyOpenAlreadyOpensItsPage(object state)
        {
            var older = Game("older", 10);
            var newer = Game("newer", 20);
            var states = new Dictionary<Game, GameRunState> { [older] = (GameRunState)state, [newer] = GameRunState.Closed };
            Assert.Null(GamePress.Starting(Entry(older, newer), g => states[g], StartsIt));
        }
    }
}
