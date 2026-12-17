using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// What is known about a game's own page in one store (Steam, Xbox, Epic Games or GOG): enough to make the links that
    /// open it (<see cref="StorePage.Links"/>).
    /// </summary>
    public sealed record StorePageInfo(GameSource Source, string Title)
    {
        /// <summary>The Steam app ID, the Xbox (Microsoft Store) product ID or the GOG product ID.</summary>
        public string? Id { get; init; }

        /// <summary>An Xbox game with no product ID: its package family name, which the Microsoft Store also finds.</summary>
        public string? PackageFamily { get; init; }

        /// <summary>
        /// A web link known for it: the store's own page, or a deal site's link that leads there (CheapShark, IsThereAnyDeal).
        /// </summary>
        public string? Web { get; init; }
    }

    /// <summary>
    /// A game's own page in its store, for "View on {store}": which store copy has one (<see cref="Of"/>), the links that
    /// open it, the store's app first and its web page after (<see cref="Links"/>), and the look-ups that find a page
    /// address Scarlett doesn't keep (<see cref="CompleteAsync"/>). Opening them is the shell's (StorePageOpener).
    /// </summary>
    public static class StorePage
    {
        public const string SteamWeb = "https://store.steampowered.com/app/", EpicWeb = "https://store.epicgames.com/p/",
            XboxWeb = "https://apps.microsoft.com/detail/";

        /// <summary>The stores that have a page per game. Games added by hand and emulated ones have none.</summary>
        public static bool Has(GameSource source) => source is GameSource.Steam or GameSource.Xbox or GameSource.Epic or GameSource.Gog;

        /// <summary>
        /// The page of one copy of a game in <paramref name="source"/>, from whatever that copy has: the installed game, the
        /// store's item, the offer (its checkout link) and, for Steam, the Store's app ID for the title. Null when the store
        /// has no page per game, or nothing says which page it is.
        /// </summary>
        public static StorePageInfo? Of(GameSource source, string title, Game? game = null, StoreItem? item = null,
            StoreOffer? offer = null, string? steamAppId = null)
        {
            if (!Has(source)) return null;
            if (game?.Source != source) game = null;
            if (item?.Source != source) item = null;
            if (offer?.Source != source) offer = null;
            title = (title ?? "").Trim();
            string? checkout = offer?.CheckoutUri ?? item?.CheckoutUri;
            switch (source)
            {
                case GameSource.Steam:
                    {
                        var id = new[] { game?.SourceId, item?.Id, SteamIdIn(checkout), steamAppId }.FirstOrDefault(IsNumber);
                        return id == null ? null : new StorePageInfo(source, title) { Id = id };
                    }
                case GameSource.Xbox:
                    {
                        var id = new[] { game?.StoreId, item?.Id, XboxIdIn(checkout) }.FirstOrDefault(IsProductId);
                        var family = game?.SourceId is { Length: > 0 } pfn && pfn.Contains('_') ? pfn : null;
                        if (id == null && family == null) return null;
                        return new StorePageInfo(source, title) { Id = id?.ToUpperInvariant(), PackageFamily = id == null ? family : null };
                    }
                case GameSource.Gog:
                    {
                        var id = IsNumber(game?.SourceId) ? game!.SourceId : IsNumber(item?.Id) ? item!.Id : null;
                        var web = WebIn(checkout);
                        if (id == null && web == null && title.Length == 0) return null;
                        return new StorePageInfo(source, title) { Id = id, Web = web };
                    }
                default: // Epic
                    {
                        var web = WebIn(checkout);
                        // The store's front page (a free game with no page of its own) isn't the game's: search for it instead.
                        if (web != null && EpicSlug(web) == null && IsHost(new Uri(web), "epicgames.com")) web = null;
                        if (web == null && title.Length == 0) return null;
                        return new StorePageInfo(source, title) { Web = web };
                    }
            }
        }

        /// <summary>
        /// The links that open the page, to be tried in order until one opens: the store's app first (Steam, the Xbox app then
        /// the Microsoft Store, the Epic Games launcher), then its web page. GOG is web only, as Galaxy's store is a web view
        /// that is hard to use with a controller. Without an address for the page, the store's search for the title.
        /// </summary>
        public static IReadOnlyList<string> Links(StorePageInfo info)
        {
            var links = new List<string>();
            switch (info.Source)
            {
                case GameSource.Steam when info.Id != null:
                    links.Add("steam://store/" + info.Id);
                    links.Add(SteamWeb + info.Id + "/");
                    break;
                case GameSource.Xbox when info.Id != null:
                    links.Add("msxbox://game/?productId=" + info.Id);
                    links.Add("ms-windows-store://pdp/?productid=" + info.Id);
                    links.Add(XboxWeb + info.Id);
                    break;
                case GameSource.Xbox when info.PackageFamily != null:
                    links.Add("ms-windows-store://pdp/?PFN=" + Uri.EscapeDataString(info.PackageFamily));
                    break;
                case GameSource.Epic:
                    if (EpicSlug(info.Web) is { } slug)
                    {
                        links.Add("com.epicgames.launcher://store/p/" + slug);
                        links.Add(EpicWeb + slug);
                    }
                    else if (info.Web != null) links.Add(info.Web);
                    else if (info.Title.Length > 0) links.Add("https://store.epicgames.com/browse?q=" + Uri.EscapeDataString(info.Title));
                    break;
                case GameSource.Gog:
                    if (info.Web != null) links.Add(info.Web);
                    else if (info.Title.Length > 0) links.Add("https://www.gog.com/en/games?query=" + Uri.EscapeDataString(info.Title));
                    break;
            }
            return links;
        }

        /// <summary>
        /// Finds a page address Scarlett doesn't keep, once, when the page is asked for (never while a shelf loads):
        /// <list type="bullet">
        /// <item>Epic with only a deal site's link: the link is followed to the store's own page, for its slug (the launcher's
        /// store needs it).</item>
        /// <item>GOG with only the product ID (a library game): GOG's product record gives the page.</item>
        /// </list>
        /// Anything that fails leaves <paramref name="info"/> as it was: its links then fall back to the deal link or a search.
        /// </summary>
        public static async Task<StorePageInfo> CompleteAsync(StorePageInfo info, HttpClient http, CancellationToken cancel = default)
        {
            try
            {
                if (info.Source == GameSource.Epic && info.Web != null && EpicSlug(info.Web) == null)
                {
                    using var res = await http.GetAsync(info.Web, HttpCompletionOption.ResponseHeadersRead, cancel);
                    var final = res.RequestMessage?.RequestUri?.AbsoluteUri;
                    if (EpicSlug(final) is { } slug) return info with { Web = EpicWeb + slug };
                }
                else if (info.Source == GameSource.Gog && info.Web == null && info.Id != null)
                {
                    var json = await http.GetStringAsync("https://api.gog.com/products/" + info.Id, cancel);
                    if (GogPage(json) is { } page) return info with { Web = page };
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or UriFormatException)
            {
                DebugLogger.Log($"[StorePage] {info.Source} look-up failed: {ex.GetType().Name}");
            }
            return info;
        }

        /// <summary>The page in GOG's product record (<c>api.gog.com/products/{id}</c>): its product card, else made from its slug.</summary>
        public static string? GogPage(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return null;
                if (root.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Object
                    && links.TryGetProperty("product_card", out var card) && card.ValueKind == JsonValueKind.String
                    && WebIn(card.GetString()) is { } page && IsHost(new Uri(page), "gog.com"))
                    return page;
                if (root.TryGetProperty("slug", out var slug) && slug.ValueKind == JsonValueKind.String && slug.GetString() is { Length: > 0 } s)
                    return "https://www.gog.com/en/game/" + Uri.EscapeDataString(s);
            }
            catch (JsonException) { }
            return null;
        }

        /// <summary>The product slug in an Epic Games Store page link (<c>store.epicgames.com/{locale}/p/{slug}</c>), or null.</summary>
        public static string? EpicSlug(string? link)
        {
            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
            if (!IsHost(uri, "store.epicgames.com") && !IsHost(uri, "www.epicgames.com")) return null;
            var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            int p = Array.IndexOf(parts, "p");
            if (p < 0 || p + 1 >= parts.Length) return null;
            var slug = Uri.UnescapeDataString(parts[p + 1]);
            return slug.Length > 0 && slug.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? slug : null;
        }

        /// <summary>The Steam app ID in a Steam store link (<c>steam://store/{id}</c>), or null.</summary>
        private static string? SteamIdIn(string? link) =>
            link != null && link.StartsWith("steam://store/", StringComparison.OrdinalIgnoreCase) ? link["steam://store/".Length..].Trim('/') : null;

        /// <summary>The product ID in a Microsoft Store or Xbox app link (<c>…productid={id}</c>), or null.</summary>
        private static string? XboxIdIn(string? link)
        {
            if (link == null) return null;
            int at = link.IndexOf("productid=", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return null;
            var id = link[(at + "productid=".Length)..];
            int end = id.IndexOf('&');
            return end < 0 ? id : id[..end];
        }

        /// <summary>A web (https) link, or null.</summary>
        private static string? WebIn(string? link) =>
            Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri.AbsoluteUri : null;

        private static bool IsHost(Uri uri, string host) =>
            uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase);

        private static bool IsNumber(string? s) => !string.IsNullOrEmpty(s) && s.Length <= 12 && s.All(char.IsAsciiDigit);

        /// <summary>A Microsoft Store product ID ("9NBLGGH4R315", "BWDFS4VVJ6F5"): twelve letters and digits.</summary>
        private static bool IsProductId(string? s) => s is { Length: 12 } && s.All(char.IsAsciiLetterOrDigit);
    }
}
