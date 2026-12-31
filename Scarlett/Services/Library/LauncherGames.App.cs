using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    internal static partial class LauncherGames
    {
        /// <summary>Whether this launcher's games are listed now.</summary>
        internal static bool IsOn(LauncherSource launcher) =>
            IsOn(launcher, ExperimentalFeatures.Channel, SettingsStore.Data.DisabledSources);

        /// <summary>Whether the player has these at all: their switches in Settings → Library → Sources.</summary>
        internal static bool Offered => ExperimentalFeatures.IsOn(ExperimentalFeature.LauncherGames);

        internal static List<Game> Allowed(IEnumerable<Game> games) =>
            Allowed(games, ExperimentalFeatures.Channel, SettingsStore.Data.DisabledSources);

        /// <summary>The found games that titles added by hand stand for, by those titles' keys (<see cref="AddedByHand(IReadOnlyCollection{Game}, IEnumerable{OwnTitle})"/>).</summary>
        internal static Dictionary<string, Game> AddedByHand(IReadOnlyCollection<Game> found, IEnumerable<Game> manual) =>
            found.Any(game => Of(game.Source) != null) ? AddedByHand(found, manual.Where(TitleKinds.IsGameAtHeart).Select(Describe)) : new();

        // ── Their own libraries ─────────────────────────────────────────────

        private static volatile IReadOnlyList<GameSource> _tiles = Array.Empty<GameSource>();

        /// <summary>
        /// The launchers All games has a tile for (<see cref="WithTile"/>), as the last scan found them: the same list until
        /// that changes, so what is made from it can be kept.
        /// </summary>
        internal static IReadOnlyList<GameSource> Tiles => _tiles;

        /// <summary>Looks again which launchers are installed and on. Returns whether that changed.</summary>
        internal static bool FindTiles()
        {
            var found = WithTile(ExperimentalFeatures.Channel, SettingsStore.Data.DisabledSources, launcher => Program(launcher) != null);
            if (found.SequenceEqual(_tiles)) return false;
            _tiles = found;
            return true;
        }

        private static string? Program(LauncherSource launcher) =>
            launcher.Source == GameSource.BattleNet ? BattleNetClient.Exe() : WindowsApps.LinkProgram(launcher.Link);

        /// <summary>
        /// Opens a launcher where the player's games are: the EA app has a link for its library, the others are started as
        /// from the Start menu, which also brings up one that is running. Throws with the reason when it can't. What the
        /// player installs there is found when they come back, as the library is read again then.
        /// </summary>
        internal static async Task OpenAsync(LauncherSource launcher)
        {
            string program = Program(launcher) ?? throw new InvalidOperationException(L10n.Format("Launcher0NotInstalled", launcher.Name));
            DebugLogger.Log($"[Library] opening {launcher.Name}");
            if (launcher.Source == GameSource.Ea)
            {
                if (!await Windows.System.Launcher.LaunchUriAsync(new Uri(EaInstalls.LibraryLink)))
                    throw new InvalidOperationException(L10n.Format("CouldnTOpen0", launcher.Name));
                return;
            }
            // Through the shell, which can also start one that asks for permission; it may take a moment, so off the UI thread.
            await Task.Run(() => Process.Start(new ProcessStartInfo(program) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(program)! })?.Dispose());
        }

        /// <summary>What a title added by hand starts: its shortcut followed, its link read, and the options saved for it.</summary>
        private static OwnTitle Describe(Game game)
        {
            string target = game.LaunchTarget, arguments = GameLaunchOptions.Get(game) ?? "";
            var links = new List<string>();
            if (game.LaunchKind == LaunchKind.Uri) links.Add(target);
            else if (target.EndsWith(".url", StringComparison.OrdinalIgnoreCase) && ManualLibrary.ShortcutUrl(target) is string link) links.Add(link);
            else if (LaunchIdentity.IsShortcut(target)) arguments = $"{GameIdentity.ShortcutArguments(target)} {arguments}";
            return new OwnTitle(game.Key, GameIdentity.Programs(game), links, arguments);
        }
    }
}
