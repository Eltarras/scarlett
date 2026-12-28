using Scarlett.Models;
using Scarlett.Services;
using System.Collections.Generic;
using Xunit;
using R = Scarlett.Services.PresetScreenRules;

namespace Scarlett.Tests
{
    /// <summary>
    /// The refresh rate of a game's preset: the game's while the game shows, the normal one while Home covers it. The rules
    /// and the queue's order; GamePresets' reading and writing behind them is not tested.
    /// </summary>
    public sealed class PresetScreenRulesTests
    {
        private static bool Covered(bool was, HomeFront front, bool menu = false, bool starting = false, bool builtIn = true) =>
            R.Covered(was, front, menu, starting, builtIn);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void HomeInFrontCoversTheGameAndTheGameInFrontDoesNot(bool was)
        {
            Assert.True(Covered(was, HomeFront.Scarlett));
            Assert.False(Covered(was, HomeFront.Game));
        }

        [Theory]
        [InlineData(HomeFront.None)]          // the foreground is changing hands
        [InlineData(HomeFront.ScarlettOther)] // Quick access or the sidebar, over the game or over Home
        [InlineData(HomeFront.GameBar)]
        [InlineData(HomeFront.Passing)]       // the touch keyboard, Start
        [InlineData(HomeFront.Other)]         // Task View, another program
        public void AnythingElseInFrontLeavesTheRateAlone(HomeFront front)
        {
            Assert.False(Covered(false, front));
            Assert.True(Covered(true, front));
        }

        [Fact]
        public void TheInGameMenuInScarlettsWindowStillShowsTheGame()
        {
            Assert.False(Covered(false, HomeFront.Scarlett, menu: true));
            // Closed, with Home behind it.
            Assert.True(Covered(false, HomeFront.Scarlett));
        }

        [Fact]
        public void AStartingGameHasItsRateAheadOfItsWindow() =>
            // Started from Home over another game: the loading screen is Scarlett's.
            Assert.False(Covered(true, HomeFront.Scarlett, starting: true));

        [Fact]
        public void OnATvOrMonitorTheGamesRateStays()
        {
            Assert.False(Covered(false, HomeFront.Scarlett, builtIn: false));
            Assert.False(Covered(true, HomeFront.Other, builtIn: false)); // docked meanwhile
        }

        [Fact]
        public void OnlyTheRefreshRateIsTheNormalOneBehindHome()
        {
            var normal = new PresetValues { Width = 1920, Height = 1200, RefreshRate = 144, CpuBoost = false, FanMode = "auto" };
            var preset = new PresetValues { Width = 1280, Height = 800, RefreshRate = 30, CpuBoost = true, FanMode = "quiet" };
            Assert.Equal("1280×800 144 Hz boost on fans quiet", GamePresetRules.Describe(R.Shown(preset, normal, covered: true)));
            Assert.Same(preset, R.Shown(preset, normal, covered: false));
            Assert.Equal(30, preset.RefreshRate); // the preset itself is left as it was
        }

        [Fact]
        public void ANormalRateThatIsNotKnownChangesNothing()
        {
            var preset = new PresetValues { RefreshRate = 30 };
            Assert.Same(preset, R.Shown(preset, new PresetValues(), covered: true));
            Assert.Null(R.RateToWrite(30, null, 30, covered: true));
        }

        [Theory]
        [InlineData(30, 144, 30, true, 144)]    // Home comes over the game
        [InlineData(30, 144, 144, false, 30)]   // back to the game
        [InlineData(30, 144, 144, true, null)]  // there already
        [InlineData(30, 144, 30, false, null)]
        [InlineData(144, 144, 144, true, null)] // a preset at the normal rate never changes the mode
        [InlineData(null, 144, 144, false, null)]
        [InlineData(30, 120, 144, true, 120)]   // the normal rate as it is kept, not what the screen happens to have
        [InlineData(30, 144, null, true, null)] // the screen can't be read
        public void OnlyARateTheScreenDoesNotHaveIsWritten(int? preset, int? normal, int? live, bool covered, int? written) =>
            Assert.Equal(written, R.RateToWrite(preset, normal, live, covered));

        [Fact]
        public void TheNormalSettingsAreOneTargetWhateverIsInFront()
        {
            Assert.Null(R.QueueKey(null, covered: true));
            Assert.Null(R.QueueKey(null, covered: false));
            Assert.NotEqual(R.QueueKey("game", covered: true), R.QueueKey("game", covered: false));
        }

        [Fact]
        public void HomeAndBackWhileASwitchIsWrittenEndsOnTheGamesRateWithNoExtraWrite()
        {
            var queue = new PresetWriteQueue<int>(null, known: true);
            Assert.True(queue.Request(R.QueueKey("game", false), 1));
            Assert.True(queue.TakeNext(out _, out _)); // the game's settings are being written
            queue.Request(R.QueueKey("game", true), 2);  // Home
            queue.Request(R.QueueKey("game", false), 3); // and back before it was done
            Assert.False(queue.TakeNext(out _, out _));
        }

        [Fact]
        public void ClosedFromHomeTheNormalSettingsComeAfterTheRate()
        {
            var queue = new PresetWriteQueue<int>(null, known: true);
            queue.Request(R.QueueKey("game", false), 1);
            queue.TakeNext(out _, out _);
            queue.Request(R.QueueKey("game", true), 2);
            var written = new List<int>();
            Assert.True(queue.TakeNext(out _, out int job)); written.Add(job);
            queue.Request(R.QueueKey(null, true), 3); // the game closed
            Assert.True(queue.TakeNext(out _, out job)); written.Add(job);
            Assert.False(queue.TakeNext(out _, out _));
            Assert.Equal(new[] { 2, 3 }, written);
        }

        [Theory]
        [InlineData(144, 30, true)]     // the Legion Go 2, stuck
        [InlineData(144, 30.0003, true)]
        [InlineData(60, 59.94, false)]
        [InlineData(144, 143.998, false)]
        [InlineData(30, 30, false)]
        [InlineData(0, 30, false)]      // unknown
        [InlineData(144, 0, false)]
        public void ARateIsOffOnlyWhenClearlyDifferent(double set, double real, bool off) => Assert.Equal(off, R.RateIsOff(set, real));
    }
}
