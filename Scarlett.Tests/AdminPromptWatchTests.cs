using Scarlett.Services;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Windows' administrator prompt while a game starts: when it is brought forward, and when the start is over.</summary>
    public sealed class AdminPromptWatchTests
    {
        private static readonly DateTime Play = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        private readonly AdminPromptWatch _watch = new();

        private static DateTime At(double seconds) => Play.AddSeconds(seconds);

        private void Look(double at, bool open, bool started = false) => _watch.Look(At(at), open, started);

        [Fact]
        public void ALaunchWithoutAPromptIsNeverWaitingNorRefused()
        {
            for (double at = 0; at < 120; at += 0.35)
            {
                Look(at, open: false, started: at < 5);
                Assert.False(_watch.Waiting);
                Assert.False(_watch.BringForward(At(at), parked: true));
                Assert.False(_watch.NotAllowed(At(at)));
            }
        }

        [Fact]
        public void APromptThatOpensByItselfIsLeftAlone()
        {
            Look(0, open: true);
            Assert.True(_watch.Waiting);
            for (double at = 0; at < 60; at += 0.35) Assert.False(_watch.BringForward(At(at), parked: false));
        }

        [Fact]
        public void AParkedPromptIsBroughtForwardAFewTimesASecondApart()
        {
            Look(0, open: true);
            var tries = Enumerable.Range(0, 200).Select(i => i * 0.35).Where(at => _watch.BringForward(At(at), parked: true)).ToList();
            Assert.Equal(AdminPromptWatch.Tries, tries.Count);
            Assert.True(tries[0] >= AdminPromptWatch.OpensWithin.TotalSeconds && tries[0] < 2);
            Assert.All(tries.Zip(tries.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 1));
        }

        [Fact]
        public void OnceThePlayerHasSeenItTheyArentPulledBackToIt()
        {
            Look(0, open: true);
            Assert.True(_watch.BringForward(At(1.1), parked: true));
            _watch.Shown();
            Assert.False(_watch.BringForward(At(5), parked: true));
        }

        [Fact]
        public void TheNextPromptOfTheSameLaunchIsBroughtForwardToo()
        {
            Look(0, open: true);
            _watch.Shown();
            Look(5, open: false, started: true);
            Look(9, open: true);
            Assert.True(_watch.BringForward(At(10.1), parked: true));
        }

        [Fact]
        public void NothingStartingAfterThePromptMeansItWasntAllowed()
        {
            Look(0, open: true);
            Look(30, open: false);
            Assert.False(_watch.Waiting);
            Assert.False(_watch.NotAllowed(At(39.9)));
            Assert.True(_watch.NotAllowed(At(40)));
        }

        [Theory]
        [InlineData(29.9)] // the program is there before the prompt's own process has ended
        [InlineData(30.2)]
        [InlineData(38)]   // a virus scan held it up
        public void AProgramStartingAroundOrAfterThePromptMeansItWasAllowed(double startsAt)
        {
            Look(29, open: true);
            for (double at = 29.35; at < 60; at += 0.35)
            {
                Look(at, open: at < 30, started: startsAt > at - 0.35 && startsAt <= at);
                Assert.False(_watch.NotAllowed(At(at)));
            }
        }

        [Fact]
        public void WhatStartedLongBeforeTheAnswerSaysNothingAboutIt()
        {
            Look(0, open: true, started: true);
            Look(0.35, open: true);
            Look(30, open: false);
            Assert.True(_watch.NotAllowed(At(40)));
        }

        [Fact]
        public void AWaitingPromptIsNeverARefusal()
        {
            Look(0, open: true);
            Look(3, open: false);
            Look(5, open: true); // the launcher asks again
            Assert.True(_watch.Waiting);
            Assert.False(_watch.NotAllowed(At(100)));
        }

        [Fact]
        public void WindowsOwnProgramsSayNothingAboutTheAnswer()
        {
            Assert.All(new[] { "svchost", "SVCHOST", "RuntimeBroker", "consent", "smartscreen", "conhost" }, name => Assert.False(AdminPromptWatch.Counts(name)));
            Assert.All(new[] { "game", "EasyAntiCheat_EOS", "UbisoftConnect", "setup", "cmd" }, name => Assert.True(AdminPromptWatch.Counts(name)));
        }
    }
}
