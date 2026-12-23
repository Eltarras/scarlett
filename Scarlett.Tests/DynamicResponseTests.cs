using Scarlett.Services.Power;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Scarlett.Tests.SessionGames;

namespace Scarlett.Tests
{
    /// <summary>
    /// How fast Dynamic answers a falling frame rate and how rarely it causes one, against sessions made from the log of
    /// Black Flag Resynced on a Legion Go 2 (DynamicSession.cs). The figures "before" are the rule of 0.2.8.78 on the same
    /// sessions.
    /// </summary>
    public class DynamicResponseTests
    {
        private static DynamicPower Go2Rule() => new() { ResponseSeconds = DynamicPower.DefaultResponseSeconds };

        /// <summary>30 fps held at 12 W with the GPU at 68 %, called every half second until the rule tries 11 W. Returns when.</summary>
        private static double UntilTheTrial(DynamicPower rule, double from = 1)
        {
            for (double t = from; t < from + 400; t += 0.5)
                if (rule.Next(t, 12, 30, new DynamicSample(30.0, 68, 30.0), 5, 35, 30) is var next && next != 12)
                {
                    Assert.Equal(11, next);
                    return t;
                }
            Assert.Fail("11 W was never tried");
            return 0;
        }

        [Fact]
        public void AFallAfterAStepDownIsGivenBackAtTheReadingThatShowsIt()
        {
            // The log's readings after 12 → 11 W (20:46:41): 30 for two seconds, then 29.6, 27.4, 26.7. The old rule went
            // back up at 3.6 s, its first look.
            var rule = Go2Rule();
            double at = UntilTheTrial(rule);
            var after = new (double T, double Fps, double Quick)[] { (1.0, 30, 30), (1.5, 30, 30), (2.0, 30, 30), (2.6, 28.6, 27.4) };
            foreach (var (t, fps, quick) in after)
                Assert.Equal(t < 2.6 ? 11 : 12, rule.Next(at + t, 11, 30, new DynamicSample(fps, 99, quick), 5, 35, 30, settled: t >= 2.15));
            Assert.Equal("fell after the step down", rule.Why);
        }

        [Fact]
        public void ALimitThatFailedIsLeftAloneForAMinuteThenLonger()
        {
            var rule = Go2Rule();
            double now = 1;
            var waits = new List<double>();
            for (int i = 0; i < 4; i++)
            {
                double at = UntilTheTrial(rule, now);
                if (i > 0) waits.Add(at - now);
                now = at + 2.5;
                Assert.Equal(12, rule.Next(now, 11, 30, new DynamicSample(27.0, 99, 27.0), 5, 35, 30));
            }
            Assert.True(waits[0] >= 60, $"tried again after {waits[0]} s");
            Assert.True(waits[1] >= 120, $"then after {waits[1]} s");
            Assert.True(waits[2] >= 240, $"then after {waits[2]} s");
        }

        [Fact]
        public void AHitchIsNotAFall()
        {
            // One long frame takes the last second to 27.5 fps, for two readings; the half second without its longest
            // frame still reads 30.
            var rule = Go2Rule();
            double t = 1;
            for (; t < 8; t += 0.5) Assert.Equal(12, rule.Next(t, 12, 30, new DynamicSample(30.0, 88, 30.0), 5, 35, 30));
            foreach (double fps in new[] { 27.5, 27.5, 30.0, 30.0 })
            {
                Assert.Equal(12, rule.Next(t, 12, 30, new DynamicSample(fps, 88, 30.0), 5, 35, 30));
                t += 0.5;
            }
        }

        [Fact]
        public void ARaiseTheSceneOutranIsNotTakenBack()
        {
            // 30 at 10 W, then the scene gets heavier: 27, and 24.3 whatever the next watts give. Judged against the ten
            // seconds before it the raise seems to have cost frames. The old rule took it back at 24.3 fps, under the
            // target, as in the log (12 → 10 W at 20:45:47), and the rate fell to 18.3.
            foreach (bool quick in new[] { true, false })
            {
                var rule = Go2Rule();
                int limit = 10;
                double t = 1;
                for (; t < 8; t += 0.5) Assert.Equal(10, limit = rule.Next(t, limit, 30, new DynamicSample(30.0, 88, 30.0), 5, 35, 30));
                for (int i = 0; i < 20; i++, t += 0.5)
                {
                    double fps = i < 3 ? 27.0 : 24.3;
                    int next = rule.Next(t, limit, 30, new DynamicSample(fps, 99, quick ? fps : null), 5, 35, 30);
                    Assert.True(next >= limit, $"{limit} → {next} W at {fps} fps");
                    limit = next;
                }
                Assert.True(limit >= 12, $"ends at {limit} W");
            }
        }

        [Fact]
        public void AFallInASteadySceneIsRaisedForOnOneReading()
        {
            var rule = Go2Rule();
            double t = 1;
            for (; t < 8; t += 0.5) Assert.Equal(12, rule.Next(t, 12, 30, new DynamicSample(30.0, 88, 30.0), 5, 35, 30));
            int next = rule.Next(t, 12, 30, new DynamicSample(28.4, 99, 26.8), 5, 35, 30);
            Assert.True(next >= 14, $"to {next} W");
            Assert.Equal("falling", rule.Why);
        }
    }
}
