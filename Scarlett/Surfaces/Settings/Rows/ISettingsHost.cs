using Scarlett.Models;
using System;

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

        /// <summary>Hand the device to Scarlett (null) or to a control app, with the switch's prompts and progress window.</summary>
        void SwitchControl(string? target);

        /// <summary>A control switch is running or its window is up: Settings is built again when it ends.</summary>
        bool ControlSwitchRunning { get; }

        /// <summary>The Game Pass and Store lists load again: at once on the tab showing, the other when it is next shown.</summary>
        void RefreshStoreLists();

        /// <summary>Uninstall a game once it was confirmed, with the toasts saying how it goes; Settings is built again after.</summary>
        void UninstallGame(Game game);

        /// <summary>An Epic account is signed in, as last checked (when Settings opened, or by a sign-in).</summary>
        bool EpicSignedIn { get; }

        /// <summary>A page for entering text, saved with <paramref name="save"/> (null when left empty).</summary>
        /// <param name="multiline">A box for a paragraph or more: Enter starts a new line.</param>
        void EditText(string title, string hint, string? current, Action<string?> save, bool multiline = false);

        /// <summary>The Epic Games sign-in.</summary>
        void OpenEpicSignIn();

        /// <summary>Linking a Steam account.</summary>
        void OpenSteamSignIn();

        /// <summary>The Xbox sign-in, with a code entered on another device.</summary>
        void OpenXboxSignIn();

        /// <summary>Store setup: each store's app to sign in to or install, and a library refresh.</summary>
        void OpenStoreSetup();

        /// <summary>Check for an update now, or install the one found, with the toasts saying how it goes.</summary>
        void CheckForUpdate();

        /// <summary>Repair Scarlett: once confirmed, download the latest verified installer and run it.</summary>
        void RepairScarlett();

        /// <summary>Start the welcome tour again: the panels close and it starts on Home.</summary>
        void RestartWelcomeTour();

        /// <summary>The recent log page, latest entries first, with a way to copy it.</summary>
        void OpenDiagnosticLog();
    }
}
