using System;
using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>How many steps Quicker trackpad sends for one of Windows' own (TrackpadStartSpeed).</summary>
    public sealed class TrackpadStartSpeedTests
    {
        [Fact]
        public void WindowsOwnSpeedsNeedNoFactor() => Assert.Equal(1, TrackpadStartSpeed.Factor(touchpad: 10, mouse: 10, enhanced: true));

        [Fact]
        public void ASpeedThatWasNotMeasuredSendsNothing()
        {
            Assert.Null(TrackpadStartSpeed.Factor(touchpad: 0, mouse: 10, enhanced: true));
            Assert.Null(TrackpadStartSpeed.Factor(touchpad: 10, mouse: 0, enhanced: true));
            Assert.Null(TrackpadStartSpeed.Factor(touchpad: 21, mouse: 21, enhanced: false));
        }

        [Fact]
        public void TheFactorChangesHowFarTheSameFingerGoes()
        {
            var rules = new TrackpadStartRules { Speed = 2 };
            int sent = 0;
            for (int i = 0; i <= 10; i++) sent += rules.Report([new PadFinger(1, true, true, 2 + i, 14)], 1000 + 4 * i, false).X;
            sent += rules.Report([], 1044, false).X;
            Assert.InRange(sent, 265, 267); // 10 mm at 26.66 steps
        }
    }
}
