using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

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
