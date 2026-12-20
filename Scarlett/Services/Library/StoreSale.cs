using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// A game's discount as the Store shows it: on its tile (a pill beside the price), in the featured block and in the
    /// line beside the Store's title.
    /// </summary>
    /// <param name="Percent">How much is taken off, 1 to 100.</param>
    /// <param name="Price">The price now, as text; null when the deal didn't say.</param>
    /// <param name="Regular">The price before, as text; null when it isn't known or reads the same as the price now.</param>
    /// <param name="Source">The store with the price.</param>
    /// <param name="Local">
    /// The price is the store's own in your currency. False for a deal only CheapShark has told of so far (US dollars),
    /// which the game's own prices replace once they are fetched.
    /// </param>
    internal sealed record StoreSale(int Percent, string? Price, string? Regular, GameSource Source, bool Local)
    {
        /// <summary>
        /// The discount on a game's lowest price, or null when it isn't on sale. Once any store's price is known in your
        /// currency the lowest of them counts, as on the tile: a deal elsewhere that isn't the lowest price is no sale.
        /// Until then, the deal the game was listed for.
        /// </summary>
        /// <param name="stores">The storefronts the Store is narrowed to (<see cref="StoreFilter"/>): only their prices and deals count. None is every store.</param>
        public static StoreSale? Of(StoreGame game, IReadOnlyCollection<GameSource>? stores = null)
        {
            bool every = stores == null || stores.Count == 0;
            var best = every ? game.Cheapest : StoreFilter.Cheapest(game, stores!);
            if (best?.Price != null)
                // A discount that rounds to nothing (a cent off) is no sale.
                return FrontPicks.Discount(best.Price, best.Regular) is int percent and > 0
                    ? new StoreSale(percent, best.PriceText, best.RegularText != best.PriceText ? best.RegularText : null, best.Source, Local: true)
                    : null;
            return game.FeaturedDeal is { Savings: int savings and > 0 } deal && (every || stores!.Contains(deal.Source))
                ? new StoreSale(Math.Min(savings, 100), deal.Price, null, deal.Source, Local: false)
                : null;
        }

        /// <summary>The games on sale, each once by its key, the biggest discount first; games with the same discount keep their order.</summary>
        public static List<StoreGame> OnSale(IEnumerable<StoreGame> games, IReadOnlyCollection<GameSource>? stores = null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var found = new List<(StoreGame Game, int Percent)>();
            foreach (var game in games)
                if (seen.Add(game.Key) && Of(game, stores) is StoreSale sale) found.Add((game, sale.Percent));
            // OrderBy is stable: equal discounts stay as the shelves had them.
            return found.OrderByDescending(entry => entry.Percent).Select(entry => entry.Game).ToList();
        }

        /// <summary>How many of the games are on sale, each counted once by its key, and the biggest discount among them (0 with none).</summary>
        public static (int Count, int Best) Summary(IEnumerable<StoreGame> games, IReadOnlyCollection<GameSource>? stores = null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int count = 0, best = 0;
            foreach (var game in games)
            {
                if (!seen.Add(game.Key) || Of(game, stores) is not StoreSale sale) continue;
                count++;
                best = Math.Max(best, sale.Percent);
            }
            return (count, best);
        }
    }
}
