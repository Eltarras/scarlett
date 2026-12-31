using Scarlett.Services.Library;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>What a game of the Store shows under its cover in the window: a discount in percent, the price before it, and the price.</summary>
    internal readonly record struct WindowPrice(int? Percent, string? Regular, string? Price, bool GamePass);

    /// <summary>What the window's Store and Game Pass (WindowPage.Store.cs) say about a game. No XAML, so it can be tested.</summary>
    internal static class WindowStoreRules
    {
        /// <summary>
        /// The lowest price, as full screen's tiles have it: the cheapest offer with a price; else the deal the shelf came with, whose
        /// price is only a quote until the stores have been asked; else that it is part of Game Pass.
        /// </summary>
        internal static WindowPrice PriceOf(StoreGame game)
        {
            var best = game.Cheapest;
            if (best?.Price == null && game.FeaturedDeal is { Price: { } quoted } deal) return new(deal.Savings is > 0 ? deal.Savings : null, null, quoted, false);
            if (best == null) return default;
            if (best.GamePass && best.Price == null) return new(null, null, null, true);
            string? regular = best.RegularText != best.PriceText ? best.RegularText : null;
            return new(FrontPicks.Discount(best.Price, best.Regular), regular, best.PriceText, false);
        }

        /// <summary>
        /// The ways to have a game in the order the picked game lists them: what you have first; then, in the Store, what is for
        /// sale (cheapest first) with Game Pass under it, and in Game Pass the other way round. The first is the one that is picked.
        /// </summary>
        internal static List<GameCopy> Order(IEnumerable<GameCopy> copies, bool gamePassFirst) =>
            copies.OrderBy(copy => copy.State switch
            {
                CopyState.Installed => 0,
                CopyState.Owned => 1,
                CopyState.OnConsole => 2,
                CopyState.GamePass => gamePassFirst ? 3 : 6,
                _ => copy.Offer?.Price != null ? 4 : 5,
            }).ThenBy(copy => copy.Offer?.Price ?? 0).ToList();

        /// <summary>
        /// The next games to ask every store about: the picked one, then those on screen, two at a time so the price services
        /// aren't rushed. A game is asked about once, whether it was answered or not.
        /// </summary>
        internal static List<StoreGame> Next(StoreGame? picked, IEnumerable<StoreGame> onScreen, ISet<StoreGame> asked)
        {
            var next = new[] { picked }.Concat(onScreen).OfType<StoreGame>().Where(game => !game.Enriched && !asked.Contains(game)).Distinct().Take(2).ToList();
            foreach (var game in next) asked.Add(game);
            return next;
        }
    }
}
