namespace Scarlett.HostApi
{
    /// <summary>
    /// The stable names of the host events (docs/host-events.md). Plugins subscribe by these names, so a name never
    /// changes once it ships; a changed payload gets a new name.
    /// </summary>
    public static class EventNames
    {
        public const string GameStarted = "game.started";
        public const string GameExited = "game.exited";
        public const string GameSuspended = "game.suspended";
        public const string GameResumed = "game.resumed";
        public const string LibraryChanged = "library.changed";
        public const string DeviceSleep = "device.sleep";
        public const string DeviceWake = "device.wake";

        public static readonly string[] All =
        {
            GameStarted, GameExited, GameSuspended, GameResumed, LibraryChanged, DeviceSleep, DeviceWake,
        };

        // Between Scarlett's own screens only: not in All, so not offered to plugins.
        public const string SettingChanged = "setting.changed";
        public const string ArtworkCleared = "artwork.cleared";
    }

    /// <summary>An event on the host's bus. Each kind of event is its own record, carrying its stable name.</summary>
    public abstract record HostEvent(string Name);

    /// <summary>A game Scarlett launched has its window up and has been handed the screen.</summary>
    public sealed record GameStarted(GameInfo Game) : HostEvent(EventNames.GameStarted);

    /// <summary>A game Scarlett launched or holds in Quick Resume has ended, however it ended.</summary>
    public sealed record GameExited(GameInfo Game) : HostEvent(EventNames.GameExited);

    /// <summary>A game was frozen into Quick Resume (by the player, or for sleep with Enhanced sleep).</summary>
    public sealed record GameSuspended(GameInfo Game) : HostEvent(EventNames.GameSuspended);

    /// <summary>A game frozen in Quick Resume was unfrozen and brought back.</summary>
    public sealed record GameResumed(GameInfo Game) : HostEvent(EventNames.GameResumed);

    /// <summary>The library changed: games added, removed, hidden, renamed or launched. Ask for the games again.</summary>
    public sealed record LibraryChanged() : HostEvent(EventNames.LibraryChanged);

    /// <summary>The device is about to sleep (Enhanced sleep's flow, right before Scarlett asks Windows to sleep).</summary>
    public sealed record DeviceSleep() : HostEvent(EventNames.DeviceSleep);

    /// <summary>Scarlett is running again after <see cref="DeviceSleep"/>.</summary>
    /// <param name="Slept">False when Windows didn't sleep after all (the screen never went off and Scarlett gave up).</param>
    public sealed record DeviceWake(bool Slept) : HostEvent(EventNames.DeviceWake);

    /// <summary>
    /// Between Scarlett's own screens (not offered to plugins): a setting was changed in Settings and saved. The screens
    /// that show it follow by themselves, so Settings doesn't have to know which they are.
    /// </summary>
    /// <param name="Setting">The setting's name in ScarlettSettingsData ("HidePlayStats").</param>
    internal sealed record SettingChanged(string Setting) : HostEvent(EventNames.SettingChanged);

    /// <summary>
    /// Between Scarlett's own screens (not offered to plugins): every cached piece of game art was deleted, to be
    /// downloaded again. What a screen holds on to of the old art is out of date.
    /// </summary>
    internal sealed record ArtworkCleared() : HostEvent(EventNames.ArtworkCleared);
}
