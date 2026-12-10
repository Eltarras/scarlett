using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class OpenNowRulesTests
    {
        [Theory]
        [InlineData(true, OpenNowRules.StillActive, false)] // still running
        [InlineData(true, 0u, true)]                        // ended normally
        [InlineData(true, 1u, true)]                        // killed (Task Manager ends a process with code 1)
        [InlineData(true, 0xC0000005u, true)]               // crashed
        [InlineData(false, 0u, false)]                      // the code couldn't be read: running, as before
        public void AProcessHasEndedOnceItHasAnExitCode(bool codeRead, uint exitCode, bool ended) =>
            Assert.Equal(ended, OpenNowRules.Ended(codeRead, exitCode));

        [Theory]
        // Its window's process known: that one decides, whatever helper is left (a frozen crash handler).
        [InlineData(true, true, true, true)]
        [InlineData(true, true, false, true)]
        [InlineData(true, false, true, false)]
        [InlineData(true, false, false, false)]
        // Not known (an older entry, or no window when frozen): any of its processes, as before.
        [InlineData(false, false, true, true)]
        [InlineData(false, false, false, false)]
        public void ASuspendedGameIsThereWhileItsWindowsProcessIs(bool windowKnown, bool windowAlive, bool anyAlive, bool alive) =>
            Assert.Equal(alive, OpenNowRules.SuspendedAlive(windowKnown, windowAlive, anyAlive));

        [Fact]
        public void ARunningGameWithoutAWindowIsStartedRatherThanSwitchedTo()
        {
            Assert.True(OpenNowRules.SwitchTo(hasWindow: true));
            Assert.False(OpenNowRules.SwitchTo(hasWindow: false));
        }

        [Theory]
        [InlineData(true, false, true, nameof(CardPageReturn.BackToWindow))] // Settings closed, the game still there: back to it
        [InlineData(true, false, false, nameof(CardPageReturn.Home))]        // the game is gone: Home, as before
        [InlineData(false, false, true, nameof(CardPageReturn.Stay))]        // something else took the front meanwhile
        [InlineData(true, true, true, nameof(CardPageReturn.Stay))]          // a game page, a panel or a launch took over
        [InlineData(false, true, false, nameof(CardPageReturn.Stay))]
        // The expected outcome is passed by name: CardPageReturn is internal, and a public test method can't take it.
        public void APageOpenedFromQuickAccessGoesBackToTheGameWhenItCloses(bool inFront, bool somethingElseOpen, bool windowThere, string expected) =>
            Assert.Equal(expected, OpenNowRules.AfterCardPage(inFront, somethingElseOpen, windowThere).ToString());
    }
}
