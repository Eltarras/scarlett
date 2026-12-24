using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Which touches Scarlett's own palm rejection would ignore (PalmRules), with made-up fingers, and what the log says of them (PalmLog).</summary>
    public sealed class PalmRulesTests
    {
        private sealed class Pad
        {
            internal readonly PalmRules Rules = new(28, 28);
            internal readonly List<PalmTouch> Ended = new();
            internal double Now = 5000;
            internal RightHand Hand = RightHand.Free;

            internal void Send(params PadFinger[] fingers) => Rules.Report(fingers, Now, Hand, Ended);

            /// <summary>One finger from (x, y) going dx in ms, and its lift.</summary>
            internal PalmTouch Touch(double dx, double ms, double x = 14, double y = 14, bool meant = true, Action<double>? each = null)
            {
                int n = (int)(ms / 4);
                double start = Now;
                for (int i = 0; i <= n; i++, Now += 4)
                {
                    each?.Invoke(Now - start);
                    Send(new PadFinger(1, meant, true, x + dx * i / n, y));
                }
                Send();
                return Ended.Last();
            }

            internal static RightHand StickAt(double at, bool now = false) => new(now, false, at, double.NegativeInfinity);
            internal static RightHand ButtonAt(double at, bool now = false) => new(false, now, double.NegativeInfinity, at);
        }

        [Theory]
        [InlineData(12, 48)]
        [InlineData(-12, 80)]
        [InlineData(6, 400)]
        [InlineData(0, 100)] // a tap
        public void WithTheRightHandFreeEverythingIsLetThrough(double dx, double ms)
        {
            var touch = new Pad().Touch(dx, ms);
            Assert.Equal(PalmReason.None, touch.Held);
            Assert.False(touch.Ignored);
        }

        [Fact]
        public void AThumbRestingWhileTheStickIsHeldIsIgnored()
        {
            var pad = new Pad { Hand = Pad.StickAt(5000, now: true) };
            var touch = pad.Touch(0.6, 700);
            Assert.Equal(PalmReason.Stick, touch.Held);
            Assert.True(touch.Ignored);
        }

        [Fact]
        public void TheSameWithAButtonHeld()
        {
            var pad = new Pad { Hand = Pad.ButtonAt(5000, now: true) };
            Assert.Equal(PalmReason.Buttons, pad.Touch(0.6, 700).Held);
        }

        [Theory]
        [InlineData(100, true)]
        [InlineData(108, false)]
        public void TheHandIsBusyForAMomentAfterItLetGo(double before, bool held)
        {
            var pad = new Pad();
            pad.Hand = Pad.StickAt(pad.Now - before);
            Assert.Equal(held, pad.Touch(4, 600).Held == PalmReason.Stick); // slow: no way out
        }

        [Fact]
        public void AFlickWithTheStickHeldIsLetGoAfterThreeMillimetres()
        {
            var pad = new Pad { Hand = Pad.StickAt(5000, now: true) };
            var touch = pad.Touch(12, 80);
            Assert.False(touch.Ignored);
            Assert.InRange(touch.FreedMs!.Value, 20, 24);
        }

        [Fact]
        public void ADriftThatGetsThereLaterStaysIgnored()
        {
            var pad = new Pad { Hand = Pad.StickAt(5000, now: true) };
            Assert.True(pad.Touch(6, 400).Ignored);
        }

        [Fact]
        public void AStrokeUnderWayIsNeverHeldForWhatTheHandDoesNext()
        {
            var pad = new Pad();
            var touch = pad.Touch(10, 600, each: ms => { if (ms >= 100) pad.Hand = Pad.StickAt(pad.Now, now: true); });
            Assert.Equal(PalmReason.None, touch.Held);
        }

        [Fact]
        public void WhatThePadCallsAPalmIsIgnored() => Assert.Equal(PalmReason.NotMeant, new Pad().Touch(1, 300, meant: false).Held);

        [Fact]
        public void AFingerThatBecomesAPalmIsNotedNotHeld()
        {
            var pad = new Pad();
            pad.Send(new PadFinger(1, true, true, 14, 14));
            pad.Now += 4;
            pad.Send(new PadFinger(1, false, true, 14, 14));
            pad.Now += 400;
            pad.Send();
            Assert.True(pad.Ended.Single().Lost);
            Assert.False(pad.Ended.Single().Ignored);
        }

        [Theory]
        [InlineData(1.5, 14)]
        [InlineData(26.5, 14)]
        [InlineData(14, 1.5)]
        [InlineData(14, 26.5)]
        public void RestingAtAnyEdgeIsIgnoredAndTheFirstMillimetreFreesIt(double x, double y)
        {
            Assert.Equal(PalmReason.Edge, new Pad().Touch(0.5, 900, x, y).Held);
            Assert.True(new Pad().Touch(0.5, 900, x, y).Ignored);
            Assert.False(new Pad().Touch(x > 20 ? -1.5 : 1.5, 900, x, y).Ignored);
        }

        [Fact]
        public void AtTheEdgeWithTheStickHeldAMillimetreIsNotEnough()
        {
            var pad = new Pad { Hand = Pad.StickAt(5000, now: true) };
            var touch = pad.Touch(1.5, 900, x: 1);
            Assert.Equal(PalmReason.Stick | PalmReason.Edge, touch.Held);
            Assert.True(touch.Ignored);
        }

        [Theory]
        [InlineData(140, true)]
        [InlineData(160, false)]
        public void ABrushJustAfterAButtonIsNoTap(double before, bool ignored)
        {
            var pad = new Pad();
            pad.Hand = Pad.ButtonAt(pad.Now - before);
            Assert.Equal(ignored ? PalmReason.Tap : PalmReason.None, pad.Touch(0.5, 80).Held);
        }

        [Fact]
        public void ABrushAsTheButtonGoesDownIsNoTapEither()
        {
            var pad = new Pad();
            var touch = pad.Touch(0.5, 80, each: ms => { if (ms >= 40) pad.Hand = Pad.ButtonAt(pad.Now, now: true); });
            Assert.Equal(PalmReason.Tap, touch.Held);
        }

        [Fact]
        public void AnImpossiblePlaceIsCountedAndIsNoMovement()
        {
            var pad = new Pad();
            pad.Send(new PadFinger(1, true, true, 14, 14));
            pad.Now += 4;
            pad.Send(new PadFinger(1, true, false, 1800, 1800));
            pad.Now += 4;
            pad.Send();
            Assert.Equal(1, pad.Ended.Single().Misplaced);
            Assert.Equal(0, pad.Ended.Single().Mm);
        }

        [Fact]
        public void EachFingerIsATouchOfItsOwn()
        {
            var pad = new Pad { Hand = Pad.StickAt(5000, now: true) };
            pad.Send(new PadFinger(1, true, true, 14, 14));
            pad.Hand = RightHand.Free;
            pad.Now += 400;
            pad.Send(new PadFinger(1, true, true, 14, 14), new PadFinger(2, true, true, 8, 8));
            pad.Now += 400;
            pad.Send(new PadFinger(1, true, true, 14, 14));
            pad.Now += 4;
            pad.Send();
            Assert.Equal([PalmReason.None, PalmReason.Stick], pad.Ended.Select(t => t.Held));
            Assert.All(pad.Ended, t => Assert.True(t.Others));
        }

        [Fact]
        public void AfterReadingStoppedAFingerStillDownIsNew()
        {
            var pad = new Pad();
            pad.Send(new PadFinger(1, true, true, 14, 14));
            pad.Rules.Reset();
            pad.Now += 1000;
            pad.Touch(0, 100);
            Assert.InRange(pad.Ended.Single().Ms, 100, 108);
        }

        private static readonly PalmTouch Fine = new(90, 21.3, PalmReason.None, null, false, false, 0);

        [Fact]
        public void TheLogSaysWhichRuleHeldWhichTouch()
        {
            var log = new PalmLog();
            Assert.Null(log.Add(Fine, 0));
            Assert.Null(log.Add(new PalmTouch(480, 0.42, PalmReason.Stick | PalmReason.Edge, null, false, false, 0), 1000));
            Assert.Null(log.Add(new PalmTouch(62, 14, PalmReason.Stick, 24, false, false, 1), 2000));
            Assert.Equal("4 touches, 2 would have been ignored (stick 1, edge 1, tap 1), 1 held at first and let go for moving: "
                + "ok 90 ms 21 mm; stick+edge 480 ms 0.4 mm; stick 62 ms 14 mm, free after 24 ms, 1 impossible places; tap 40 ms 0.0 mm, with another finger",
                log.Add(new PalmTouch(40, 0, PalmReason.Tap, null, true, false, 0), 60_000));
            Assert.Null(log.Rest());
        }

        [Fact]
        public void AtMostOneLineAMinuteAndTheHeldOnesAreNeverLeftOut()
        {
            var log = new PalmLog();
            for (int i = 0; i < 100; i++) Assert.Null(log.Add(Fine, i * 100));
            Assert.Null(log.Add(new PalmTouch(300, 0.1, PalmReason.Stick, null, false, false, 0), 11_000));
            Assert.Null(log.Due(59_999));
            string line = log.Due(60_000)!;
            Assert.Contains("stick 300 ms 0.1 mm", line);
            Assert.EndsWith("; and 61 more", line);
            Assert.Equal("101 touches in all, 1 would have been ignored, 0 held at first and let go for moving", log.Total());
        }
    }
}
