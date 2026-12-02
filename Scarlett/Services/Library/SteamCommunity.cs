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
        internal sealed record Friend(string Id, string Name, string Status, string? Game, string? Avatar = null)
        {
            public bool Online => Status != "Offline";
        }

        // Holds the steamcommunity.com sign-in from Scarlett's Steam link, when there is one (see UseSession).
        private static readonly CookieContainer Cookies = new();
        private static readonly HttpClient Http = new(new HttpClientHandler { CookieContainer = Cookies, UseCookies = true }) { Timeout = TimeSpan.FromSeconds(15) };
        private static readonly Regex RecentGame = new(@"class=""recent_game"".*?class=""game_info_details"">\s*(?<details>.*?)</div>.*?class=""game_name""\s*>\s*<a[^>]*>(?<name>[^<]+)</a>", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex LastPlayed = new(@"last played on (?<date>[^<\r\n]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>True once a signed-in steamcommunity.com session is in use.</summary>
        public static bool HasSession { get; private set; }

        /// <summary>Uses Steam's sign-in cookies, so friends' pages show what they show you as a friend.</summary>
        public static void UseSession(IEnumerable<Cookie> cookies)
        {
            foreach (var cookie in cookies)
                try { Cookies.Add(cookie); } catch (CookieException) { }
            Cookies.Add(new Cookie("Steam_Language", "english", "/", "steamcommunity.com"));
            HasSession = Cookies.GetCookies(new Uri("https://steamcommunity.com/")).Any(c => c.Name == "steamLoginSecure");
        }

        /// <summary>
        /// The game a friend played most recently, from their profile. Steam shows this to friends by default, so it
        /// needs a signed-in session; without one, or when the friend hides it, the result is null.
        /// </summary>
        public static async Task<(string Game, DateTimeOffset? When)?> RecentGameAsync(string friendId)
        {
            var html = await Http.GetStringAsync($"https://steamcommunity.com/profiles/{friendId}/?l=english");
            var match = RecentGame.Match(html);
            if (!match.Success) return null;
            string game = WebUtility.HtmlDecode(match.Groups["name"].Value).Trim();
            DateTimeOffset? when = null;
            var details = match.Groups["details"].Value;
            if (details.Contains("Currently In-Game", StringComparison.OrdinalIgnoreCase)) when = DateTimeOffset.UtcNow;
            else if (LastPlayed.Match(details) is { Success: true } lp)
            {
                var text = WebUtility.HtmlDecode(lp.Groups["date"].Value).Trim().TrimEnd('.');
                var formats = new[] { "d MMM", "d MMM, yyyy", "d MMM yyyy", "MMM d", "MMM d, yyyy" };
                if (DateTime.TryParseExact(text, formats, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var date))
                {
                    if (date > DateTime.Now.AddDays(1)) date = date.AddYears(-1); // "30 Dec" seen in January
                    when = new DateTimeOffset(date.Date.AddHours(12));
                }
            }
            return (game, when);
        }
        private static readonly Regex Cards = new(@"class=""selectable friend_block_v2 persona (?<status>[^""]*)""[^>]*\bdata-steamid=""(?<id>\d{17})""[^>]*>", RegexOptions.Compiled);
        private static readonly Regex Name = new(@"class=""friend_block_content""\s*>(?<text>[^<]+)", RegexOptions.Compiled);
        private static readonly Regex Avatar = new(@"class=""player_avatar[^""]*""\s*>\s*<img src=""(?<text>https://[^""]+)""", RegexOptions.Compiled);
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
