using Scarlett.Services.Power;
using Xunit;

namespace Scarlett.Tests
{
    public class FrameLimitAvailabilityTests
    {
        [Theory]
        // Offered: the driver has a limit and Scarlett controls performance.
        [InlineData(true, true, "None", null)]
        // A living-room PC or an unknown handheld with AMD graphics: the limit exists, Scarlett doesn't keep it there.
        [InlineData(true, false, "NoPerformanceControl", "FrameLimitNeedsPerformanceControl")]
        // No AMD limit in the driver: that is the reason, with or without performance control.
        [InlineData(false, true, "NoDriverLimit", "FrameLimitNeedsAmdDriver")]
        [InlineData(false, false, "NoDriverLimit", "FrameLimitNeedsAmdDriver")]
        public void SaysWhyTheFrameRateLimitIsMissing(bool driver, bool performanceControl, string block, string? key)
        {
            var why = FrameLimitAvailability.Why(driver, performanceControl);
            Assert.Equal(block, why.ToString());
            Assert.Equal(key, FrameLimitAvailability.ReasonKey(why));
        }

        [Fact]
        public void WithoutADriverLimitTheLineNamesTheLimitersSwitchWhenOnlyThatIsOff()
        {
            var why = FrameLimitAvailability.Why(driverHasLimit: false, performanceControl: true, ownLimiterOff: true);
            Assert.Equal(FrameLimitBlock.OwnLimiterOff, why);
            Assert.Equal("FrameLimitNeedsOwnLimiter", FrameLimitAvailability.ReasonKey(why));
            // With the driver's limit the limiter's switch is no reason: the driver still limits.
            Assert.Equal(FrameLimitBlock.None, FrameLimitAvailability.Why(true, true, ownLimiterOff: true));
        }

        // ── Scarlett's own limiter where the driver has no limit (NVIDIA) ──

        [Theory]
        // Experimental channel: NVIDIA's, AMD's (a driver without the setting) and unknown graphics; not Intel's.
        [InlineData(true, 0x10DEu, true)]
        [InlineData(true, 0x1002u, true)]
        [InlineData(true, null, true)]
        [InlineData(true, 0x8086u, false)]
        // Stable: nowhere.
        [InlineData(false, 0x10DEu, false)]
        [InlineData(false, null, false)]
        [InlineData(false, 0x8086u, false)]
        public void TheLimiterAloneIsOfferedOnExperimentalAndNotWithIntelGraphics(bool experimental, uint? vendor, bool offered)
        {
            Assert.Equal(offered, FrameLimitSource.OfferedWithoutDriver(experimental, vendor));
        }

        [Theory]
        // No driver limit, offered (Experimental channel), switched on, library in the build: the limiter holds the limit.
        [InlineData(false, true, true, true, true)]
        // The driver has a limit: as in 0.2.8, the limiter works beside it, never alone.
        [InlineData(true, true, true, true, false)]
        // Stable: not offered without the driver's limit.
        [InlineData(false, false, true, true, false)]
        // Switched off, or a build without the library: nothing could hold the limit.
        [InlineData(false, true, false, true, false)]
        [InlineData(false, true, true, false, false)]
        public void TheLimiterHoldsTheLimitAloneOnlyWithoutADriverLimit(bool driver, bool offered, bool on, bool inBuild, bool alone)
        {
            Assert.Equal(alone, FrameLimitSource.OwnAlone(driver, offered, on, inBuild));
        }

        [Theory]
        // Only the switch is in the way.
        [InlineData(false, true, false, true, true)]
        // On already: nothing to turn on.
        [InlineData(false, true, true, true, false)]
        // The switch wouldn't help: the driver has the limit, Stable, or no library in this build.
        [InlineData(true, true, false, true, false)]
        [InlineData(false, false, false, true, false)]
        [InlineData(false, true, false, false, false)]
        public void SaysWhenOnlyTheSwitchKeepsTheLimitAway(bool driver, bool offered, bool on, bool inBuild, bool onlySwitch)
        {
            Assert.Equal(onlySwitch, FrameLimitSource.OnlySwitchedOff(driver, offered, on, inBuild));
        }

        [Theory]
        [InlineData(true, false, true)]   // beside the driver's limit, as before
        [InlineData(true, true, true)]
        [InlineData(false, true, true)]   // without it, where the limiter is offered alone
        [InlineData(false, false, false)] // Stable without a driver limit: nothing to switch
        public void SettingsShowsTheLimitersSwitchWhereItCanAct(bool driver, bool offered, bool shown)
        {
            Assert.Equal(shown, FrameLimitSource.SwitchShown(driver, offered));
        }

        [Fact]
        public void LimitsChosenWithTheLimiterAloneAreHeldBackOnStable()
        {
            Assert.True(FrameLimitSource.HeldBack(chosenWithoutDriver: true, offeredWithoutDriver: false, driverHasLimit: false));
            // Offered again (back on Experimental), they come back; limits chosen with the driver's are never held.
            Assert.False(FrameLimitSource.HeldBack(true, true, false));
            Assert.False(FrameLimitSource.HeldBack(false, false, false));
            Assert.False(FrameLimitSource.HeldBack(false, true, false));
            // The driver has a limit after all (it read as missing when the limit was chosen): the menus show it, nothing is held.
            Assert.False(FrameLimitSource.HeldBack(true, false, driverHasLimit: true));
        }

        [Theory]
        [InlineData(60, true, 60)]
        [InlineData(0, false, 0)]
        [InlineData(-1, false, 0)]
        public void AloneTheMenusShowThePlayersOwnChoice(int target, bool on, int fps)
        {
            Assert.Equal((on, fps), FrameLimitSource.ShownAlone(target));
        }
    }
}
