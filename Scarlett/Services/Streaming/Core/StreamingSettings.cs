using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Streaming
{
    /// <summary>Settings → Library → Streaming, as saved (part of the settings file).</summary>
    public sealed class StreamingSettings
    {
        /// <summary>Xbox Cloud Gaming routes. On unless turned off.</summary>
        public bool XboxCloud { get; set; } = true;
        /// <summary>Remote play from the player's own Xbox. On unless turned off.</summary>
        public bool XboxConsoles { get; set; } = true;
        /// <summary>The PlayStation's tile in the Library, while a remote play app is installed. On unless turned off.</summary>
        public bool PlayStation { get; set; } = true;
        /// <summary>The app that tile opens (<see cref="PlayStationApp.Id"/>), once the player picked one.</summary>
        public string? PlayStationApp { get; set; }
        /// <summary>GeForce NOW's tile in the Library, once the player switched it; until then it shows while NVIDIA's app is installed.</summary>
        public bool? GeForceNow { get; set; }
        /// <summary>Where that tile opens it, once picked: "app" or "web" (<see cref="Streaming.GeForceNow.AppTargetId"/>).</summary>
        public string? GeForceNowIn { get; set; }
        /// <summary>The PCs the player paired with (Scarlett Host). A new list for every change: other threads read it.</summary>
        public List<PairedHost> Hosts { get; set; } = new();
        /// <summary>What this device calls itself to those PCs: a random ID, made as the first one is paired.</summary>
        public string? ClientId { get; set; }
        /// <summary>
        /// This Scarlett starts a game it is sent scarlett://play/ for (<see cref="StreamLinks"/>), while streaming is on. For
        /// Scarlett Host on the same PC, which reads it in the settings file: an earlier Scarlett would only open.
        /// </summary>
        public bool PlaysLinks => true;
        /// <summary>The route each title was last streamed with (by <see cref="StreamTitle.Key"/>): the one press picks it first.</summary>
        public Dictionary<string, string> LastRoute { get; set; } = new();
    }

    /// <summary>A library title or a Store product as streaming sees it.</summary>
    internal static class StreamTitles
    {
        public static StreamTitle? From(LibraryEntry? entry, StoreGame? product)
        {
            string? name = entry?.MatchName is { Length: > 0 } match ? match : entry?.Name ?? product?.Title;
            if (string.IsNullOrWhiteSpace(name)) return null;
            var keys = new List<string>();
            var products = new List<string?>();
            bool game = product is not { IsGame: false };
            foreach (var g in entry?.Games ?? [])
            {
                keys.Add(g.Key);
                game &= !g.IsApp && g.Source != GameSource.Emulated;
                products.Add(XboxProduct(g, null, null));
            }
            foreach (var item in entry?.Owned ?? [])
            {
                if (item.Source == GameSource.Steam && item.Id.Length > 0) keys.Add("steam:" + item.Id);
                products.Add(XboxProduct(null, item, null));
            }
            if (product != null)
            {
                if (product.SteamAppId is { Length: > 0 } steam) keys.Add("steam:" + steam);
                // An offer that is only for sale has no item: its product is in the checkout link. A copy, as the Store's
                // details load on another thread.
                foreach (var offer in product.Offers.ToArray()) products.Add(XboxProduct(null, offer.Item, offer));
            }
            // Only there: its product is all there is to go by, so it can be tried in the cloud too.
            if (entry is { OnConsoleOnly: true, OnConsole.Item.Id: { Length: > 0 } console }) products.Add(console);
            return new StreamTitle(name, keys.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                products.OfType<string>().Distinct().ToArray(), game) { OnConsole = entry?.OnConsole };
        }

        /// <summary>The Microsoft Store product ID of an Xbox copy or offer, as its store page is found by; null for any other.</summary>
        private static string? XboxProduct(Game? game, StoreItem? item, StoreOffer? offer) =>
            StorePage.Of(GameSource.Xbox, "", game, item, offer)?.Id;
    }
}
