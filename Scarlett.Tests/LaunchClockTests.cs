using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class LaunchClockTests
    {
        private static readonly DateTime Start = new(2026, 12, 30, 18, 0, 0, DateTimeKind.Utc);

        /// <summary>Looks every second from one time to another, as the launch does while the PC is awake.</summary>
        private static void Look(LaunchClock clock, int from, int to)
        {
            for (int s = from; s <= to; s++) Assert.Equal(TimeSpan.Zero, clock.Look(Start.AddSeconds(s)));
        }

        private static double Elapsed(LaunchClock clock, int at) => clock.Elapsed(Start.AddSeconds(at)).TotalSeconds;

        [Fact]
        public void AnOrdinaryStartCountsInFull()
        {
            var clock = new LaunchClock(Start);
            Look(clock, 1, 90);
            Assert.Equal(90, Elapsed(clock, 90));
        }

        [Fact]
        public void TheTimeThePcSleptDoesntCount()
        {
            var clock = new LaunchClock(Start);
            Look(clock, 1, 20);
            Assert.Equal(TimeSpan.FromHours(2), clock.Look(Start.AddSeconds(20).AddHours(2)));
            Assert.Equal(20, Elapsed(clock, 20 + 7200));
            Look(clock, 7221, 7230);
            Assert.Equal(30, Elapsed(clock, 7230));
        }

        [Fact]
        public void ASlowLookIsNotASleep()
        {
            var clock = new LaunchClock(Start);
            Assert.Equal(TimeSpan.Zero, clock.Look(Start.AddSeconds(8)));
            Assert.Equal(8, Elapsed(clock, 8));
        }

        [Fact]
        public void AnUpdateOrAQuestionDoesntCountHoweverLongItTakes()
        {
            var clock = new LaunchClock(Start);
            Look(clock, 1, 10);
            clock.Hold(true);
            Look(clock, 11, 1810);
            clock.Hold(false);
            Look(clock, 1811, 1830);
            Assert.Equal(30, Elapsed(clock, 1830));
        }

        [Fact]
        public void ASleepDuringAnUpdateIsLeftOutOnce()
        {
            var clock = new LaunchClock(Start);
            Look(clock, 1, 10);
            clock.Hold(true);
            Look(clock, 11, 20);
            clock.Look(Start.AddSeconds(3620));
            clock.Hold(false);
            Look(clock, 3621, 3625);
            Assert.Equal(15, Elapsed(clock, 3625));
        }

        [Fact]
        public void AClockSetBackGivesNoTimeToTheStart()
        {
            var clock = new LaunchClock(Start);
            Look(clock, 1, 10);
            clock.Hold(true);
            Assert.Equal(TimeSpan.Zero, clock.Look(Start.AddSeconds(4)));
            Assert.Equal(TimeSpan.Zero, clock.Left);
        }
    }
}
