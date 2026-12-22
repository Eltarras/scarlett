using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Scarlett.Services.Library
{
    /// <summary>Reading Xbox Live's friends answer, in a file of its own so it can be tested without Windows.</summary>
    internal static partial class XboxFriends
    {
        internal sealed record Friend(string Xuid, string Gamertag, string? Picture, bool Online, string? Playing,
            string? LastGame, DateTimeOffset? LastSeen);

        /// <summary>The friends in a peoplehub answer: who is online, what they play, and what they played last and when.</summary>
        internal static List<Friend> ParseFriends(JsonElement root, DateTimeOffset now)
        {
            var friends = new List<Friend>();
            foreach (var p in root.GetProperty("people").EnumerateArray())
            {
                if (p.TryGetProperty("isFollowedByCaller", out var followed) && followed.ValueKind == JsonValueKind.False) continue;
                string xuid = Str(p, "xuid") ?? "";
                string name = Str(p, "modernGamertag") ?? Str(p, "gamertag") ?? Str(p, "displayName") ?? "Xbox player";
                bool online = Str(p, "presenceState") == "Online";
                string? playing = null, lastGame = null;
                DateTimeOffset? lastSeen = null;
                if (p.TryGetProperty("presenceDetails", out var details) && details.ValueKind == JsonValueKind.Array)
                    foreach (var d in details.EnumerateArray())
                    {
                        string? title = Str(d, "TitleName");
                        if (title == null || IsShell(title)) continue;
                        if (online && d.TryGetProperty("IsGame", out var game) && game.ValueKind == JsonValueKind.True
                            && Str(d, "State") == "Active") playing ??= title;
                        lastGame ??= title;
                    }
                // "Last seen 3h ago: Forza Horizon 6" when they're offline.
                if (Str(p, "presenceText") is string text2 && text2.StartsWith("Last seen", StringComparison.OrdinalIgnoreCase))
                {
                    int colon = text2.IndexOf(':');
                    if (colon > 0 && text2[(colon + 1)..].Trim() is { Length: > 0 } t && !IsShell(t)) lastGame ??= t;
                    lastSeen = ParseAgo(colon > 0 ? text2[..colon] : text2, now);
                }
                if (p.TryGetProperty("lastSeenDateTimeUtc", out var ls) && ls.ValueKind == JsonValueKind.String
                    && DateTimeOffset.TryParse(ls.GetString(), out var seen)) lastSeen = seen;
                friends.Add(new Friend(xuid, name, Str(p, "displayPicRaw"), online, playing, lastGame ?? playing, lastSeen));
            }
            return friends;
        }

        /// <summary>The dashboard and Xbox app, not games.</summary>
        private static bool IsShell(string title) =>
            title is "Home" or "Online" or "Away" or "Xbox App" or "Xbox" or "Xbox 360 Dashboard" || title.StartsWith("Last seen", StringComparison.OrdinalIgnoreCase);

        private static DateTimeOffset? ParseAgo(string text, DateTimeOffset now)
        {
            // "Last seen 5m ago", "Last seen 3h ago", "Last seen 2d ago"
            var m = System.Text.RegularExpressions.Regex.Match(text, @"(\d+)\s*([mhd])");
            if (!m.Success) return null;
            int n = int.Parse(m.Groups[1].Value);
            return now - (m.Groups[2].Value switch { "m" => TimeSpan.FromMinutes(n), "h" => TimeSpan.FromHours(n), _ => TimeSpan.FromDays(n) });
        }

        private static string? Str(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
    }
}
