using Scarlett.Models;
using Scarlett.Services;
using System;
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
        [InlineData(nameof(HomeFront.None))]          // the foreground is changing hands
        [InlineData(nameof(HomeFront.ScarlettOther))] // Quick access or the sidebar, over the game or over Home
        [InlineData(nameof(HomeFront.GameBar))]
        [InlineData(nameof(HomeFront.Passing))]       // the touch keyboard, Start
        [InlineData(nameof(HomeFront.Other))]         // Task View, another program
        public void AnythingElseInFrontLeavesTheRateAlone(string inFront) // by name: the enum is internal
        {
            var front = Enum.Parse<HomeFront>(inFront);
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
        public void OnATvOrMonitorWhoIsInFrontChangesNothing()
        {
            Assert.False(Covered(false, HomeFront.Scarlett, builtIn: false)); // the game's rate stays
            Assert.True(Covered(true, HomeFront.Scarlett, builtIn: false));   // docked on Home: the game's isn't put on the TV
            Assert.True(Covered(true, HomeFront.Game, builtIn: false));
        }

        [Theory]
        [InlineData(1920, 1200, false, true)]
        [InlineData(1280, 720, false, false)] // the game set its own resolution as it came back: its mode is left alone
        [InlineData(1280, 720, true, true)]   // Home gets the resolution Windows keeps
        [InlineData(0, 0, false, true)]       // not known
        public void AGamesOwnFullScreenResolutionIsLeftAlone(int w, int h, bool covered, bool write) =>
            Assert.Equal(write, R.MayWriteRate((1920, 1200), (w, h), covered));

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

        [Theory]
        [InlineData(30, 144, 30, true)]    // the Legion Go 2, stuck after a 30 Hz game
        [InlineData(60, 144, 60.0004, true)]
        [InlineData(60, 144, 144, false)]
        [InlineData(60, 144, 113, false)]  // on its way up
        [InlineData(144, 30, 144, false)]  // into a game's lower rate: not this
        [InlineData(30, 120, 60, false)]   // Windows' own dynamic rate
        [InlineData(0, 144, 60, false)]    // the rate before isn't known
        [InlineData(60, 144, 0, false)]    // nor the real one
        public void AScreenStayedBehindOnlyAtTheRateItHadBefore(double before, double set, double real, bool behind) =>
            Assert.Equal(behind, R.StayedBehind(before, set, real));

        [Fact]
        public void TheScreenIsFreedOnlyWithScarlettInFrontAndNothingElseGoingOn()
        {
            static bool May(bool front = true, bool menu = false, bool starting = false, bool busy = false, bool builtIn = true, bool idle = true, bool desktop = false) =>
                R.MayFree(front, menu, starting, busy, builtIn, idle, desktop);
            Assert.True(May());
            Assert.False(May(front: false));
            Assert.False(May(menu: true));
            Assert.False(May(starting: true));
            Assert.False(May(busy: true));
            Assert.False(May(builtIn: false));
            Assert.False(May(idle: false));
            Assert.False(May(desktop: true));
        }

        [Fact]
        public void TheStepAsideIsTheClosestSmallerResolutionAtTheSameRate()
        {
            var modes = new[] { (1280, 800, 144), (1920, 1200, 144), (1920, 1080, 144), (1920, 1080, 60), (2560, 1600, 144), (1600, 1200, 60) };
            Assert.Equal((1920, 1080), R.StepAside(modes, (1920, 1200, 144)));
            Assert.Equal((1920, 1080), R.StepAside(new[] { (1280, 800, 60), (1920, 1080, 60) }, (1920, 1200, 60)));
        }

        [Fact]
        public void NoStepAsideWithoutAnotherResolutionAtThatRate()
        {
            Assert.Null(R.StepAside(new[] { (1920, 1200, 144), (1280, 800, 60), (2560, 1600, 144) }, (1920, 1200, 144)));
            Assert.Null(R.StepAside(System.Array.Empty<(int, int, int)>(), (1920, 1200, 144)));
        }
    }
}
