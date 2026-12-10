using System.Collections.Generic;
using System.Text.Json;

namespace Scarlett.Services.Downloads
{
    /// <summary>
    /// The games Legendary lists for the signed-in Epic account (<c>legendary list-games --json</c>): each with its name
    /// and the art Epic keeps for it. Without the art's addresses an owned game's cover has to be searched for by name,
    /// which is slow and finds nothing for many of them.
    /// </summary>
    internal static class LegendaryOwned
    {
        /// <param name="CoverUrl">Epic's tall box art, or null when the game has none.</param>
        /// <param name="HeroUrl">Epic's wide box art, or null when the game has none.</param>
        internal readonly record struct Entry(string AppName, string Title, string? CoverUrl, string? HeroUrl);

        // The kinds of picture Epic keeps for a game, best first. Most games have the first of each.
        private static readonly string[] Tall = { "DieselGameBoxTall", "OfferImageTall", "DieselStoreFrontTall" };
        private static readonly string[] Wide = { "DieselGameBox", "OfferImageWide", "DieselStoreFrontWide" };

        /// <summary>Reads the list. A game without a name is left out; one without pictures comes with no addresses.</summary>
        internal static List<Entry> Parse(string json)
        {
            var list = new List<Entry>();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var game in doc.RootElement.EnumerateArray())
            {
                if (Text(game, "app_name") is not { Length: > 0 } appName || Text(game, "app_title") is not { Length: > 0 } title) continue;
                list.Add(new Entry(appName, title, Picture(game, Tall), Picture(game, Wide)));
            }
            return list;
        }

        private static string? Picture(JsonElement game, string[] kinds)
        {
            if (game.ValueKind != JsonValueKind.Object || !game.TryGetProperty("metadata", out var metadata) || metadata.ValueKind != JsonValueKind.Object
                || !metadata.TryGetProperty("keyImages", out var images) || images.ValueKind != JsonValueKind.Array) return null;
            foreach (var kind in kinds)
                foreach (var image in images.EnumerateArray())
                    if (Text(image, "type") == kind && Text(image, "url") is { Length: > 0 } url
                        && url.StartsWith("https://", System.StringComparison.OrdinalIgnoreCase))
                        return url;
            return null;
        }

        private static string? Text(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
    }
}
