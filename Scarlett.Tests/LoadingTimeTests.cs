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
    }
}
