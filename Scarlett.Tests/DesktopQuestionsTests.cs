using Scarlett.Services;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>What the questions before Switch to desktop mode and Close Scarlett say (DesktopQuestions).</summary>
    public class DesktopQuestionsTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SwitchingAlwaysSaysWhereToCloseScarlett(bool overGame) =>
            Assert.Equal("DesktopModeWhereToClose", DesktopQuestions.Switch(overGame).Last());

        [Fact]
        public void SwitchingSaysTheGameKeepsRunningOnlyOverOne()
        {
            Assert.Equal("DesktopModeKeepsGameRunning0", DesktopQuestions.Switch(overGame: true)[0]);
            Assert.DoesNotContain("DesktopModeKeepsGameRunning0", DesktopQuestions.Switch(overGame: false));
        }

        [Fact]
        public void ClosingMentionsSuspendedGamesOnlyWhenThereAreAny()
        {
            Assert.Equal(["CloseScarlettDescription"], DesktopQuestions.Close(suspendedGames: false));
            Assert.Equal(["CloseScarlettDescription", "CloseScarlettSuspendedGames"], DesktopQuestions.Close(suspendedGames: true));
        }

        [Fact]
        public void ClosingSaysBothWhenGamesAreSuspendedAndArmouryCrateStaysOff()
        {
            Assert.Equal(["CloseScarlettDescription", "ArmouryCrateStaysOffWhenClosed"], DesktopQuestions.Close(suspendedGames: false, appStaysOff: true));
            Assert.Equal(["CloseScarlettDescription", "CloseScarlettSuspendedGames", "ArmouryCrateStaysOffWhenClosed"],
                DesktopQuestions.Close(suspendedGames: true, appStaysOff: true));
        }
    }
}
