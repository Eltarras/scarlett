using Scarlett.Services.Downloads;
using Xunit;

namespace Scarlett.Tests
{
    public class DownloadActionsTests
    {
        private static string Label(DownloadState state, bool inLine = false, bool canPause = true) =>
            DownloadActions.Label(DownloadActions.Main(state, inLine, canPause, needsSignIn: false));

        [Fact]
        public void TheFirstButtonFollowsTheState()
        {
            Assert.Equal("Pause", Label(DownloadState.Downloading));
            Assert.Equal("Resume", Label(DownloadState.Paused));
            Assert.Equal("Retry", Label(DownloadState.Failed));
            Assert.Equal("DownloadNow", Label(DownloadState.Queued, inLine: true));
        }

        [Fact]
        public void SteamsDownloadsHaveNoneWhileTheyRunButCanBeRetriedAndStarted()
        {
            Assert.Equal(DownloadAction.None, DownloadActions.Main(DownloadState.Downloading, inLine: false, canPause: false, needsSignIn: false));
            Assert.Equal("Retry", Label(DownloadState.Failed, canPause: false));
            Assert.Equal("DownloadNow", Label(DownloadState.Queued, inLine: true, canPause: false));
        }

        [Fact]
        public void SigningInComesBeforeAnythingElse() =>
            Assert.Equal(DownloadAction.SignIn, DownloadActions.Main(DownloadState.WaitingForGame, inLine: true, canPause: true, needsSignIn: true));
    }
}
