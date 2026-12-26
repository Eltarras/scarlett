using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// The order streaming routes are offered in, and the one a single press starts. Which buttons show for them is the game
    /// page's (GamePageViewModel): playing on this device keeps the main button.
    /// </summary>
    public static class StreamRouteRules
    {
        /// <summary>
        /// Play on…'s order: detected routes first, then the player's own PC, their console and the cloud, then by the target's name.
        /// One route per target; found twice, the detected one is kept.
        /// </summary>
        public static IReadOnlyList<StreamRoute> Order(IEnumerable<StreamRoute> routes) => routes
            .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(r => r.Reach).First())
            .OrderByDescending(r => r.Reach)
            .ThenBy(r => r.Kind switch { PlayRoute.PcHost => 0, PlayRoute.XboxConsole => 1, _ => 2 })
            .ThenBy(r => r.TargetName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        /// <summary>
        /// The route one press starts: the one used last for this title when it is detected now, otherwise the first detected
        /// one. Null when none is: nothing streams then without the player asking for it (Play on…).
        /// </summary>
        public static StreamRoute? Quick(IEnumerable<StreamRoute> routes, string? lastUsedId)
        {
            var detected = Order(routes).Where(r => r.Detected).ToArray();
            return detected.FirstOrDefault(r => string.Equals(r.Id, lastUsedId, StringComparison.OrdinalIgnoreCase))
                ?? detected.FirstOrDefault();
        }
    }
}
