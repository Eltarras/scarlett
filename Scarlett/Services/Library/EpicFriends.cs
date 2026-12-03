using Scarlett.Services.Downloads;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Epic friends through the sign-in Legendary already keeps. Epic doesn't share live presence or profile
    /// pictures with outside apps, so this is the list, names and when each friend was last online.
    /// </summary>
    internal static class EpicFriends
    {
        internal sealed record Friend(string Id, string Name, DateTimeOffset? LastOnline);

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

        /// <summary>Null when not signed in to Epic or the list can't be read.</summary>
        public static async Task<IReadOnlyList<Friend>?> FriendsAsync()
        {
            if (!Legendary.IsInstalled || await SessionAsync() is not var (token, account)) return null;

            using var summary = await GetAsync($"https://friends-public-service-prod.ol.epicgames.com/friends/api/v1/{account}/summary", token);
            var ids = summary.RootElement.GetProperty("friends").EnumerateArray()
                .Select(f => f.GetProperty("accountId").GetString()).OfType<string>().ToList();
            var aliases = summary.RootElement.GetProperty("friends").EnumerateArray()
                .Where(f => f.TryGetProperty("alias", out var a) && a.GetString() is { Length: > 0 })
                .ToDictionary(f => f.GetProperty("accountId").GetString()!, f => f.GetProperty("alias").GetString()!);
            if (ids.Count == 0) return Array.Empty<Friend>();

            var names = new Dictionary<string, string>();
            foreach (var chunk in ids.Chunk(100))
            {
                using var accounts = await GetAsync("https://account-public-service-prod.ol.epicgames.com/account/api/public/account?"
                    + string.Join("&", chunk.Select(id => "accountId=" + id)), token);
                foreach (var a in accounts.RootElement.EnumerateArray())
                {
                    var id = a.GetProperty("id").GetString();
                    if (id == null) continue;
                    // Console-only accounts have no Epic name; use the linked Xbox, PlayStation or Switch name instead.
                    string? name = a.TryGetProperty("displayName", out var d) ? d.GetString() : null;
                    if (string.IsNullOrEmpty(name) && a.TryGetProperty("externalAuths", out var ext) && ext.ValueKind == JsonValueKind.Object)
                        name = ext.EnumerateObject().Select(e => e.Value.TryGetProperty("externalDisplayName", out var n) ? n.GetString() : null)
                            .FirstOrDefault(n => !string.IsNullOrEmpty(n));
                    if (!string.IsNullOrEmpty(name)) names[id] = name;
                }
            }

            var lastOnline = new Dictionary<string, DateTimeOffset>();
            try
            {
                using var presence = await GetAsync($"https://presence-public-service-prod.ol.epicgames.com/presence/api/v1/_/{account}/last-online", token);
                foreach (var p in presence.RootElement.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() > 0
                        && DateTimeOffset.TryParse(p.Value[0].GetProperty("last_online").GetString(), out var when))
                        lastOnline[p.Name] = when;
            }
            catch (Exception ex) { DebugLogger.Log($"[Friends] Epic last-online failed: {ex.GetType().Name}"); }

            return ids.Select(id => new Friend(id,
                    aliases.TryGetValue(id, out var alias) ? alias : names.TryGetValue(id, out var name) ? name : "Epic player",
                    lastOnline.TryGetValue(id, out var seen) ? seen : null))
                .ToList();
        }

        /// <summary>Legendary's access token, renewed by running Legendary when it's about to expire.</summary>
        internal static async Task<(string Token, string Account)?> SessionAsync()
        {
            var file = Path.Combine(Legendary.ConfigDir, "user.json");
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (File.Exists(file))
                {
                    using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(file));
                    var root = doc.RootElement;
                    if (root.TryGetProperty("access_token", out var t) && t.GetString() is { Length: > 0 } token
                        && root.TryGetProperty("account_id", out var a) && a.GetString() is { Length: > 0 } account
                        && root.TryGetProperty("expires_at", out var e) && DateTimeOffset.TryParse(e.GetString(), out var expires)
                        && expires > DateTimeOffset.UtcNow.AddMinutes(5))
                        return (token, account);
                }
                if (attempt == 0 && (await Legendary.RunAsync("status --json")).Code != 0) return null;
            }
            return null;
        }

        internal static async Task<JsonDocument> GetAsync(string url, string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("bearer", token);
            using var response = await Http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        }
    }
}
