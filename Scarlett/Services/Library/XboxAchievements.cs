using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// An Xbox game's achievements from Xbox Live, with the sign-in in XboxFriends.cs (not approved by Microsoft; see
    /// there). Only reads: nothing is ever written to Xbox Live. The game's package is matched to its Xbox title through
    /// titlehub once, and that answer is kept (xbox-titles.json). PlayStats decides when to ask and keeps the record.
    /// </summary>
    internal static class XboxAchievements
    {
        private static readonly string TitlesPath = Path.Combine(ApplicationData.Current.LocalFolder.Path, "xbox-titles.json");
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly object _titlesLock = new();
        private static Dictionary<string, XboxTitleLookup>? _titles;
        /// <summary>Pages of achievements followed at most: a game has far fewer than 1000 a page.</summary>
        private const int MaxPages = 10;

        private static string Language => CultureInfo.CurrentUICulture.Name is { Length: > 0 } l ? l : "en-US";

        /// <summary>
        /// The game's achievements with the player's unlocks, or null when it has none to show (no Xbox title, no
        /// achievements, or not signed in). Throws when Xbox Live can't be reached or refuses, so the caller keeps what it had.
        /// </summary>
        public static async Task<List<Achievement>?> ReadAsync(string xuid, string pfn, string gameName)
        {
            if (!XboxFriends.SignedIn) return null;
            if (await XboxFriends.AuthorizationAsync() is not string auth) throw new HttpRequestException("no Xbox Live token (sign-in couldn't be renewed)");
            if (await TitleAsync(auth, xuid, pfn, gameName) is not { Usable: true } title) return null;

            var list = new List<Achievement>();
            string? continuation = null;
            var seen = new HashSet<string>();
            for (int page = 0; page < MaxPages; page++)
            {
                string url = $"https://achievements.xboxlive.com/users/xuid({xuid})/achievements?titleId={Uri.EscapeDataString(title.TitleId!)}&maxItems=1000"
                    + (continuation != null ? "&continuationToken=" + Uri.EscapeDataString(continuation) : "");
                using var request = Request(HttpMethod.Get, url, auth);
                var body = await SendAsync(request);
                if (XboxAchievementData.ParseAchievements(body) is not var (items, next)) throw new InvalidDataException("Xbox's achievement list couldn't be read");
                list.AddRange(items);
                if (next == null || !seen.Add(next)) break;
                continuation = next;
            }
            // The same achievement on two pages is counted once.
            list = list.GroupBy(a => a.Id).Select(g => g.First()).ToList();
            return list.Count > 0 ? list : null;
        }

        /// <summary>
        /// Xbox Live has said this package has no achievements Scarlett can show (no Xbox title, or one without any). False
        /// while the answer isn't at hand, or is old enough to ask again. Reads no file.
        /// </summary>
        public static bool KnownWithout(string pfn)
        {
            lock (_titlesLock) return _titles != null && _titles.TryGetValue(pfn, out var known) && !known.Usable && !known.Stale(DateTimeOffset.UtcNow);
        }

        /// <summary>The package's Xbox title: from what's kept, or titlehub when it isn't known (or a "none" has grown old).</summary>
        private static async Task<XboxTitleLookup?> TitleAsync(string auth, string xuid, string pfn, string gameName)
        {
            var now = DateTimeOffset.UtcNow;
            lock (_titlesLock)
                if (Titles.TryGetValue(pfn, out var known) && !known.Stale(now)) return known;

            using var request = Request(HttpMethod.Post, $"https://titlehub.xboxlive.com/users/xuid({xuid})/titles/batch/decoration/Achievement,Image", auth);
            string body = $$"""{"pfns":[{{JsonSerializer.Serialize(pfn, ScarlettJsonContext.Default.String)}}],"windowsPhoneProductIds":[]}""";
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            var answer = XboxAchievementData.ParseTitles(await SendAsync(request), new[] { pfn }, now)
                ?? throw new InvalidDataException("Xbox's title lookup couldn't be read");
            var found = answer[pfn];
            DebugLogger.Log($"[Achievements] Xbox {gameName}: " + (found.TitleId == null ? "no Xbox title for its package"
                : $"title {found.TitleId}{(found.HasAchievements ? "" : ", without achievements")}"));
            lock (_titlesLock)
            {
                Titles[pfn] = found;
                SaveTitles();
            }
            return found;
        }

        private static HttpRequestMessage Request(HttpMethod method, string url, string auth)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.TryAddWithoutValidation("Authorization", auth);
            request.Headers.Add("x-xbl-contract-version", "2");
            request.Headers.TryAddWithoutValidation("Accept-Language", Language);
            request.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            return request;
        }

        private static async Task<string> SendAsync(HttpRequestMessage request)
        {
            using var response = await Http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            // A token Xbox Live no longer takes: the next call renews it.
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) XboxFriends.ForgetToken();
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"{(int)response.StatusCode} from {request.RequestUri?.Host}: {body[..Math.Min(body.Length, 200)]}", null, response.StatusCode);
            return body;
        }

        // ── Kept title answers ─────────────────────────────────────────

        /// <summary>Read from disk on first use. Only under <see cref="_titlesLock"/>.</summary>
        private static Dictionary<string, XboxTitleLookup> Titles => _titles ??= LoadTitles();

        private static Dictionary<string, XboxTitleLookup> LoadTitles()
        {
            try
            {
                if (File.Exists(TitlesPath) && JsonSerializer.Deserialize(File.ReadAllText(TitlesPath), ScarlettJsonContext.Default.DictionaryStringXboxTitleLookup) is { } saved)
                    return new Dictionary<string, XboxTitleLookup>(saved, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) { DebugLogger.Log($"[Achievements] read {Path.GetFileName(TitlesPath)} failed: {ex.Message}"); }
            return new(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Under <see cref="_titlesLock"/>.</summary>
        private static void SaveTitles()
        {
            try { File.WriteAllText(TitlesPath, JsonSerializer.Serialize(Titles, ScarlettJsonContext.Default.DictionaryStringXboxTitleLookup)); }
            catch (Exception ex) { DebugLogger.Log($"[Achievements] save {Path.GetFileName(TitlesPath)} failed: {ex.Message}"); }
        }
    }
}
