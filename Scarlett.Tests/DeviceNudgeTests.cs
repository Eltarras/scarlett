using Scarlett.Services;
using System;
using Xunit;
using Kind = Scarlett.Services.DeviceNudgeRules.Kind;
using Rules = Scarlett.Services.DeviceNudgeRules;

namespace Scarlett.Tests
{
    /// <summary>When a game unfrozen after a wake is told devices changed (DeviceNudgeRules).</summary>
    public sealed class DeviceNudgeTests
    {
        private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

        [Fact]
        public void ADeviceThatReportsNoReturnIsToldAtOnceAndOnce()
        {
            Assert.Equal(Kind.Nudge, Rules.Decide(S(11), expectsReturn: false, wakeAt: S(10), returnAt: null, nudgedAt: null).Kind);
            Assert.Equal(Kind.Done, Rules.Decide(S(12), expectsReturn: false, wakeAt: S(10), returnAt: S(12), nudgedAt: S(11)).Kind);
        }

        [Fact]
        public void WithoutAWakeTheGameIsToldAtOnce()
        {
            Assert.Equal(Kind.Nudge, Rules.Decide(S(11), expectsReturn: true, wakeAt: null, returnAt: null, nudgedAt: null).Kind);
        }

        [Fact]
        public void TheNudgeWaitsForTheControllerAfterAWake()
        {
            // Schedule I on the Go 2: unfrozen 1.6 s after the wake, controller back 2 s later.
            var step = Rules.Decide(S(11.6), expectsReturn: true, wakeAt: S(10), returnAt: S(2), nudgedAt: null);
            Assert.Equal(Kind.Wait, step.Kind);
            Assert.True(step.After > TimeSpan.Zero && step.After <= Rules.Poll);
            // Back at 13.6: a moment for Windows to add the gamepad, then the game is told.
            Assert.Equal(Kind.Wait, Rules.Decide(S(13.7), expectsReturn: true, wakeAt: S(10), returnAt: S(13.6), nudgedAt: null).Kind);
            Assert.Equal(Kind.Nudge, Rules.Decide(S(13.6) + Rules.Settle, expectsReturn: true, wakeAt: S(10), returnAt: S(13.6), nudgedAt: null).Kind);
        }

        [Fact]
        public void AControllerAlreadyBackDoesNotHoldTheNudge()
        {
            Assert.Equal(Kind.Nudge, Rules.Decide(S(14), expectsReturn: true, wakeAt: S(10), returnAt: S(12), nudgedAt: null).Kind);
        }

        [Fact]
        public void AReturnBeforeTheWakeDoesNotCount()
        {
            Assert.Equal(Kind.Wait, Rules.Decide(S(11), expectsReturn: true, wakeAt: S(10), returnAt: S(9.9), nudgedAt: null).Kind);
        }

        [Fact]
        public void TheWaitEndsAtTheCap()
        {
            Assert.Equal(Kind.Wait, Rules.Decide(S(10) + Rules.Cap - S(0.05), expectsReturn: true, wakeAt: S(10), returnAt: null, nudgedAt: null).Kind);
            Assert.Equal(Kind.Nudge, Rules.Decide(S(10) + Rules.Cap, expectsReturn: true, wakeAt: S(10), returnAt: null, nudgedAt: null).Kind);
            // A game resumed long after the wake isn't held at all.
            Assert.Equal(Kind.Nudge, Rules.Decide(S(100), expectsReturn: true, wakeAt: S(10), returnAt: null, nudgedAt: null).Kind);
        }

        [Fact]
        public void AReturnAfterTheNudgeSendsItAgainOnce()
        {
            // Told at the cap; the controller comes back 2 s later.
            var nudged = S(10) + Rules.Cap;
            Assert.Equal(Kind.Wait, Rules.Decide(nudged + S(1), expectsReturn: true, wakeAt: S(10), returnAt: null, nudgedAt: nudged).Kind);
            Assert.Equal(Kind.Wait, Rules.Decide(nudged + S(2.1), expectsReturn: true, wakeAt: S(10), returnAt: nudged + S(2), nudgedAt: nudged).Kind);
            Assert.Equal(Kind.NudgeAgain, Rules.Decide(nudged + S(2) + Rules.Settle, expectsReturn: true, wakeAt: S(10), returnAt: nudged + S(2), nudgedAt: nudged).Kind);
        }

        [Fact]
        public void AReturnBeforeTheNudgeDoesNotSendItAgain()
        {
            var nudged = S(14);
            Assert.Equal(Kind.Wait, Rules.Decide(S(15), expectsReturn: true, wakeAt: S(10), returnAt: S(13), nudgedAt: nudged).Kind);
        }

        [Fact]
        public void TheWatchAfterANudgeEnds()
        {
            var nudged = S(16);
            Assert.Equal(Kind.Done, Rules.Decide(nudged + Rules.AgainWithin, expectsReturn: true, wakeAt: S(10), returnAt: null, nudgedAt: nudged).Kind);
        }
    }
}
