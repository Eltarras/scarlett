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
    }
}
