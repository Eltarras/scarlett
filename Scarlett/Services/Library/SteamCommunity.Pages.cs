using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Scarlett.Services.Library
{
    /// <summary>Reading Steam's answers, pages and list of accounts, in a file of its own so it can be tested without Windows.</summary>
    internal static partial class SteamCommunity
    {
        internal sealed record Friend(string Id, string Name, string Status, string? Game, string? Avatar = null)
        {
            public bool Online => Status != "Offline";
        }

        /// <summary>
        /// The games in a GetOwnedGames answer, or null when it has no list (which isn't the same as owning none). One Steam
        /// gives no name for, as some it no longer sells, is owned all the same: its name is "".
        /// </summary>
        /// <param name="whole">As many games came as Steam says there are.</param>
        internal static List<(string AppId, string Name)>? ParseOwnedGames(string json, out bool whole)
        {
            whole = false;
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("response", out var response) || !response.TryGetProperty("games", out var games)) return null;
            var list = new List<(string, string)>();
            foreach (var g in games.EnumerateArray())
                if (g.TryGetProperty("appid", out var id))
                    list.Add((id.GetInt64().ToString(), g.TryGetProperty("name", out var name) ? name.GetString() ?? "" : ""));
            whole = response.TryGetProperty("game_count", out var count) && count.TryGetInt64(out long said) && list.Count >= said;
            return list;
        }

        /// <summary>
        /// The Steam Family in a GetFamilyGroupForUser answer: its id, or "" when the account is in none. Null when the
        /// answer says neither, which isn't the same as being in no family.
        /// </summary>
        internal static string? ParseFamilyGroup(string json)
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("response", out var response)) return null;
            if (response.TryGetProperty("is_not_member_of_any_group", out var none) && none.ValueKind == JsonValueKind.True) return "";
            // A 64-bit number, which Steam writes as text.
            if (!response.TryGetProperty("family_groupid", out var id)) return null;
            var text = id.ValueKind == JsonValueKind.String ? id.GetString() : id.GetRawText();
            return ulong.TryParse(text, out ulong group) && group != 0 ? text : null;
        }

        /// <summary>
        /// The games in a GetSharedLibraryApps answer that others share with the account, or null when it isn't an answer.
        /// Steam gives a reason with each one that isn't shared (free, private, or left out by its publisher), a type (1 is
        /// a game) and its owners: one the account owns too is its own.
        /// </summary>
        internal static List<(string AppId, string Name)>? ParseFamilyGames(string json, string userId)
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("response", out var response)) return null;
            // Steam leaves an empty list out: whose library it is says that this is one.
            if (!response.TryGetProperty("apps", out var apps)) return response.TryGetProperty("owner_steamid", out _) ? new() : null;
            bool Own(JsonElement app) => app.TryGetProperty("owner_steamids", out var owners) && owners.ValueKind == JsonValueKind.Array
                && owners.EnumerateArray().Any(o => (o.ValueKind == JsonValueKind.String ? o.GetString() : o.GetRawText()) == userId);
            static long Number(JsonElement app, string name, long missing) =>
                app.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n) ? n : missing;
            var list = new List<(string, string)>();
            foreach (var app in apps.EnumerateArray())
                if (Number(app, "appid", 0) is > 0 and var id && Number(app, "exclude_reason", 0) == 0 && Number(app, "app_type", 1) == 1 && !Own(app)
                    && app.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } n)
                    list.Add((id.ToString(), n));
            return list;
        }

        /// <summary>When each game in a GetOwnedGames answer was last played on any device, by app id (unix seconds), where Steam says.</summary>
        internal static Dictionary<string, long> ParseLastPlayed(string json)
        {
            var times = new Dictionary<string, long>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("response", out var response) || !response.TryGetProperty("games", out var games)) return times;
            foreach (var g in games.EnumerateArray())
                if (g.TryGetProperty("appid", out var id) && g.TryGetProperty("rtime_last_played", out var at)
                    && at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out long seconds) && seconds > 0)
                    times[id.GetInt64().ToString()] = seconds;
            return times;
        }

        /// <summary>
        /// The account loginusers.vdf says Steam used last (the only one, when there is one); null when it doesn't say.
        /// False when the text has no list of accounts, as when Steam is writing the file.
        /// </summary>
        internal static bool TryLocalUser(string loginUsers, out string? userId)
        {
            userId = null;
            var users = VdfNode.Parse(loginUsers).Child("users");
            var accounts = users?.Children.Where(pair => pair.Key.Length == 17 && pair.Key.All(char.IsAsciiDigit)).ToArray();
            if (accounts == null) return false;
            userId = accounts.Length == 1 ? accounts[0].Key : accounts.FirstOrDefault(pair => pair.Value.Get("MostRecent") == "1").Key;
            return true;
        }

        private static readonly Regex Cards = new(@"class=""selectable friend_block_v2 persona (?<status>[^""]*)""[^>]*\bdata-steamid=""(?<id>\d{17})""[^>]*>", RegexOptions.Compiled);
        private static readonly Regex Name = new(@"class=""friend_block_content""\s*>(?<text>[^<]+)", RegexOptions.Compiled);
        private static readonly Regex Avatar = new(@"class=""player_avatar[^""]*""\s*>\s*<img src=""(?<text>https://[^""]+)""", RegexOptions.Compiled);
        private static readonly Regex Game = new(@"class=""friend_game_link""\s*>(?<text>[^<]+)", RegexOptions.Compiled);

        /// <summary>The friends on a Steam Community friends page; null when it isn't one (a sign-in page, a private profile).</summary>
        internal static IReadOnlyList<Friend>? ParseFriends(string html)
        {
            var cards = Cards.Matches(html);
            if (cards.Count == 0) return html.Contains("id=\"search_results\"", StringComparison.Ordinal) ? Array.Empty<Friend>() : null;
            var friends = new List<Friend>();
            for (int i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                int start = card.Index + card.Length;
                int end = i + 1 < cards.Count ? cards[i + 1].Index : html.Length;
                var details = html[start..end];
                string? name = Text(Name, details);
                if (name == null) continue;
                string? game = Text(Game, details);
                string status = card.Groups["status"].Value.Trim() switch
                {
                    "in-game" => game == null ? "In game" : "Playing " + game,
                    "online" => "Online",
                    "offline" => "Offline",
                    _ => "Status unavailable",
                };
                // The page links the 64 px picture; Steam serves the same image at 184 px as _full.
                string? avatar = Text(Avatar, details)?.Replace("_medium.jpg", "_full.jpg", StringComparison.Ordinal);
                friends.Add(new Friend(card.Groups["id"].Value, name, status, game, avatar));
            }
            return friends;
        }

        private static string? Text(Regex pattern, string content)
        {
            var value = WebUtility.HtmlDecode(pattern.Match(content).Groups["text"].Value).Trim();
            return value.Length > 0 ? value : null;
        }
    }
}
