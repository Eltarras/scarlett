using Scarlett.Models;
using System.Collections.Generic;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Titles you moved between Games and Apps by hand (≡ Options → Move to Apps / Move to Games). The choices are kept in
    /// settings by title key (ScarlettSettingsData.TitlesMoved) and applied to every scan, so a library refresh doesn't undo
    /// them. What Scarlett found the title to be is kept beside the choice (<see cref="Game.FoundAsApp"/>): moving it back
    /// there drops the choice, and Scarlett decides again.
    /// </summary>
    internal static class TitleKinds
    {
        /// <summary>
        /// Whether a title can be moved. An emulated game can't: it has its emulator's own section and is never an app. Nor
        /// can a stream, which is no title of the library.
        /// </summary>
        public static bool CanMove(Game g) => g.Source != GameSource.Emulated;

        /// <summary>What the title is without a choice: as its store says, or as it was added.</summary>
        public static bool FoundAsApp(Game g) => g.FoundAsApp ?? g.IsApp;

        /// <summary>The title is somewhere else than where Scarlett put it.</summary>
        public static bool IsMoved(Game g) => g.FoundAsApp is bool found && found != g.IsApp;

        /// <summary>
        /// A game to its store or launcher, or added by hand as one, whichever list it is in: what a store does with its games
        /// (uninstall, start through its own app, the account to start with) goes on for one moved to Apps.
        /// </summary>
        public static bool IsGameAtHeart(Game g) => !g.IsApp || !FoundAsApp(g);

        /// <summary>
        /// Shown by its program's icon where a game is shown by its art. A store's game moved to Apps keeps the art of the
        /// game, which is known for certain; for a title added by hand the art was only looked up by its name.
        /// </summary>
        public static bool ShownByIcon(Game g) => g.IsApp && (g.Source == GameSource.Manual || FoundAsApp(g));

        /// <summary>A store's game moved to Apps: its art is that game's for certain, so it can stand in for an icon it doesn't have.</summary>
        public static bool ArtStandsInForIcon(Game g) => g.IsApp && !ShownByIcon(g);

        /// <summary>Puts the title where the player chose, or back where it was found when there is no choice. Safe to call more than once.</summary>
        public static void Apply(Game g, IReadOnlyDictionary<string, bool> moved)
        {
            bool found = FoundAsApp(g);
            if (moved.TryGetValue(g.Key, out bool app) && CanMove(g))
            {
                g.FoundAsApp = found;
                g.IsApp = app;
                return;
            }
            g.FoundAsApp = null;
            g.IsApp = found;
        }

        public static void Apply(IEnumerable<Game> games, IReadOnlyDictionary<string, bool> moved)
        {
            foreach (var g in games) Apply(g, moved);
        }

        /// <summary>The choices with these titles moved. A title moved to where it was found has none.</summary>
        public static Dictionary<string, bool> Move(IReadOnlyDictionary<string, bool> moved, IEnumerable<Game> games, bool toApps)
        {
            var next = new Dictionary<string, bool>(moved);
            foreach (var g in games)
            {
                if (!CanMove(g)) continue;
                if (FoundAsApp(g) == toApps) next.Remove(g.Key);
                else next[g.Key] = toApps;
            }
            return next;
        }
    }
}
