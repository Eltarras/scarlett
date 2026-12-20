using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// How the game page offers streaming. Local play is always the default: the main button plays, resumes or installs the
    /// copy on this device as before, and streaming only takes the main button when there is no local option at all. A
    /// detected route gets its own one-press button after the main one; every route, detected or not, is in Play on….
    /// </summary>
    public static class StreamRouteRules
    {
        /// <summary>
        /// Which kind comes first among routes equally sure: the player's own hardware on their network before the cloud,
        /// a PC (the same games, with their saves) before a console.
        /// </summary>
        private static int Rank(PlayRoute kind) => kind switch
        {
            PlayRoute.PcHost => 0,
            PlayRoute.XboxConsole => 1,
            PlayRoute.PlayStation => 2,
            PlayRoute.XboxCloud => 3,
            _ => 9,
        };

        /// <summary>
        /// One route per target (a provider may report the same console twice, once detected): the detected one is kept.
        /// Local is never a streaming route and is dropped.
        /// </summary>
        public static IReadOnlyList<StreamRoute> Merge(IEnumerable<StreamRoute> routes) => routes
            .Where(r => r.Kind != PlayRoute.Local)
            .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(r => r.Reach).First())
            .ToArray();

        /// <summary>Play on…'s order: detected routes first, then by kind (<see cref="Rank"/>), then by the target's name.</summary>
        public static IReadOnlyList<StreamRoute> Order(IEnumerable<StreamRoute> routes) => Merge(routes)
            .OrderByDescending(r => r.Reach)
            .ThenBy(r => Rank(r.Kind))
            .ThenBy(r => r.TargetName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        /// <summary>
        /// The route one press starts: the one used last for this title when it is detected now, otherwise the first detected
        /// one in <see cref="Order"/>. Null when none is detected: nothing streams without the player asking (Play on…).
        /// </summary>
        public static StreamRoute? Quick(IEnumerable<StreamRoute> routes, string? lastUsedId)
        {
            var detected = Order(routes).Where(r => r.Detected).ToArray();
            return detected.FirstOrDefault(r => string.Equals(r.Id, lastUsedId, StringComparison.OrdinalIgnoreCase))
                ?? detected.FirstOrDefault();
        }

        /// <summary>
        /// The main button streams only when the title can't be played, installed or bought for this device at all and a route
        /// is detected. Anything local keeps the main button.
        /// </summary>
        public static bool MainStreams(bool localOption, IEnumerable<StreamRoute> routes, string? lastUsedId = null) =>
            !localOption && Quick(routes, lastUsedId) != null;

        /// <summary>
        /// The one-press Stream button after the main one: when a route is detected and the main button isn't already that
        /// route.
        /// </summary>
        public static bool ShowsStreamButton(bool localOption, IEnumerable<StreamRoute> routes, string? lastUsedId = null) =>
            localOption && Quick(routes, lastUsedId) != null;

        /// <summary>Play on… is there whenever any route is, detected or not, so streaming can always be tried.</summary>
        public static bool ShowsPlayOn(IEnumerable<StreamRoute> routes) => routes.Any(r => r.Kind != PlayRoute.Local);
    }
}
