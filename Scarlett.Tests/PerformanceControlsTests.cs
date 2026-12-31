using Scarlett.Services;
using Scarlett.Services.Power;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// The choices behind CPU boost, fan mode and the frame rate limit. The writes themselves need an Ally and its
    /// drivers; these check what gets written, and when.
    /// </summary>
    public sealed class PerformanceControlsTests
    {
        [Theory]
        [InlineData(null, "auto")]
        [InlineData("", "auto")]
        [InlineData("custom", "auto")] // the player's fan curve, where it isn't offered: Automatic
        [InlineData("silent", "silent")]
        [InlineData("turbo", "turbo")]
        public void UnknownFanChoicesAreAutomatic(string? saved, string expected) =>
            Assert.Equal(expected, FanProfiles.Normalize(saved));

        [Theory]
        [InlineData("silent", 2)]
        [InlineData("performance", 0)]
        [InlineData("turbo", 1)]
        public void FanChoicesUseTheFirmwaresModeValues(string choice, int policy) =>
            Assert.Equal(policy, FanProfiles.PolicyFor(choice));

        [Fact]
        public void AutomaticHoldsNoProfile()
        {
            Assert.Null(FanProfiles.PolicyFor(FanProfiles.Automatic));
            Assert.Null(FanProfiles.PolicyFor(null));
            Assert.Null(FanProfiles.PolicyForMode("Manual"));
        }

        [Theory]
        [InlineData("Silent", 2)]
        [InlineData("Performance", 0)]
        [InlineData("Turbo", 1)]
        public void AutomaticWritesTheLimitsModeWithTheFirstLimit(string limitMode, int policy)
        {
            // After Windows starts, nothing else sets the mode: left alone, the fans kept the one the firmware started in.
            Assert.Equal(policy, FanProfiles.ToWrite(FanProfiles.Automatic, limitMode, written: null));
            Assert.Equal(policy, FanProfiles.ToWrite(null, limitMode, written: null));
        }

        [Fact]
        public void TheOwnCurveIsAChoiceOnlyWhereItIsOffered()
        {
            Assert.Equal("custom", FanProfiles.Normalize("custom", curve: true));
            Assert.Equal("auto", FanProfiles.Normalize("later", curve: true));
            Assert.Equal(new[] { "auto", "silent", "performance", "turbo" }, System.Linq.Enumerable.Select(FanProfiles.For(false), c => c.Id));
            Assert.Equal(new[] { "auto", "silent", "performance", "turbo", "custom" }, System.Linq.Enumerable.Select(FanProfiles.For(true), c => c.Id));
            // It holds no mode of its own: the limit's, which could cap the power otherwise.
            Assert.Equal(1, FanProfiles.ToWrite("custom", "Turbo", written: 2));
            Assert.Null(FanProfiles.ToWrite("custom", "Turbo", written: 1));
        }

        [Fact]
        public void AutomaticFollowsTheLimitFromModeToMode()
        {
            // Home at a low limit, a game at Turbo, then Home again: one write at each change of mode, none in between.
            int? written = null;
            var writes = new System.Collections.Generic.List<int>();
            foreach (var mode in new[] { "Silent", "Silent", "Turbo", "Turbo", "Performance", "Silent" })
                if (FanProfiles.ToWrite(FanProfiles.Automatic, mode, written) is int policy)
                    writes.Add((written = policy).Value);
            Assert.Equal(new[] { 2, 1, 0, 2 }, writes);
        }

        [Fact]
        public void AChosenProfileIsWrittenOnce()
        {
            Assert.Equal(2, FanProfiles.ToWrite("silent", "Turbo", written: null));
            Assert.Null(FanProfiles.ToWrite("silent", "Turbo", written: 2));
            Assert.Equal(1, FanProfiles.ToWrite("turbo", "Silent", written: 2));
        }

        [Fact]
        public void BackToAutomaticFollowsTheLimitsModeAgain()
        {
            Assert.Equal(1, FanProfiles.ToWrite(FanProfiles.Automatic, "Turbo", written: 2));
            Assert.Equal(0, FanProfiles.ToWrite(FanProfiles.Automatic, "Performance", written: 1));
        }

        [Fact]
        public void AChosenProfileIsWrittenAgainAfterAHandBackOrAWake()
        {
            Assert.Equal(2, FanProfiles.ToWrite("silent", "Turbo", written: 2, stale: true));
            Assert.Equal(1, FanProfiles.ToWrite("turbo", "Silent", written: 2, stale: true));
        }

        [Fact]
        public void AutomaticIsWrittenAgainAfterAHandBackOrAWake()
        {
            // Silent was written, power was handed back (nothing may have reset it), then Automatic was picked.
            Assert.Equal(1, FanProfiles.ToWrite(FanProfiles.Automatic, "Turbo", written: 2, stale: true));
            // The same mode as before, but the firmware may have dropped it.
            Assert.Equal(1, FanProfiles.ToWrite(FanProfiles.Automatic, "Turbo", written: 1, stale: true));
            Assert.Null(FanProfiles.ToWrite(FanProfiles.Automatic, "Turbo", written: 1));
        }

        [Fact]
        public void EveryFanChoiceHasALabel()
        {
            foreach (var choice in FanProfiles.Choices)
            {
                Assert.False(string.IsNullOrEmpty(choice.Key));
                Assert.Equal(choice.Key, FanProfiles.KeyFor(choice.Id));
            }
            Assert.Equal(FanProfiles.Automatic, FanProfiles.Choices[0].Id); // the default comes first
        }

        [Fact]
        public void FrameRateStepsAreOffThenTheUsualCapsAndTheRefreshRate() =>
            Assert.Equal(new[] { 0, 30, 40, 45, 60, 120 }, FrameRateLimits.Steps(30, 300, 120, 0));

        [Fact]
        public void FrameRateStepsStayInsideTheDriversRange() =>
            Assert.Equal(new[] { 0, 40, 45, 60 }, FrameRateLimits.Steps(40, 100, 120, 0));

        [Fact]
        public void ARefreshRateAmongTheCapsIsListedOnce() =>
            Assert.Equal(new[] { 0, 30, 40, 45, 60 }, FrameRateLimits.Steps(30, 300, 60, 60));

        [Fact]
        public void ALimitSetElsewhereStaysAStep() =>
            Assert.Equal(new[] { 0, 30, 40, 45, 50, 60, 144 }, FrameRateLimits.Steps(30, 300, 144, 50));

        [Fact]
        public void NoRangeKeepsEveryStep() =>
            Assert.Equal(new[] { 0, 30, 40, 45, 60 }, FrameRateLimits.Steps(0, 0, 0, 0));

        [Fact]
        public void With_VRR_the_limit_has_more_steps_and_ends_a_little_below_the_screens_rate()
        {
            Assert.Equal(new[] { 0, 30, 40, 45, 50, 60, 70, 80, 90, 100, 120, 141 }, FrameRateLimits.Steps(30, 300, 144, 0, VrrRules.Ceiling(144, 144)));
            Assert.Equal(new[] { 0, 30, 40, 45, 50, 60, 70, 80, 90, 100, 117 }, FrameRateLimits.Steps(30, 300, 120, 0, VrrRules.Ceiling(120, 0)));
            // A monitor whose VRR ends below its highest rate, and a limit set elsewhere.
            Assert.Equal(new[] { 0, 30, 40, 45, 50, 60, 70, 80, 90, 97, 120 }, FrameRateLimits.Steps(30, 300, 120, 120, VrrRules.Ceiling(120, 100)));
        }

        [Fact]
        public void With_VRR_a_limit_at_its_top_doesnt_start_Dynamic_there()
        {
            int top = VrrRules.Ceiling(144, 144);
            Assert.Equal(141, DynamicTarget.Highest(0, top));
            Assert.Equal(60, DynamicTarget.Effective(0, 0, top));
            Assert.Equal(60, DynamicTarget.Effective(0, 141, top));
            Assert.Equal(141, DynamicTarget.Effective(144, 0, top)); // saved while the screen had a fixed 144 Hz
        }

        [Fact]
        public void NothingIsWrittenUntilALimitIsChosenInScarlett()
        {
            Assert.Null(FrameRateLimits.Target(null, null));
            Assert.Null(FrameRateLimits.Target(40, null)); // a game's limit is never kept without a default beside it
        }

        [Fact]
        public void AGameWithItsOwnLimitGetsItAndEveryOtherGetsTheDefault()
        {
            Assert.Equal(40, FrameRateLimits.Target(40, 60));
            Assert.Equal(60, FrameRateLimits.Target(null, 60));
        }

        [Fact]
        public void AGamesLimitMayBeOffWhileTheDefaultIsNot()
        {
            Assert.Equal(0, FrameRateLimits.Target(0, 60));
            Assert.Equal(60, FrameRateLimits.Target(60, 0));
            Assert.Equal(0, FrameRateLimits.Target(null, 0));
        }

        [Fact]
        public void TheFirstLimitForAGameKeepsWhatTheDriverHadAsTheDefault()
        {
            Assert.Equal(60, FrameRateLimits.DefaultAfter(null, 60, 30, forGame: true));
            Assert.Equal(0, FrameRateLimits.DefaultAfter(null, 0, 30, forGame: true));
        }

        [Fact]
        public void ALimitForAGameLeavesTheDefaultAlone() =>
            Assert.Equal(45, FrameRateLimits.DefaultAfter(45, 30, 30, forGame: true));

        [Fact]
        public void ALimitChosenAsTheDefaultReplacesIt()
        {
            Assert.Equal(30, FrameRateLimits.DefaultAfter(45, 60, 30, forGame: false));
            Assert.Equal(0, FrameRateLimits.DefaultAfter(null, 60, 0, forGame: false));
        }

        [Fact]
        public void BoostValuesRoundTrip()
        {
            Assert.Equal("2,3", BoostIndex.Encode(2, 3));
            var decoded = BoostIndex.Decode("2,3");
            Assert.NotNull(decoded);
            Assert.Equal(2u, decoded!.Value.Ac);
            Assert.Equal(3u, decoded.Value.Dc);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("2")]
        [InlineData("a,b")]
        [InlineData("1,2,3")]
        public void UnreadableBoostValuesAreIgnored(string? text) => Assert.Null(BoostIndex.Decode(text));

        [Fact]
        public void TurningBoostOnPutsBackThePlansOwnValues() =>
            Assert.Equal(((uint)1, (uint)4), BoostIndex.Restored((1, 4)));

        [Fact]
        public void TurningBoostOnNeverPutsBackOff()
        {
            Assert.Equal(((uint)2, (uint)1), BoostIndex.Restored((0, 1)));
            Assert.Equal(((uint)2, (uint)2), BoostIndex.Restored(null));
        }

        [Fact]
        public void OnlyDisabledStopsBoost()
        {
            Assert.False(BoostIndex.IsOn(0));
            for (uint value = 1; value <= 6; value++) Assert.True(BoostIndex.IsOn(value));
        }

        // ── After an earlier build's cap ────────────────────────────────

        [Fact]
        public void AfterAnEarlierBuildsCapTheDriverGetsWhatItWouldHaveHad()
        {
            // Nothing chosen in Scarlett: exactly what the driver had, off with its old rate included (the Go 2 that
            // ran the build with the cap: off, 60).
            Assert.Equal(new FrameRateLimits.Before(false, 60), FrameRateLimits.AfterCap(null, new FrameRateLimits.Before(false, 60)));
            Assert.Equal(new FrameRateLimits.Before(true, 40), FrameRateLimits.AfterCap(null, new FrameRateLimits.Before(true, 40)));
            // Chosen in Scarlett: that, as it is now.
            Assert.Equal(new FrameRateLimits.Before(true, 45), FrameRateLimits.AfterCap(45, new FrameRateLimits.Before(true, 60)));
            Assert.Equal(new FrameRateLimits.Before(false, 60), FrameRateLimits.AfterCap(0, new FrameRateLimits.Before(true, 60)));
        }

        [Fact]
        public void AnEarlierBuildsCapIsWrittenOverOnlyWhileTheDriverStillHasIt()
        {
            var before = new FrameRateLimits.Before(false, 60);
            int[] caps = { 30, 0 }; // a target of 30, and one never chosen (60)
            // The cap is still there: write the player's limit (off, with its old rate).
            Assert.Equal((FrameRateLimits.OldCap.Write, before), FrameRateLimits.AfterOldCap(true, true, 30, null, before, caps));
            // Read again after a write the driver turned down: still to write, so the saved value is kept.
            Assert.Equal(FrameRateLimits.OldCap.Write, FrameRateLimits.AfterOldCap(true, true, 30, null, before, caps).What);
            // The driver can't be read: wait, keep the saved value.
            Assert.Equal(FrameRateLimits.OldCap.Wait, FrameRateLimits.AfterOldCap(false, false, 0, null, before, caps).What);
            // The driver has the player's limit (off; whatever rate it keeps): done.
            Assert.Equal(FrameRateLimits.OldCap.Back, FrameRateLimits.AfterOldCap(true, false, 30, null, before, caps).What);
            // The player set another limit in AMD's software since: not the cap, left alone.
            Assert.Equal(FrameRateLimits.OldCap.Changed, FrameRateLimits.AfterOldCap(true, true, 45, null, before, caps).What);
            // A target never chosen was 60.
            Assert.Equal(FrameRateLimits.OldCap.Write, FrameRateLimits.AfterOldCap(true, true, 60, null, new FrameRateLimits.Before(true, 40), caps).What);
            // A limit chosen in Scarlett is what goes back, and counts as back once the driver has it.
            Assert.Equal((FrameRateLimits.OldCap.Write, new FrameRateLimits.Before(true, 45)), FrameRateLimits.AfterOldCap(true, true, 30, 45, before, caps));
            Assert.Equal(FrameRateLimits.OldCap.Back, FrameRateLimits.AfterOldCap(true, true, 45, 45, before, caps).What);
        }
    }
}
