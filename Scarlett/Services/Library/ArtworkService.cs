using Scarlett.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services.Library
{
    public enum ArtKind { Cover, Landscape, Hero, Logo, Square }

    /// <summary>One artwork option offered in the artwork picker.</summary>
    public sealed record ArtChoice(string Label, string ThumbUrl, string Url);

    /// <summary>
    /// Finds and caches art: cover (600x900, library), landscape (920x430, home cards), hero (wide banner)
    /// logo (transparent title art) and square (1:1 tiles for the Square Home style; only SteamGridDB has them).
    /// Default order: the art you picked → official Microsoft Store art (Xbox games, by product ID) → official
    /// Steam art (for non-Steam games, via the matching Steam app) → the most popular SteamGridDB art → art the
    /// store keeps locally. Matches by name must be exact: no art (a plain tile) beats another game's art.
    /// </summary>
    public static class ArtworkService
    {
        private static readonly string CacheDir = Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "art");
        private static readonly string OverridesPath = Path.Combine(ApplicationData.Current.LocalFolder.Path, "art-overrides.json");
        private static readonly TimeSpan MissRetry = TimeSpan.FromDays(3);

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly SemaphoreSlim Gate = new(4, 4);
        private static readonly ConcurrentDictionary<string, Task<string?>> InFlight = new();
        private static readonly ConcurrentDictionary<string, int?> SgdbIds = new();
        private static readonly ConcurrentDictionary<int, string?> SteamIdsForSgdb = new();
        private static readonly ConcurrentDictionary<string, Lazy<Task<string?>>> SteamTitleMatches = new();
        private static readonly ConcurrentDictionary<string, Lazy<Task<Dictionary<string, string>?>>> XboxImages = new();
        private static Dictionary<string, string>? _overrides;

        static ArtworkService()
        {
            Directory.CreateDirectory(CacheDir);
            Http.DefaultRequestHeaders.UserAgent.ParseAdd("Scarlett-Launcher/1.0");
            DropLooseMatches();
        }

        /// <summary>
        /// Once: forget art found by name for non-Steam games, which older versions matched loosely (an Xbox game could get
        /// another game's cover). It's fetched again with exact matching; art you picked is kept and downloaded again.
        /// </summary>
        private static void DropLooseMatches()
        {
            var marker = Path.Combine(CacheDir, "exact-matches-v1");
            if (File.Exists(marker)) return;
            try
            {
                foreach (var f in Directory.EnumerateFiles(CacheDir))
                {
                    var name = Path.GetFileName(f);
                    if (name.StartsWith("xbox_") || name.StartsWith("epic_") || name.StartsWith("gog_") || name.StartsWith("manual_")
                        || name.StartsWith("friend_") || name.EndsWith("_sgdb"))
                        TryDelete(f);
                }
                File.WriteAllText(marker, "");
            }
            catch (Exception ex) { DebugLogger.Log($"[Art] cache cleanup failed: {ex.Message}"); }
        }

        public static string? ApiKey => SettingsStore.Clean(SettingsStore.Data.SteamGridDbApiKey);

        // ── Public API ──────────────────────────────────────────────────

        /// <summary>Returns a local file path for the art, or null if none could be found.</summary>
        public static Task<string?> GetAsync(Game game, ArtKind kind)
        {
            var file = CachePath(game, kind);
            if (File.Exists(file)) return Task.FromResult<string?>(file);
            return InFlight.GetOrAdd(file, f => Task.Run(() => FetchAsync(game, kind, f)));
        }

        /// <summary>Every option for the picker: official Steam art first, then SteamGridDB by popularity.</summary>
        public static async Task<List<ArtChoice>> GetChoicesAsync(Game game, ArtKind kind)
        {
            var list = new List<ArtChoice>();
            if (game.IsApp) return list; // apps aren't games: no game art for them
            if (await XboxArtUrlAsync(game, kind) is string xbox)
                list.Add(new ArtChoice("Microsoft Store (official)", xbox, xbox));
            var steamId = await SteamAppIdAsync(game);
            if (steamId != null)
            {
                foreach (var url in SteamCdnUrls(steamId, kind))
                    if (await ExistsAsync(url)) { list.Add(new ArtChoice("Steam (official)", url, url)); break; }
            }
            if (ApiKey != null)
                list.AddRange(await SgdbListAsync(game, kind));
            return list;
        }

        /// <summary>Use a specific image from now on (kept until reset).</summary>
        public static async Task<string?> SetChoiceAsync(Game game, ArtKind kind, string url)
        {
            var file = CachePath(game, kind);
            if (!await DownloadAsync(url, file)) return null;
            Overrides[OverrideKey(game, kind)] = url;
            SaveOverrides();
            return file;
        }

        /// <summary>Go back to the default choice for one kind (or all kinds when null).</summary>
        public static void Reset(Game game, ArtKind? kind = null)
        {
            foreach (var k in kind is ArtKind one ? new[] { one } : Enum.GetValues<ArtKind>())
            {
                Overrides.Remove(OverrideKey(game, k));
                DeleteCached(game, k);
            }
            SaveOverrides();
        }

        /// <summary>Fetch art again (your picks are kept).</summary>
        public static void Forget(Game game)
        {
            SgdbIds.TryRemove(game.MatchName, out _);
            SteamTitleMatches.TryRemove(UnifiedStore.Key(game.MatchName), out _);
            if (!string.IsNullOrWhiteSpace(game.StoreId)) XboxImages.TryRemove(game.StoreId.Trim().ToUpperInvariant(), out _);
            foreach (var k in Enum.GetValues<ArtKind>()) DeleteCached(game, k);
        }

        /// <summary>Download (once) and cache an image from a URL, e.g. store catalog art.</summary>
        public static Task<string?> GetUrlAsync(string url, string cacheKey)
        {
            var file = Path.Combine(CacheDir, Safe(cacheKey));
            if (File.Exists(file)) return Task.FromResult<string?>(file);
            return InFlight.GetOrAdd(file, f => Task.Run(async () =>
            {
                await Gate.WaitAsync();
                try { return await DownloadAsync(url, f) ? f : null; }
                finally { Gate.Release(); InFlight.TryRemove(f, out _); }
            }));
        }

        /// <summary>
        /// Store art, with Steam or community art as fallbacks. <paramref name="skipStore"/> forces the fallback.
        /// </summary>
        public static async Task<string?> StoreArtAsync(string? url, string title, ArtKind kind, string cacheKey, bool skipStore = false)
        {
            if (!skipStore && url != null && await GetUrlAsync(url, cacheKey) is string got) return got;
            var file = Path.Combine(CacheDir, Safe(cacheKey + "_sgdb"));
            if (File.Exists(file)) return file;
            if (string.IsNullOrWhiteSpace(title)) return null;
            try
            {
                await Gate.WaitAsync();
                try
                {
                    var probe = new Game { Name = title, Source = GameSource.Manual, Key = "store:" + title };
                    if (await SteamAppIdAsync(probe) is string appId)
                        foreach (var u in SteamCdnUrls(appId, kind))
                            if (await DownloadAsync(u, file)) return file;
                    if (ApiKey == null) return null;
                    foreach (var choice in (await SgdbListAsync(probe, kind)).Take(3))
                        if (await DownloadAsync(choice.Url, file)) return file;
                    // A wide slot can use a hero, a tall one a wide grid, rather than nothing
                    var alt = kind == ArtKind.Cover ? ArtKind.Landscape : ArtKind.Hero;
                    foreach (var choice in (await SgdbListAsync(probe, alt)).Take(2))
                        if (await DownloadAsync(choice.Url, file)) return file;
                    return null;
                }
                finally { Gate.Release(); }
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Art] store fallback for {title} failed: {ex.Message}");
                return null;
            }
        }

        public static void ClearMisses()
        {
            foreach (var f in Directory.EnumerateFiles(CacheDir, "*.miss")) TryDelete(f);
            SgdbIds.Clear();
            SteamTitleMatches.Clear();
            XboxImages.Clear();
        }

        public static void ClearAll()
        {
            foreach (var f in Directory.EnumerateFiles(CacheDir)) TryDelete(f);
            SgdbIds.Clear();
            SteamTitleMatches.Clear();
            XboxImages.Clear();
        }

        // ── Default lookup ──────────────────────────────────────────────

        private static async Task<string?> FetchAsync(Game game, ArtKind kind, string file)
        {
            try
            {
                await Gate.WaitAsync();
                try
                {
                    // 1. Your pick
                    if (Overrides.TryGetValue(OverrideKey(game, kind), out var picked) && await DownloadAsync(picked, file)) return file;

                    // Apps you added aren't games: looking them up by name only finds some game's art. They get their own icon.
                    if (game.IsApp) return await IconTileAsync(game, kind, file);

                    var miss = file + ".miss";
                    bool recentlyMissed = File.Exists(miss) && DateTime.UtcNow - File.GetLastWriteTimeUtc(miss) < MissRetry;
                    if (!recentlyMissed)
                    {
                        // 2. Official Microsoft Store art, found by the Xbox game's product ID (not its name)
                        if (await XboxArtUrlAsync(game, kind) is string xbox && await DownloadAsync(xbox, file)) return file;

                        // 3. Official Steam art (Steam's own local copy first, then its CDN)
                        if (game.Source == GameSource.Steam && LocalSource(game, kind) is string steamLocal && CopyLocal(steamLocal, file)) return file;
                        if (await SteamAppIdAsync(game) is string appId)
                            foreach (var url in SteamCdnUrls(appId, kind))
                                if (await DownloadAsync(url, file)) return file;

                        // 4. Most popular SteamGridDB art
                        if (ApiKey != null && (await SgdbListAsync(game, kind)).FirstOrDefault() is ArtChoice top && await DownloadAsync(top.Url, file)) return file;

                        File.WriteAllText(miss, "");
                    }

                    // 5. Whatever the store keeps on disk (e.g. Xbox splash screens)
                    if (LocalSource(game, kind) is string local && CopyLocal(local, file + "_local")) return file + "_local";

                    // 6. A game you added yourself that has no art anywhere: its own icon
                    return game.Source == GameSource.Manual ? await IconTileAsync(game, kind, file) : null;
                }
                finally
                {
                    Gate.Release();
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Art] {game.Key} {kind} failed: {ex.Message}");
                return null;
            }
            finally
            {
                InFlight.TryRemove(file, out _);
            }
        }

        private static string? LocalSource(Game game, ArtKind kind) => kind switch
        {
            ArtKind.Cover => game.LocalCover,
            ArtKind.Landscape => game.LocalLandscape ?? game.LocalHero,
            ArtKind.Hero => game.LocalHero,
            ArtKind.Logo => game.LocalLogo,
            _ => null,
        };

        private static bool CopyLocal(string src, string dest)
        {
            try
            {
                if (!File.Exists(dest) || File.GetLastWriteTimeUtc(dest) < File.GetLastWriteTimeUtc(src))
                    File.Copy(src, dest, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Art] can't copy {src}: {ex.Message}");
                return false;
            }
        }

        // ── Icons (apps you added) ──────────────────────────────────────

        /// <summary>A tile for an app: its own icon, centred on a dark background, in the shape of the art kind.</summary>
        private static async Task<string?> IconTileAsync(Game game, ArtKind kind, string file)
        {
            var (w, h) = kind switch
            {
                ArtKind.Cover => (600, 900),
                ArtKind.Landscape => (920, 430),
                ArtKind.Hero => (1920, 1080),
                ArtKind.Square => (512, 512),
                _ => (0, 0), // no logo: the name is shown instead
            };
            if (w == 0) return null;
            try
            {
                using var icon = await AppIconAsync(game);
                if (icon == null) return null;
                var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(icon);
                int box = Math.Min(256, (int)(Math.Min(w, h) * 0.42));
                double scale = (double)box / Math.Max(decoder.PixelWidth, decoder.PixelHeight);
                uint iw = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale)), ih = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale));
                var data = await decoder.GetPixelDataAsync(
                    Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                    new Windows.Graphics.Imaging.BitmapTransform { ScaledWidth = iw, ScaledHeight = ih, InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant },
                    Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation, Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
                var px = data.DetachPixelData();

                // Background #2A2E31 (the tile colour), then the icon blended on top (premultiplied alpha).
                var canvas = new byte[w * h * 4];
                for (int i = 0; i < canvas.Length; i += 4) { canvas[i] = 0x31; canvas[i + 1] = 0x2E; canvas[i + 2] = 0x2A; canvas[i + 3] = 0xFF; }
                int ox = (w - (int)iw) / 2, oy = (h - (int)ih) / 2;
                for (int y = 0; y < ih; y++)
                    for (int x = 0; x < iw; x++)
                    {
                        int s = (y * (int)iw + x) * 4, d = ((oy + y) * w + ox + x) * 4;
                        int a = px[s + 3];
                        for (int c = 0; c < 3; c++) canvas[d + c] = (byte)Math.Min(255, px[s + c] + canvas[d + c] * (255 - a) / 255);
                    }

                var tmp = file + ".tmp";
                using (var output = new Windows.Storage.Streams.InMemoryRandomAccessStream())
                {
                    var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, output);
                    encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, (uint)w, (uint)h, 96, 96, canvas);
                    await encoder.FlushAsync();
                    output.Seek(0);
                    await using var fs = File.Create(tmp);
                    await output.AsStreamForRead().CopyToAsync(fs);
                }
                File.Move(tmp, file, overwrite: true);
                return file;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Art] icon for {game.Key} failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>The app's own icon: a Store app's logo, or the icon of the program or shortcut.</summary>
        private static async Task<Windows.Storage.Streams.IRandomAccessStream?> AppIconAsync(Game game)
        {
            if (game.LaunchKind == LaunchKind.Aumid)
            {
                var family = game.LaunchTarget.Split('!')[0];
                var pm = new Windows.Management.Deployment.PackageManager();
                foreach (var pkg in pm.FindPackagesForUser(string.Empty, family))
                    foreach (var entry in await pkg.GetAppListEntriesAsync())
                        if (entry.AppUserModelId.Equals(game.LaunchTarget, StringComparison.OrdinalIgnoreCase))
                            return await entry.DisplayInfo.GetLogo(new Windows.Foundation.Size(256, 256)).OpenReadAsync();
                return null;
            }
            if (game.LaunchKind == LaunchKind.Exe && File.Exists(game.LaunchTarget))
            {
                var f = await StorageFile.GetFileFromPathAsync(game.LaunchTarget);
                return await f.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.SingleItem, 256,
                    Windows.Storage.FileProperties.ThumbnailOptions.ResizeThumbnail);
            }
            return null;
        }

        // ── Microsoft Store ─────────────────────────────────────────────

        /// <summary>Official art for an Xbox game from the Microsoft Store catalog, by its product ID.</summary>
        private static async Task<string?> XboxArtUrlAsync(Game game, ArtKind kind)
        {
            if (game.Source != GameSource.Xbox || string.IsNullOrWhiteSpace(game.StoreId)) return null;
            var images = await XboxImages.GetOrAdd(game.StoreId.Trim().ToUpperInvariant(),
                id => new Lazy<Task<Dictionary<string, string>?>>(() => XboxImagesAsync(id))).Value;
            if (images == null) return null;
            string? Pick(params string[] purposes) => purposes.Select(p => images.GetValueOrDefault(p)).FirstOrDefault(u => u != null);
            return kind switch
            {
                ArtKind.Cover => Pick("Poster") is string c ? c + "?w=600" : null,
                ArtKind.Landscape => Pick("TitledHeroArt", "SuperHeroArt") is string l ? l + "?w=920" : null,
                ArtKind.Hero => Pick("SuperHeroArt", "TitledHeroArt") is string h ? h + "?w=1920" : null,
                ArtKind.Square => Pick("BoxArt", "FeaturePromotionalSquareArt") is string q ? q + "?w=512" : null,
                _ => null, // the store's "Logo" is a square icon, not title art
            };
        }

        private static async Task<Dictionary<string, string>?> XboxImagesAsync(string productId)
        {
            try
            {
                var url = $"https://displaycatalog.mp.microsoft.com/v7.0/products?bigIds={Uri.EscapeDataString(productId)}&market={UnifiedStore.Country}&languages=en-us&MS-CV=DGU1mcuYo0WMMp+F.1";
                using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
                var images = new Dictionary<string, string>();
                foreach (var p in doc.RootElement.GetProperty("Products").EnumerateArray())
                {
                    if (!string.Equals(p.GetProperty("ProductId").GetString(), productId, StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var lp in p.GetProperty("LocalizedProperties").EnumerateArray())
                        foreach (var i in lp.GetProperty("Images").EnumerateArray())
                        {
                            var purpose = i.GetProperty("ImagePurpose").GetString();
                            var uri = i.GetProperty("Uri").GetString();
                            if (purpose != null && !string.IsNullOrEmpty(uri) && !images.ContainsKey(purpose))
                                images[purpose] = uri.StartsWith("//") ? "https:" + uri : uri;
                        }
                }
                DebugLogger.Log($"[Art] Microsoft Store {productId}: {images.Count} image kinds");
                return images;
            }
            catch (Exception ex)
            {
                XboxImages.TryRemove(productId, out _); // try again next time
                DebugLogger.Log($"[Art] Microsoft Store lookup for {productId} failed: {ex.Message}");
                return null;
            }
        }

        // ── Steam ───────────────────────────────────────────────────────

        private static IEnumerable<string> SteamCdnUrls(string appId, ArtKind kind)
        {
            var root = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/";
            switch (kind)
            {
                case ArtKind.Cover: yield return root + "library_600x900_2x.jpg"; yield return root + "library_600x900.jpg"; break;
                case ArtKind.Landscape: yield return root + "header.jpg"; break;
                case ArtKind.Hero: yield return root + "library_hero.jpg"; break;
                case ArtKind.Square: yield break; // Steam has no square art
                default: yield return root + "logo.png"; break;
            }
        }

        /// <summary>Finds the Steam app ID for Steam games and exact matches from other stores.</summary>
        private static async Task<string?> SteamAppIdAsync(Game game)
        {
            if (game.Source == GameSource.Steam) return game.SourceId;
            if (game.IsApp) return null;
            if (SteamShortcutAppId(game.LaunchTarget) is string shortcut) return shortcut;
            if (ApiKey == null || await SgdbGameIdAsync(game.MatchName) is not int gid)
            {
                string title = UnifiedStore.Key(game.MatchName);
                if (title.Length == 0) return null;
                return await SteamTitleMatches.GetOrAdd(title,
                    _ => new Lazy<Task<string?>>(() => FindSteamTitleAsync(game.MatchName, title))).Value;
            }
            if (SteamIdsForSgdb.TryGetValue(gid, out var cached)) return cached;
            string? steam = null;
            using (var doc = await GetJsonAsync($"https://www.steamgriddb.com/api/v2/games/id/{gid}?platformdata=steam"))
            {
                if (doc != null && doc.RootElement.TryGetProperty("data", out var d)
                    && d.TryGetProperty("external_platform_data", out var ext) && ext.TryGetProperty("steam", out var s)
                    && s.ValueKind == JsonValueKind.Array && s.GetArrayLength() > 0 && s[0].TryGetProperty("id", out var sid))
                    steam = sid.ValueKind == JsonValueKind.String ? sid.GetString() : sid.GetRawText();
            }
            SteamIdsForSgdb[gid] = steam;
            return steam;
        }

        /// <summary>
        /// The Steam app in a steam://rungameid/ link (added Steam shortcuts). Shortcuts to non-Steam games use
        /// 64-bit ids with no store art, so only real app ids (below 2^32) count.
        /// </summary>
        public static string? SteamShortcutAppId(string? target)
        {
            const string prefix = "steam://rungameid/";
            if (target == null || !target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
            var id = new string(target[prefix.Length..].TakeWhile(char.IsDigit).ToArray());
            return ulong.TryParse(id, out var n) && n > 0 && n <= uint.MaxValue ? n.ToString() : null;
        }

        private static async Task<string?> FindSteamTitleAsync(string name, string title)
        {
            try
            {
                var results = await StoreBrowse.SteamSearchAsync(name);
                return results.Where(result => UnifiedStore.Key(result.Title) == title)
                    .Select(result => result.Id).Distinct().Take(2).ToArray() is [var appId] ? appId : null;
            }
            catch (Exception ex)
            {
                SteamTitleMatches.TryRemove(title, out _);
                DebugLogger.Log($"[Art] Steam title lookup failed: {ex.Message}");
                return null;
            }
        }

        // ── SteamGridDB ─────────────────────────────────────────────────

        private static async Task<List<ArtChoice>> SgdbListAsync(Game game, ArtKind kind)
        {
            var (path, query) = kind switch
            {
                ArtKind.Cover => ("grids", "?dimensions=600x900&nsfw=false&humor=false"),
                ArtKind.Landscape => ("grids", "?dimensions=920x430,460x215&nsfw=false&humor=false"),
                ArtKind.Hero => ("heroes", "?nsfw=false&humor=false"),
                ArtKind.Square => ("grids", "?dimensions=512x512,1024x1024&nsfw=false&humor=false"),
                _ => ("logos", "?nsfw=false&humor=false"),
            };
            string? endpoint = null;
            if (game.Source == GameSource.Steam) endpoint = $"https://www.steamgriddb.com/api/v2/{path}/steam/{game.SourceId}{query}";
            else if (await SgdbGameIdAsync(game.MatchName) is int id) endpoint = $"https://www.steamgriddb.com/api/v2/{path}/game/{id}{query}";
            if (endpoint == null) return new();

            using var doc = await GetJsonAsync(endpoint);
            if (doc == null || !doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return new();
            var items = new List<(int Score, ArtChoice Choice)>();
            foreach (var i in data.EnumerateArray())
            {
                var url = i.TryGetProperty("url", out var u) ? u.GetString() : null;
                if (string.IsNullOrEmpty(url) || url.EndsWith(".webm") || url.EndsWith(".mp4")) continue;
                var thumb = i.TryGetProperty("thumb", out var t) ? t.GetString() ?? url : url;
                int score = i.TryGetProperty("score", out var sc) && sc.ValueKind == JsonValueKind.Number ? sc.GetInt32() : 0;
                int up = i.TryGetProperty("upvotes", out var uv) && uv.ValueKind == JsonValueKind.Number ? uv.GetInt32() : 0;
                var style = i.TryGetProperty("style", out var st) ? st.GetString() : null;
                items.Add((score * 1000 + up, new ArtChoice($"SteamGridDB · {style ?? "art"} · ▲{up}", thumb, url)));
            }
            return items.OrderByDescending(x => x.Score).Select(x => x.Choice).ToList();
        }

        private static async Task<int?> SgdbGameIdAsync(string name)
        {
            if (SgdbIds.TryGetValue(name, out var cached)) return cached;
            int? id = null;
            using (var doc = await GetJsonAsync("https://www.steamgriddb.com/api/v2/search/autocomplete/" + Uri.EscapeDataString(name)))
            {
                // Only an exact title match: the top result for a name SteamGridDB doesn't know is often another game
                // (or a mod or tool that mentions it), and showing its art is worse than a plain tile.
                var wanted = UnifiedStore.Key(name);
                if (wanted.Length > 0 && doc != null && doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                    foreach (var r in data.EnumerateArray())
                    {
                        var found = r.TryGetProperty("name", out var n) ? n.GetString() : null;
                        if (found != null && UnifiedStore.Key(found) == wanted && r.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number)
                        {
                            id = idEl.GetInt32();
                            break;
                        }
                    }
                if (id == null && doc != null) DebugLogger.Log($"[Art] SteamGridDB has no exact match for \"{name}\"");
            }
            SgdbIds[name] = id;
            return id;
        }

        private static async Task<JsonDocument?> GetJsonAsync(string url)
        {
            if (ApiKey == null) return null;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
                using var res = await Http.SendAsync(req);
                if (!res.IsSuccessStatusCode)
                {
                    DebugLogger.Log($"[Art] SGDB {(int)res.StatusCode} for {url}");
                    return null;
                }
                return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Art] SGDB request failed: {ex.Message}");
                return null;
            }
        }

        // ── Files ───────────────────────────────────────────────────────

        private static async Task<bool> ExistsAsync(string url)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, url);
                using var res = await Http.SendAsync(req);
                return res.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        private static async Task<bool> DownloadAsync(string url, string file)
        {
            try
            {
                using var res = await Http.GetAsync(url);
                if (!res.IsSuccessStatusCode) return false;
                var tmp = file + ".tmp";
                await using (var fs = File.Create(tmp))
                    await res.Content.CopyToAsync(fs);
                File.Move(tmp, file, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Art] download {url} failed: {ex.Message}");
                return false;
            }
        }

        private static string CachePath(Game game, ArtKind kind) =>
            Path.Combine(CacheDir, Safe(game.Key) + "_" + kind.ToString().ToLowerInvariant());

        private static void DeleteCached(Game game, ArtKind kind)
        {
            var file = CachePath(game, kind);
            foreach (var f in new[] { file, file + "_local", file + ".miss" }) TryDelete(f);
        }

        private static void TryDelete(string f)
        {
            try { if (File.Exists(f)) File.Delete(f); } catch (Exception ex) { DebugLogger.Log($"[Art] can't delete {f}: {ex.Message}"); }
        }

        private static string OverrideKey(Game game, ArtKind kind) => game.Key + "|" + kind;

        private static Dictionary<string, string> Overrides
        {
            get
            {
                if (_overrides != null) return _overrides;
                try
                {
                    if (File.Exists(OverridesPath))
                        _overrides = JsonSerializer.Deserialize(File.ReadAllText(OverridesPath), ScarlettJsonContext.Default.DictionaryStringString);
                }
                catch { }
                return _overrides ??= new Dictionary<string, string>();
            }
        }

        private static void SaveOverrides()
        {
            try { File.WriteAllText(OverridesPath, JsonSerializer.Serialize(Overrides, ScarlettJsonContext.Default.DictionaryStringString)); }
            catch (Exception ex) { DebugLogger.Log($"[Art] save overrides failed: {ex.Message}"); }
        }

        private static string Safe(string key)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) key = key.Replace(c, '_');
            return key;
        }
    }
}
