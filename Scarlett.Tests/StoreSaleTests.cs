using Scarlett.Models;
using Scarlett.Services.Library;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class StoreSaleTests
    {
        private static StoreGame Game(string key, params (GameSource Source, decimal? Price, decimal? Regular)[] offers)
        {
            var game = new StoreGame { Key = key, Title = key };
            foreach (var (source, price, regular) in offers)
            {
                var offer = game.Offer(source);
                offer.Price = price;
                offer.PriceText = price is decimal now ? "€" + now.ToString("0.00", CultureInfo.InvariantCulture) : null;
                offer.Regular = regular;
                offer.RegularText = regular is decimal before ? "€" + before.ToString("0.00", CultureInfo.InvariantCulture) : null;
            }
            return game;
        }

        [Fact]
        public void TheSaleIsTheDiscountOnTheLowestPrice()
        {
            var sale = StoreSale.Of(Game("hades", (GameSource.Steam, 24.99m, 24.99m), (GameSource.Gog, 9.99m, 24.99m)));
            Assert.Equal(new StoreSale(60, "€9.99", "€24.99", GameSource.Gog, Local: true), sale);
        }

        [Fact]
        public void ADiscountElsewhereThatIsNotTheLowestPriceIsNoSale()
        {
            // GOG takes 10% off a higher price: the tile shows Steam's, which is its regular price.
            Assert.Null(StoreSale.Of(Game("celeste", (GameSource.Steam, 10m, 10m), (GameSource.Gog, 18m, 20m))));
        }

        [Fact]
        public void FullPriceFreeAndUnknownPricesAreNoSale()
        {
            Assert.Null(StoreSale.Of(Game("full", (GameSource.Steam, 59.99m, 59.99m))));
            Assert.Null(StoreSale.Of(Game("no-regular", (GameSource.Steam, 59.99m, null))));
            // A cent off rounds to 0%.
            Assert.Null(StoreSale.Of(Game("a-cent", (GameSource.Steam, 59.98m, 59.99m))));
            // Free now on Epic: its tile says so; it is not a discount to work out.
            Assert.Null(StoreSale.Of(Game("free", (GameSource.Epic, 0m, 19.99m))));
            Assert.Null(StoreSale.Of(Game("unknown", (GameSource.Steam, null, null))));
            Assert.Null(StoreSale.Of(new StoreGame { Key = "bare", Title = "bare" }));
        }

        [Fact]
        public void ARegularPriceThatReadsTheSameIsLeftOut()
        {
            var game = Game("rounded", (GameSource.Steam, 5m, 10m));
            game.Offers[0].RegularText = game.Offers[0].PriceText;
            var sale = StoreSale.Of(game);
            Assert.Equal(50, sale?.Percent);
            Assert.Null(sale!.Regular);
        }

        [Fact]
        public void UntilPricesAreFetchedTheListedDealCounts()
        {
            var game = Game("deal", (GameSource.Steam, null, null));
            game.FeaturedDeal = (GameSource.Gog, "US$4.99", 75);
            Assert.Equal(new StoreSale(75, "US$4.99", null, GameSource.Gog, Local: false), StoreSale.Of(game));

            // A deal with no offer at all yet (another store's, without a Steam ID) still counts.
            var bare = new StoreGame { Key = "bare", Title = "bare", FeaturedDeal = (GameSource.Epic, null, 50) };
            Assert.Equal(50, StoreSale.Of(bare)?.Percent);

            // Once a price is known in your currency it decides: here the game is no longer on sale.
            game.Offers[0].Price = game.Offers[0].Regular = 19.99m;
            Assert.Null(StoreSale.Of(game));

            // A deal that takes nothing off is none.
            var nothing = new StoreGame { Key = "nothing", Title = "nothing", FeaturedDeal = (GameSource.Steam, "US$10.00", 0) };
            Assert.Null(StoreSale.Of(nothing));
        }

        [Fact]
        public void TheSummaryCountsEachGameOnSaleOnceWithTheBiggestDiscount()
        {
            var games = new[]
            {
                Game("a", (GameSource.Steam, 5m, 20m)),      // 75%
                Game("b", (GameSource.Steam, 15m, 20m)),     // 25%
                Game("c", (GameSource.Steam, 20m, 20m)),     // full price
                Game("A", (GameSource.Steam, 2m, 20m)),      // the same game again on another shelf
            };
            Assert.Equal((2, 75), StoreSale.Summary(games));
            Assert.Equal((0, 0), StoreSale.Summary(games.Skip(2).Take(1)));
            Assert.Equal((0, 0), StoreSale.Summary(Enumerable.Empty<StoreGame>()));
        }
    }
}
