using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>Which releases Scarlett updates to (Settings → Updates and about → Update channel).</summary>
    public enum UpdateChannel
    {
        /// <summary>The default: releases whose features have been tried. Only GitHub's latest full release.</summary>
        Stable,
        /// <summary>New features early, which may break: pre-releases as well as full releases, the newest of them.</summary>
        Experimental,
    }

    /// <summary>
    /// Features that are only on in the Experimental update channel. On Stable each one is hidden and does nothing, but
    /// its saved settings are kept, so it comes back as it was when it graduates (its entry leaves this list) or the
    /// player switches channel. Anything that shipped in 0.2.7 or earlier is never on this list.
    /// Each feature is checked where it starts: the row, tile, menu item or button that would show or use it.
    /// </summary>
    public enum ExperimentalFeature
    {
        /// <summary>A Steam game's own Steam account (its Options, the switch at Play) and Settings → Library → Steam signs in as.</summary>
        SteamAccountPerGame,
        /// <summary>Quick access's Discord tiles and Settings → In game → Discord keys.</summary>
        DiscordTiles,
        /// <summary>The running game on the player's Discord profile: Settings → In game → Show what you play on Discord, and its question.</summary>
        DiscordPresence,
        /// <summary>Living-room PC: the controller's Xbox button opens Quick access when it replaces Game Bar.</summary>
        PcXboxButtonQuickAccess,
        /// <summary>
        /// Xbox Allys: setting up HidHide from Scarlett to keep the Xbox button from Windows (Settings → In game → Use the
        /// Xbox button for Scarlett, its update screen page, the prompts and the installer). Off, a set-up already made
        /// stays as it is: nothing is offered, removed or uninstalled.
        /// </summary>
        XboxButtonSetup,
        /// <summary>Settings → In game → Rest while playing. Off, Scarlett never rests behind a game, whatever was chosen.</summary>
        RestWhilePlaying,
        /// <summary>
        /// Legion Go 2: Settings → Updates and about → Drivers → Repair the graphics driver. Off, none can be started; one
        /// already under way is still seen to its end. Driver updates are on both channels.
        /// </summary>
        GraphicsDriverRepair,
        /// <summary>
        /// Controls per game: Mouse controls with their layouts and the offer on the loading screen.
        /// Off, a game's options have the Desktop controls switch instead, as in 0.2.8, and only that counts.
        /// </summary>
        MouseControls,
        /// <summary>
        /// Steam messages on the Friends page: Settings → Accounts → Steam chat, the page that offers it beside a Steam
        /// friend, and its connection. Off, Steam friends stay in the list.
        /// </summary>
        SteamChat,
        /// <summary>
        /// Epic messages on the Friends page: Settings → Accounts → Epic chat, the page that offers it beside an Epic
        /// friend, its connection and its signing key. Off, the key is deleted from this device; Epic friends stay in the list.
        /// </summary>
        EpicChat,
        /// <summary>
        /// Legion Go 2: Settings → Controller → Enhanced trackpad, the start of a stroke that Windows leaves out
        /// (TrackpadStart), added on Scarlett's own screens, in Windows and in other programs; in games only with mouse
        /// controls. Off, the trackpad isn't read for it and nothing is sent, whatever was chosen. With it Trackpad speed and
        /// Pointer acceleration, which change Windows' own settings (WindowsTouchpad); off, those are given back.
        /// </summary>
        EnhancedTrackpad,
        /// <summary>
        /// Settings → Performance → Quick launch: the Turbo level and CPU boost while a game starts. Putting CPU boost back
        /// after a crash is not held back (CpuBoost.TakeBackAfterCrash).
        /// </summary>
        QuickLaunch,
        /// <summary>Settings → Library → Preload game launchers: Steam and others started quietly after Scarlett.</summary>
        PreloadLaunchers,
        /// <summary>
        /// Games' updates that start by themselves on the charger (Settings → Library → Update games automatically, and a
        /// game's own choice in its Options). Updating by hand isn't part of it.
        /// </summary>
        AutomaticGameUpdates,
        /// <summary>
        /// Legion Go 2: Settings → Controller → Palm rejection: Windows' own off while Scarlett runs, and Scarlett's own
        /// counting in the log what it would ignore (PalmWatch). Off, Windows' setting is given back and nothing is counted.
        /// </summary>
        TrackpadPalmRejection,
        /// <summary>
        /// The mouse wheel as a button's secondary function (Wheel up, Wheel down), and on the ROG Allys the triggers kept
        /// from the game while a Secondary-function paddle is held. Off, a saved wheel does nothing and isn't shown, and the
        /// triggers' mapping on the controller is never written, other than to put it back.
        /// </summary>
        MouseWheelSecondary,
        /// <summary>
        /// Enhanced sleep on a PC whose power button Scarlett doesn't know (Sleep.SleepAbilities): Settings → Sleep, and
        /// games suspended before a sleep Scarlett starts. Off, nothing of it runs there. The Allys and the Legion Go
        /// line-up have Enhanced sleep on both channels.
        /// </summary>
        EnhancedSleepOtherPcs,
        /// <summary>
        /// Windows' own power mode and its EPP as a CPU / GPU balance (Power.WindowsPower): Settings → Performance → Windows
        /// power, the menu's card, two Quick access tiles and the Command Center widget's. Off, neither is read, shown or
        /// written, also not as Scarlett takes control or a power plan changes. What was chosen stays in Windows.
        /// </summary>
        WindowsPower,
        /// <summary>
        /// ROG Allys: Custom among the fan modes and Settings → Performance → Fan curve. Off, a chosen Custom counts as
        /// Automatic everywhere and a curve in the firmware is taken off; the curve itself is kept.
        /// </summary>
        FanCurve,
        /// <summary>
        /// Settings → Library → Save backups and the same row in the Options of a game added by hand. Off, nothing of it is
        /// shown, Ludusavi is neither downloaded nor run, and copies already made stay where they are.
        /// </summary>
        SaveBackups,
        /// <summary>
        /// Streaming a game from the player's own Xbox (remote play) or Xbox Cloud Gaming (Streaming.StreamRoutes): the game
        /// page's Stream button and Play on…, and Settings → Library → Streaming. Off, none of it is built, looked up on the
        /// network or started.
        /// </summary>
        Streaming,
        /// <summary>
        /// Quick Resume also stops the threads of a game that a process freeze passes over (QuickResume.StopRunningThreads).
        /// Off, they run on as before; those already stopped are still let go with their game.
        /// </summary>
        FullSuspend,
        /// <summary>
        /// Games installed by Ubisoft Connect, the EA app, Battle.net and RecompLauncher in the library
        /// (Library.LauncherGames), each with a switch in Settings → Library → Sources. Off, their records aren't read and none of their games is listed; ones the
        /// player added by hand stay as they are.
        /// </summary>
        LauncherGames,
        /// <summary>
        /// Epic games that start through Rockstar's launcher (EpicHandovers): Epic's launcher installs them, and one that
        /// Scarlett installed is stopped at Play and can be handed over to Epic (its Options). Off, they are downloaded and
        /// started as any other; a record already written is still looked after, and can be taken back. That Epic starts,
        /// updates and uninstalls the ones it has isn't part of it.
        /// </summary>
        EpicHandover,
        /// <summary>
        /// Xbox games installed and updated by Microsoft's own Store tool (Downloads.XboxStoreTool): by choice under Settings →
        /// Library → Xbox, or by itself where Windows refuses Scarlett. Off, only Scarlett's own way is there, whatever was
        /// chosen.
        /// </summary>
        XboxStoreTool,
        /// <summary>
        /// ROG Allys: Settings → System → Lights → Match the screen in games (ScreenLights.ScreenLightsService). Off, the
        /// screen is never read, the lights stay as chosen, and the switch is kept but not shown.
        /// </summary>
        StickLightsMatchScreen,
        /// <summary>
        /// Hibernate beside Sleep in the menu and Quick access, where the PC can hibernate (Sleep.HibernateTile). Off, it isn't
        /// there; Settings → Sleep → Hibernate isn't part of it.
        /// </summary>
        HibernateTile,
        /// <summary>
        /// Gyro aiming's Gyro source: which controller moves the right stick (Legion Go 2), and as mouse the controllers or
        /// the tablet (Legion Go and Go 2). Off, the right controller moves the stick and the mouse follows the tablet,
        /// whatever was chosen.
        /// </summary>
        GyroSource,
        /// <summary>
        /// Gyro as mouse with less delay: sent as a reading or the hold button arrives, no smoothing in fast turns, late
        /// readings bridged for longer (GyroOutput.Quicker). Off, it works as in 0.2.9.
        /// </summary>
        QuickerGyro,
        /// <summary>
        /// Handhelds with AMD graphics: VRR among the refresh rates, on a screen that has it (VrrRules, AmdGraphics.FreeSync).
        /// Off, FreeSync is neither read nor written, other than to put back what a preset changed; a preset's VRR is its
        /// highest refresh rate.
        /// </summary>
        VariableRefreshRate,
        /// <summary>
        /// ROG Xbox Ally X20: Settings → Controller → M1 and M2 from Scarlett (Devices.AllyRemapping), off until turned on.
        /// Off, nothing is written to its controller's mapping, other than to put M1 and M2 back once if Scarlett had them.
        /// The other Allys' buttons are on both channels.
        /// </summary>
        X20BackButtons,
        /// <summary>
        /// Settings → Updates and about → Windows updates (WindowsUpdateService): what Windows Update offers, installed when
        /// chosen, and an optional restart, asked about on Home and in the power menu. Off, Windows isn't asked about its
        /// updates or a restart, and the power menu is as before.
        /// </summary>
        WindowsUpdates,
        /// <summary>
        /// Steam games with Steam Cloud: the loading screen's line about the cloud saves, and the notice when their upload
        /// failed after the game closed (Library.SteamCloudSaves). Off, Steam's cloud log isn't read.
        /// </summary>
        CloudSaveStatus,
        /// <summary>
        /// The loading screen's buttons: B goes Home and the game keeps starting (its tile says so, and X there cancels), Y
        /// shows the launcher at any moment, going to another program counts as B, and a keyboard reaches the screen while it
        /// covers another program (Surfaces.LaunchSurface). Off, B cancels and Y shows only a window that may need the player.
        /// </summary>
        LoadingScreenButtons,
        /// <summary>
        /// The loading screen's quieter look: its buttons at the bottom right, the option picked in white, the time since Play,
        /// and a bar for reported progress, the game's usual time or only that something goes on (LoadingBar). Off, the bar
        /// shows a rough guess at each step.
        /// </summary>
        LoadingScreenLook,
        /// <summary>
        /// The loading screen's card has Steam's own options for a question that takes one press, and passes the press on to
        /// Steam's button (SteamWindowAnswer). Off, Steam's window isn't read, and every question is answered there.
        /// </summary>
        LoadingScreenAnswers,
        /// <summary>
        /// Settings → Desktop controls → Controller presses its keys, for RecompLauncher (AppKeys), off until turned
        /// on. Off, it isn't shown and the controller is left to RecompLauncher, whatever was chosen.
        /// </summary>
        ControllerAsAppKeys,
        /// <summary>
        /// Settings → In game → Hide the mouse pointer in games (GamePointer), off until turned on. Off, the switch isn't there
        /// and the pointer in games is left to them, whatever was chosen. On Scarlett's own screens it is hidden on both channels.
        /// </summary>
        HidePointerInGames,
    }

    internal static partial class ExperimentalFeatures
    {
        /// <summary>Every feature on the Experimental channel only, in the order the list above gives them.</summary>
        internal static IReadOnlyList<ExperimentalFeature> All { get; } = Enum.GetValues<ExperimentalFeature>();

        /// <summary>Whether the feature is on for a player on this channel: only on Experimental.</summary>
        internal static bool IsOn(ExperimentalFeature feature, UpdateChannel channel) =>
            channel == UpdateChannel.Experimental && Enum.IsDefined(feature);

        /// <summary>The channel a saved setting names: "experimental" or anything else (nothing saved: Stable).</summary>
        internal static UpdateChannel ChannelFrom(string? saved) =>
            string.Equals(saved?.Trim(), SavedExperimental, StringComparison.OrdinalIgnoreCase) ? UpdateChannel.Experimental : UpdateChannel.Stable;

        /// <summary>How a channel is saved: null for Stable (the default), "experimental".</summary>
        internal static string? Saved(UpdateChannel channel) => channel == UpdateChannel.Experimental ? SavedExperimental : null;

        private const string SavedExperimental = "experimental";
    }
}
