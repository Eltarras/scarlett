using System;
using System.Collections.Generic;

namespace Scarlett.Models
{
    /// <summary>A game you can get from a store (Game Pass catalog or owned-but-not-installed).</summary>
    public sealed class StoreItem
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public GameSource Source { get; set; }
        public string? CoverUrl { get; set; }
        public string? HeroUrl { get; set; }
        /// <summary>URI that opens the store's install/download page for this game.</summary>
        public string InstallUri { get; set; } = "";
        /// <summary>Wide (roughly 16:9) art for store shelves.</summary>
        public string? WideUrl { get; set; }
        /// <summary>Shared by someone in your Steam Family, not one of your own games.</summary>
        public bool FamilyShared { get; set; }
        public string? Price { get; set; }
        public decimal? PriceAmount { get; set; }
        public bool IncludedWithGamePass { get; set; }
        public string? OriginalPrice { get; set; }
        public string? Description { get; set; }
        /// <summary>Where to buy it (opens the store at checkout).</summary>
        public string? CheckoutUri { get; set; }
        /// <summary>Genres (e.g. "Shooter", "Role playing"), where the store provides them.</summary>
        public List<string>? Categories { get; set; }
        public DateOnly? ReleaseDate { get; set; }
        /// <summary>When you last played it on any device (unix seconds), where the store says: Steam, for a game you own. 0: not known.</summary>
        public long LastPlayed { get; set; }
        /// <summary>A tile that opens a list rather than a game (a shelf's "View all"): there is no art to look for.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool OpensList { get; set; }
    }
}
