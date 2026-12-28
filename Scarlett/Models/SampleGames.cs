using System.Collections.Generic;

namespace Scarlett.Models
{
    /// <summary>
    /// The made-up games Scarlett's own previews show: setup, the update screen, the tour and the samples in Settings. Both
    /// the names and the art (Assets\Onboarding) are Scarlett's, so no real game's name or picture ships with it. The
    /// names are the same in every language.
    /// </summary>
    internal static class SampleGames
    {
        /// <summary>The game in front: the one that is running, suspended or shown on its own.</summary>
        internal const string Main = "Lanternmoor";
        /// <summary>The others, for a row, a second suspended game or the downloads.</summary>
        internal const string Racing = "Tarmac Nine", Sea = "Lowfathom", Space = "Far Perigee", Building = "Cogsprout";

        internal static readonly IReadOnlyList<string> All = new[] { Main, Racing, Sea, Space, Building };

        /// <summary>The main game's wide picture, for a whole screen (its subject is right of the middle), its cover with the
        /// name on it, and its logo.</summary>
        internal const string Wide = "Lanternmoor.jpg", Cover = "LanternmoorCover.jpg", Logo = "LanternmoorLogo.png";

        /// <summary>A game's small picture, for a tile of any shape: its subject is in the middle.</summary>
        internal static string Tile(string name) => name.Replace(" ", "") + "Tile.jpg";
    }
}
