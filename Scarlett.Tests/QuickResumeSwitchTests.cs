using Scarlett.Models;
using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class QuickResumeSwitchTests
    {
        private static readonly Game Running = new() { Key = "steam:1", Name = "Running" };
        private static readonly Game Next = new() { Key = "steam:2", Name = "Next" };

        [Fact]
        public void TheGameRunningBehindScarlettIsSuspendedBeforeAnotherComesUp()
        {
            Assert.Same(Running, QuickResumeSwitch.ToSuspend(true, Running, Next));
        }

        [Fact]
        public void NothingIsSuspendedWithTheSettingOff()
        {
            Assert.Null(QuickResumeSwitch.ToSuspend(false, Running, Next));
        }

        [Fact]
        public void NothingIsSuspendedWhenNothingRuns()
        {
            Assert.Null(QuickResumeSwitch.ToSuspend(true, null, Next));
        }

        [Fact]
        public void TheGameComingUpIsNotSuspended()
        {
            Assert.Null(QuickResumeSwitch.ToSuspend(true, Next, new Game { Key = Next.Key }));
        }

        [Fact]
        public void AnAppIsLeftRunning()
        {
            Assert.Null(QuickResumeSwitch.ToSuspend(true, new Game { Key = "manual:app", IsApp = true }, Next));
        }

        [Fact]
        public void TheLogSaysWhyNothingWasSuspended()
        {
            Assert.Contains("is off", QuickResumeSwitch.WhyNot(false, Running, Next));
            // The setting comes first: off, what runs doesn't matter.
            Assert.Contains("is off", QuickResumeSwitch.WhyNot(false, null, Next));
            Assert.Contains("no game", QuickResumeSwitch.WhyNot(true, null, Next));
            Assert.Contains("Notepad", QuickResumeSwitch.WhyNot(true, new Game { Key = "manual:app", Name = "Notepad", IsApp = true }, Next));
        }

        [Fact]
        public void TheLogSaysNothingWhenAGameIsSuspendedOrItIsTheSameGame()
        {
            Assert.Null(QuickResumeSwitch.WhyNot(true, Running, Next));
            Assert.Null(QuickResumeSwitch.WhyNot(true, Next, new Game { Key = Next.Key }));
        }
    }
}
