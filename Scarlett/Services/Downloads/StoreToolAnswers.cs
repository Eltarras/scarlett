using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Scarlett.Services.Downloads
{
    /// <summary>What the Store's tool answers to a question, read from its result lines. Free of WinUI so it can be tested on its own.</summary>
    internal static class StoreToolAnswers
    {
        /// <summary>The package families of the product <c>show</c> was asked for; none when it doesn't say.</summary>
        public static List<string> Families(StoreToolReading? shown)
        {
            var families = new List<string>();
            foreach (var result in shown?.Results ?? Enumerable.Empty<JsonElement>())
                if (result.TryGetProperty("productDetails", out var product) && product.ValueKind == JsonValueKind.Object
                    && product.TryGetProperty("packageFamilyNames", out var names) && names.ValueKind == JsonValueKind.Array)
                    families.AddRange(names.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.String).Select(n => n.GetString()!).Where(n => n.Length > 0));
            return families;
        }

        /// <summary>
        /// The packages <c>updates</c> found an update for, by family, with the version installed. It only gives the version
        /// there is, not the new one or its size. Null when the tool didn't get through: not the same as none.
        /// </summary>
        public static Dictionary<string, string?>? Updates(StoreToolReading? answer)
        {
            if (answer?.Succeeded != true) return null;
            var updates = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in answer.Results)
                if (StoreToolReading.Text(item, "packageId") is { } family && StoreToolReading.Text(item, "status")?.EndsWith("UpdateAvailable", StringComparison.OrdinalIgnoreCase) == true)
                    updates[family] = StoreToolReading.Text(item, "version");
            return updates;
        }
    }
}
