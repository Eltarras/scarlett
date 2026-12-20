using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class StoreFilterTests
    {
        private static readonly GameSource[] None = Array.Empty<GameSource>();

        private static StoreGame Game(string key, params (GameSource Source, decimal? Price, decimal? Regular)[] offers)
        {
            var game = new StoreGame { Key = key, Title = key };
            foreach (var (source, price, regular) in offers)
            {
                var offer = game.Offer(source);
                offer.Price = price;
                offer.PriceText = price?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                offer.Regular = regular;
                offer.RegularText = regular?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            }
            return game;
        }

        [Fact]
        public void AGameStaysForAStoreThatSellsItOrHasItsDeal()
        {
            var both = Game("hades", (GameSource.Steam, 20m, 20m), (GameSource.Gog, 10m, 20m));
            var steamOnly = Game("portal", (GameSource.Steam, 10m, 10m));
            // Listed for a GOG deal, with only its Steam page known so far.
            var deal = Game("witcher", (GameSource.Steam, null, null));
            deal.FeaturedDeal = (GameSource.Gog, "$4.99", 75);

            Assert.True(StoreFilter.Sells(steamOnly, None));
            Assert.True(StoreFilter.Sells(both, new[] { GameSource.Gog }));
            Assert.False(StoreFilter.Sells(steamOnly, new[] { GameSource.Gog }));
            Assert.True(StoreFilter.Sells(steamOnly, new[] { GameSource.Gog, GameSource.Steam }));
            Assert.True(StoreFilter.Sells(deal, new[] { GameSource.Gog }));
            Assert.False(StoreFilter.Sells(deal, new[] { GameSource.Epic }));
        }

        [Fact]
        public void TheBestOfferIsTheLowestAmongThePickedStores()
        {
            var game = Game("hades", (GameSource.Steam, 20m, 20m), (GameSource.Gog, 10m, 20m), (GameSource.Epic, 15m, 20m));
            Assert.Same(game.Cheapest, StoreFilter.Cheapest(game, None));
            Assert.Equal(GameSource.Gog, StoreFilter.Cheapest(game, None)!.Source);
            Assert.Equal(GameSource.Steam, StoreFilter.Cheapest(game, new[] { GameSource.Steam })!.Source);
            Assert.Equal(GameSource.Epic, StoreFilter.Cheapest(game, new[] { GameSource.Steam, GameSource.Epic })!.Source);
            Assert.Null(StoreFilter.Cheapest(game, new[] { GameSource.Xbox }));

            // Without a price there, Game Pass counts before a store that is only known to list it.
            var included = Game("halo", (GameSource.Steam, 40m, 40m), (GameSource.Xbox, null, null));
            included.Offers[1].GamePass = true;
            Assert.True(StoreFilter.Cheapest(included, new[] { GameSource.Xbox })!.GamePass);
        }

        [Fact]
        public void TheSaleIsThePickedStoresOwn()
        {
            // GOG has the lowest price and the discount; Steam sells at full price.
            var game = Game("hades", (GameSource.Steam, 20m, 20m), (GameSource.Gog, 10m, 20m));
            Assert.Equal(50, StoreSale.Of(game)!.Percent);
            Assert.Equal(50, StoreSale.Of(game, None)!.Percent);
            Assert.Null(StoreSale.Of(game, new[] { GameSource.Steam }));
            Assert.Equal(GameSource.Gog, StoreSale.Of(game, new[] { GameSource.Gog })!.Source);

            // A deal at GOG on a game whose Steam price is known and full: all stores show Steam's price and no sale,
            // GOG alone shows the deal it was listed for.
            var deal = Game("witcher", (GameSource.Steam, 30m, 30m));
            deal.FeaturedDeal = (GameSource.Gog, "$4.99", 75);
            Assert.Null(StoreSale.Of(deal));
            Assert.Equal(new StoreSale(75, "$4.99", null, GameSource.Gog, Local: false), StoreSale.Of(deal, new[] { GameSource.Gog }));
            Assert.Null(StoreSale.Of(deal, new[] { GameSource.Steam }));
        }

        [Fact]
        public void EverySaleIsListedOnceTheBiggestDiscountFirst()
        {
            var half = Game("half", (GameSource.Steam, 10m, 20m));
            var full = Game("full", (GameSource.Steam, 20m, 20m));
            var most = Game("most", (GameSource.Gog, 5m, 20m));
            var alsoHalf = Game("alsohalf", (GameSource.Epic, 15m, 30m));
            var again = Game("half", (GameSource.Steam, 10m, 20m));

            Assert.Equal(new[] { most, half, alsoHalf }, StoreSale.OnSale(new[] { half, full, most, alsoHalf, again }));
            Assert.Equal(new[] { half }, StoreSale.OnSale(new[] { half, full, most, alsoHalf }, new[] { GameSource.Steam }));
            Assert.Equal((1, 75), StoreSale.Summary(new[] { half, full, most, alsoHalf }, new[] { GameSource.Gog }));
        }

        [Fact]
        public void AStoreGetsAChipWhenItSellsSomethingAndThereIsAChoice()
        {
            var deal = Game("witcher", (GameSource.Steam, null, null));
            deal.FeaturedDeal = (GameSource.Gog, "$4.99", 75);
            var games = new[] { Game("halo", (GameSource.Xbox, 40m, 40m)), deal };
            Assert.Equal(new[] { GameSource.Steam, GameSource.Gog, GameSource.Xbox }, StoreFilter.Choices(games));
            // One store alone is nothing to narrow.
            Assert.Empty(StoreFilter.Choices(games.Take(1)));
            Assert.Empty(StoreFilter.Choices(Array.Empty<StoreGame>()));
        }
    }
}
