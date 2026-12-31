using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    internal static class LibraryRefresh
    {
        /// <summary>Steam's list of owned games is read again when Scarlett comes to the front this long after the last time.</summary>
        internal const long OwnedAgainAfterMs = 15 * 60 * 1000;

        /// <summary>How long after coming to the front: a game just closed is seen as ended by then, and passing through Scarlett reads nothing.</summary>
        internal const int AfterFrontMs = 5_000;

        /// <summary>And after the screen came back on, when the network needs longer to return.</summary>
        internal const int AfterWakeMs = 20_000;

        /// <summary>
        /// Whether to read Steam's list of owned games again. Only with a Steam sign-in Steam still takes (without one it
        /// gives no list), and never beside a running game or a stream.
        /// </summary>
        /// <param name="sinceReadMs">How long ago Steam was last asked in this run, or null when it hasn't been.</param>
        internal static bool OwnedDue(long? sinceReadMs, bool signedIn, bool playing) =>
            signedIn && !playing && !(sinceReadMs < OwnedAgainAfterMs);

        /// <summary>The same games by the same names, owned or shared as before, last played at the same times: nothing in the Library needs laying out again.</summary>
        internal static bool SameGames(IReadOnlyList<StoreItem>? before, IReadOnlyList<StoreItem> now) =>
            before != null && before.Select(i => (i.Id, i.Title, i.FamilyShared, i.LastPlayed)).SequenceEqual(now.Select(i => (i.Id, i.Title, i.FamilyShared, i.LastPlayed)));

        public static Task ManualAsync(Func<Task> scanInstalled, Func<bool, Task> loadOwned) =>
            Task.WhenAll(scanInstalled(), loadOwned(true));
    }
}
