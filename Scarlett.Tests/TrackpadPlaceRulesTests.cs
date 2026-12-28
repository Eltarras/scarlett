using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.FrameLimiter;
using System;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>When Enhanced trackpad may put the pointer in its place itself, and how far (TrackpadPlaceRules).</summary>
    public sealed class TrackpadPlaceRulesTests
    {
        // ── Right before the pointer is moved ──

        private static readonly TrackpadPlaceFacts OwnScreen = new(TrackpadPlaceNear.Running, ScreenInFront: true, OverScreen: true);
        private static readonly TrackpadPlaceFacts OverAProgram = new(TrackpadPlaceNear.Nothing, LookedAt: true);
        private static readonly TrackpadPlaceFacts NextToASuspendedOne = OverAProgram with { Near = TrackpadPlaceNear.Suspended, ConfirmedAgo = 20 };

        private static bool May(TrackpadPlaceFacts facts) => TrackpadPlaceRules.May(facts);

        [Fact]
        public void OverScarlettsOwnScreenWhateverRuns()
        {
            foreach (var near in Enum.GetValues<TrackpadPlaceNear>()) Assert.True(May(OwnScreen with { Near = near }), $"{near}");
        }

        [Fact]
        public void PastItsEdgeOnlyWithoutAntiCheatNear()
        {
            Assert.True(May(OwnScreen with { Near = TrackpadPlaceNear.Nothing, OverScreen = false }));
            Assert.False(May(OwnScreen with { Near = TrackpadPlaceNear.Suspended, OverScreen = false, ConfirmedAgo = 20 }));
            Assert.False(May(OwnScreen with { OverScreen = false }));
        }

        [Fact]
        public void OverAProgramOnlyWhereItWasLookedAt()
        {
            Assert.True(May(OverAProgram));
            Assert.False(May(OverAProgram with { LookedAt = false }));
            Assert.False(May(NextToASuspendedOne with { LookedAt = false }));
        }

        [Fact]
        public void OverAProgramNotWhileAntiCheatRuns() => Assert.False(May(NextToASuspendedOne with { Near = TrackpadPlaceNear.Running }));

        [Fact]
        public void NeverOverASuspendedGamesOwnWindow()
        {
            Assert.True(May(NextToASuspendedOne));
            Assert.False(May(NextToASuspendedOne with { OverSuspended = true }));
        }

        [Theory]
        [InlineData(null, false)] // no look has answered
        [InlineData(0.0, true)]
        [InlineData(500.0, true)]
        [InlineData(501.0, false)]
        [InlineData(-1.0, false)]
        public void OnlyShortlyAfterALookThatFoundItSuspended(double? ago, bool may) =>
            Assert.Equal(may, May(NextToASuspendedOne with { ConfirmedAgo = ago }));

        [Theory]
        [InlineData(null, true)]
        [InlineData(0.0, false)]
        [InlineData(250.0, false)] // still counts once Windows moves the pointer itself
        [InlineData(251.0, true)]
        [InlineData(-1.0, true)]
        public void ANewLookIsAskedForBeforeTheLastOneRunsOut(double? ago, bool needed) =>
            Assert.Equal(needed, TrackpadPlaceRules.NeedsLook(ago));

        // ── Whether the game is suspended ──

        [Theory]
        [InlineData(100, 93, true)]  // Forza Horizon 6 in Quick Resume, on a device
        [InlineData(61, 59, true)]   // another game there
        [InlineData(2, 1, true)]
        [InlineData(100, 0, false)]  // it runs
        [InlineData(100, 49, false)]
        [InlineData(0, 0, false)]    // nothing is known about it
        public void AProcessIsSuspendedWithAtLeastHalfItsThreads(int threads, int suspended, bool expected) =>
            Assert.Equal(expected, TrackpadPlaceRules.Suspended(threads, suspended));

        private static readonly SeenProgram Explorer = new(10, "explorer");
        private static readonly SeenProgram Forza = new(20, "ForzaHorizon6", 100, 93);
        private static readonly SeenProgram Helper = new(21, "helper", 4, 4);
        private static readonly int[] ForzaHeld = [20, 21];

        private static TrackpadNearGame Game(FolderOutcome files, string name = "One", bool vac = false) =>
            new(name, new() { Source = GameSource.Steam, SourceId = "1086940", Folder = @"C:\Games\One", Files = new(files) }, vac);

        /// <summary>The held games by their processes, with clean files: what gives them away is their program's name.</summary>
        private static bool Only(TrackpadNearGame[] running, int[][] held, params SeenProgram[] programs) =>
            TrackpadPlaceRules.OnlySuspended(running, Array.ConvertAll(held, pids => new TrackpadHeldGame(Game(FolderOutcome.Clean, "Held"), pids)), programs);

        [Fact]
        public void TheOnlyGameWithAntiCheatIsSuspended() => Assert.True(Only([], [ForzaHeld], Explorer, Forza, Helper));

        [Fact]
        public void AnotherGameWithoutAntiCheatMayRun() =>
            Assert.True(Only([Game(FolderOutcome.Clean)], [ForzaHeld], Explorer, Forza, Helper));

        [Fact]
        public void NotWhileItRuns()
        {
            Assert.False(Only([], [], Explorer, Forza, Helper));
            Assert.False(Only([], [ForzaHeld], Explorer, Forza with { Suspended = 0 }, Helper));
        }

        [Fact]
        public void NotWhenOneOfItsProcessesRunsOrIsGone()
        {
            Assert.False(Only([], [ForzaHeld], Explorer, Forza, Helper with { Suspended = 0 }));
            Assert.False(Only([], [ForzaHeld], Explorer, Forza));
        }

        [Fact]
        public void NotWithASecondOneThatQuickResumeDoesNotHold() =>
            Assert.False(Only([], [ForzaHeld], Forza, Helper, new SeenProgram(30, "ForzaHorizon6", 100, 93)));

        [Theory]
        [InlineData("cs2")]
        [InlineData("BEService")]
        [InlineData("EasyAntiCheat_EOS")]
        public void NotWithOtherAntiCheatRunning(string program) =>
            Assert.False(Only([], [ForzaHeld], Forza, Helper, new SeenProgram(30, program)));

        [Fact]
        public void NotWithARunningGameThatHasAntiCheatOrCannotBeTold()
        {
            foreach (var files in new[] { FolderOutcome.Found, FolderOutcome.Unreadable, FolderOutcome.Unknown })
                Assert.False(Only([Game(files)], [ForzaHeld], Forza, Helper), $"{files}");
        }

        [Fact]
        public void TwoSuspendedGamesAreJudgedOneByOne()
        {
            var other = new SeenProgram(40, "GTA5", 80, 78);
            Assert.True(Only([], [ForzaHeld, [40]], Forza, Helper, other));
            Assert.False(Only([], [ForzaHeld, [40]], Forza, Helper, other with { Suspended = 0 }));
        }

        [Fact]
        public void WithoutAnyAntiCheatThereIsNothingToSay() =>
            Assert.False(Only([], [[21]], Explorer, Helper));

        [Fact]
        public void ASuspendedGameCountsByItsFilesAndValvesListToo()
        {
            foreach (var game in new[] { Game(FolderOutcome.Found), Game(FolderOutcome.Unreadable), Game(FolderOutcome.Unknown), Game(FolderOutcome.Clean, vac: true) })
            {
                Assert.True(TrackpadPlaceRules.OnlySuspended([], [new(game, [21])], [Explorer, Helper]));
                Assert.False(TrackpadPlaceRules.OnlySuspended([], [new(game, [21])], [Explorer, Helper with { Suspended = 0 }]));
            }
        }

        // ── Where the pointer goes ──

        [Theory]
        [InlineData(500, 500, 30, -20, 530, 480)]
        [InlineData(1900, 500, 100, 0, 1919, 500)]
        [InlineData(10, 10, -50, -50, 0, 0)]
        [InlineData(500, 1190, 0, 40, 500, 1199)]
        public void ThePointerStaysOnTheScreen(int x, int y, int dx, int dy, int toX, int toY) =>
            Assert.Equal((toX, toY), TrackpadPlaceRules.Target((x, y), (dx, dy), 0, 0, 1920, 1200));

        [Fact]
        public void WithoutAScreenItStaysWhereItIs() =>
            Assert.Equal((5, 6), TrackpadPlaceRules.Target((5, 6), (10, 10), 0, 0, 0, 0));

        // ── How far ──

        /// <summary>A stroke to the right as the pad reports it, every 4 ms, through both rules: how far the pointer goes.</summary>
        /// <param name="readEvery">How far apart they are read, in ms; when each came is told too, on a clock that ticks every 16 ms.</param>
        private static int Stroke(double mm, int ms, int touchpad = 10, double start = 1000, TrackpadPlaceCurve? curve = null, double? readEvery = null)
        {
            var rules = new TrackpadStartRules();
            curve ??= new TrackpadPlaceCurve();
            curve.TouchpadSpeed = touchpad;
            int pixels = 0, reports = ms / 4;
            double Posted(int i) => readEvery == null ? 0 : Math.Floor((start + 4 * i) / 16) * 16;
            curve.Land(start, Posted(0));
            for (int i = 0; i <= reports + 1; i++)
            {
                double now = start + (readEvery ?? 4) * i;
                PadFinger[] fingers = i > reports ? [] : [new PadFinger(1, true, true, 2 + mm * i / reports, 14)];
                var steps = rules.Report(fingers, now, held: false);
                pixels += curve.Pixels(steps.X, steps.Y, now, Posted(i)).X;
            }
            return pixels;
        }

        // Windows' own movement for the same stroke, measured: 538, 453 and 342 pixels for 293, 302 and 307 steps, of 320.
        [Theory]
        [InlineData(48, 588)]
        [InlineData(72, 480)]
        [InlineData(100, 356)]
        public void AStrokeGoesAsFarAsWithWindows(int ms, int pixels) =>
            Assert.InRange(Stroke(24, ms), pixels * 0.95, pixels * 1.05);

        [Fact]
        public void TheTouchpadsSpeedCountsInProportion()
        {
            Assert.InRange(Stroke(24, 72, touchpad: 5), 480 / 2 * 0.95, 480 / 2 * 1.05);
            Assert.InRange(Stroke(24, 72, touchpad: 20), 480 * 2 * 0.95, 480 * 2 * 1.05);
        }

        // Measured in a virtual machine: at 200 % Windows takes the pointer twice as many pixels.
        [Fact]
        public void OnAScaledScreenItGoesFurtherInProportion() =>
            Assert.InRange(Stroke(24, 72, curve: new TrackpadPlaceCurve { Scale = 1.5 }), 480 * 1.5 * 0.95, 480 * 1.5 * 1.05);

        [Fact]
        public void WithoutAccelerationEveryStepCountsTheSame()
        {
            foreach (int ms in new[] { 48, 100, 240 })
                foreach (int touchpad in new[] { 2, 20 })
                {
                    Assert.InRange(Stroke(24, ms, touchpad, curve: new TrackpadPlaceCurve { Plain = 1.5 }), 470, 481); // 320 steps
                    Assert.InRange(Stroke(24, ms, touchpad, curve: new TrackpadPlaceCurve { Plain = 1.5, Scale = 2 }), 940, 961);
                }
        }

        [Fact]
        public void AFasterFingerGoesFurtherButNotWithoutEnd()
        {
            double last = 0;
            for (double speed = 0; speed <= 0.5; speed += 0.01)
            {
                double now = TrackpadPlaceCurve.PerStep(speed);
                Assert.True(now >= last, $"{speed}");
                last = now;
            }
            Assert.Equal(TrackpadPlaceCurve.PerStep(0.5), TrackpadPlaceCurve.PerStep(50));
            Assert.Equal(TrackpadPlaceCurve.PerStep(0.03), TrackpadPlaceCurve.PerStep(0));
        }

        [Fact]
        public void ANewTouchDoesNotGoByTheLastOnesSpeed()
        {
            var curve = new TrackpadPlaceCurve();
            int alone = Stroke(24, 100);
            Stroke(24, 48, curve: curve);
            Assert.Equal(alone, Stroke(24, 100, start: 2000, curve: curve));
        }

        [Theory]
        [InlineData(72)]
        [InlineData(200)]
        public void ReportsReadLateAllAtOnceDoNotMakeAFastFinger(int ms)
        {
            Assert.InRange(Stroke(24, ms, readEvery: 0.05), Stroke(24, ms) * 0.95, Stroke(24, ms) * 1.3);
            Assert.Equal(Stroke(24, ms), Stroke(24, ms, readEvery: 4)); // read as they come, that clock changes nothing
        }

        [Fact]
        public void LessThanAPixelIsKeptForLater()
        {
            var curve = new TrackpadPlaceCurve();
            curve.Land(0);
            int pixels = 0;
            for (int i = 1; i <= 100; i++) pixels += curve.Pixels(1, 0, 100 * i).X;
            Assert.InRange(pixels, 59, 62);
        }
    }
}
