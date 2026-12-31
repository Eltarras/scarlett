using Scarlett.Models;
using System.Collections.Generic;

namespace Scarlett.Services.Downloads
{
    /// <summary>
    /// Starting an Epic game without Epic's sign-in, when it can't be reached. Only for a game Epic allows it for, by the
    /// record Legendary keeps of what is installed. Chosen by the player for one start; nothing is remembered.
    /// </summary>
    internal static class EpicOffline
    {
        private static readonly HashSet<string> Next = new();

        public static bool Allowed(Game game) => EpicStart.OfflineAllowed(Legendary.ReadInstalledJson(), game.SourceId);

        /// <summary>The next start of this game is offline.</summary>
        public static void PlayNext(Game game) => Next.Add(game.Key);

        internal static bool Take(Game game) => Next.Remove(game.Key);
    }
}
