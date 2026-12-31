using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Scarlett.Services.Library
{
    /// <summary>What Microsoft's store catalogue said about an installed Store app (store-apps.json, by package family name).</summary>
    internal sealed class StoreAppAnswer
    {
        /// <summary>The Store's product, or null when the catalogue doesn't have the package.</summary>
        public string? ProductId { get; set; }
        public bool Game { get; set; }
        public DateTimeOffset AskedAt { get; set; }

        /// <summary>Whether to ask again: only about a package the catalogue didn't have. What a product is doesn't change.</summary>
        public bool Stale(DateTimeOffset now) => ProductId == null && now - AskedAt > TimeSpan.FromDays(7);
    }

    /// <summary>
    /// Which installed Store apps are games. A newer Xbox game carries a MicrosoftGame.config; an older one (UWP: Ori and
    /// the Blind Forest, Resident Evil 7) has nothing in its package that an ordinary app doesn't have too. Microsoft's
    /// store catalogue says it: every product is a "Game" or an "Application" there, by package family name and without a
    /// sign-in. Apart from <see cref="StoreApps"/>, which asks and remembers, so it can be tested.
    /// </summary>
    internal static class StoreAppKinds
    {
        /// <summary>Games Windows brings along: nobody chose to install them, so they don't come into the library by themselves.</summary>
        private static readonly HashSet<string> CameWithWindows = new(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft.MicrosoftSolitaireCollection_8wekyb3d8bbwe",
        };

        /// <summary>The Games section's own categories for what isn't a game (a launcher for Minecraft is under Tools).</summary>
        private static readonly HashSet<string> NoGames = new(StringComparer.OrdinalIgnoreCase) { "Tools", "Companion", "Video" };

        /// <summary>Whether the package can be an older Store game at all: from the Store, and an app of its own.</summary>
        public static bool MayBeGame(string family, bool fromStore, bool partOfAnother) =>
            fromStore && !partOfAnother && !CameWithWindows.Contains(family);

        /// <summary>
        /// The catalogue's page for a package. <paramref name="market"/> is the player's country; "neutral" also has what
        /// isn't sold there. In English, for the category's name.
        /// </summary>
        public static string Url(string family, string market) =>
            $"https://displaycatalog.mp.microsoft.com/v7.0/products/lookup?alternateId=PackageFamilyName&value={Uri.EscapeDataString(family)}"
            + $"&market={Uri.EscapeDataString(market)}&languages=en-us&fieldsTemplate=Details";

        /// <summary>What the catalogue's answer says about the package. Throws for one that isn't an answer.</summary>
        public static StoreAppAnswer Read(JsonElement answer, string family, DateTimeOffset now)
        {
            var products = answer.GetProperty("Products").EnumerateArray().Where(product => Is(product, family)).ToList();
            // A package can be sold as more than one product; one of them being the game settles it.
            var game = products.FirstOrDefault(IsGame);
            var found = game.ValueKind == JsonValueKind.Object ? game : products.FirstOrDefault();
            return new StoreAppAnswer
            {
                ProductId = found.ValueKind == JsonValueKind.Object ? Text(found, "ProductId") : null,
                Game = game.ValueKind == JsonValueKind.Object,
                AskedAt = now,
            };
        }

        /// <summary>
        /// The older Store games found that the player added by hand already, as a game or an app (Add a game → Store apps):
        /// theirs stays, with its art, play time and options, and the found one isn't listed until it is removed.
        /// </summary>
        public static List<Game> AddedByHand(IReadOnlyCollection<Game> found, IEnumerable<Game> manual)
        {
            if (!found.Any(game => game.OlderStoreGame)) return new();
            var own = manual.Select(LaunchIdentity.PackageFamily).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            return found.Where(game => game.OlderStoreGame && own.Contains(game.SourceId)).ToList();
        }

        private static bool Is(JsonElement product, string family) =>
            Text(product, "ProductId") is { Length: > 0 }
            && product.TryGetProperty("Properties", out var properties) && properties.ValueKind == JsonValueKind.Object
            && string.Equals(Text(properties, "PackageFamilyName"), family, StringComparison.OrdinalIgnoreCase);

        private static bool IsGame(JsonElement product) =>
            Text(product, "ProductKind") == "Game" && !NoGames.Contains(Text(product.GetProperty("Properties"), "Category") ?? "");

        private static string? Text(JsonElement of, string name) =>
            of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
