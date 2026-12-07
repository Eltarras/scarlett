using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Desktop controls' aim assist: friction, pull and settle (DesktopAimAssist), and the target a click lands on.</summary>
    public sealed class DesktopAimAssistTests
    {
        /// <summary>A 60 by 30 button with its top left corner at (100, 100).</summary>
        private static readonly AimTarget Button = new(100, 100, 160, 130);
        private static readonly AimTarget[] One = { Button };
        private static readonly AimTarget[] None = Array.Empty<AimTarget>();
        private const double Tick = 0.008;
        /// <summary>The strength most tests use (the old medium level): reach 40 px, friction 1 / 1.8.</summary>
        private const int Medium = 20;
        private const double MediumFriction = 1 / 1.8;

        private static (double Dx, double Dy) Once(double x, double y, double dx, double dy, double stick, AimTarget[] targets,
            int strength = Medium, bool dragging = false) =>
            new DesktopAimAssist().Apply(x, y, dx, dy, stick, Tick, targets, strength, 1, dragging);

        private static double Length((double Dx, double Dy) m) => Math.Sqrt(m.Dx * m.Dx + m.Dy * m.Dy);

        /// <summary>An assist whose stick was just pushed with the pointer at (x, y): the next tick at rest is the transition.</summary>
        private static DesktopAimAssist Pushed(double x, double y, AimTarget[] targets, int strength = Medium, bool dragging = false)
        {
            var assist = new DesktopAimAssist();
            assist.Apply(x, y, 0, 0, 0.3, Tick, targets, strength, 1, dragging);
            return assist;
        }

        /// <summary>Ticks every tickMs with the stick at rest for 300 ms, moving the pointer by what comes back; where it ends and how far it went.</summary>
        private static (double X, double Y, double Moved) Rest(DesktopAimAssist assist, double x, double y, AimTarget[] targets,
            double tickMs = 8, int strength = Medium, bool dragging = false)
        {
            double moved = 0;
            for (double t = 0; t < 300; t += tickMs)
            {
                var m = assist.Apply(x, y, 0, 0, 0, tickMs / 1000, targets, strength, 1, dragging);
                x += m.Dx;
                y += m.Dy;
                moved += Length(m);
            }
            return (x, y, moved);
        }

        private static bool Inside(double x, double y, AimTarget t) => x >= t.Left && x <= t.Right - 1 && y >= t.Top && y <= t.Bottom - 1;

        // ── Off and nothing to aim at ───────────────────────────────────

        [Theory]
        [InlineData(0)]
        [InlineData(-10)]
        public void OffChangesNothing(int strength)
        {
            var assist = new DesktopAimAssist();
            Assert.Equal((2.0, 1.0), assist.Apply(130, 115, 2, 1, 0.2, Tick, One, strength, 1, false));
            Assert.Equal((0.0, 0.0), assist.Apply(130, 85, 0, 0, 0, Tick, One, strength, 1, false));
            Assert.False(assist.Settling);
        }

        [Fact]
        public void NoTargetsChangesNothing()
        {
            Assert.Equal((2.0, 1.0), Once(130, 115, 2, 1, 0.2, None));
            var (x, y, moved) = Rest(Pushed(130, 85, None), 130, 85, None);
            Assert.Equal(0, moved);
            Assert.Equal((130.0, 85.0), (x, y));
        }

        // ── Friction ────────────────────────────────────────────────────

        [Fact]
        public void FrictionSlowsOverATarget()
        {
            var m = Once(130, 115, 2, 1, 0.2, One);
            Assert.Equal(2 * MediumFriction, m.Dx, 6);
            Assert.Equal(1 * MediumFriction, m.Dy, 6);
        }

        [Fact]
        public void FrictionStartsJustOutsideTheEdge()
        {
            Assert.True(Length(Once(130, 98, 2, 0, 0.2, One)) < 2);
        }

        [Fact]
        public void NoFrictionBesideATarget()
        {
            Assert.Equal((2.0, 1.0), Once(130, 300, 2, 1, 0.2, One));
        }

        [Fact]
        public void FrictionGrowsWithTheStrength()
        {
            double before = 2;
            for (int strength = 10; strength <= 100; strength += 10)
            {
                double now = Length(Once(130, 115, 2, 0, 0.2, One, strength));
                Assert.True(now < before, $"{strength}");
                before = now;
            }
            // The strongest still lets the pointer move.
            Assert.True(before > 0.3);
        }

        [Theory]
        [InlineData(30, 0.85)]
        [InlineData(30, 1.0)]
        [InlineData(100, 0.95)]
        [InlineData(100, 1.0)]
        public void NoFrictionAtAFirmPush(int strength, double stick)
        {
            Assert.Equal((20.0, 0.0), Once(130, 115, 20, 0, stick, One, strength));
        }

        [Fact]
        public void FrictionFadesAsTheStickIsPushedHarder()
        {
            double gentle = Length(Once(130, 115, 2, 0, 0.2, One));
            double middle = Length(Once(130, 115, 2, 0, 0.5, One));
            Assert.True(middle > gentle);
            Assert.True(middle < 2);
        }

        // ── Pull ────────────────────────────────────────────────────────

        [Fact]
        public void PullBendsMovementTowardANearbyTarget()
        {
            // 20 px above the button, moving right and a little down: the movement turns further down.
            var m = Once(130, 80, 2, 1, 0.2, One);
            Assert.True(m.Dy / m.Dx > 0.5);
        }

        [Fact]
        public void NoPullWhenMovingAway()
        {
            Assert.Equal((0.0, -2.0), Once(130, 80, 0, -2, 0.2, One));
            Assert.Equal((-2.0, -1.0), Once(130, 80, -2, -1, 0.2, One));
        }

        [Fact]
        public void NoPullAcrossTheWayToTheTarget()
        {
            // Straight above the button's middle, moving sideways: at right angles to the way to it.
            var m = Once(130, 80, 2, 0, 0.2, One);
            Assert.Equal(2.0, m.Dx, 9);
            Assert.Equal(0.0, m.Dy, 9);
        }

        [Fact]
        public void NoPullWithTheStickAtRest()
        {
            Assert.Equal((0.0, 0.0), Once(130, 80, 0, 0, 0, One));
        }

        [Fact]
        public void NoPullOutOfReach()
        {
            Assert.Equal((2.0, 1.0), Once(130, 50, 2, 1, 0.2, One));
        }

        [Fact]
        public void NoPullAtAFirmPush()
        {
            Assert.Equal((20.0, 10.0), Once(130, 80, 20, 10, 0.85, One, 30));
            Assert.Equal((20.0, 10.0), Once(130, 80, 20, 10, 0.95, One, 100));
        }

        [Fact]
        public void PullNeverLengthensTheMovementPastItsCap()
        {
            for (int strength = 10; strength <= 100; strength += 10)
                for (int degrees = 0; degrees < 360; degrees += 5)
                {
                    double a = degrees * Math.PI / 180;
                    double dx = 3 * Math.Cos(a), dy = 3 * Math.Sin(a);
                    var m = Once(130, 75, dx, dy, 0.1, One, strength);
                    Assert.True(Length(m) <= 3 * (1 + DesktopAimAssist.MaxGain(strength)) + 1e-9, $"{strength} at {degrees}°");
                    Assert.True(Length(m) >= 3 - 1e-9, $"{strength} at {degrees}°");
                }
        }

        [Fact]
        public void PullGrowsWithTheStrength()
        {
            // 20 px above the button, moving right and a little down: bent further down the stronger the setting.
            double before = 0.5;
            for (int strength = 10; strength <= 100; strength += 10)
            {
                var m = Once(130, 80, 2, 1, 0.2, One, strength);
                Assert.True(m.Dy / m.Dx > before, $"{strength}");
                before = m.Dy / m.Dx;
            }
        }

        [Fact]
        public void TheOldHighLevelIsNearTheLowEnd()
        {
            // The strength the old high level becomes pulls far less than the strongest setting.
            var high = Once(130, 80, 2, 1, 0.2, One, 30);
            var strongest = Once(130, 80, 2, 1, 0.2, One, 100);
            Assert.True(strongest.Dy - 1 > 2 * (high.Dy - 1));
        }

        [Fact]
        public void PullNeverCarriesThePointerPastTheTarget()
        {
            // 5 px above the button, moving 4 px straight down: no more than the 11 px to the point inside it.
            var m = Once(130, 95, 0, 4, 0.1, One, 100);
            Assert.True(m.Dy <= 11 + 1e-9);
            Assert.True(m.Dy >= 4);
            // Moving 20 px down already goes past it: nothing is added.
            Assert.Equal((0.0, 20.0), Once(130, 95, 0, 20, 0.1, One, 100));
        }

        [Fact]
        public void TheNearestTargetWins()
        {
            // 21 px right of A, 40 px left of B: the settle goes to A.
            var a = new AimTarget(100, 100, 140, 130);
            var b = new AimTarget(200, 100, 240, 130);
            var targets = new[] { b, a };
            var (x, y, _) = Rest(Pushed(160, 115, targets), 160, 115, targets);
            Assert.True(Inside(x, y, a));
        }

        // ── Several targets close together: the one ahead ──────────────

        /// <summary>Two buttons side by side, 25 px apart.</summary>
        private static readonly AimTarget Left = new(100, 100, 140, 130), Right = new(165, 100, 205, 130);
        private static readonly AimTarget[] Pair = { Left, Right };

        /// <summary>An assist whose pointer has travelled right along y from fromX to toX, 2 px a tick.</summary>
        private static DesktopAimAssist Travelled(double fromX, double toX, double y, AimTarget[] targets, int strength = Medium, double step = 2)
        {
            var assist = new DesktopAimAssist();
            for (double x = fromX; x < toX; x += step) assist.Apply(x, y, step, 0, 0.2, Tick, targets, strength, 1, false);
            return assist;
        }

        [Fact]
        public void PullIsTowardTheTargetAheadNotTheNearerOneBehind()
        {
            // 11 px right of the left button, 15 px from one lower down on the right, moving right: bent down toward it.
            var lower = new AimTarget(165, 120, 205, 150);
            var m = Once(150, 115, 2, 0, 0.2, new[] { Left, lower });
            Assert.True(m.Dy > 0);
            Assert.True(m.Dx > 0);
        }

        [Fact]
        public void AnAdjustmentOnATargetIsStillSlowedWithANeighbourAhead()
        {
            // On the left button, a first small movement toward the right one: friction, as with no neighbour.
            var m = Once(130, 115, 2, 0, 0.2, Pair);
            Assert.Equal(2 * MediumFriction, m.Dx, 9);
        }

        [Fact]
        public void ADeliberateMovementTowardANeighbourIsNotSlowed()
        {
            // Travelled 12 px to the right across the left button, still on it, the right one within reach ahead.
            var assist = Travelled(118, 130, 115, Pair);
            var m = assist.Apply(130, 115, 2, 0, 0.2, Tick, Pair, Medium, 1, false);
            Assert.True(m.Dx >= 2 - 1e-9);
        }

        [Fact]
        public void ADeliberateMovementWithNothingAheadIsStillSlowed()
        {
            var assist = Travelled(118, 130, 115, One);
            var m = assist.Apply(130, 115, 2, 0, 0.2, Tick, One, Medium, 1, false);
            Assert.Equal(2 * MediumFriction, m.Dx, 9);
        }

        [Fact]
        public void TurningBackStartsTheDeliberateCountAgain()
        {
            var assist = Travelled(118, 130, 115, Pair);
            assist.Apply(130, 115, -2, 0, 0.2, Tick, Pair, Medium, 1, false);
            assist.Apply(128, 115, -2, 0, 0.2, Tick, Pair, Medium, 1, false);
            // Right again, only one step: an adjustment, slowed.
            var m = assist.Apply(126, 115, 2, 0, 0.2, Tick, Pair, Medium, 1, false);
            Assert.Equal(2 * MediumFriction, m.Dx, 9);
        }

        [Fact]
        public void SettleGoesToTheTargetAheadAfterADeliberateMovement()
        {
            // Stopped 11 px past the left button and 15 px short of the right one, having come from the left.
            var assist = Travelled(136, 150, 115, Pair);
            var (x, y, _) = Rest(assist, 150, 115, Pair);
            Assert.True(Inside(x, y, Right));
        }

        [Fact]
        public void SettleGoesToTheTargetAheadAfterAShortMovementToo()
        {
            // Nearer the left button, but moving away from it toward the right one.
            var assist = Travelled(146, 150, 115, Pair);
            var (x, y, _) = Rest(assist, 150, 115, Pair);
            Assert.True(Inside(x, y, Right));
        }

        // ── Approaching, leaving and overshooting ──────────────────────

        [Fact]
        public void NoSettleBackInAtTheEdgeOnTheWayOut()
        {
            // Stopped 1 px inside the button's right edge, moving right: on its way out, with or without a neighbour.
            foreach (var targets in new[] { One, Pair })
            {
                var edge = targets == One ? 158.0 : 138.0;
                var assist = Travelled(edge - 14, edge, 115, targets);
                var (_, _, moved) = Rest(assist, edge, 115, targets);
                Assert.Equal(0.0, moved);
            }
        }

        [Fact]
        public void SettleGoesFurtherInAtTheEdgeOnTheWayIn()
        {
            // Came from the left and stopped 1 px inside the button's left edge.
            var assist = Travelled(87, 101, 115, One);
            var (x, _, moved) = Rest(assist, 101, 115, One);
            Assert.True(moved > 0);
            Assert.True(x > 101);
        }

        [Fact]
        public void NoSettleBackIntoATargetBeingLeft()
        {
            // Started on the button, moved out to the right and stopped 11 px past it.
            var assist = Travelled(150, 170, 115, One);
            var (_, _, moved) = Rest(assist, 170, 115, One);
            Assert.Equal(0.0, moved);
        }

        [Fact]
        public void NoSettleOntoATargetPassedBeside()
        {
            // Moved right, 10 px above the button, and stopped past its middle: it was never ahead any more.
            var assist = Travelled(150, 170, 90, One);
            var (_, _, moved) = Rest(assist, 170, 90, One);
            Assert.Equal(0.0, moved);
        }

        [Fact]
        public void AnOvershootSettlesBackIn()
        {
            // Came from the left, through the button in about 120 ms, and stopped 11 px past it.
            var assist = Travelled(80, 170, 115, One, step: 4);
            var (x, y, _) = Rest(assist, 170, 115, One);
            Assert.True(Inside(x, y, Button));
        }

        [Fact]
        public void ASlowCrossingIsNotAnOvershoot()
        {
            // Through the button in about half a second: left on purpose.
            var assist = Travelled(90, 170, 115, One, step: 1);
            var (_, _, moved) = Rest(assist, 170, 115, One);
            Assert.Equal(0.0, moved);
        }

        [Fact]
        public void AnOvershootIsForgottenWhenThePointerMovesOn()
        {
            // Through the button quickly, then on for another 40 ticks (320 ms) before stopping, still within reach.
            var assist = Travelled(80, 160, 115, One, step: 4);
            for (int i = 0; i < 40; i++) assist.Apply(160 + i * 0.5, 115, 0.5, 0, 0.2, Tick, One, Medium, 1, false);
            var (_, _, moved) = Rest(assist, 180, 115, One);
            Assert.Equal(0.0, moved);
        }

        [Fact]
        public void TheStrongEndCorrectsASlowerOvershoot()
        {
            // The same half-second crossing as above: at full strength it still counts as an overshoot.
            var assist = Travelled(90, 170, 115, One, strength: 100, step: 1);
            var (x, y, _) = Rest(assist, 170, 115, One, strength: 100);
            Assert.True(Inside(x, y, Button));
        }

        [Fact]
        public void TheStrongEndCorrectsALaterStop()
        {
            // Through the button quickly, then on for 320 ms before stopping: at full strength still an overshoot.
            var assist = Travelled(80, 160, 115, One, strength: 100, step: 4);
            for (int i = 0; i < 40; i++) assist.Apply(160 + i * 0.5, 115, 0.5, 0, 0.2, Tick, One, 100, 1, false);
            var (x, y, _) = Rest(assist, 180, 115, One, strength: 100);
            Assert.True(Inside(x, y, Button));
        }

        [Fact]
        public void AnOvershootGoesBackRatherThanOnToTheNextTarget()
        {
            // Quickly through the left button and stopped 7 px past it, 19 px short of the right one.
            var assist = Travelled(80, 146, 115, Pair, step: 4);
            var (x, y, _) = Rest(assist, 146, 115, Pair);
            Assert.True(Inside(x, y, Left));
        }

        // ── Capture zones ───────────────────────────────────────────────

        /// <summary>Three buttons in a row, 2 px apart.</summary>
        private static readonly AimTarget PackedA = new(100, 100, 140, 130), PackedB = new(142, 100, 182, 130), PackedC = new(184, 100, 224, 130);
        private static readonly AimTarget[] Packed = { PackedA, PackedB, PackedC };

        [Fact]
        public void AFewPixelsShortSettlesWhicheverWayThePointerMoved()
        {
            // Moving right along the button, 3 px above it: never heading for it, but stopped in its zone.
            var assist = Travelled(110, 130, 97, One);
            var (x, y, _) = Rest(assist, 130, 97, One);
            Assert.True(Inside(x, y, Button));
        }

        [Fact]
        public void NoSettleBackAfterSlippingJustOffATarget()
        {
            // Started on the button, moved right and stopped 3 px past it, nothing else near: left, so it stays.
            var assist = Travelled(150, 162, 115, One);
            Assert.Equal(0, Rest(assist, 162, 115, One).Moved);
        }

        [Fact]
        public void LeavingATargetIsALittleSlower()
        {
            // Started on the button and just came out of it, 5 px past (beyond the friction margin): slower, but less than over it.
            var assist = Travelled(150, 164, 115, One);
            var m = assist.Apply(164, 115, 2, 0, 0.2, Tick, One, Medium, 1, false);
            Assert.True(m.Dx < 2);
            Assert.True(m.Dx > 2 * MediumFriction);
            Assert.Equal(0, m.Dy, 9);
        }

        [Fact]
        public void LeavingIsSlowerOnlyOnTheWayOut()
        {
            // Came out of the button, then turned back toward it: not slowed (pulled, if anything).
            var assist = Travelled(150, 162, 115, One);
            var m = assist.Apply(164, 115, -2, 0, 0.2, Tick, One, Medium, 1, false);
            Assert.True(m.Dx <= -2);
            // Never on the button at all: moving away from it is not slowed.
            Assert.Equal((2.0, 0.0), Once(164, 115, 2, 0, 0.2, One));
        }

        [Fact]
        public void LeavingTowardANeighbourIsPulledToIt()
        {
            // Started on A and just came out of it into the gap, heading for B: not slowed, pulled on.
            var assist = Travelled(130, 140, 115, Packed);
            var m = assist.Apply(140, 115, 1, 0, 0.2, Tick, Packed, Medium, 1, false);
            Assert.True(m.Dx > 1);
        }

        [Fact]
        public void AnOvershootIntoTheNextPackedTargetGoesBack()
        {
            // Quickly through A and stopped 7 px past it, inside B.
            var assist = Travelled(60, 146, 115, Packed, step: 4);
            var (x, y, _) = Rest(assist, 146, 115, Packed);
            Assert.True(Inside(x, y, PackedA));
        }

        [Fact]
        public void AnUndershootInsideTheTargetBeforeGoesOn()
        {
            // Started on A, moved right toward B and stopped 6 px short of it, still inside A.
            var assist = Travelled(120, 136, 115, Packed);
            var (x, y, _) = Rest(assist, 136, 115, Packed);
            Assert.True(Inside(x, y, PackedB));
        }

        [Fact]
        public void StoppingWellInsideATargetStaysThere()
        {
            // Moving right toward B but stopped in the middle of A, 17 px short of B.
            var assist = Travelled(110, 125, 115, Packed);
            Assert.Equal(0, Rest(assist, 125, 115, Packed).Moved);
        }

        [Fact]
        public void LeavingForANeighbourGoesToTheNeighbour()
        {
            // Started on A, moved right and stopped in the gap, 1 px past A and 1 px short of B.
            var assist = Travelled(130, 141, 115, Packed);
            var (x, y, _) = Rest(assist, 141, 115, Packed);
            Assert.True(Inside(x, y, PackedB));
        }

        [Fact]
        public void OverlappingThingsAreOneArea()
        {
            // A toolbar around the buttons: all one area. Stopped in the gap inside it, 1 px from B, heading for B: stays.
            var toolbar = new AimTarget(90, 95, 234, 135);
            var targets = new[] { toolbar, PackedA, PackedB, PackedC };
            var assist = Travelled(130, 141, 115, targets);
            Assert.Equal(0, Rest(assist, 141, 115, targets).Moved);
        }

        [Fact]
        public void NoPullWithinOneArea()
        {
            // A list row with a button in it: moving along the row toward the button is slowed as over any target, not pulled.
            var row = new AimTarget(80, 90, 300, 140);
            var button = new AimTarget(200, 100, 240, 130);
            var targets = new[] { row, button };
            var assist = Travelled(150, 170, 115, targets);
            var m = assist.Apply(170, 115, 2, 0, 0.2, Tick, targets, Medium, 1, false);
            Assert.Equal(2 * MediumFriction, m.Dx, 9);
            Assert.Equal(0, m.Dy, 9);
            // And stopping just short of the button inside the row stays.
            var before = Travelled(180, 195, 115, targets);
            Assert.Equal(0, Rest(before, 195, 115, targets).Moved);
        }

        [Fact]
        public void TouchingThingsAreSeparateAreas()
        {
            // Two buttons edge to edge (no overlap): stopped in A 3 px short of B, heading for B, goes on to B.
            var a = new AimTarget(100, 100, 140, 130);
            var b = new AimTarget(140, 100, 180, 130);
            var targets = new[] { a, b };
            var assist = Travelled(120, 137, 115, targets);
            var (x, y, _) = Rest(assist, 137, 115, targets);
            Assert.True(Inside(x, y, b));
        }

        [Fact]
        public void TheCaptureZoneGrowsWithTheStrength()
        {
            // 20 px above the button, moving sideways: outside the zone at 10, inside it at 100.
            Assert.Equal(0, Rest(Travelled(110, 130, 80, One, strength: 10), 130, 80, One, strength: 10).Moved);
            var (x, y, _) = Rest(Travelled(110, 130, 80, One, strength: 100), 130, 80, One, strength: 100);
            Assert.True(Inside(x, y, Button));
        }

        [Fact]
        public void HugeTargetsAreIgnored()
        {
            var pane = new[] { new AimTarget(0, 0, 1000, 50) };
            Assert.Equal((2.0, 1.0), Once(500, 25, 2, 1, 0.2, pane));
            var tall = new[] { new AimTarget(0, 0, 50, 900) };
            Assert.Equal((2.0, 1.0), Once(25, 500, 2, 1, 0.2, tall));
        }

        [Fact]
        public void TinyTargetsAreIgnored()
        {
            var tiny = new[] { new AimTarget(100, 100, 103, 103) };
            Assert.Equal((2.0, 1.0), Once(101, 101, 2, 1, 0.2, tiny));
            Assert.Equal(0, Rest(Pushed(101, 95, tiny), 101, 95, tiny).Moved);
        }

        // ── Settle ──────────────────────────────────────────────────────

        [Fact]
        public void SettleEndsInsideTheTarget()
        {
            var assist = Pushed(130, 85, One);
            var (x, y, moved) = Rest(assist, 130, 85, One);
            Assert.True(Inside(x, y, Button));
            Assert.Equal(130, x, 6);
            Assert.Equal(106, y, 6); // 6 px inside the top edge
            Assert.Equal(21, moved, 6);
            Assert.False(assist.Settling);
        }

        [Fact]
        public void TheStrongEndSettlesFurtherIn()
        {
            // 15 px above the button: the old levels stop 6 px inside the top edge, full strength halfway to the middle.
            Assert.Equal(106, Rest(Pushed(130, 85, One, strength: 30), 130, 85, One, strength: 30).Y, 6);
            var (x, y, _) = Rest(Pushed(130, 85, One, strength: 100), 130, 85, One, strength: 100);
            // The button's middle is (129.5, 114.5).
            Assert.Equal(130 + (129.5 - 130) * 0.5, x, 6);
            Assert.Equal(106 + (114.5 - 106) * 0.5, y, 6);
        }

        [Fact]
        public void SettleTakesAboutAnEighthOfASecond()
        {
            var assist = Pushed(130, 85, One);
            assist.Apply(130, 85, 0, 0, 0, 0.008, One, Medium, 1, false);
            Assert.True(assist.Settling);
            for (int i = 0; i < 20; i++) assist.Apply(130, 90, 0, 0, 0, 0.008, One, Medium, 1, false);
            Assert.False(assist.Settling);
        }

        [Fact]
        public void SettleStartsOnlyOnTheTransitionToRest()
        {
            // Never pushed: the pointer sitting near a target is left alone.
            Assert.Equal(0, Rest(new DesktopAimAssist(), 130, 85, One).Moved);
            // After a settle, staying at rest does nothing more.
            var assist = Pushed(130, 85, One);
            var (x, y, _) = Rest(assist, 130, 85, One);
            Assert.Equal(0, Rest(assist, x, y, One).Moved);
        }

        [Fact]
        public void SettleMovesAtMostTheReach()
        {
            // 39 px above the button at strength 20 (reach 40): 45 px to the settle point, capped at 40.
            Assert.Equal(40, DesktopAimAssist.Reach(Medium), 9);
            var (x, y, moved) = Rest(Pushed(130, 61, One), 130, 61, One);
            Assert.True(moved <= 40 + 1e-6);
            Assert.Equal(101, y, 6);
            Assert.True(Inside(x, y, Button));
        }

        [Fact]
        public void NoSettleOutOfReach()
        {
            Assert.Equal(0, Rest(Pushed(130, 50, One), 130, 50, One).Moved);
        }

        [Fact]
        public void SettleMovesInFromTheEdge()
        {
            var (_, y, _) = Rest(Pushed(130, 101, One), 130, 101, One);
            Assert.Equal(106, y, 6);
        }

        [Fact]
        public void NoSettleWellInside()
        {
            Assert.Equal(0, Rest(Pushed(130, 115, One), 130, 115, One).Moved);
        }

        [Fact]
        public void StickMovementCancelsTheSettle()
        {
            var assist = Pushed(130, 85, One);
            var first = assist.Apply(130, 85, 0, 0, 0, Tick, One, Medium, 1, false);
            Assert.True(first.Dy > 0);
            Assert.True(assist.Settling);
            // Pushed again, away from the button: exactly the stick's movement, nothing of the settle.
            var m = assist.Apply(130, 85 + first.Dy, 0, -2, 0.2, Tick, One, Medium, 1, false);
            Assert.Equal((0.0, -2.0), m);
            Assert.False(assist.Settling);
        }

        [Fact]
        public void SettleIsTheSameAtAnyTickRate()
        {
            var fast = Rest(Pushed(130, 70, One), 130, 70, One, tickMs: 4);
            var slow = Rest(Pushed(130, 70, One), 130, 70, One, tickMs: 16);
            Assert.Equal(fast.X, slow.X, 2);
            Assert.Equal(fast.Y, slow.Y, 2);
            Assert.Equal(fast.Moved, slow.Moved, 2);
        }

        // ── Dragging ────────────────────────────────────────────────────

        [Fact]
        public void DraggingTurnsEverythingOff()
        {
            Assert.Equal((2.0, 1.0), Once(130, 115, 2, 1, 0.2, One, dragging: true));
            Assert.Equal((2.0, 1.0), Once(130, 80, 2, 1, 0.2, One, dragging: true));
            Assert.Equal(0, Rest(Pushed(130, 85, One, dragging: true), 130, 85, One, dragging: true).Moved);
            Assert.Equal(0, Rest(Pushed(130, 85, One), 130, 85, One, dragging: true).Moved);
        }

        // ── Where a click lands ─────────────────────────────────────────

        [Fact]
        public void UnderFindsTheSmallestTargetUnderThePointer()
        {
            var item = new AimTarget(80, 90, 300, 140);
            var targets = new[] { item, Button };
            Assert.Equal(Button, DesktopAimAssist.Under(130, 115, targets, 1));
            Assert.Equal(item, DesktopAimAssist.Under(250, 115, targets, 1));
            Assert.Null(DesktopAimAssist.Under(130, 300, targets, 1));
            // Right and bottom are exclusive.
            Assert.Null(DesktopAimAssist.Under(160, 115, new[] { Button }, 1));
        }
    }
}
