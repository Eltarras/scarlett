using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    internal static class SteamCommunity
    {
        internal sealed record Friend(string Id, string Name, string Status, string? Game);

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
        private static readonly Regex Cards = new(@"class=""selectable friend_block_v2 persona (?<status>[^""]*)""[^>]*\bdata-steamid=""(?<id>\d{17})""[^>]*>", RegexOptions.Compiled);
        private static readonly Regex Name = new(@"class=""friend_block_content""\s*>(?<text>[^<]+)", RegexOptions.Compiled);
        private static readonly Regex Game = new(@"class=""friend_game_link""\s*>(?<text>[^<]+)", RegexOptions.Compiled);

        public static string? LocalUserId()
        {
            if (GameSources.SteamPath() is not string path) return null;
            var file = Path.Combine(path, "config", "loginusers.vdf");
            if (!File.Exists(file)) return null;
            try
            {
                var users = VdfNode.Parse(File.ReadAllText(file)).Child("users");
                var accounts = users?.Children.Where(pair => pair.Key.Length == 17 && pair.Key.All(char.IsAsciiDigit)).ToArray();
                if (accounts is { Length: 1 }) return accounts[0].Key;
                return accounts?.FirstOrDefault(pair => pair.Value.Get("MostRecent") == "1").Key;
            }
            catch (IOException) { return null; }
        }

        /// <summary>Reads what the account exposes on its public Steam Community friends page.</summary>
        public static async Task<IReadOnlyList<Friend>?> FriendsAsync(string userId)
        {
            var html = await Http.GetStringAsync($"https://steamcommunity.com/profiles/{userId}/friends/");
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
                friends.Add(new Friend(card.Groups["id"].Value, name, status, game));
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
