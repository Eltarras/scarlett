namespace Scarlett.Services.Downloads
{
    /// <summary>What a download's first button does.</summary>
    internal enum DownloadAction { None, SignIn, Start, Resume, Retry, Pause }

    /// <summary>
    /// The first button of a line in the downloads, in full screen and in the window. No WinUI and no stores, so it can be
    /// tested on its own.
    /// </summary>
    internal static class DownloadActions
    {
        /// <param name="inLine">It waits its turn in the queue (<see cref="DownloadQueue.Waiting"/>).</param>
        /// <param name="canPause">Its store lets Scarlett pause it (Steam doesn't, nor does the Store's tool).</param>
        /// <param name="needsSignIn">It would start now if the player signed in to Steam in Scarlett.</param>
        public static DownloadAction Main(DownloadState state, bool inLine, bool canPause, bool needsSignIn) =>
            needsSignIn ? DownloadAction.SignIn
            : inLine ? DownloadAction.Start
            : state == DownloadState.Paused ? DownloadAction.Resume
            : state == DownloadState.Failed ? DownloadAction.Retry
            : canPause ? DownloadAction.Pause
            : DownloadAction.None;

        /// <summary>The button's words, as a resource key. A sign-in has its own (DownloadJob.SteamSignInLabel).</summary>
        public static string Label(DownloadAction action) => action switch
        {
            DownloadAction.SignIn => "SignIn",
            DownloadAction.Start => "DownloadNow",
            DownloadAction.Resume => "Resume",
            DownloadAction.Retry => "Retry",
            _ => "Pause",
        };
    }
}
