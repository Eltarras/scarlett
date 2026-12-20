using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Streaming
{
    /// <summary>Settings → Streaming, as saved (part of the settings file).</summary>
    public sealed class StreamingSettings
    {
        /// <summary>Xbox Cloud Gaming routes (Game Pass Ultimate). On unless turned off.</summary>
        public bool XboxCloud { get; set; } = true;
        /// <summary>Remote play from the Xbox consoles on the Xbox account Scarlett is signed in to. On unless turned off.</summary>
        public bool XboxConsoles { get; set; } = true;
        /// <summary>PlayStation remote play through chiaki-ng. Off until a console is set up.</summary>
        public bool PlayStation { get; set; }
        public List<PlayStationConsole> PlayStationConsoles { get; set; } = new();
        /// <summary>chiaki-ng uses a DualSense's haptics and adaptive triggers when streaming from a PS5.</summary>
        public bool DualSenseHaptics { get; set; } = true;
        /// <summary>Gaming PCs running Scarlett Host that this handheld paired with.</summary>
        public List<PairedHost> Hosts { get; set; } = new();
        /// <summary>This handheld's ID towards hosts, made once.</summary>
        public string ClientId { get; set; } = "";
        /// <summary>The route each title was last streamed with (by <see cref="StreamTitle.Key"/>): the one press picks it first.</summary>
        public Dictionary<string, string> LastRoute { get; set; } = new();
    }

    /// <summary>A library title or a Store product as the streaming providers see it.</summary>
    internal static class StreamTitles
    {
        public static StreamTitle? From(LibraryEntry? entry, StoreGame? product)
        {
            string? name = entry?.MatchName ?? entry?.Name ?? product?.Title;
            if (string.IsNullOrWhiteSpace(name)) return null;
            var keys = new List<string>();
            var products = new List<string>();
            bool app = false, emulated = false;
            if (entry != null)
            {
                foreach (var g in entry.Games)
                {
                    keys.Add(g.Key);
                    app |= g.IsApp;
                    emulated |= g.Source == GameSource.Emulated;
                    if (g.Source == GameSource.Xbox && !string.IsNullOrEmpty(g.StoreId)) products.Add(g.StoreId);
                }
                foreach (var o in entry.Owned)
                {
                    if (o.Source == GameSource.Steam && o.Id.Length > 0) keys.Add("steam:" + o.Id);
                    if (o.Source == GameSource.Xbox && o.Id.Length > 0) products.Add(o.Id);
                }
            }
            if (product != null)
            {
                if (product.SteamAppId is { Length: > 0 } steam) keys.Add("steam:" + steam);
                foreach (var o in product.Offers)
                    if (o.Source == GameSource.Xbox && o.Item?.Id is { Length: > 0 } id) products.Add(id);
                app |= product.IsHardware || product.IsAddOn;
            }
            return new StreamTitle(name,
                keys.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                products.Select(p => p.Trim().ToUpperInvariant()).Distinct().ToArray(),
                IsGame: !app && !emulated);
        }
    }
}
