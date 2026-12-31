using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public class WindowStoreRulesTests
    {
        private static StoreGame Game(params StoreOffer[] offers)
        {
            var game = new StoreGame { Key = "game", Title = "Game" };
            game.Offers.AddRange(offers);
            return game;
        }

        private static StoreOffer Offer(GameSource source, decimal? price, decimal? regular = null) => new()
        {
            Source = source, Price = price, PriceText = price is { } p ? "$" + p : null, Regular = regular, RegularText = regular is { } r ? "$" + r : null,
        };

        [Fact]
        public void TheLowestPriceShowsWithItsOwnDiscount() =>
            Assert.Equal(new WindowPrice(50, "$40", "$20", false), WindowStoreRules.PriceOf(Game(Offer(GameSource.Epic, 30), Offer(GameSource.Steam, 20, 40))));

        [Fact]
        public void WithoutADiscountThereIsOnlyThePrice() =>
            Assert.Equal(new WindowPrice(null, null, "$20", false), WindowStoreRules.PriceOf(Game(Offer(GameSource.Steam, 20, 20))));

        [Fact]
        public void ADealsQuoteShowsUntilTheStoresHaveAnswered()
        {
            var game = Game(Offer(GameSource.Steam, null));
            game.FeaturedDeal = (GameSource.Steam, "$5", 75);
            Assert.Equal(new WindowPrice(75, null, "$5", false), WindowStoreRules.PriceOf(game));
            game.Offers[0].Price = 6;
            game.Offers[0].PriceText = "$6";
            Assert.Equal("$6", WindowStoreRules.PriceOf(game).Price);
        }

        [Fact]
        public void GamePassAloneSaysSoAndNothingIsNothing()
        {
            Assert.True(WindowStoreRules.PriceOf(Game(new StoreOffer { Source = GameSource.Xbox, GamePass = true, PriceText = "Game Pass" })).GamePass);
            Assert.Equal(default, WindowStoreRules.PriceOf(Game()));
        }

        private static GameCopy Copy(GameSource source, CopyState state, decimal? price = null) => new(source, state, null, null, Offer(source, price));

        [Theory]
        [InlineData(false, "Installed,Owned,OnConsole,5,20,none,GamePass")]
        [InlineData(true, "Installed,Owned,OnConsole,GamePass,5,20,none")]
        public void WhatYouHaveComesFirstThenThePagesOwnWay(bool gamePassFirst, string expected)
        {
            GameCopy[] copies = [Copy(GameSource.Xbox, CopyState.GamePass), Copy(GameSource.Gog, CopyState.NotOwned), Copy(GameSource.Steam, CopyState.NotOwned, 20),
                Copy(GameSource.Epic, CopyState.NotOwned, 5), Copy(GameSource.Xbox, CopyState.OnConsole), Copy(GameSource.Epic, CopyState.Owned), Copy(GameSource.Steam, CopyState.Installed)];
            Assert.Equal(expected, string.Join(",", WindowStoreRules.Order(copies, gamePassFirst)
                .Select(c => c.State == CopyState.NotOwned ? c.Offer!.Price is { } price ? price.ToString() : "none" : c.State.ToString())));
        }

        [Fact]
        public void ThePickedGameIsAskedAboutFirstTwoAtATimeAndEachOnce()
        {
            var games = Enumerable.Range(0, 4).Select(_ => Game()).ToArray();
            games[1].Enriched = true;
            var asked = new HashSet<StoreGame>();
            Assert.Equal([games[3], games[0]], WindowStoreRules.Next(games[3], games, asked));
            Assert.Equal([games[2]], WindowStoreRules.Next(games[3], games, asked));
            Assert.Empty(WindowStoreRules.Next(games[3], games, asked));
            Assert.Empty(WindowStoreRules.Next(null, [], asked));
        }
    }
}
