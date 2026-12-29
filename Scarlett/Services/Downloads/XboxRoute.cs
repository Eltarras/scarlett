using System;

namespace Scarlett.Services.Downloads
{
    /// <summary>
    /// Which way an Xbox game is installed: Scarlett asking Windows itself (<see cref="XboxInstaller"/>), or Microsoft's own
    /// Store tool (<see cref="StoreToolInstaller"/>). Free of WinUI and the Store so it can be tested on its own.
    /// </summary>
    internal static class XboxRoute
    {
        /// <summary>
        /// Windows won't let Scarlett use its install service at all: access denied, or the service's class isn't there or
        /// doesn't answer to it. Not a full disk, a lost connection or a game this account may not install: the tool asks
        /// the same service, so it would only fail again.
        /// </summary>
        public static bool RefusesScarlett(Exception? ex)
        {
            for (; ex != null; ex = ex.InnerException)
                if (ex.HResult is unchecked((int)0x80070005) // E_ACCESSDENIED
                    or unchecked((int)0x80040154)            // REGDB_E_CLASSNOTREG
                    or unchecked((int)0x80040111)            // CLASS_E_CLASSNOTAVAILABLE
                    or unchecked((int)0x80004002)            // E_NOINTERFACE
                    or unchecked((int)0x80004001)) return true; // E_NOTIMPL
            return false;
        }

        /// <summary>
        /// The tool takes over an install by itself: only on Experimental, with the tool there, when Windows refuses Scarlett,
        /// and only while nothing of it is in Windows' queue. After that a second install could start beside the first.
        /// </summary>
        public static bool TakesOver(Exception refusal, bool offered, bool toolInstalled, bool begun) =>
            offered && toolInstalled && !begun && RefusesScarlett(refusal);

        /// <summary>
        /// Nothing has happened for too long: the install still waits in Windows' queue, or downloads without a byte having
        /// come. One paused in the Store or the Xbox app may take as long as it likes, and so may one that is under way.
        /// </summary>
        public static bool Stuck(StoreToolStage stage, long bytesDone, double percent, TimeSpan unchanged, TimeSpan limit) =>
            unchanged > limit && percent <= 0 && bytesDone <= 0
            && stage is (StoreToolStage.Starting or StoreToolStage.License or StoreToolStage.Downloading);
    }
}
