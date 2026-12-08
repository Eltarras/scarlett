using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Xbox friends through a Microsoft account sign-in and Xbox Live user tokens, the way community tools do it. Xbox
    /// achievements (XboxAchievements.cs) use the same sign-in. This isn't an Xbox services integration approved by Microsoft (see docs/xbox-account-linking.md), and
    /// Microsoft can stop it working at any time.
    /// </summary>
    internal static class XboxFriends
    {
        /// <summary>
        /// The Application (client) ID of Scarlett's app registration in Microsoft Entra: personal Microsoft
        /// accounts only, with "Allow public client flows" turned on. Client IDs aren't secret.
        /// </summary>
        internal const string ClientId = "3c222714-dac0-4015-a657-7a9a9d90abbb";

        internal sealed record Friend(string Xuid, string Gamertag, string? Picture, bool Online, string? Playing,
            string? LastGame, DateTimeOffset? LastSeen);

        internal sealed record DeviceCode(string UserCode, string VerificationUri, string Code, int Interval, DateTimeOffset Expires);

        private const string RefreshSecret = "xbox-refresh-token";
        /// <summary>The player's Xbox user id, kept so the record of unlocks knows the Xbox account without asking Xbox Live.</summary>
        private const string XuidSecret = "xbox-xuid";
        private const string Scope = "XboxLive.signin offline_access";
        private const string TokenUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly SemaphoreSlim Gate = new(1, 1);
        private static (string Header, DateTimeOffset Expires)? _xsts;

        public static bool Available => ClientId.Length > 0;
        public static bool SignedIn => Available && SecretStore.Get(RefreshSecret) != null;
        public static string? Gamertag { get; private set; }

        /// <summary>The signed-in player's Xbox user id (XUID), or null while signed out or not known yet.</summary>
        public static string? Xuid => SignedIn ? SecretStore.Get(XuidSecret) : null;

        // ── Sign-in: a code to enter at microsoft.com/link, so it works with a controller ──

        public static async Task<DeviceCode> StartSignInAsync()
        {
            using var response = await Http.PostAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode",
                Form(("client_id", ClientId), ("scope", Scope)));
            using var doc = await ReadAsync(response);
            var r = doc.RootElement;
            return new DeviceCode(r.GetProperty("user_code").GetString()!, r.GetProperty("verification_uri").GetString()!,
                r.GetProperty("device_code").GetString()!, r.TryGetProperty("interval", out var i) ? i.GetInt32() : 5,
                DateTimeOffset.UtcNow.AddSeconds(r.GetProperty("expires_in").GetInt32()));
        }

        /// <summary>Waits for the code to be entered. True when signed in; false when it expired or was declined.</summary>
        public static async Task<bool> FinishSignInAsync(DeviceCode code, CancellationToken ct)
        {
            int interval = code.Interval;
            while (DateTimeOffset.UtcNow < code.Expires)
            {
                await Task.Delay(TimeSpan.FromSeconds(interval), ct);
                using var response = await Http.PostAsync(TokenUrl, Form(
                    ("grant_type", "urn:ietf:params:oauth:grant-type:device_code"), ("client_id", ClientId), ("device_code", code.Code)), ct);
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                var r = doc.RootElement;
                if (response.IsSuccessStatusCode)
                {
                    SecretStore.Set(RefreshSecret, r.GetProperty("refresh_token").GetString());
                    SecretStore.Set(XuidSecret, null);
                    _xsts = null;
                    await XstsAsync(r.GetProperty("access_token").GetString()!);
                    return true;
                }
                switch (r.TryGetProperty("error", out var e) ? e.GetString() : null)
                {
                    case "authorization_pending": continue;
                    case "slow_down": interval += 5; continue;
                    default:
                        DebugLogger.Log($"[Xbox] sign-in ended: {(r.TryGetProperty("error", out var err) ? err.GetString() : response.StatusCode.ToString())}");
                        return false;
                }
            }
            return false;
        }

        public static void SignOut()
        {
            SecretStore.Set(RefreshSecret, null);
            SecretStore.Set(XuidSecret, null);
            _xsts = null;
            Gamertag = null;
        }

        // ── Friends ──

        /// <summary>Null when not signed in or Xbox Live refused.</summary>
        public static async Task<IReadOnlyList<Friend>?> FriendsAsync()
        {
            if (!SignedIn || await AuthorizationAsync() is not string auth) return null;
            using var request = new HttpRequestMessage(HttpMethod.Get,
                "https://peoplehub.xboxlive.com/users/me/people/social/decoration/detail,preferredcolor,presencedetail");
            request.Headers.TryAddWithoutValidation("Authorization", auth);
            request.Headers.Add("x-xbl-contract-version", "5");
            request.Headers.Add("Accept-Language", "en-US");
            using var response = await Http.SendAsync(request);
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) { _xsts = null; return null; }
            using var doc = await ReadAsync(response);
            var friends = new List<Friend>();
            foreach (var p in doc.RootElement.GetProperty("people").EnumerateArray())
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
                    lastSeen = ParseAgo(colon > 0 ? text2[..colon] : text2);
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

        private static DateTimeOffset? ParseAgo(string text)
        {
            // "Last seen 5m ago", "Last seen 3h ago", "Last seen 2d ago"
            var m = System.Text.RegularExpressions.Regex.Match(text, @"(\d+)\s*([mhd])");
            if (!m.Success) return null;
            int n = int.Parse(m.Groups[1].Value);
            return DateTimeOffset.UtcNow - (m.Groups[2].Value switch { "m" => TimeSpan.FromMinutes(n), "h" => TimeSpan.FromHours(n), _ => TimeSpan.FromDays(n) });
        }

        // ── Tokens: Microsoft account → Xbox Live user token → XSTS token for xboxlive.com ──

        /// <summary>The "XBL3.0 x=…" Authorization header for Xbox Live, renewed when needed. Null when signed out or refused.</summary>
        internal static async Task<string?> AuthorizationAsync()
        {
            await Gate.WaitAsync();
            try
            {
                if (_xsts is { } cached && cached.Expires > DateTimeOffset.UtcNow.AddMinutes(5)) return cached.Header;
                if (SecretStore.Get(RefreshSecret) is not string refresh) return null;
                using var response = await Http.PostAsync(TokenUrl, Form(
                    ("grant_type", "refresh_token"), ("client_id", ClientId), ("refresh_token", refresh), ("scope", Scope)));
                if (!response.IsSuccessStatusCode)
                {
                    DebugLogger.Log($"[Xbox] token refresh refused ({(int)response.StatusCode}); sign in again");
                    if (response.StatusCode == System.Net.HttpStatusCode.BadRequest) SignOut();
                    return null;
                }
                using var doc = await ReadAsync(response);
                if (doc.RootElement.TryGetProperty("refresh_token", out var next)) SecretStore.Set(RefreshSecret, next.GetString());
                return await XstsAsync(doc.RootElement.GetProperty("access_token").GetString()!);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Xbox] authorization failed: {ex.GetType().Name} {ex.Message}");
                return null;
            }
            finally { Gate.Release(); }
        }

        private static async Task<string> XstsAsync(string accessToken)
        {
            var user = await PostJsonAsync("https://user.auth.xboxlive.com/user/authenticate",
                $$$"""{"RelyingParty":"http://auth.xboxlive.com","TokenType":"JWT","Properties":{"AuthMethod":"RPS","SiteName":"user.auth.xboxlive.com","RpsTicket":"d={{{accessToken}}}"}}""");
            string userToken = user.RootElement.GetProperty("Token").GetString()!;
            user.Dispose();
            using var xsts = await PostJsonAsync("https://xsts.auth.xboxlive.com/xsts/authorize",
                $$$"""{"RelyingParty":"http://xboxlive.com","TokenType":"JWT","Properties":{"SandboxId":"RETAIL","UserTokens":["{{{userToken}}}"]}}""");
            var r = xsts.RootElement;
            var claims = r.GetProperty("DisplayClaims").GetProperty("xui")[0];
            string header = $"XBL3.0 x={claims.GetProperty("uhs").GetString()};{r.GetProperty("Token").GetString()}";
            if (claims.TryGetProperty("gtg", out var gtg)) Gamertag = gtg.GetString();
            _xsts = (header, DateTimeOffset.TryParse(r.GetProperty("NotAfter").GetString(), out var until) ? until : DateTimeOffset.UtcNow.AddHours(4));
            if (Str(claims, "xid") is string xid) KeepXuid(xid);
            else if (SecretStore.Get(XuidSecret) == null) await ProfileXuidAsync(header);
            return header;
        }

        /// <summary>A token Xbox Live refused: renew it on the next call.</summary>
        internal static void ForgetToken() => _xsts = null;

        private static void KeepXuid(string xuid)
        {
            if (SecretStore.Get(XuidSecret) != xuid) SecretStore.Set(XuidSecret, xuid);
        }

        /// <summary>
        /// The XUID from the player's own profile, for when the token's claims don't carry it. A failure only means
        /// achievements wait for the next renewal; the sign-in itself still counts.
        /// </summary>
        private static async Task ProfileXuidAsync(string auth)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://profile.xboxlive.com/users/me/profile/settings?settings=Gamertag");
                request.Headers.TryAddWithoutValidation("Authorization", auth);
                request.Headers.Add("x-xbl-contract-version", "2");
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using var response = await Http.SendAsync(request);
                using var doc = await ReadAsync(response);
                if (doc.RootElement.TryGetProperty("profileUsers", out var users) && users.ValueKind == JsonValueKind.Array && users.GetArrayLength() > 0
                    && Str(users[0], "id") is string id)
                {
                    KeepXuid(id);
                    if (Gamertag == null && users[0].TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.Array)
                        foreach (var setting in settings.EnumerateArray())
                            if (Str(setting, "id") == "Gamertag" && Str(setting, "value") is string tag) Gamertag = tag;
                }
                else DebugLogger.Log("[Xbox] profile gave no Xbox user id");
            }
            catch (Exception ex) { DebugLogger.Log($"[Xbox] profile read failed: {ex.GetType().Name} {ex.Message}"); }
        }

        private static async Task<JsonDocument> PostJsonAsync(string url, string json)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            request.Headers.Add("x-xbl-contract-version", "1");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await Http.SendAsync(request);
            return await ReadAsync(response);
        }

        private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response)
        {
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"{(int)response.StatusCode} from {response.RequestMessage?.RequestUri?.Host}: {body[..Math.Min(body.Length, 200)]}", null, response.StatusCode);
            return JsonDocument.Parse(body);
        }

        private static FormUrlEncodedContent Form(params (string Key, string Value)[] fields) =>
            new(fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value)));

        private static string? Str(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
    }
}
