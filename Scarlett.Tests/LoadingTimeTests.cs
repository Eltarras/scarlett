using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>What the loading screen says about time and progress: only what is known.</summary>
    public sealed class LoadingTimeTests
    {
        [Fact]
        public void TheBarNeverStandsForAGuessInTheQuieterLook()
        {
            Assert.False(LoadingTime.Bar(quiet: true, done: null));
            Assert.True(LoadingTime.Bar(quiet: true, done: 0.38));
            // Without the look, the bar is what it was: always there.
            Assert.True(LoadingTime.Bar(quiet: false, done: null));
        }

        [Theory]
        [InlineData(0, "")]
        [InlineData(9.9, "")]
        [InlineData(10, "0:10")]
        [InlineData(80, "1:20")]
        public void TheTimeShowsFromTenSecondsOn(double seconds, string text) =>
            Assert.Equal(text, LoadingTime.Line(TimeSpan.FromSeconds(seconds)));

        [Fact]
        public void TheUsualTimeIsTheMiddleOfThreeStartsAndNothingBefore()
        {
            Assert.Null(LoadingTime.Usual(null));
            Assert.Null(LoadingTime.Usual(new[] { 24, 26 }));
            Assert.Equal(25, LoadingTime.Usual(new[] { 24, 90, 25 })); // one slow start doesn't move it much
            Assert.Equal(new[] { 26, 25, 31 }, LoadingTime.With(new[] { 24, 26, 25 }, TimeSpan.FromSeconds(31.2)));
            Assert.Equal(new[] { 1 }, LoadingTime.With(null, TimeSpan.Zero));
        }

        [Fact]
        public void LongerThanUsualIsSaidAfterTwiceTheUsualTime()
        {
            StartPace At(double seconds, int? usual = 25, bool held = false) => LoadingTime.Pace(TimeSpan.FromSeconds(seconds), usual, held);
            Assert.Equal(StartPace.Usual, At(14));
            Assert.Equal(StartPace.Usual, At(50));
            Assert.Equal(StartPace.Longer, At(51));
            Assert.Equal(StartPace.Unknown, At(51, usual: null));
            // An update, a question or a sleep: this start can't be compared.
            Assert.Equal(StartPace.Unknown, At(51, held: true));
        }

        [Theory]
        [InlineData(2, 5)]
        [InlineData(24, 25)]
        [InlineData(57, 55)]
        [InlineData(58, 60)]
        [InlineData(76, 80)]
        public void AboutIsRounded(int seconds, int about) => Assert.Equal(about, LoadingTime.About(seconds));

        [Fact]
        public void ARunningNumberStaysOneStep()
        {
            var steps = new StartSteps();
            Assert.True(steps.Note("Starting…", TimeSpan.Zero));
            Assert.False(steps.Note("Starting", TimeSpan.FromSeconds(1)));
            Assert.False(steps.Note("", TimeSpan.FromSeconds(1)));
            Assert.True(steps.Note("Updating Far Perigee 3 %", TimeSpan.FromSeconds(5)));
            Assert.True(steps.Note("Updating Far Perigee 38 %", TimeSpan.FromSeconds(60)));
            Assert.Equal(new[] { (TimeSpan.Zero, "Starting"), (TimeSpan.FromSeconds(5), "Updating Far Perigee 38 %") }, steps.All);
        }

        [Fact]
        public void TheOldestStepsMakeRoom()
        {
            var steps = new StartSteps();
            foreach (char c in "abcdefghij") steps.Note(c.ToString(), TimeSpan.Zero);
            Assert.Equal(StartSteps.Most, steps.All.Count);
            Assert.Equal("j", steps.All[^1].Text);
        }
    }
}
