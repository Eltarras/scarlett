using Scarlett.Models;
using Scarlett.Services.Library;
using System.Linq;

namespace Scarlett.HostApi
{
    /// <summary>
    /// The launcher's event bus and the calls its sources make to feed it: LaunchMonitor, QuickResume, LibraryService and
    /// the sleep coordinator each publish through one of these at the point where the change already happens, and so
    /// does Settings for a changed setting, which Scarlett's own screens follow. Of the others,
    /// save backups and Steam's cloud saves follow game.exited, and plugins what they ask for. Events are built only when something listens, so a source
    /// pays nothing for them until then. Threads and order: docs/host-events.md.
    /// </summary>
    internal static class HostEvents
    {
        public static EventBus Bus { get; } = new();

        private static readonly GameLifecycle Lifecycle = new();

        /// <summary>game.started: a launched game's window is up and handed the screen. Pool thread (LaunchMonitor.Poll).</summary>
        public static void GameStarted(Game game)
        {
            if (game.IsApp || !Lifecycle.Move(game.Key, GameState.Running)) return;
            Bus.Publish(() => new GameStarted(Project(game)));
        }

        /// <summary>
        /// game.exited: a game Scarlett launched (pool thread, LaunchMonitor) or held in Quick Resume (UI thread) has ended.
        /// </summary>
        public static void GameExited(Game game)
        {
            if (game.IsApp || !Lifecycle.Move(game.Key, GameState.Exited)) return;
            Bus.Publish(() => new GameExited(Project(game)));
        }

        /// <inheritdoc cref="GameExited(Game)"/>
        public static void GameExited(string key, string name)
        {
            if (!Lifecycle.Move(key, GameState.Exited)) return;
            Bus.Publish<GameExited>(() => Find(key, name) is GameInfo game ? new GameExited(game) : null);
        }

        /// <summary>game.suspended: a game joined Quick Resume. UI thread.</summary>
        public static void GameSuspended(string key, string name)
        {
            if (!Lifecycle.Move(key, GameState.Suspended)) return;
            Bus.Publish<GameSuspended>(() => Find(key, name) is GameInfo game ? new GameSuspended(game) : null);
        }

        /// <summary>game.resumed: a game left Quick Resume unfrozen, to be played. The thread that resumed it, normally the UI thread.</summary>
        public static void GameResumed(string key, string name)
        {
            if (!Lifecycle.Move(key, GameState.Running)) return;
            Bus.Publish<GameResumed>(() => Find(key, name) is GameInfo game ? new GameResumed(game) : null);
        }

        /// <summary>library.changed, on the thread LibraryService raised Changed on (any).</summary>
        public static void LibraryChanged() => Bus.Publish(() => new LibraryChanged());

        /// <summary>device.sleep: Enhanced sleep is about to ask Windows to sleep. UI thread.</summary>
        public static void DeviceSleep() => Bus.Publish(() => new DeviceSleep());

        /// <summary>device.wake: running again after <see cref="DeviceSleep"/>, or Windows didn't sleep. UI thread.</summary>
        public static void DeviceWake(bool slept) => Bus.Publish(() => new DeviceWake(slept));

        /// <summary>
        /// setting.changed: a setting was changed in Settings and saved. UI thread. Handlers run before this returns, in
        /// the order they subscribed: the shell's own first, then the screens', then what the shell lays out again.
        /// </summary>
        /// <param name="setting">The setting's name in ScarlettSettingsData.</param>
        public static void SettingChanged(string setting) => Bus.Publish(() => new SettingChanged(setting));

        /// <summary>artwork.cleared: the cached game art was deleted (Settings → Library → Re-download all artwork). UI thread.</summary>
        public static void ArtworkCleared() => Bus.Publish(() => new ArtworkCleared());

        private static GameInfo Project(Game game) => GameInfo.From(game, PlayStats.SecondsPlayed(game));

        /// <summary>
        /// The game with this key as plugins see it. Null for an app (apps get no game events); a game no longer in the
        /// library is still described by its name.
        /// </summary>
        private static GameInfo? Find(string key, string name)
        {
            if (LibraryService.Games.FirstOrDefault(g => g.Key == key) is Game game) return Project(game);
            if (LibraryService.Apps.Any(a => a.Key == key)) return null;
            return GameInfo.Unlisted(key, name);
        }
    }
}
