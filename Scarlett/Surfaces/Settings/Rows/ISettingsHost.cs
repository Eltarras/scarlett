namespace Scarlett.Surfaces
{
    /// <summary>
    /// What Settings' rows still reach in the shell, beyond what every screen has (<see cref="IShellHost"/>): panels and
    /// actions that are still ShellPage's own. It shrinks as those panels move out of ShellPage.
    /// </summary>
    internal interface ISettingsHost
    {
        /// <summary>Fill the in-game menu's Performance tab again, after a setup changed what it offers.</summary>
        void RefreshGameMenuPerformance();

        /// <summary>The Game Pass and Store lists load again: at once on the tab showing, the other when it is next shown.</summary>
        void RefreshStoreLists();

        /// <summary>Check for an update now, or install the one found, with the toasts saying how it goes.</summary>
        void CheckForUpdate();

        /// <summary>Ask whether to restart or shut down to finish Windows' updates (Settings → Updates and about → Windows updates).</summary>
        void AskToFinishWindowsUpdates();

        /// <summary>Repair Scarlett: once confirmed, download the latest verified installer and run it.</summary>
        void RepairScarlett();

        /// <summary>Start the welcome tour again: the panels close and it starts on Home.</summary>
        void RestartWelcomeTour();
    }
}
