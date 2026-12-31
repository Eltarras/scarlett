using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The loading screen's bar: reported progress, the game's usual time, or a line that only moves.</summary>
    public sealed class LoadingBarTests
    {
        private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

        /// <summary>Looks every half second from one time to another, as the launch does. The last look is what the bar shows then.</summary>
        private static LoadingBarLook Look(LoadingBar bar, double from, double to, LaunchDoing doing = LaunchDoing.WithTheStore, double? done = null)
        {
            LoadingBarLook look = default;
            double before = 0;
            for (double s = from; s <= to; s += 0.5)
            {
                look = bar.Look(S(s), doing, done);
                if (look.Shows != LoadingBarShows.Time) continue;
                Assert.True(look.At >= before && look.Next >= look.At, $"back at {s} s");
                before = look.At;
            }
            return look;
        }

        [Fact]
        public void AGameWithoutAUsualTimeHasTheMovingLine()
        {
            Assert.Equal(new LoadingBarLook(LoadingBarShows.Line), Look(new LoadingBar(null), 0, 60));
            Assert.Equal(LoadingBarShows.Line, Look(new LoadingBar(0), 0, 1).Shows);
        }

        [Fact]
        public void TheBarFillsOverTheUsualTimeAndThenWaits()
        {
            var bar = new LoadingBar(20);
            Assert.Equal(new LoadingBarLook(LoadingBarShows.Time, 0, LoadingBar.Waits * 0.1), bar.Look(S(0), LaunchDoing.GettingReady, null));
            var half = Look(bar, 0.5, 10);
            Assert.Equal(LoadingBar.Waits / 2, half.At, 6);
            Assert.Equal(LoadingBar.Waits * 0.6, half.Next, 6);
            Assert.Equal(new LoadingBarLook(LoadingBarShows.Time, LoadingBar.Waits, LoadingBar.Waits), Look(bar, 10.5, 90));
        }

        [Fact]
        public void ItStandsStillWhileAQuestionWaitsAndGoesOnFromThere()
        {
            var bar = new LoadingBar(20);
            double at = Look(bar, 0, 5).At;
            var asked = Look(bar, 5.5, 60, LaunchDoing.NeedsYou);
            Assert.True(asked.Still);
            Assert.Equal(asked.At, asked.Next);
            Assert.Equal(at + LoadingBar.Waits * 0.5 / 20, asked.At, 6); // up to the look that found the question
            Assert.Equal(asked.At, bar.Look(S(60.5), LaunchDoing.WithTheStore, null).At, 6);
            Assert.True(new LoadingBar(null).Look(S(1), LaunchDoing.NeedsYou, null).Still);
        }

        [Fact]
        public void ASleepAndAQuestionBeforeTheStartDontFillIt()
        {
            var bar = new LoadingBar(20);
            double at = Look(bar, 0, 5).At;
            Assert.Equal(at, bar.Look(S(7205), LaunchDoing.WithTheStore, null).At);
            var asked = new LoadingBar(20);
            asked.Look(S(0), LaunchDoing.GettingReady, null);
            asked.Skip(S(9));
            Assert.Equal(LoadingBar.Waits * 0.05, asked.Look(S(10), LaunchDoing.WithTheStore, null).At, 6);
        }

        [Fact]
        public void ReportedProgressTakesOverAndTheUsualTimeDoesntComeBack()
        {
            var bar = new LoadingBar(20);
            Look(bar, 0, 5);
            Assert.Equal(new LoadingBarLook(LoadingBarShows.Progress, 0.38), bar.Look(S(5.5), LaunchDoing.Updating, 0.38));
            Assert.Equal(1, bar.Look(S(6), LaunchDoing.Updating, 1.2).At);
            // The bar was full a moment ago: it doesn't start again from a quarter.
            Assert.Equal(LoadingBarShows.Line, bar.Look(S(6.5), LaunchDoing.Starting, null).Shows);
            Assert.Equal(LoadingBarShows.Progress, Look(new LoadingBar(null), 0, 1, LaunchDoing.Updating, 0.1).Shows);
        }

        [Fact]
        public void AnUpdateThatDoesntSayHowFarItIsHasTheLine() =>
            Assert.Equal(new LoadingBarLook(LoadingBarShows.Line), Look(new LoadingBar(20), 0, 3, LaunchDoing.Updating));
    }
}
