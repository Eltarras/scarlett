using Scarlett.Models;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Trackball mode: which lifts are flicks (TrackpadGlideRules), and how far a glide is at a moment (TrackpadGlide).</summary>
    public sealed class TrackpadGlideRulesTests
    {
        private const double Every = 4;

        /// <summary>A made-up trackpad: strokes in reports of 4 ms, with what each report meant.</summary>
        private sealed class Pad
        {
            internal readonly TrackpadGlideRules Rules = new();
            internal readonly List<GlideDo> Said = new();
            internal double Now = 1000, X = 5, Y = 10;
            internal bool Held, Meant = true, Placed = true, Second;
            internal int Id;

            internal GlideDo Report(params PadFinger[] fingers)
            {
                var what = Rules.Report(fingers, Now, Held);
                Said.Add(what);
                return what;
            }

            internal GlideDo Touch()
            {
                var finger = new PadFinger(Id, Meant, Placed, X, Y);
                var what = Second ? Report(finger, new PadFinger(Id + 1, true, true, X + 20, Y)) : Report(finger);
                Now += Every;
                return what;
            }

            /// <summary>On by so far in so long; the finger stays down.</summary>
            internal Pad Move(double mm, double ms, double down = 0)
            {
                int reports = (int)Math.Round(ms / Every);
                for (int i = 0; i < reports; i++)
                {
                    X += mm / reports;
                    Y += down / reports;
                    Touch();
                }
                return this;
            }

            internal Pad Land() { Touch(); return this; }
            internal GlideDo Lift() => Report();
            internal Pad Wait(double ms) { Now += ms; return this; }

            internal static GlideDo Flick(double mm, double ms) => new Pad().Land().Move(mm, ms).Lift();
        }

        // ── Which lift is a flick ──

        [Theory]
        [InlineData(10, 400, false)] // aiming
        [InlineData(24, 400, false)]
        [InlineData(24, 240, false)] // 100 mm/s: a precise stroke
        [InlineData(10, 80, true)]     // 125
        [InlineData(24, 100, true)]
        [InlineData(21, 76, true)]     // as on a Go 2
        public void AFastFingerFlicks(double mm, double ms, bool flick) => Assert.Equal(flick ? GlideDo.Start : GlideDo.Nothing, Pad.Flick(mm, ms));

        [Fact]
        public void SaysHowFastAndWhichWay()
        {
            var pad = new Pad();
            Assert.Equal(GlideDo.Start, pad.Land().Move(-18, 100, down: 24).Lift());
            Assert.Equal(300, pad.Rules.Speed, 1);
            Assert.Equal(-0.6, pad.Rules.X, 6);
            Assert.Equal(0.8, pad.Rules.Y, 6);
        }

        [Fact]
        public void OnlyTheSpeedAtTheLiftCounts()
        {
            Assert.Equal(GlideDo.Start, new Pad().Land().Move(5, 400).Move(8, 40).Lift());
            var slowed = new Pad().Land().Move(16, 60).Move(3, 40);
            Assert.Equal(GlideDo.Nothing, slowed.Lift());
        }

        [Fact]
        public void NotAfterBrakingAtTheEnd()
        {
            Assert.Equal(GlideDo.Nothing, new Pad().Land().Move(24, 80).Move(0.9, 12).Lift());
            Assert.Equal(GlideDo.Nothing, new Pad().Land().Move(24, 80).Move(-3, 12).Lift());
            Assert.Equal(GlideDo.Start, new Pad().Land().Move(24, 80).Move(2.4, 12).Lift()); // a little slower
        }

        [Fact]
        public void NotAfterRestingWithoutAWordFromThePad() => Assert.Equal(GlideDo.Nothing, new Pad().Land().Move(24, 80).Wait(20).Lift());

        [Theory]
        [InlineData(5.5, false)]
        [InlineData(6.5, true)]
        public void NotForATapOrJitter(double mm, bool flick) => Assert.Equal(flick ? GlideDo.Start : GlideDo.Nothing, Pad.Flick(mm, 28));

        [Fact]
        public void NotFromThreeReports() => Assert.Equal(GlideDo.Nothing, Pad.Flick(8, 8));

        [Fact]
        public void AFlickBackToWhereItBeganCounts() => Assert.Equal(GlideDo.Start, new Pad().Land().Move(12, 60).Move(-12, 60).Lift());

        [Fact]
        public void NotWithASecondFingerAtAnyTime()
        {
            var pad = new Pad { Second = true };
            pad.Land();
            pad.Second = false;
            Assert.Equal(GlideDo.Nothing, pad.Move(24, 100).Lift());
        }

        [Fact]
        public void NotForAPalm()
        {
            var pad = new Pad().Land().Move(4, 16);
            pad.Meant = false;
            pad.Touch();
            pad.Meant = true;
            Assert.Equal(GlideDo.Nothing, pad.Move(24, 100).Lift());
        }

        [Fact]
        public void NotWithAButtonDownAtAnyTime()
        {
            // A tap and drag: Windows holds the button from the landing on and lets go of it before the lift.
            var pad = new Pad { Held = true };
            pad.Land();
            pad.Held = false;
            Assert.Equal(GlideDo.Nothing, pad.Move(24, 100).Lift());
            // Pressed and let go between two reports.
            pad = new Pad().Land().Move(12, 48);
            pad.Rules.Pressed();
            Assert.Equal(GlideDo.Nothing, pad.Move(12, 48).Lift());
            // Before the finger landed it means nothing.
            pad = new Pad();
            pad.Rules.Pressed();
            Assert.Equal(GlideDo.Start, pad.Land().Move(24, 100).Lift());
        }

        [Fact]
        public void ButtonsAreAskedForWhileItCanStillBeAFlick()
        {
            var pad = new Pad();
            Assert.True(pad.Rules.AsksForButtons);
            Assert.True(pad.Land().Rules.AsksForButtons);
            pad.Second = true;
            Assert.False(pad.Land().Rules.AsksForButtons);
            pad.Lift();
            Assert.True(pad.Rules.AsksForButtons);
        }

        [Theory]
        [InlineData(false, 500, 500)] // off the pad, as the Go 2 sends at some lifts
        [InlineData(false, 31, 13)]
        [InlineData(true, 40, 25)]    // on it, but further than a finger goes
        public void AnImpossiblePlaceAtTheLiftIsLeftOut(bool placed, double x, double y)
        {
            var pad = new Pad().Land().Move(24, 100);
            (pad.Placed, pad.X, pad.Y) = (placed, x, y);
            pad.Touch();
            Assert.Equal(GlideDo.Start, pad.Lift());
            Assert.Equal(240, pad.Rules.Speed, 1);
            Assert.Equal((1, 0), (Math.Round(pad.Rules.X, 6), Math.Round(pad.Rules.Y, 6)));
        }

        [Fact]
        public void ReportsThatComeAllAtOnceDontMakeItFaster()
        {
            var pad = new Pad().Land().Move(12, 60);
            // The thread was held up for 32 ms; then eight reports in a row.
            double at = pad.Now + 28;
            for (int i = 0; i < 8; i++)
            {
                pad.X += 0.8;
                pad.Now = at;
                pad.Touch();
            }
            pad.Now = at;
            Assert.Equal(GlideDo.Start, pad.Lift());
            Assert.InRange(pad.Rules.Speed, 150, 210);
            // The whole touch in 10 ms.
            pad = new Pad();
            for (int i = 0; i < 25; i++)
            {
                (pad.X, pad.Now) = (5 + i * 0.8, 1000 + i * 0.4);
                pad.Touch();
            }
            Assert.Equal(GlideDo.Start, pad.Lift());
            Assert.InRange(pad.Rules.Speed, 200, 270);
        }

        // ── Touches and broken flicks ──

        [Fact]
        public void ANewTouchStopsAtOnce()
        {
            var pad = new Pad().Land().Move(24, 100);
            Assert.Equal(GlideDo.Start, pad.Lift());
            Assert.Equal(GlideDo.Stop, pad.Wait(21).Touch());
            Assert.Equal(GlideDo.Nothing, pad.Lift());
        }

        [Fact]
        public void APieceTooShortToTellGoesOnWithTheSpeedFromBefore()
        {
            var pad = new Pad().Land().Move(24, 100);
            Assert.Equal(GlideDo.Start, pad.Lift());
            Assert.Equal(GlideDo.Pause, pad.Wait(8).Touch());
            Assert.Equal(GlideDo.Resume, pad.Lift());
            // And once more.
            Assert.Equal(GlideDo.Pause, pad.Wait(8).Touch());
            Assert.Equal(GlideDo.Resume, pad.Lift());
        }

        [Fact]
        public void ALongerPieceIsJudgedAnew()
        {
            var pad = new Pad().Land().Move(12, 48);
            Assert.Equal(GlideDo.Start, pad.Lift());
            pad.Wait(8).Move(12, 40);
            Assert.Equal(new[] { GlideDo.Pause, GlideDo.Nothing, GlideDo.Nothing, GlideDo.Stop }, pad.Said.Skip(14).Take(4));
            Assert.Equal(GlideDo.Start, pad.Lift());
            Assert.Equal(300, pad.Rules.Speed, 1);

            pad = new Pad().Land().Move(12, 48);
            pad.Lift();
            Assert.Equal(GlideDo.Nothing, pad.Wait(8).Move(0.4, 40).Lift()); // it stayed
        }

        [Fact]
        public void ThePiecesOfAFlickAreOneStroke()
        {
            // Neither goes 6 mm; the time between them doesn't count.
            var pad = new Pad().Land().Move(4, 16);
            Assert.Equal(GlideDo.Nothing, pad.Lift());
            Assert.Equal(GlideDo.Nothing, pad.Wait(16).Touch());
            Assert.Equal(GlideDo.Start, pad.Move(4, 16).Lift());
            Assert.Equal(250, pad.Rules.Speed, 1);
            // Another finger without an empty report between is a new piece too.
            pad = new Pad().Land().Move(4, 16);
            (pad.Id, pad.X) = (3, 14);
            Assert.Equal(GlideDo.Start, pad.Land().Move(4, 16).Lift());
            Assert.Equal(250, pad.Rules.Speed, 1);
        }

        [Fact]
        public void APieceOfATouchThatWasNoFlickIsNoneEither()
        {
            var pad = new Pad { Held = true }.Land().Move(12, 48);
            pad.Lift();
            pad.Held = false;
            Assert.Equal(GlideDo.Nothing, pad.Wait(8).Move(24, 100).Lift());
            Assert.Equal(GlideDo.Start, pad.Wait(100).Land().Move(24, 100).Lift());
        }

        [Fact]
        public void AButtonDuringTheNextPieceStops()
        {
            var pad = new Pad().Land().Move(24, 100);
            pad.Lift();
            pad.Held = true;
            Assert.Equal(GlideDo.Stop, pad.Wait(8).Touch());
            Assert.Equal(GlideDo.Nothing, pad.Lift());
        }

        [Fact]
        public void AfterAResetNothingIsLeft()
        {
            var pad = new Pad().Land().Move(24, 100);
            pad.Rules.Reset();
            Assert.Equal(GlideDo.Stop, pad.Touch());
            Assert.Equal(GlideDo.Nothing, pad.Lift());
            pad = new Pad().Land().Move(24, 100);
            pad.Lift();
            pad.Rules.Reset();
            Assert.Equal(GlideDo.Stop, pad.Wait(8).Touch());
        }

        // ── How far ──

        /// <summary>The pointer's speed as TrackpadStartInput has it, at touchpad speed 10.</summary>
        private static double Pointer(double mm) => mm * TrackpadStartRules.StepsPerMm * TrackpadPlaceCurve.PerStep(mm / 1000);

        private static (int X, int Y, GlideEnd End, double Ms) Run(TrackpadGlide glide, Func<int, double>? every = null)
        {
            double now = 0;
            int x = 0, y = 0;
            for (int i = 0; ; i++)
            {
                now += every?.Invoke(i) ?? Every;
                var step = glide.Step(now);
                (x, y) = (x + step.X, y + step.Y);
                if (step.End is { } end) return (x, y, end, now);
            }
        }

        [Theory]
        [InlineData(100, 0, 0, 0)]
        [InlineData(125, 4, 4, 5)]
        [InlineData(160, 101, 152, 225)]
        [InlineData(240, 386, 612, 991)]
        [InlineData(274, 505, 809, 1325)]
        [InlineData(369, 672, 1083, 1795)]
        public void ThePointerGoesAsFarAsDesigned(double mm, int shorter, int medium, int longer)
        {
            // 1200 pixels high; the table in the design is rounded, and so are its speeds.
            foreach (var (length, expected) in new[] { (TrackpadGlideLength.Short, shorter), (TrackpadGlideLength.Medium, medium), (TrackpadGlideLength.Long, longer) })
            {
                var ran = Run(TrackpadGlide.OfPointer(length, mm, Pointer(mm), 1, 0, 1200, 0));
                Assert.Equal(GlideEnd.RanOut, ran.End);
                Assert.InRange(ran.X, expected - 1 - expected * 0.005, expected + 1 + expected * 0.005);
                Assert.Equal(0, ran.Y);
            }
        }

        [Theory]
        [InlineData(160, 11, 16, 25)]
        [InlineData(240, 36, 57, 94)]
        [InlineData(400, 61, 99, 165)]
        public void AGamesViewTurnsAsFarAsDesigned(double mm, int shorter, int medium, int longer)
        {
            foreach (var (length, degrees) in new[] { (TrackpadGlideLength.Short, shorter), (TrackpadGlideLength.Medium, medium), (TrackpadGlideLength.Long, longer) })
                Assert.InRange(Run(TrackpadGlide.OfGame(length, mm, view: true, -1, 0, 0)).X / -10.0, degrees - 0.7, degrees + 0.7);
        }

        [Fact]
        public void AViewGlidesLessUpAndDownAndAPointerKeepsItsWay()
        {
            double half = Math.Sqrt(0.5);
            var view = Run(TrackpadGlide.OfGame(TrackpadGlideLength.Medium, 300, view: true, half, half, 0));
            Assert.InRange(view.Y / (double)view.X, 0.45, 0.55);
            var pointer = Run(TrackpadGlide.OfGame(TrackpadGlideLength.Medium, 300, view: false, half, half, 0));
            Assert.Equal(pointer.X, pointer.Y);
        }

        [Fact]
        public void ItStartsWithThePointersOwnSpeed()
        {
            // No jump: the first 4 ms go as far as the finger's last did, a little less for the brakes.
            var glide = TrackpadGlide.OfPointer(TrackpadGlideLength.Medium, 240, Pointer(240), 1, 0, 1200, 0);
            Assert.InRange(glide.Step(4).X, Pointer(240) * 0.004 - 1.5, Pointer(240) * 0.004);
            Assert.Equal(0, TrackpadGlideRules.Fade(120));
            Assert.Equal(0.5, TrackpadGlideRules.Fade(160));
            Assert.Equal(1, TrackpadGlideRules.Fade(400));
        }

        [Fact]
        public void ThereIsAFastest()
        {
            Assert.InRange(TrackpadGlide.OfPointer(TrackpadGlideLength.Long, 2000, 50_000, 1, 0, 1200, 0).Step(10).X, 55, 60);
            Assert.InRange(TrackpadGlide.OfGame(TrackpadGlideLength.Long, 2000, true, 1, 0, 0).Step(10).X, 55, 60);
        }

        [Fact]
        public void LateStepsChangeNothing()
        {
            TrackpadGlide New() => TrackpadGlide.OfPointer(TrackpadGlideLength.Long, 282, Pointer(282), 0.6, -0.8, 1200, 0);
            var even = Run(New());
            var random = new Random(5);
            for (int i = 0; i < 20; i++)
            {
                var late = Run(New(), _ => 4 + random.NextDouble() * 60);
                Assert.Equal((even.X, even.Y), (late.X, late.Y));
            }
            // On the way too.
            var (steady, slow) = (New(), New());
            int gone = 0;
            for (int ms = 4; ms <= 120; ms += 4) gone += steady.Step(ms).X;
            Assert.Equal(gone, slow.Step(50).X + slow.Step(120).X);
        }

        [Fact]
        public void PartsOfAPixelArentLost()
        {
            // 0.6 of a pixel each step.
            var glide = new TrackpadGlide(150, 1, 0, 10, 10, 0.001, 0);
            int gone = 0;
            for (int i = 1; i <= 50; i++) gone += glide.Step(i * 4).X;
            Assert.InRange(gone, 29, 30);
        }

        [Fact]
        public void AStallEndsItWithoutAStep()
        {
            var glide = TrackpadGlide.OfPointer(TrackpadGlideLength.Long, 300, Pointer(300), 1, 0, 1200, 0);
            Assert.Null(glide.Step(4).End);
            Assert.Null(glide.Step(104).End);
            Assert.Equal((0, 0, GlideEnd.Stall), glide.Step(205));
            Assert.Equal(104, glide.RanMs);
        }

        [Fact]
        public void NoneRunsLongerThanASecondAndAHalf()
        {
            var ran = Run(new TrackpadGlide(3000, 1, 0, 2, 2, 100, 0));
            Assert.Equal(GlideEnd.TooLong, ran.End);
            Assert.InRange(ran.Ms, 1500, 1504);
        }

        [Fact]
        public void AWaitForTheNextPieceDoesntCount()
        {
            var straight = TrackpadGlide.OfPointer(TrackpadGlideLength.Medium, 300, Pointer(300), 1, 0, 1200, 0);
            var broken = TrackpadGlide.OfPointer(TrackpadGlideLength.Medium, 300, Pointer(300), 1, 0, 1200, 0);
            Assert.Equal(straight.Step(8), broken.Step(8));
            broken.Pause(10);
            broken.Resume(130);
            Assert.Equal(straight.Step(20), broken.Step(140));
            Assert.Equal(20, broken.RanMs, 6);
        }

        // ── Another hand on the pointer ──

        [Fact]
        public void APlaceThatWindowsIsLateWithIsNoOtherHand()
        {
            var trail = new TrackpadGlideTrail();
            trail.Start((100, 50));
            trail.Put((110, 50));
            Assert.Equal((110, 50), trail.From((110, 50), late: false));
            trail.Put((119, 50));
            Assert.Equal((119, 50), trail.From((100, 50), late: false)); // not even the first is carried out
            Assert.Equal((119, 50), trail.From((110, 50), late: false));
            Assert.Null(trail.From((110, 51), late: false));
            for (int i = 0; i < 6; i++) trail.Put((130 + i, 50));
            Assert.Null(trail.From((119, 50), late: false)); // too long ago
        }

        [Fact]
        public void TheFingersLastMovementMovesTheGlideAlong()
        {
            var trail = new TrackpadGlideTrail();
            trail.Start((100, 50));
            trail.Put((110, 50));
            Assert.Equal((126, 52), trail.From((126, 52), late: true));
            trail.Put((135, 52));
            Assert.Equal((135, 52), trail.From((126, 52), late: false));
            Assert.Null(trail.From((110, 50), late: false));
        }

        // ── What stops it, and the edge ──

        [Fact]
        public void AViewGoesOnTurningWhileThePlayerShootsAndWalks()
        {
            foreach (var end in Enum.GetValues<GlideEnd>())
            {
                Assert.True(TrackpadGlideRules.Ends(end, GlideOver.Pointer));
                Assert.Equal(end != GlideEnd.Controller, TrackpadGlideRules.Ends(end, GlideOver.GamePointer));
                Assert.Equal(end is not (GlideEnd.Controller or GlideEnd.Click), TrackpadGlideRules.Ends(end, GlideOver.View));
            }
        }

        [Fact]
        public void ItStaysOnItsScreen()
        {
            Assert.Equal(((120, 90), false), TrackpadGlideRules.Target((100, 100), (20, -10), 0, 0, 1920, 1200));
            Assert.Equal(((1919, 90), true), TrackpadGlideRules.Target((1910, 100), (20, -10), 0, 0, 1920, 1200));
            Assert.Equal(((-1920, 100), true), TrackpadGlideRules.Target((-1900, 100), (-40, 0), -1920, 0, 0, 1080));
            Assert.Equal(((1925, 100), true), TrackpadGlideRules.Target((1925, 100), (20, 0), 0, 0, 1920, 1200)); // on the next screen already
        }

        [Theory]
        [InlineData(1919, 600, 1, 0, true)]
        [InlineData(1919, 600, -1, 0, false)]
        [InlineData(0, 600, -0.9, 0.1, true)]
        [InlineData(900, 0, 0, -1, true)]
        [InlineData(900, 1199, 0.9, 0.1, true)]
        [InlineData(900, 600, 1, 0, false)]
        public void AGamesPointerAtTheEdge(int px, int py, double x, double y, bool at) =>
            Assert.Equal(at, TrackpadGlideRules.AtEdge((px, py), x, y, 0, 0, 1920, 1200));

        // ── The setting and the log ──

        [Theory]
        [InlineData("off", 0)]
        [InlineData("short", 1)]
        [InlineData("medium", 2)]
        [InlineData("long", 3)]
        [InlineData("huge", 0)]
        [InlineData(null, 0)]
        public void TheSetting(string? saved, int length)
        {
            Assert.Equal((TrackpadGlideLength)length, TrackpadGlideRules.LengthOf(saved));
            if (length != 0) Assert.Equal(saved, TrackpadGlideRules.Saved[length]);
        }

        [Fact]
        public void OffUntilThePlayerChoosesIt()
        {
            Assert.Equal("off", JsonSerializer.Deserialize("{}", ScarlettJsonContext.Default.ScarlettSettingsData)!.TrackpadTrackball);
            Assert.Equal("off", new GameTrackpad().Trackball);
        }

        [Fact]
        public void ThirtyLinesAnHourWithoutAPlace()
        {
            var log = new TrackpadGlideLog();
            Assert.Equal("flick: 241 mm/s at the lift, glided 512 ms, ended by a touch", log.Line(240.6, 512.2, GlideEnd.Touch, 5));
            Assert.Equal(29, Enumerable.Range(0, 60).Count(i => log.Line(240, 500, GlideEnd.RanOut, 1000 + i) != null));
            Assert.Null(log.Line(240, 500, GlideEnd.RanOut, 3_600_004));
            Assert.NotNull(log.Line(240, 500, GlideEnd.RanOut, 3_600_005));
        }
    }
}
