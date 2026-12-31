using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// When an account last played each of its Steam games on any device, by app id (unix seconds), as Steam last said. It
    /// comes with the list of owned games, so it needs the sign-in and a connection; kept in a file per account beside
    /// <see cref="SteamLastLibrary"/>'s, for when there is neither. No WinUI here.
    /// </summary>
    internal static class SteamLastPlayed
    {
        /// <summary>Steam opened in September 2003. It gives a day in 1970 for games played before it kept the time.</summary>
        private const long SteamOpened = 1_063_152_000;
        private const long Day = 24 * 60 * 60;

        /// <summary>
        /// The times to use: those Steam gave now over the ones kept, the later of the two for each game. What says nothing
        /// is left out: no time, one from before Steam, and one still to come.
        /// </summary>
        /// <param name="given">What Steam gave now, or null when it gave nothing.</param>
        public static IReadOnlyDictionary<string, long> Settle(string folder, string userId, IReadOnlyDictionary<string, long>? given, DateTimeOffset now)
        {
            var file = Path.Combine(folder, $"steam-played-{userId}.json");
            var times = SafeFile.Read(file, text => JsonSerializer.Deserialize(text, ScarlettJsonContext.Default.DictionaryStringInt64)) ?? new();
            bool newer = false;
            foreach (var (app, at) in given ?? new Dictionary<string, long>())
            {
                if (at < SteamOpened || at > now.ToUnixTimeSeconds() + Day || at <= times.GetValueOrDefault(app)) continue;
                times[app] = at;
                newer = true;
            }
            if (newer) SafeFile.Write(file, JsonSerializer.Serialize(times, ScarlettJsonContext.Default.DictionaryStringInt64));
            return times;
        }
    }
}
