using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class SaleEventsTests
    {
        private static DateTimeOffset Utc(int year, int month, int day, int hour = 12) => new(year, month, day, hour, 0, 0, TimeSpan.Zero);

        [Fact]
        public void APublishedSaleRunsFromItsFirstMorningToItsLastWhateverIsDiscounted()
        {
            var sale = SaleEvents.Steam(Utc(2026, 12, 20), discounted: 0, priced: 10);
            Assert.NotNull(sale);
            Assert.Equal((GameSource.Steam, SaleSeason.Winter, true), (sale!.Store, sale.Season, sale.Dated));
            Assert.Equal("Steam Winter Sale", sale.Title);
            Assert.Equal(Utc(2027, 1, 4, 17), sale.Ends);

            // It starts and ends at 10 a.m. Pacific: not yet on the morning (UTC) of its first day, over by the evening of its last.
            Assert.Null(SaleEvents.Steam(Utc(2026, 12, 17, 17), 9, 10));
            Assert.NotNull(SaleEvents.Steam(Utc(2026, 12, 17, 18), 0, 10));
            Assert.NotNull(SaleEvents.Steam(Utc(2027, 1, 4, 16), 0, 10));
            Assert.Null(SaleEvents.Steam(Utc(2027, 1, 4, 17), 9, 10));
        }

        [Fact]
        public void EachPublishedSaleIsItsSeason()
        {
            Assert.Equal(SaleSeason.Spring, SaleEvents.Steam(Utc(2026, 3, 20), 0, 0)?.Season);
            Assert.Equal(SaleSeason.Summer, SaleEvents.Steam(Utc(2026, 7, 1), 0, 0)?.Season);
            Assert.Equal(SaleSeason.Autumn, SaleEvents.Steam(Utc(2026, 10, 5), 0, 0)?.Season);
            Assert.Equal(SaleSeason.Summer, SaleEvents.Steam(Utc(2027, 6, 30), 0, 0)?.Season);
            foreach (var (_, first, last) in SaleEvents.SteamPublished) Assert.True(first < last);
        }

        [Fact]
        public void BetweenPublishedSalesThereIsNoneHoweverMuchIsDiscounted()
        {
            Assert.Null(SaleEvents.Steam(Utc(2026, 11, 27), 10, 10));
            Assert.Null(SaleEvents.Steam(Utc(2027, 1, 5), 10, 10));
            // In the weeks a spring sale usually falls in, but outside the published one.
            Assert.Null(SaleEvents.Steam(Utc(2027, 3, 14), 10, 10));
        }

        [Fact]
        public void PastThePublishedSalesASeasonCountsOnlyWhileMostTopSellersAreDiscounted()
        {
            var winter = SaleEvents.Steam(Utc(2027, 12, 26), discounted: 6, priced: 10);
            Assert.Equal((SaleSeason.Winter, false), (winter!.Season, winter.Dated));
            // Over New Year it is still the sale that began in December.
            var january = SaleEvents.Steam(Utc(2028, 1, 3), 5, 10);
            Assert.Equal(SaleSeason.Winter, january!.Season);
            Assert.Equal(2027, january.Starts.Year);
            Assert.Equal(SaleSeason.Summer, SaleEvents.Steam(Utc(2028, 6, 28), 4, 8)?.Season);
            Assert.Equal(SaleSeason.Autumn, SaleEvents.Steam(Utc(2027, 10, 2), 7, 9)?.Season);

            // The season alone is no sale: fewer than half discounted, or too few to tell.
            Assert.Null(SaleEvents.Steam(Utc(2027, 12, 26), 4, 10));
            Assert.Null(SaleEvents.Steam(Utc(2027, 12, 26), 3, 3));
            // Nor are discounts outside the weeks a sale falls in.
            Assert.Null(SaleEvents.Steam(Utc(2027, 11, 5), 10, 10));
            Assert.Null(SaleEvents.Steam(Utc(2028, 1, 7), 10, 10));
        }

        [Fact]
        public void EachSeasonHasItsOwnTitle()
        {
            Assert.Equal("Steam Summer Sale", SaleEvents.Title(GameSource.Steam, SaleSeason.Summer));
            Assert.Equal(4, Enum.GetValues<SaleSeason>().Select(season => SaleEvents.Title(GameSource.Steam, season)).Distinct().Count());
        }
    }
}
