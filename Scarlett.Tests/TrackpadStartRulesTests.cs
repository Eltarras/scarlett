using System;
using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The start of a trackpad stroke that Windows leaves out (TrackpadStartRules), with made-up fingers.</summary>
    public sealed class TrackpadStartRulesTests
    {
        /// <summary>A made-up pad with a report every 4 ms, and Windows moving the pointer from <see cref="_wait"/> ms into each touch.</summary>
        private sealed class Pad(double wait)
        {
            internal readonly TrackpadStartRules Rules = new();
            internal double Now = 1000;
            internal int SentX, SentY, Id = 1;
            /// <summary>Steps Windows made itself.</summary>
            internal double WindowsX;
            internal bool Held;
            private readonly double _wait = wait;

            internal void Send(params PadFinger[] fingers)
            {
                var (x, y) = Rules.Report(fingers, Now, Held && Rules.AsksForButtons);
                SentX += x;
                SentY += y;
            }

            /// <summary>One finger from (x, y), going (dx, dy) in ms; its lift too unless told otherwise.</summary>
            internal void Stroke(double x, double y, double dx, double dy, double ms, bool lift = true)
            {
                int n = (int)(ms / 4);
                double landed = Now, windowsAt = x;
                Send(new PadFinger(Id, true, true, x, y));
                for (int i = 1; i <= n; i++)
                {
                    Now += 4;
                    double at = x + dx * i / n;
                    Send(new PadFinger(Id, true, true, at, y + dy * i / n));
                    if (Now - landed >= _wait)
                    {
                        // Windows moves with this report, a moment after it.
                        WindowsX += (at - windowsAt) * 13.33;
                        Rules.WindowsMoved(Now + 1);
                    }
                    windowsAt = at;
                }
                Now += 4;
                if (lift) Send();
            }
        }

        private const double Go2 = 105, Never = 1e9;

        [Theory]
        [InlineData(48)]
        [InlineData(72)]
        [InlineData(100)]
        public void AFlickWindowsMakesNothingOfMovesThePointerAllTheWay(double ms)
        {
            var pad = new Pad(Go2);
            pad.Stroke(2, 14, 24, 0, ms);
            Assert.Equal(0, pad.WindowsX);
            Assert.InRange(pad.SentX, 318, 320); // 24 mm
            Assert.Equal(0, pad.SentY);
        }

        [Theory]
        [InlineData(120)]
        [InlineData(132)]
        [InlineData(400)]
        public void WhereWindowsTakesOverTheTwoMakeUpTheWholeStrokeOnce(double ms)
        {
            var pad = new Pad(Go2);
            pad.Stroke(2, 14, 24, 0, ms);
            Assert.True(pad.WindowsX > 0);
            Assert.InRange(pad.SentX + pad.WindowsX, 316, 321);
        }

        /// <summary>Not 3 mm yet when Windows starts: the start stays lost, as without this, rather than a tap moving the pointer.</summary>
        [Fact]
        public void ASlowStrokeIsWindowsAlone()
        {
            var pad = new Pad(Go2);
            pad.Stroke(2, 14, 24, 0, 1000);
            Assert.Equal(0, pad.SentX);
            Assert.InRange(pad.WindowsX, 280, 292);
        }

        [Fact]
        public void NothingMoreIsSentOnceWindowsMoves()
        {
            var pad = new Pad(Never);
            pad.Stroke(2, 14, 12, 0, 60, lift: false);
            pad.Rules.WindowsMoved(pad.Now);
            int before = pad.SentX;
            pad.Send(new PadFinger(1, true, true, 16, 14));
            pad.Now += 4;
            pad.Send(new PadFinger(1, true, true, 18, 14));
            pad.Now += 4;
            pad.Send();
            Assert.Equal(before, pad.SentX);
        }

        [Fact]
        public void TheNewestReportIsHeldBackUntilTheNextOne()
        {
            var pad = new Pad(Never);
            pad.Send(new PadFinger(1, true, true, 5, 14));
            pad.Now += 4;
            pad.Send(new PadFinger(1, true, true, 9, 14)); // 4 mm: enough, but Windows may be about to move with it
            Assert.Equal(0, pad.SentX);
            pad.Now += 4;
            pad.Send(new PadFinger(1, true, true, 10, 14));
            Assert.Equal(53, pad.SentX);
        }

        [Fact]
        public void EveryDirectionCounts()
        {
            var pad = new Pad(Never);
            pad.Stroke(24, 4, -18, 18, 80);
            Assert.InRange(pad.SentX, -240, -238);
            Assert.InRange(pad.SentY, 238, 240);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(2.5)]
        [InlineData(2.9)]
        public void ATapMovesNothing(double mm)
        {
            var pad = new Pad(Never);
            pad.Stroke(10, 14, mm, 0, 48);
            Assert.Equal((0, 0), (pad.SentX, pad.SentY));
        }

        [Fact]
        public void ThreeMillimetresIsAStroke()
        {
            var pad = new Pad(Never);
            pad.Stroke(10, 14, 3, 0, 48);
            Assert.InRange(pad.SentX, 38, 40);
        }

        [Fact]
        public void AFingerTremblingInPlaceForLongMovesNothing()
        {
            var pad = new Pad(Never);
            pad.Send(new PadFinger(1, true, true, 10, 14));
            for (int i = 0; i < 2000; i++)
            {
                pad.Now += 4;
                pad.Send(new PadFinger(1, true, true, 10 + (i % 2 == 0 ? 1 : -1), 14));
            }
            Assert.Equal(0, pad.SentX);
        }

        [Fact]
        public void TwoFingersMoveNothing()
        {
            var pad = new Pad(Never);
            for (int i = 0; i <= 20; i++, pad.Now += 4)
                pad.Send(new PadFinger(1, true, true, 6, 4 + i), new PadFinger(2, true, true, 18, 4 + i));
            pad.Send();
            Assert.Equal((0, 0), (pad.SentX, pad.SentY));
        }

        [Fact]
        public void ASecondFingerLandingLateStopsIt()
        {
            var pad = new Pad(Never);
            pad.Stroke(6, 4, 0, 8, 32, lift: false);
            int before = pad.SentY;
            Assert.True(before > 0);
            for (int i = 0; i <= 10; i++, pad.Now += 4)
                pad.Send(new PadFinger(1, true, true, 6, 12 + i), new PadFinger(2, true, true, 18, 12 + i));
            Assert.Equal(before, pad.SentY);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void WhatIsLeftOfTwoFingersMovesNothing(int staying)
        {
            var pad = new Pad(Never);
            pad.Send(new PadFinger(1, true, true, 6, 4), new PadFinger(2, true, true, 18, 4));
            for (int i = 1; i <= 15; i++)
            {
                pad.Now += 4;
                pad.Send(new PadFinger(staying, true, true, 6, 4 + i));
            }
            pad.Now += 4;
            pad.Send();
            Assert.Equal((0, 0), (pad.SentX, pad.SentY));
            // The next touch, a moment later, is an ordinary one again.
            pad.Now += 300;
            pad.Stroke(2, 14, 24, 0, 72);
            Assert.InRange(pad.SentX, 318, 320);
        }

        [Theory]
        [InlineData(0, false)]  // another finger number at once, no empty report
        [InlineData(4, true)]
        [InlineData(20, true)]
        public void AFlickBrokenIntoPiecesIsFilledInAllTheWay(double gap, bool empty)
        {
            var pad = new Pad(Never);
            // 2, 11 and 11 mm: the first piece alone is still short enough for a tap.
            pad.Stroke(2, 14, 2, 0, 8, lift: empty);
            pad.Now += empty ? gap : 0;
            pad.Id = 2;
            pad.Stroke(4, 14, 11, 0, 36, lift: empty);
            pad.Now += empty ? gap : 0;
            pad.Id = 3;
            pad.Stroke(15, 14, 11, 0, 36);
            Assert.InRange(pad.SentX, 317, 320); // 24 mm
        }

        [Fact]
        public void APieceAfterWindowsHadStartedIsFilledInFromItsFirstReport()
        {
            var pad = new Pad(Go2);
            pad.Stroke(2, 14, 20, 0, 160);
            int before = pad.SentX;
            Assert.True(pad.WindowsX > 0);
            pad.Id = 2;
            pad.Stroke(22, 14, 2, 0, 20);
            Assert.InRange(pad.SentX - before, 25, 27); // 2 mm, under the 3 a new touch needs
        }

        [Fact]
        public void APieceAfterASlowStartThatWindowsMovedNeedsNoThreeMillimetresEither()
        {
            var pad = new Pad(Go2);
            pad.Stroke(2, 14, 2, 0, 400); // Windows took over half a millimetre in
            Assert.Equal(0, pad.SentX);
            pad.Id = 2;
            pad.Stroke(4, 14, 2, 0, 20);
            Assert.InRange(pad.SentX, 25, 27); // 2 mm; 2.5 with the start of the first piece
        }

        [Fact]
        public void WindowsLastMovementForOnePieceDoesNotStopTheNext()
        {
            var pad = new Pad(Go2);
            pad.Stroke(2, 14, 12, 0, 120, lift: false);
            int before = pad.SentX;
            pad.Id = 2;
            pad.Send(new PadFinger(2, true, true, 14, 14));
            pad.Rules.WindowsMoved(pad.Now + 1);
            for (int i = 1; i <= 8; i++)
            {
                pad.Now += 4;
                pad.Send(new PadFinger(2, true, true, 14 + i, 14));
            }
            pad.Now += 4;
            pad.Send();
            Assert.InRange(pad.SentX - before, 105, 107); // 8 mm
        }

        [Fact]
        public void AStrokeAfterAPauseStartsFromNothing()
        {
            var pad = new Pad(Never);
            pad.Stroke(2, 14, 2, 0, 400);
            pad.Now += 21;
            pad.Stroke(4, 14, 2, 0, 400);
            Assert.Equal(0, pad.SentX);
        }

        [Fact]
        public void AnImpossiblePlaceAtTheLiftIsPassedOver()
        {
            var pad = new Pad(Never);
            pad.Stroke(2, 14, 24, 0, 72, lift: false);
            pad.Send(new PadFinger(1, true, false, 1792, 1792));
            pad.Now += 4;
            pad.Send();
            Assert.InRange(pad.SentX, 318, 320);
            Assert.Equal(0, pad.SentY);
        }

        [Fact]
        public void AnImpossiblePlaceInTheMiddleOfAStrokeLosesNoneOfIt()
        {
            var pad = new Pad(Never);
            pad.Stroke(2, 14, 12, 0, 36, lift: false);
            pad.Send(new PadFinger(1, true, false, 1792, 1792));
            pad.Now += 4;
            pad.Stroke(16, 14, 10, 0, 32); // the finger went on meanwhile
            Assert.InRange(pad.SentX, 318, 320); // 24 mm
            Assert.Equal(0, pad.SentY);
        }

        [Fact]
        public void AJumpOnThePadIsNoMovement()
        {
            var pad = new Pad(Never);
            pad.Stroke(2, 14, 8, 0, 40, lift: false);
            pad.Send(new PadFinger(1, true, true, 27, 1));
            pad.Now += 4;
            pad.Send(new PadFinger(1, true, true, 27, 1));
            pad.Now += 4;
            pad.Send();
            Assert.InRange(pad.SentX, 105, 107); // the 8 mm before it
            Assert.Equal(0, pad.SentY);
        }

        [Fact]
        public void AFastFingerWithALateReportIsNoJump()
        {
            var pad = new Pad(Never);
            pad.Send(new PadFinger(1, true, true, 2, 14));
            foreach (double x in new[] { 10.0, 18, 26 }) // 8 mm in 8 ms
            {
                pad.Now += 8;
                pad.Send(new PadFinger(1, true, true, x, 14));
            }
            pad.Now += 4;
            pad.Send();
            Assert.InRange(pad.SentX, 318, 320);
        }

        [Fact]
        public void APalmMovesNothingAndNeitherDoesAFingerThatBecomesOne()
        {
            var pad = new Pad(Never);
            for (int i = 0; i <= 20; i++, pad.Now += 4) pad.Send(new PadFinger(1, false, true, 2 + i, 14));
            pad.Send();
            Assert.Equal(0, pad.SentX);
            pad.Now += 1000;
            pad.Send(new PadFinger(1, true, true, 2, 14));
            pad.Now += 4;
            pad.Send(new PadFinger(1, false, true, 3, 14));
            for (int i = 2; i <= 20; i++, pad.Now += 4) pad.Send(new PadFinger(1, true, true, 2 + i, 14));
            pad.Send();
            Assert.Equal(0, pad.SentX);
        }

        [Fact]
        public void NothingOnceAButtonGoesDownDuringTheTouch()
        {
            var pad = new Pad(Never);
            pad.Send(new PadFinger(1, true, true, 2, 14));
            pad.Held = true; // the pad itself was pressed
            for (int i = 1; i <= 18; i++) { pad.Now += 4; pad.Send(new PadFinger(1, true, true, 2 + i, 14)); }
            pad.Held = false; // and let go: the touch stays Windows'
            for (int i = 19; i <= 24; i++) { pad.Now += 4; pad.Send(new PadFinger(1, true, true, 2 + i, 14)); }
            pad.Send();
            Assert.Equal(0, pad.SentX);
        }

        [Fact]
        public void ADragWithAButtonHeldBeforeIsFilledIn()
        {
            var pad = new Pad(Go2) { Held = true };
            pad.Stroke(2, 14, 24, 0, 72);
            Assert.InRange(pad.SentX, 318, 320);
        }

        /// <summary>A tap, then a stroke; the tap's button is down until <paramref name="up"/> ms after the tap, as Windows has it.</summary>
        private static int AfterATap(double gap, double up, int pieces = 1)
        {
            var pad = new Pad(Never);
            pad.Stroke(10, 14, 0, 0, 48);
            double lifted = pad.Now;
            pad.Now += gap;
            for (int piece = 0; piece < pieces; piece++)
            {
                pad.Id = 2 + piece;
                for (int i = 0; i <= 18 / pieces; i++)
                {
                    // Windows' button is down a moment after the tap.
                    pad.Held = pad.Now - lifted is >= 4 and var since && since < up;
                    pad.Send(new PadFinger(pad.Id, true, true, 2 + 24.0 * (piece * 18 / pieces + i) / 18, 14));
                    pad.Now += 4;
                }
                pad.Send();
            }
            return pad.SentX;
        }

        [Theory]
        [InlineData(0, 1)]   // before the tap's button is down
        [InlineData(8, 1)]
        [InlineData(60, 1)]
        [InlineData(200, 1)]
        [InlineData(150, 2)] // in pieces
        public void ATapAndADragStaysWindows(double gap, int pieces) => Assert.Equal(0, AfterATap(gap, up: 1000, pieces));

        [Theory]
        [InlineData(230)]
        [InlineData(300)]
        [InlineData(450)]
        public void AStrokeAfterATapIsFilledInOnceTheTapsButtonIsUp(double gap) => Assert.InRange(AfterATap(gap, up: 228), 318, 320);

        [Fact]
        public void AStrokeWindowsMakesNoDragOfGoesOnFromWhereTheButtonWentUp()
        {
            // Landed far from the tap: Windows lets the button go at once.
            Assert.InRange(AfterATap(gap: 100, up: 106), 250, 319);
            // What the finger did with the button down isn't made up for later.
            Assert.InRange(AfterATap(gap: 180, up: 220), 60, 200);
        }

        [Fact]
        public void APressAfterTheTapsButtonWentUpLeavesTheTouchToWindows()
        {
            var pad = new Pad(Never);
            pad.Stroke(10, 14, 0, 0, 48);
            pad.Now += 100;
            pad.Held = true;
            pad.Send(new PadFinger(2, true, true, 2, 14));
            pad.Now += 4;
            pad.Held = false;
            pad.Send(new PadFinger(2, true, true, 2, 14));
            pad.Held = true; // the pad itself is pressed now
            for (int i = 1; i <= 24; i++) { pad.Now += 4; pad.Send(new PadFinger(2, true, true, 2 + i, 14)); }
            pad.Send();
            Assert.Equal(0, pad.SentX);
        }

        [Fact]
        public void APieceOfATouchLeftToWindowsIsLeftToo()
        {
            var pad = new Pad(Never);
            pad.Send(new PadFinger(1, true, true, 8, 14), new PadFinger(2, true, true, 20, 14)); // two fingers scroll
            pad.Now += 40;
            pad.Send();
            pad.Now += 8;
            pad.Id = 3;
            pad.Stroke(2, 14, 24, 0, 72);
            Assert.Equal(0, pad.SentX);
        }

        /// <summary>A tap on another window brings it to the front, and listening starts again while the tap's button is down.</summary>
        [Fact]
        public void ATapThatChangesTheWindowIsStillATap()
        {
            var pad = new Pad(Never);
            pad.Stroke(10, 14, 0, 0, 48);
            pad.Held = true;
            pad.Now += 20;
            pad.Rules.Reset(pad.Now);
            pad.Now += 60;
            pad.Id = 2;
            pad.Stroke(2, 14, 24, 0, 72);
            Assert.Equal(0, pad.SentX);
        }

        [Fact]
        public void APressThatChangesTheWindowLeavesTheTouchToWindows()
        {
            var pad = new Pad(Never) { Held = true };
            pad.Rules.Reset(pad.Now);
            pad.Now += 4;
            pad.Stroke(2, 14, 24, 0, 72);
            Assert.Equal(0, pad.SentX);
        }

        [Fact]
        public void TheButtonOfADragPressedAgainLeavesTheTouchToWindows()
        {
            var pad = new Pad(Never) { Held = true };
            pad.Send(new PadFinger(1, true, true, 2, 14));
            pad.Now += 4;
            pad.Held = false;
            pad.Send(new PadFinger(1, true, true, 2, 14));
            pad.Held = true;
            for (int i = 1; i <= 24; i++) { pad.Now += 4; pad.Send(new PadFinger(1, true, true, 2 + i, 14)); }
            pad.Send();
            Assert.Equal(0, pad.SentX);
        }

        [Fact]
        public void APressBetweenTwoPiecesOfAFlickIsNoDrag()
        {
            var pad = new Pad(Never);
            pad.Stroke(2, 14, 8, 0, 32);
            int before = pad.SentX;
            pad.Now += 8;
            pad.Id = 2;
            pad.Held = true;
            pad.Stroke(11, 14, 12, 0, 48);
            Assert.True(before > 0);
            Assert.Equal(before, pad.SentX);
        }

        [Fact]
        public void ADragBrokenIntoPiecesIsFilledInAllTheWay()
        {
            var pad = new Pad(Never) { Held = true };
            pad.Stroke(2, 14, 8, 0, 32);
            int before = pad.SentX;
            pad.Now += 8;
            pad.Id = 2;
            pad.Stroke(11, 14, 12, 0, 48);
            Assert.True(pad.SentX > before + 100);
        }

        [Fact]
        public void ASecondTapIsATapToo()
        {
            var pad = new Pad(Never);
            pad.Stroke(10, 14, 0, 0, 48);
            pad.Now += 60;
            pad.Held = true;
            pad.Stroke(10, 14, 0, 0, 48);
            pad.Now += 60;
            pad.Stroke(2, 14, 24, 0, 72); // a drag of the double tap
            Assert.Equal(0, pad.SentX);
        }

        [Fact]
        public void AStrokeAfterAFingerThatOnlyRestedIsFilledIn()
        {
            var pad = new Pad(Never);
            pad.Stroke(10, 14, 0, 0, 900);
            pad.Now += 150;
            pad.Stroke(2, 14, 24, 0, 72);
            Assert.InRange(pad.SentX, 318, 320);
        }

        [Fact]
        public void AFingerThatRestedFirstIsWindowsFromItsFirstMovement()
        {
            var pad = new Pad(Go2);
            pad.Stroke(2, 14, 0, 0, 200, lift: false);
            // Windows' wait is over: it moves with every report from here on.
            for (int i = 1; i <= 20; i++, pad.Now += 4)
            {
                pad.Send(new PadFinger(1, true, true, 2 + i, 14));
                pad.Rules.WindowsMoved(pad.Now + 1);
            }
            pad.Send();
            Assert.Equal(0, pad.SentX);
        }

        [Fact]
        public void AfterStartingOverNothingOfTheOldTouchIsLeft()
        {
            var pad = new Pad(Never);
            pad.Stroke(2, 14, 2.5, 0, 20, lift: false);
            pad.Rules.Reset(pad.Now);
            pad.Stroke(4.5, 14, 2.5, 0, 20);
            Assert.Equal(0, pad.SentX);
        }

        // ── Handed over to Windows ──

        [Fact]
        public void ATouchHandedOverStaysWithWindowsUntilThePadIsEmpty()
        {
            var rules = new TrackpadStartRules();
            int Stroke(double from, int start, bool handOver)
            {
                int steps = 0;
                for (int i = 0; i <= 10; i++)
                {
                    if (handOver && i == 5) rules.HandOver();
                    int more = rules.Report([new PadFinger(1, true, true, from + 2 * i, 14)], start + 4 * i, held: false).X;
                    if (!handOver || i >= 5) steps += more;
                }
                return steps + rules.Report([], start + 44, held: false).X;
            }
            Assert.Equal(0, Stroke(2, 1000, handOver: true));
            Assert.InRange(Stroke(2, 2000, handOver: false), 250, 270); // the next one is as ever
        }

        [Fact]
        public void HandingOverSaysNothingAboutTheNextTouch()
        {
            var rules = new TrackpadStartRules();
            rules.HandOver();
            Assert.True(rules.AsksForButtons);
        }

        [Theory]
        [InlineData(@"\\?\HID#VID_17EF&PID_61EB&MI_02#8&1a2b&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}", 0x17EFu, 0x61EBu)]
        [InlineData(@"\\?\HID#vid_046d&pid_c52b#1", 0x046Du, 0xC52Bu)]
        [InlineData(@"\\?\HID#{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&0217ef_PID&61eb#1", null, null)]
        [InlineData("VID_17EF&PID_61", null, null)]
        [InlineData(null, null, null)]
        public void ADevicesNumbersAreReadFromItsName(string? name, uint? vendor, uint? product)
        {
            var numbers = TrackpadStartRules.UsbNumbers(name);
            Assert.Equal(vendor, numbers?.Vendor);
            Assert.Equal(product, numbers?.Product);
        }
    }
}
