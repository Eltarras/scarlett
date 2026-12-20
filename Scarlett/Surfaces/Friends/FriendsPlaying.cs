using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The games your friends play, for the suggestions that come from them (Game Pass's "Friends are playing" row).
    /// Free of the services and the clock, so it is tested as it is.
    /// </summary>
    internal static class FriendsPlaying
    {
        /// <summary>How long ago a friend's last game still counts.</summary>
        public static readonly TimeSpan Recent = TimeSpan.FromDays(30);

        /// <summary>
        /// The games friends play now or played last, as their titles' keys, each once: the games played right now first,
        /// then by how many friends play them, then as the friends list has them. A last game counts when the friend was
        /// seen within <see cref="Recent"/>, or when the service doesn't say when.
        /// </summary>
        /// <param name="key">A title's store key (UnifiedStore.Key), which matches a title across stores.</param>
        public static List<string> Keys(IEnumerable<Person> people, Func<string, string> key, DateTimeOffset now)
        {
            var cutoff = now - Recent;
            // Per game: friends playing it now, friends in all, and its place in the list.
            var games = new Dictionary<string, (int Now, int All, int Order)>(StringComparer.Ordinal);
            foreach (var person in people)
            {
                bool playing = !string.IsNullOrWhiteSpace(person.Game);
                string? title = playing ? person.Game : person.LastSeen is DateTimeOffset seen && seen < cutoff ? null : person.LastGame;
                if (string.IsNullOrWhiteSpace(title)) continue;
                string id = key(title);
                if (id.Length == 0) continue;
                var (nowCount, all, order) = games.TryGetValue(id, out var known) ? known : (0, 0, games.Count);
                games[id] = (nowCount + (playing ? 1 : 0), all + 1, order);
            }
            return games.OrderByDescending(game => game.Value.Now).ThenByDescending(game => game.Value.All)
                .ThenBy(game => game.Value.Order).Select(game => game.Key).ToList();
        }
    }
}
