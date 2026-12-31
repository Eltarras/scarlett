using Scarlett.Services.Sleep;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>A device that runs on after Windows should have hibernated it is noticed, and an ordinary sleep never is.</summary>
    public sealed class HibernateOverdueTests
    {
        private static readonly DateTime Off = new(2026, 12, 29, 1, 57, 7, DateTimeKind.Utc);
        private const int TwentyMinutes = 1200;

        /// <summary>Looks at these seconds after the screen went off; the minutes said at each that said anything.</summary>
        private static List<(int At, int Minutes)> Said(IEnumerable<int> looks, int? timeout = TwentyMinutes, bool asked = true)
        {
            var overdue = new HibernateOverdue();
            var said = new List<(int, int)>();
            foreach (int at in looks)
                if (overdue.Look(Off, Off.AddSeconds(at), timeout, asked) is var (due, running))
                {
                    Assert.Equal(Off.AddSeconds(timeout!.Value), due);
                    said.Add((at, (int)running.TotalMinutes));
                }
            return said;
        }

        private static IEnumerable<int> EveryMinute(int from, int to) => Enumerable.Range(0, (to - from) / 60 + 1).Select(i => from + i * 60);

        [Fact]
        public void TheX20ThatRanOnForTenMinutesIsNoticed()
        {
            // KingMonke90's log: running for a moment after 5 minutes, then from the 20th minute until it stopped at 29:56.
            Assert.Equal(new[] { (1320, 2), (1500, 5), (1740, 9) }, Said(new[] { 301 }.Concat(EveryMinute(1200, 1796))));
        }

        [Fact]
        public void AHibernateThatWorksSaysNothing()
        {
            // A Legion Go 2's log: running for ten seconds at the 20th minute, back 67 minutes later and in use soon after.
            Assert.Empty(Said(new[] { 1201, 5213 }));
            Assert.Empty(Said(new[] { 61, 5213 }, timeout: 60));
        }

        [Fact]
        public void EachWakeCountsFromItself()
        {
            // Back from hibernate hours later with the screen still off: two minutes of running, not hours.
            Assert.Equal(new[] { (30120, 2) }, Said(new[] { 1201 }.Concat(EveryMinute(30000, 30120))));
            // A moment now and then, as standby gives, never adds up.
            Assert.Empty(Said(Enumerable.Range(1, 100).Select(i => i * 300)));
        }

        [Fact]
        public void ADeviceThatNeverSleptIsOnlyOverdueWhenScarlettAskedForTheSleep()
        {
            var awake = EveryMinute(60, 1500).ToList();
            Assert.Empty(Said(awake, asked: false));
            Assert.Equal(new[] { (1320, 2), (1500, 5) }, Said(awake, asked: true));
        }

        [Fact]
        public void ASleepWindowsStartedCountsOnceTheDeviceSlept() =>
            Assert.Equal(new[] { (1320, 2) }, Said(EveryMinute(1200, 1320), asked: false));

        [Theory]
        [InlineData(null)]
        [InlineData(0)]
        [InlineData(int.MaxValue)]
        public void WithoutATimeoutNothingIsDue(int? timeout) => Assert.Empty(Said(EveryMinute(1200, 9000), timeout));

        [Fact]
        public void AfterAnHourItIsSaidOnceAnHour() =>
            Assert.Equal(new[] { 2, 5, 9, 15, 30, 60, 120, 180 }, Said(EveryMinute(1200, 1200 + 200 * 60)).Select(s => s.Minutes));

        [Fact]
        public void ItRunsOnUntilItSleeps()
        {
            var overdue = new HibernateOverdue();
            foreach (int at in EveryMinute(1200, 1500)) overdue.Look(Off, Off.AddSeconds(at), TwentyMinutes, true);
            Assert.True(overdue.RunsOn);
            // Between two lines in the log it still does.
            overdue.Look(Off, Off.AddSeconds(1560), TwentyMinutes, true);
            Assert.True(overdue.RunsOn);
            // It hibernated late and is back, or slept again.
            overdue.Look(Off, Off.AddSeconds(5000), TwentyMinutes, true);
            Assert.False(overdue.RunsOn);
        }

        [Fact]
        public void TheNextSleepStartsAfresh()
        {
            var overdue = new HibernateOverdue();
            foreach (int at in EveryMinute(1200, 1800)) overdue.Look(Off, Off.AddSeconds(at), TwentyMinutes, true);
            var next = Off.AddHours(5);
            Assert.Null(overdue.Look(next, next.AddSeconds(1200), TwentyMinutes, true));
            Assert.Null(overdue.Look(next, next.AddSeconds(1260), TwentyMinutes, true));
            Assert.NotNull(overdue.Look(next, next.AddSeconds(1320), TwentyMinutes, true));
        }
    }
}
