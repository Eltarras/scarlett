using Scarlett.Services.FrameLimiter;
using Scarlett.Services.Power;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The frame rate limit at its edges: the steps offered, when "Not limiting this game" is said, and which games' processes are never opened for it.</summary>
    public sealed class FrameLimitEdgesTests
    {
        [Fact]
        public void TheDriversHighestAndLowestRatesAreOffered() =>
            Assert.Equal(new[] { 0, 30, 40, 45, 60, 120 }, FrameRateLimits.Steps(30, 120, 120, 0));

        [Theory]
        // A limiter lets a frame or two more through; "not limiting" is for a game that runs past it.
        [InlineData(30, 31, false)]
        [InlineData(30, 32, true)]
        [InlineData(40, 41, false)]
        [InlineData(40, 43, true)]
        [InlineData(60, 62, false)]
        [InlineData(60, 64, true)]
        public void AFrameOrTwoOverTheLimitIsStillLimited(int limit, int fps, bool notLimiting)
        {
            var watch = new FrameLimitWatch();
            for (int t = 0; t <= 60; t++) watch.Look(t, limit, fps);
            Assert.Equal(notLimiting, watch.NotLimiting);
        }

        /// <summary>A game in front with a 40 FPS limit whose process hasn't been opened yet: everything else says go on.</summary>
        private static LimiterFacts NotOpenedYet() => new()
        {
            SwitchOn = true, Limit = 40, GameInFront = true, Pid = 4242, LibraryInBuild = true, Api = PresentApi.Dxgi,
        };

        [Fact]
        public void AGameWithAntiCheatIsNeverOpened()
        {
            // Opening a protected game's process is itself what an anti-cheat looks for: the refusal comes first.
            Assert.Equal(new LimiterChoice(LimiterAction.Open), LimiterDecision.Decide(NotOpenedYet()));
            Assert.Equal(new LimiterChoice(LimiterAction.Refuse, LimiterReason.AntiCheat),
                LimiterDecision.Decide(NotOpenedYet() with { AntiCheat = new AntiCheatVerdict(true, "BattlEye", AntiCheatFact.Files) }));
            Assert.Equal(new LimiterChoice(LimiterAction.Refuse, LimiterReason.Unchecked),
                LimiterDecision.Decide(NotOpenedYet() with { AntiCheat = new AntiCheatVerdict(true, null, AntiCheatFact.FolderUnknown) }));
        }

        [Fact]
        public void NoGameIsOpenedWhenTheLimiterCouldNotLoadAnyway()
        {
            Assert.Equal(new LimiterChoice(LimiterAction.Nothing, LimiterReason.LimitOff), LimiterDecision.Decide(NotOpenedYet() with { Limit = 0 }));
            Assert.Equal(new LimiterChoice(LimiterAction.Refuse, LimiterReason.SmartAppControl),
                LimiterDecision.Decide(NotOpenedYet() with { SmartAppControlOn = true }));
            // One load into this process failed: opening it again every look would do no better.
            Assert.Equal(new LimiterChoice(LimiterAction.Refuse, LimiterReason.LoadFailed),
                LimiterDecision.Decide(NotOpenedYet() with { FailedBefore = LimiterReason.LoadFailed }));
        }
    }
}
