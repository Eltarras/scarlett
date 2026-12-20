using Scarlett.Models;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// The Store narrowed to the storefronts the player picked: which games stay, and which of a game's prices its tile
    /// shows. No store picked is every store.
    /// </summary>
    internal static class StoreFilter
    {
        /// <summary>The storefronts that can be picked, in the order their chips come.</summary>
        public static readonly IReadOnlyList<GameSource> Stores = new[] { GameSource.Steam, GameSource.Epic, GameSource.Gog, GameSource.Xbox };

        /// <summary>
        /// The game is sold (or given, or included) by one of the stores: it has an offer there, or the deal it was listed
        /// for is there. A game whose other stores haven't been looked up yet only counts for the ones known so far.
        /// </summary>
        public static bool Sells(StoreGame game, IReadOnlyCollection<GameSource> stores) =>
            stores.Count == 0 || game.Offers.Any(offer => stores.Contains(offer.Source))
            || (game.FeaturedDeal is { } deal && stores.Contains(deal.Source));

        /// <summary>The game's best offer among the stores, picked as <see cref="StoreGame.Cheapest"/> picks among all of them; null when none of them has one.</summary>
        public static StoreOffer? Cheapest(StoreGame game, IReadOnlyCollection<GameSource> stores)
        {
            if (stores.Count == 0) return game.Cheapest;
            var offers = game.Offers.Where(offer => stores.Contains(offer.Source)).ToList();
            return offers.Where(offer => offer.Price != null).OrderBy(offer => offer.Price).FirstOrDefault()
                ?? offers.FirstOrDefault(offer => offer.GamePass) ?? offers.FirstOrDefault();
        }

        /// <summary>The stores worth a chip: those that sell at least one of the games, in <see cref="Stores"/>' order. None when only one does, since there is nothing to narrow.</summary>
        public static List<GameSource> Choices(IEnumerable<StoreGame> games)
        {
            var found = new HashSet<GameSource>();
            foreach (var game in games)
            {
                foreach (var offer in game.Offers) found.Add(offer.Source);
                if (game.FeaturedDeal is { } deal) found.Add(deal.Source);
            }
            var choices = Stores.Where(found.Contains).ToList();
            return choices.Count > 1 ? choices : new List<GameSource>();
        }
    }
}
