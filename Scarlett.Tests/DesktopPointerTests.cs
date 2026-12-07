using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Desktop controls' stick maths: dead zone, curve, speeds, sub-pixel accumulation, scrolling, arrow keys and key repeat.</summary>
    public sealed class DesktopPointerTests
    {
        /// <summary>Steps of tickSeconds for seconds in all, with the stick held; the total movement.</summary>
        private static (long X, long Y) Move(double x, double y, double tickSeconds, double seconds, double height = 1080, int speed = 50, bool slow = false)
        {
            var motion = new PointerMotion();
            long tx = 0, ty = 0;
            int steps = (int)Math.Round(seconds / tickSeconds);
            for (int i = 0; i < steps; i++)
            {
                var (dx, dy) = motion.Step(x, y, tickSeconds, height, speed, slow);
                tx += dx;
                ty += dy;
            }
            return (tx, ty);
        }

        [Fact]
        public void InsideTheDeadZoneNothingMoves()
        {
            Assert.Equal((0.0, 0.0), DesktopPointer.ApplyDeadZone(0.1, 0.1));
            Assert.Equal((0.0, 0.0), DesktopPointer.ApplyDeadZone(0, -0.15));
            Assert.Equal((0L, 0L), Move(0.1, -0.08, 0.008, 2));
        }

        [Fact]
        public void JustOutsideTheDeadZoneMovementStartsFromZero()
        {
            var (x, y) = DesktopPointer.ApplyDeadZone(0.16, 0);
            Assert.InRange(x, 0, 0.02);
            Assert.Equal(0, y);
            var (fx, _) = DesktopPointer.ApplyDeadZone(1, 0);
            Assert.Equal(1, fx, 6);
            // Past the edge of travel (a square gate's corner) the length is still at most 1, and the direction is kept.
            var (cx, cy) = DesktopPointer.ApplyDeadZone(1, 1);
            Assert.Equal(1, Math.Sqrt(cx * cx + cy * cy), 6);
            Assert.Equal(cx, cy, 9);
        }

        [Fact]
        public void TheCurveRisesFromZeroToOneAndIsGentleAtFirst()
        {
            Assert.Equal(0, DesktopPointer.Curve(0));
            Assert.Equal(1, DesktopPointer.Curve(1), 9);
            double previous = 0;
            for (double p = 0.01; p <= 1; p += 0.01)
            {
                double c = DesktopPointer.Curve(p);
                Assert.True(c > previous, $"not rising at {p}");
                previous = c;
            }
            Assert.True(DesktopPointer.Curve(0.3) < 0.3 * 0.5);
        }

        [Fact]
        public void TheSticksDirectionsAreSymmetric()
        {
            var right = Move(0.6, 0, 0.008, 1);
            var left = Move(-0.6, 0, 0.008, 1);
            var up = Move(0, 0.6, 0.008, 1);
            var down = Move(0, -0.6, 0.008, 1);
            Assert.True(right.X > 0);
            Assert.Equal(right.X, -left.X);
            // Up on the stick moves the pointer up the screen (y shrinks).
            Assert.True(up.Y < 0);
            Assert.Equal(up.Y, -down.Y);
            Assert.Equal(right.X, -up.Y);
        }

        [Fact]
        public void AFullPushCrossesTheScreenInAboutThreeQuartersOfASecond()
        {
            // Without acceleration (a push just under full), the first 0.75 s at the full-speed rate would cover the height.
            double speed = DesktopPointer.FullSpeed(1080, 50);
            Assert.Equal(1080 / 0.75, speed, 6);
            // A real full push accelerates, so it gets there a little sooner.
            var (x, _) = Move(1, 0, 0.008, 0.75);
            Assert.InRange(x, 1080, 1080 * DesktopPointer.MaxBoost);
        }

        [Fact]
        public void SpeedScalesWithTheScreenHeight()
        {
            var hd = Move(0.7, 0, 0.008, 1, height: 1080);
            var uhd = Move(0.7, 0, 0.008, 1, height: 2160);
            Assert.InRange(uhd.X, hd.X * 2 - 2, hd.X * 2 + 2);
        }

        [Fact]
        public void TheSpeedSettingIsGeometricAroundFifty()
        {
            Assert.Equal(1, DesktopPointer.SpeedFactor(50), 9);
            Assert.Equal(2, DesktopPointer.SpeedFactor(100), 9);
            Assert.Equal(0.4, DesktopPointer.SpeedFactor(10), 9);
            Assert.Equal(DesktopPointer.SpeedFactor(60) / DesktopPointer.SpeedFactor(50), DesktopPointer.SpeedFactor(70) / DesktopPointer.SpeedFactor(60), 9);
            Assert.Equal(DesktopPointer.SpeedFactor(40) / DesktopPointer.SpeedFactor(30), DesktopPointer.SpeedFactor(30) / DesktopPointer.SpeedFactor(20), 9);
            var slow = Move(0.7, 0, 0.008, 1, speed: 10);
            var fast = Move(0.7, 0, 0.008, 1, speed: 100);
            Assert.InRange(fast.X, slow.X * 5 - 3, slow.X * 5 + 3);
        }

        [Fact]
        public void HoldingSlowPointerSlowsIt()
        {
            var normal = Move(0.7, 0, 0.008, 1);
            var slow = Move(0.7, 0, 0.008, 1, slow: true);
            Assert.InRange(slow.X, normal.X * DesktopPointer.SlowFactor - 1, normal.X * DesktopPointer.SlowFactor + 1);
        }

        [Fact]
        public void AFullPushHeldSpeedsUpGently()
        {
            Assert.Equal(1, DesktopPointer.Boost(0));
            Assert.Equal(DesktopPointer.MaxBoost, DesktopPointer.Boost(DesktopPointer.BoostRamp), 9);
            Assert.Equal(DesktopPointer.MaxBoost, DesktopPointer.Boost(10), 9);
            var motion = new PointerMotion();
            int early = 0, late = 0;
            for (int i = 0; i < 25; i++) early += motion.Step(1, 0, 0.008, 1080, 50, false).Dx;
            for (int i = 0; i < 100; i++) motion.Step(1, 0, 0.008, 1080, 50, false);
            for (int i = 0; i < 25; i++) late += motion.Step(1, 0, 0.008, 1080, 50, false).Dx;
            Assert.InRange(late / (double)early, 1.3, DesktopPointer.MaxBoost + 0.01);
        }

        [Fact]
        public void SubPixelMovementAddsUpExactly()
        {
            // A light push moves well under a pixel a tick; over many ticks nothing is lost to rounding.
            double push = 0.25;
            var (sx, _) = DesktopPointer.ApplyDeadZone(push, 0);
            double perSecond = DesktopPointer.Curve(sx) * DesktopPointer.FullSpeed(1080, 50);
            Assert.True(perSecond * 0.008 < 1);
            var (x, y) = Move(push, 0, 0.008, 10);
            Assert.InRange(x, Math.Floor(perSecond * 10) - 1, Math.Ceiling(perSecond * 10));
            Assert.Equal(0, y);
        }

        [Fact]
        public void TheDistanceDoesntDependOnTheTickRate()
        {
            foreach (var push in new[] { 0.3, 0.6, 0.85, 1.0 })
            {
                var fast = Move(push, 0.2, 0.004, 2);
                var slow = Move(push, 0.2, 0.02, 2);
                Assert.InRange(slow.X, fast.X - 2, fast.X + 2);
                Assert.InRange(slow.Y, fast.Y - 2, fast.Y + 2);
            }
        }

        [Fact]
        public void ALongWaitDoesntJump()
        {
            var motion = new PointerMotion();
            var (dx, _) = motion.Step(1, 0, 2.0, 1080, 50, false);
            Assert.True(dx <= DesktopPointer.FullSpeed(1080, 50) * DesktopPointer.MaxBoost * DesktopPointer.MaxStep + 1);
        }

        [Fact]
        public void ScrollingAddsUpAndGoesTheRightWay()
        {
            var scroll = new ScrollMotion();
            long vertical = 0, horizontal = 0;
            for (int i = 0; i < 125; i++)
            {
                var (v, h) = scroll.Step(0, 1, 0.008, 50);
                Assert.InRange(v, 0, 120); // small whole steps, every tick
                vertical += v;
                horizontal += h;
            }
            // A full push at speed 50: about 12 notches a second.
            Assert.InRange(vertical, 12 * 120 - 2, 12 * 120);
            Assert.Equal(0, horizontal);
            Assert.True(scroll.Step(0, -1, 0.008, 50).Vertical < 0); // stick down scrolls down
            var sideways = new ScrollMotion();
            long right = 0;
            for (int i = 0; i < 50; i++) right += sideways.Step(1, 0, 0.008, 50).Horizontal;
            Assert.True(right > 0);
            Assert.Equal(0, new ScrollMotion().Step(0.1, 0.1, 0.008, 50).Vertical);
        }

        [Fact]
        public void ArrowKeysHoldWithHysteresisAndAllowDiagonals()
        {
            var arrows = new ArrowStick();
            Assert.Equal(StickArrows.None, arrows.Step(0, 0.5));
            Assert.Equal(StickArrows.Up, arrows.Step(0, 0.65));
            Assert.Equal(StickArrows.Up, arrows.Step(0, 0.5)); // under the press point, over the release point: still held
            Assert.Equal(StickArrows.None, arrows.Step(0, 0.4));
            Assert.Equal(StickArrows.Down | StickArrows.Left, arrows.Step(-0.7, -0.7));
            Assert.Equal(StickArrows.Right, arrows.Step(0.9, 0));
            arrows.Reset();
            Assert.Equal(StickArrows.None, arrows.Held);
        }

        [Fact]
        public void KeysRepeatAfterTheDelayThenAtTheInterval()
        {
            var repeat = new KeyRepeat { Delay = 0.4, Interval = 0.033 };
            repeat.Start(0);
            Assert.False(repeat.Due(0.2));
            Assert.False(repeat.Due(0.399));
            Assert.True(repeat.Due(0.4));
            Assert.False(repeat.Due(0.42));
            Assert.True(repeat.Due(0.434));
            // A late look sends one repeat, not a burst.
            Assert.True(repeat.Due(1.0));
            Assert.False(repeat.Due(1.01));
            repeat.Stop();
            Assert.False(repeat.Due(5));
            Assert.False(repeat.Running);
        }

        [Fact]
        public void RepeatTimingFollowsWindowsSettings()
        {
            var (delay, interval) = DesktopPointer.RepeatTiming(1, 31);
            Assert.Equal(0.5, delay, 9);
            Assert.Equal(1 / 30.0, interval, 9);
            var (slowDelay, slowInterval) = DesktopPointer.RepeatTiming(3, 0);
            Assert.Equal(1.0, slowDelay, 9);
            Assert.Equal(1 / 2.5, slowInterval, 9);
        }

        [Fact]
        public void ModifierKeysDontRepeat()
        {
            Assert.True(DesktopPointer.Repeats(0x26));
            Assert.True(DesktopPointer.Repeats(KeyCombo.Pack(0x25, alt: true)));
            Assert.False(DesktopPointer.Repeats(0xA2)); // left Ctrl
            Assert.False(DesktopPointer.Repeats(0xA0)); // left Shift
            Assert.False(DesktopPointer.Repeats(KeyCombo.Pack(0xA0, ctrl: true))); // Ctrl + Shift
            Assert.False(DesktopPointer.Repeats(0x5B)); // Win
            Assert.False(DesktopPointer.Repeats(0));
        }
    }
}
