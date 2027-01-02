using Scarlett.Services.Power;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Whether the white ROG Xbox Ally follows the watts (WattsFollow): the steps, what is kept, and that no other device has
    /// any of it. The firmware's own part needs that Ally.
    /// </summary>
    public sealed class WattsFollowTests
    {
        private static readonly DateTime Start = new(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc);
        private static readonly AllyModel White = AllyModel.Models.Single(model => model.BoardPrefix == WattsFollow.Board);
        private static readonly (string Name, int Watts)[] Modes = White.Presets;

        private static LimitVerdict Over(int limit = 10, double average = 15.1) => new(false, limit, DrawKind.Apu, average, 15);
        private static LimitVerdict Held(int limit = 10, double average = 10.2) => new(true, limit, DrawKind.Apu, average, 15);

        /// <summary>Two windows over the limit: one step.</summary>
        private static FollowStep NotFollowed(WattsFollow follow, bool playersCurve = false, int limit = 10)
        {
            Assert.Equal(FollowDo.Nothing, follow.Add(Over(limit), playersCurve)!.Value.Do);
            return follow.Add(Over(limit), playersCurve)!.Value;
        }

        // ── Every other device ──────────────────────────────────────────

        public static TheoryData<string> Others()
        {
            var boards = new TheoryData<string>();
            foreach (var model in AllyModel.Models)
                if (model.BoardPrefix != "RC73Y") boards.Add(model.BoardPrefix);
            boards.Add(AllyModel.MatchUnrecognized("ASUS", "ASUS", "ROG Ally Z RC75XA_RC75XA", "RC75XA")!.BoardPrefix);
            return boards;
        }

        [Fact]
        public void TheOtherFourAllysAndAnUnknownOneAreChecked() => Assert.Equal(5, Others().Count);

        [Theory]
        [MemberData(nameof(Others))]
        public void NoOtherAllyHasTheCheckWhateverIsSaved(string board)
        {
            // Settings copied from a white Xbox Ally too, and nothing is read for it.
            foreach (string? saved in new[] { null, "curve", "modes" })
                Assert.Null(WattsFollow.For(board, saved, "same", () => throw new InvalidOperationException("read on another device")));
        }

        [Fact]
        public void WithoutTheCheckEveryLimitGoesTheWayItWent()
        {
            foreach (var model in AllyModel.Models)
                for (int watts = 0; watts <= model.MaxWatts + 5; watts++)
                    Assert.Equal(watts, WattsFollow.PlanWatts(null, watts, model.Presets));
            Assert.False(WattsFollow.SendsCurve(null, playersCurve: false));
            Assert.False(WattsFollow.SendsCurve(null, playersCurve: true));
        }

        [Fact]
        public void TheOldLimitCheckKeepsItsMargin()
        {
            // 5.9 W over a limit was no fault before, 6.1 W was.
            Assert.Equal(6, new LimitHold().Over);
            Assert.True(Window(new LimitHold(), 13 + 5.9).Holding);
            Assert.False(Window(new LimitHold(), 13 + 6.1).Holding);
        }

        /// <summary>
        /// In AllyPower a fan curve is sent along only behind the check, and nothing else sets it as sent: without the check every
        /// condition that asks for it is false, as if it weren't there. AllyPower itself needs Windows, so its text is read.
        /// </summary>
        [Fact]
        public void OnlyTheCheckSendsACurveAlong()
        {
            string source = File.ReadAllText(Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett", "Services", "Power", "AllyPower.cs"));
            Assert.Contains("private bool OwnCurveWanted => Follow != null && WattsFollow.SendsCurve(Follow,", source);
            Assert.Equal(2, source.Split("_ownCurveSent = true;").Length);
            Assert.Equal(2, source.Split("AsusAcpi.WriteOwnFanCurve(").Length);
            int write = source.IndexOf("private void WriteOwnCurve()", StringComparison.Ordinal);
            int guard = source.IndexOf("if (!OwnCurveWanted || _ownCurveSent", write, StringComparison.Ordinal);
            int sent = source.IndexOf("AsusAcpi.WriteOwnFanCurve(", StringComparison.Ordinal);
            Assert.True(write > 0 && guard > write && sent > guard && source.IndexOf("_ownCurveSent = true;", StringComparison.Ordinal) > sent);
            Assert.Contains("Follow = WattsFollow.For(model.BoardPrefix,", source);
        }

        // ── The steps ───────────────────────────────────────────────────

        [Fact]
        public void AFollowedLimitChangesNothing()
        {
            var follow = new WattsFollow();
            var step = follow.Add(Held(), playersCurve: false)!.Value;
            Assert.Equal(FollowDo.Nothing, step.Do);
            Assert.Contains("10.2 W", step.Say);
            Assert.EndsWith("with the watts alone: followed", step.Say);
            Assert.Null(follow.Add(Held(), playersCurve: false)); // said once
            Assert.Equal(WattsRoute.Plain, follow.Route);
            Assert.Null(follow.Saved);
        }

        [Fact]
        public void AChipWithLittleToDoSaysNothing()
        {
            var follow = new WattsFollow();
            Assert.Null(follow.Add(Held(average: 5), playersCurve: false));
        }

        [Fact]
        public void OneWindowOverTheLimitIsLookedAtAgain()
        {
            var follow = new WattsFollow();
            Assert.Equal(FollowDo.Nothing, follow.Add(Over(), playersCurve: false)!.Value.Do);
            follow.Add(Held(), playersCurve: false);
            Assert.Equal(FollowDo.Nothing, follow.Add(Over(), playersCurve: false)!.Value.Do);
            // Another limit in between: the two aren't in a row.
            Assert.Equal(FollowDo.Nothing, follow.Add(Over(limit: 8), playersCurve: false)!.Value.Do);
            Assert.Equal(WattsRoute.Plain, follow.Route);
        }

        [Fact]
        public void TheCurveIsNextAndThenTheModes()
        {
            var follow = new WattsFollow();
            Assert.Equal(FollowDo.WriteAgain, NotFollowed(follow).Do);
            Assert.Equal((WattsRoute.WithCurve, "curve"), (follow.Route, follow.Saved));
            Assert.True(WattsFollow.SendsCurve(follow, playersCurve: false));
            Assert.Equal(10, WattsFollow.PlanWatts(follow, 10, Modes)); // still the exact limit's own mode

            // Not at the first go: it is sent once more.
            Assert.Equal(FollowDo.SendCurveAgain, NotFollowed(follow).Do);
            Assert.Equal(WattsRoute.WithCurve, follow.Route);
            var last = NotFollowed(follow);
            Assert.Equal(FollowDo.WriteAgain, last.Do);
            Assert.Contains("with the mode's fan curve: not followed", last.Say);
            Assert.Equal((WattsRoute.ModesOnly, "modes"), (follow.Route, follow.Saved));
            Assert.False(WattsFollow.SendsCurve(follow, playersCurve: false));
            Assert.Null(follow.Add(Over(), playersCurve: false)); // nothing left to try
        }

        [Fact]
        public void ACurveThatHelpsIsKeptAndABadMomentLaterIsForgiven()
        {
            var follow = new WattsFollow();
            NotFollowed(follow);
            for (int n = 0; n < 5; n++)
            {
                follow.Add(Held(), playersCurve: false);
                Assert.Equal(FollowDo.SendCurveAgain, NotFollowed(follow).Do); // after a sleep, say
            }
            Assert.Equal(WattsRoute.WithCurve, follow.Route);
        }

        [Fact]
        public void WithThePlayersOwnCurveTheModesAreNext()
        {
            // The firmware had a curve all along: the mode's own would be no other test.
            var follow = new WattsFollow();
            var step = NotFollowed(follow, playersCurve: true);
            Assert.Equal((FollowDo.WriteAgain, WattsRoute.ModesOnly), (step.Do, follow.Route));
            Assert.Contains("with the player's fan curve", step.Say);
        }

        // ── Sending the curve ───────────────────────────────────────────

        [Fact]
        public void AFewFailedTriesDontRuleTheCurveOut()
        {
            var follow = new WattsFollow(WattsRoute.WithCurve);
            var at = Start;
            for (int n = 1; n < WattsFollow.CurveTries; n++, at = at.AddSeconds(5)) Assert.False(follow.CurveTried(false, at));
            Assert.False(follow.CurveTried(true, at)); // sent: the count starts over
            for (int n = 1; n < WattsFollow.CurveTries; n++, at = at.AddSeconds(5)) Assert.False(follow.CurveTried(false, at));
            Assert.True(follow.CurveTried(false, at));
            Assert.Contains("mode closest", follow.CurveFailed());
            Assert.Equal(WattsRoute.ModesOnly, follow.Route);
            Assert.Null(follow.CurveFailed()); // said and done once
        }

        [Fact]
        public void ManyTriesInAMomentAreStillOneMoment()
        {
            var follow = new WattsFollow(WattsRoute.WithCurve);
            for (int n = 0; n < 30; n++) Assert.False(follow.CurveTried(false, Start.AddMilliseconds(n * 300)));
            Assert.True(follow.CurveTried(false, Start + WattsFollow.CurveTryingFor));
        }

        [Fact]
        public void TriesFromBeforeASleepDontCount()
        {
            var follow = new WattsFollow(WattsRoute.WithCurve);
            for (int n = 1; n < WattsFollow.CurveTries; n++) follow.CurveTried(false, Start.AddSeconds(5 * n));
            follow.Woke();
            Assert.False(follow.CurveTried(false, Start.AddHours(8)));
        }

        [Fact]
        public void ALimitIsNotJudgedBeforeItsCurveIsThere()
        {
            Assert.True(WattsFollow.Judges(WattsRoute.Plain, curveInForce: false));
            Assert.False(WattsFollow.Judges(WattsRoute.WithCurve, curveInForce: false));
            Assert.True(WattsFollow.Judges(WattsRoute.WithCurve, curveInForce: true));
            Assert.False(WattsFollow.Judges(WattsRoute.ModesOnly, curveInForce: true));
        }

        [Fact]
        public void TheModesOwnCurveIsSentAsItCame()
        {
            byte[] own = { 40, 50, 55, 60, 65, 70, 80, 90, 5, 10, 15, 20, 30, 40, 50, 60 };
            Assert.Equal(own, FanCurve.OwnBytes(own.Concat(new byte[16]).ToArray()));
            Assert.False(FanCurve.MayWrite(FanCurve.CpuFan, own)); // not one a player could set: only this way
            Assert.Null(FanCurve.OwnBytes(null));
            Assert.Null(FanCurve.OwnBytes(new byte[32]));
            byte[] standing = { 40, 50, 55, 60, 65, 70, 80, 90, 5, 10, 15, 20, 30, 40, 50, 0 };
            Assert.Null(FanCurve.OwnBytes(standing));
            // The firmware counts Silent's and Turbo's curves the other way round.
            Assert.Equal((0, 2, 1), (FanCurve.CurvesOf(FanProfiles.PolicyForMode("Performance")!.Value),
                FanCurve.CurvesOf(FanProfiles.PolicyForMode("Turbo")!.Value), FanCurve.CurvesOf(FanProfiles.PolicyForMode("Silent")!.Value)));
        }

        // ── What is kept ────────────────────────────────────────────────

        [Theory]
        [InlineData(null, "a|1", (int)WattsRoute.Plain)]
        [InlineData("curve", "a|1", (int)WattsRoute.WithCurve)]
        [InlineData("modes", "a|1", (int)WattsRoute.ModesOnly)]
        [InlineData("something newer", "a|1", (int)WattsRoute.Plain)]
        [InlineData("modes", "a|2", (int)WattsRoute.Plain)]  // another Scarlett
        [InlineData("modes", "b|1", (int)WattsRoute.Plain)]  // another BIOS
        [InlineData("modes", null, (int)WattsRoute.Plain)]
        public void AFindingCountsForTheBiosAndScarlettItWasMadeWith(string? saved, string? savedFor, int route) =>
            Assert.Equal((WattsRoute)route, WattsFollow.For(White.BoardPrefix, saved, savedFor, () => WattsFollow.Key("a", "1"))!.Route);

        // ── When a limit can tell ───────────────────────────────────────

        [Theory]
        [InlineData(6, false)]  // Silent is 6 W itself
        [InlineData(7, true)]
        [InlineData(10, true)]
        [InlineData(12, true)]
        [InlineData(13, false)] // Performance looks like a limit that is followed
        [InlineData(15, false)]
        [InlineData(16, true)]  // Turbo, 20 W
        [InlineData(18, false)]
        [InlineData(20, false)]
        public void OnlyALimitWellUnderItsModeCanTell(int limit, bool tells) =>
            Assert.Equal(tells, WattsFollow.Tells(limit, Modes.Single(mode => mode.Name == PowerModeFor(limit)).Watts));

        /// <summary>PowerService.ModeFor's rule: the lowest mode whose watts cover the limit.</summary>
        private static string PowerModeFor(int limit) => Modes.First(mode => limit <= mode.Watts).Name;

        [Fact]
        public void PerformancesFifteenWattsOnATenWattLimitAreSeen()
        {
            Assert.True(Window(new LimitHold(), 15, limit: 10).Holding); // the old check never said it
            Assert.False(Window(new LimitHold { Over = WattsFollow.Margin }, 15, limit: 10).Holding);
            Assert.True(Window(new LimitHold { Over = WattsFollow.Margin }, 11.8, limit: 10).Holding);
        }

        private static LimitVerdict Window(LimitHold hold, double apu, int limit = 13)
        {
            for (int t = 0; t <= 30; t += 2)
                if (hold.Add(new DrawSample(Start.AddSeconds(t), limit, Start.AddMinutes(-1), true, apu, null)) is { } verdict) return verdict;
            throw new InvalidOperationException("no verdict in a full window");
        }

        // ── The closest mode ────────────────────────────────────────────

        [Fact]
        public void TheClosestModeIsUsed()
        {
            var follow = new WattsFollow(WattsRoute.ModesOnly);
            for (int watts = 5; watts <= 20; watts++)
            {
                var expected = watts <= 10 ? ("Silent", 6) : watts <= 17 ? ("Performance", 15) : ("Turbo", 20);
                Assert.Equal(expected, WattsFollow.RunsAs(watts, fanMode: null, Modes));
                // The plan and the fan mode come from these watts, by the rule every limit goes by.
                int plan = WattsFollow.PlanWatts(follow, watts, Modes);
                Assert.Equal(expected, (PowerModeFor(plan), plan));
            }
        }

        [Fact]
        public void AFanModeChosenByHandDecides()
        {
            Assert.Equal(("Silent", 6), WattsFollow.RunsAs(20, "Silent", Modes));
            Assert.Equal(("Turbo", 20), WattsFollow.RunsAs(7, "Turbo", Modes));
        }

        [Fact]
        public void DynamicStandsAtPerformance()
        {
            int stands = WattsFollow.WattsOf("Performance", Modes);
            Assert.Equal(15, stands);
            Assert.Equal(("Performance", 15), WattsFollow.RunsAs(stands, null, Modes));
            Assert.Equal(0, WattsFollow.WattsOf("Windows", Modes));
        }

        [Fact]
        public void EveryLimitsLogLineSaysTheRoute()
        {
            Assert.Equal("", WattsFollow.Suffix(WattsRoute.Plain, null));
            Assert.Contains("fan curve", WattsFollow.Suffix(WattsRoute.WithCurve, null));
            Assert.Contains("runs as Silent, about 6 W", WattsFollow.Suffix(WattsRoute.ModesOnly, ("Silent", 6)));
        }
    }
}
