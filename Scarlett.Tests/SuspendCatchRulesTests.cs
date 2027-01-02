using Scarlett.Services.Sleep;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class SuspendCatchRulesTests
    {
        private const long Second = 10_000_000;

        [Fact]
        public void ASleepWindowsStartsIsCaughtWhereWindowsKeepsTheButton() =>
            Assert.True(SuspendCatchRules.Catches(enabled: true, ownsButton: false, suspendsGames: true, ownSleep: false));

        [Theory]
        [InlineData(false, false, true, false)] // Enhanced sleep off, or not offered (Stable)
        [InlineData(true, true, true, false)]   // an Ally or a Legion Go: as before
        [InlineData(true, false, false, false)] // Quick Resume doesn't suspend by itself
        [InlineData(true, false, true, true)]   // Scarlett's own sleep has suspended them already
        public void AnythingElseIsLeftToWindows(bool enabled, bool ownsButton, bool suspendsGames, bool ownSleep) =>
            Assert.False(SuspendCatchRules.Catches(enabled, ownsButton, suspendsGames, ownSleep));

        [Fact]
        public void InputWhileGoingDownDoesNotBringTheGameBack() =>
            Assert.Equal(102 * Second, SuspendCatchRules.InputCountsFrom(100 * Second, 5000 * Second, Second));

        [Fact]
        public void APressThatWokeThePcCounts() =>
            Assert.True(4999 * Second > SuspendCatchRules.InputCountsFrom(100 * Second, 5000 * Second, Second));

        [Fact]
        public void AfterAVeryShortSleepAnyInputFromWakingOnCounts() =>
            Assert.Equal(101 * Second, SuspendCatchRules.InputCountsFrom(100 * Second, 101 * Second, Second));

        [Fact]
        public void WindowsSecondNoticeMeansAPersonOnS3Only()
        {
            Assert.True(SuspendCatchRules.WokenByPerson(SleepWay.Suspend));
            Assert.False(SuspendCatchRules.WokenByPerson(SleepWay.ScreenOff));
        }

        [Fact]
        public void WatchedOnlyWhereEverythingItNeedsIsOn() =>
            Assert.Null(SuspendCatchRules.WhyNotWatched(ownsButton: false, offered: true, enhancedSleep: true, suspendsGames: true));

        [Theory]
        [InlineData(true, true, true, true, "power button")]
        [InlineData(false, false, true, true, "isn't offered")]
        [InlineData(false, true, false, true, "Enhanced sleep is off")]
        [InlineData(false, true, true, false, "Suspend when switching games")]
        public void TheLogSaysWhatIsMissing(bool ownsButton, bool offered, bool enhancedSleep, bool suspendsGames, string names) =>
            Assert.Contains(names, SuspendCatchRules.WhyNotWatched(ownsButton, offered, enhancedSleep, suspendsGames));

        [Theory]
        [InlineData(100, 0, 101, true)]     // the button pressed twice, a display switched over
        [InlineData(100, 0, 102, false)]    // off for longer: a sleep, or meant as one
        [InlineData(100, 0, 5000, false)]
        [InlineData(100, 101, 101, false)]  // Windows called: it was going to sleep
        [InlineData(0, 0, 1, false)]        // the screen never went off
        public void AScreenOffForAMomentIsNoSleep(long off, long windows, long on, bool blinked) =>
            Assert.Equal(blinked, SuspendCatchRules.OnlyBlinked(off * Second, windows * Second, on * Second, Second));

        [Fact]
        public void AGapBetweenTwoLooksMeansThatWindowsStoppedScarlett()
        {
            Assert.False(SuspendCatchRules.StoodStill(100 * Second, 102 * Second, Second)); // only a slow look
            Assert.True(SuspendCatchRules.StoodStill(100 * Second, 160 * Second, Second));
        }
    }
}
