using Scarlett.Services.Downloads;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class LegendaryOwnedTests
    {
        private static string Game(string app, string title, string images) =>
            "{\"app_name\":\"" + app + "\",\"app_title\":\"" + title + "\",\"asset_infos\":{},\"base_urls\":[],\"metadata\":{\"title\":\"" + title
            + "\",\"keyImages\":[" + images + "]}}";

        private static string Image(string type, string url) =>
            "{\"type\":\"" + type + "\",\"url\":\"" + url + "\",\"width\":1200,\"height\":1600}";

        [Fact]
        public void AGameComesWithItsNameAndEpicsTallAndWideArt()
        {
            var list = LegendaryOwned.Parse("[" + Game("Flounder", "3 out of 10", string.Join(",",
                Image("DieselGameBox", "https://cdn1.epicgames.com/item/a/wide.jpg"),
                Image("DieselGameBoxTall", "https://cdn1.epicgames.com/item/a/tall.jpg"),
                Image("Thumbnail", "https://cdn1.epicgames.com/item/a/thumb.jpg"))) + "]");

            var game = Assert.Single(list);
            Assert.Equal(new LegendaryOwned.Entry("Flounder", "3 out of 10", "https://cdn1.epicgames.com/item/a/tall.jpg", "https://cdn1.epicgames.com/item/a/wide.jpg"), game);
        }

        [Fact]
        public void TheBoxArtIsPreferredWhateverOrderThePicturesComeIn()
        {
            var list = LegendaryOwned.Parse("[" + Game("a", "A", string.Join(",",
                Image("OfferImageTall", "https://e/offer-tall.jpg"), Image("DieselStoreFrontWide", "https://e/front-wide.jpg"),
                Image("DieselGameBoxTall", "https://e/box-tall.jpg"), Image("OfferImageWide", "https://e/offer-wide.jpg"))) + "]");

            Assert.Equal("https://e/box-tall.jpg", list[0].CoverUrl);
            Assert.Equal("https://e/offer-wide.jpg", list[0].HeroUrl);
        }

        [Fact]
        public void AGameWithoutPicturesStillComesWithItsName()
        {
            var list = LegendaryOwned.Parse("""
                [{"app_name":"plain","app_title":"Plain"},
                 {"app_name":"empty","app_title":"Empty","metadata":{"keyImages":[]}},
                 {"app_name":"odd","app_title":"Odd","metadata":{"keyImages":[{"type":"DieselGameBoxTall"},{"type":"DieselGameBox","url":""},{"type":"DieselGameBoxTall","url":"file:///c:/x.jpg"}]}},
                 {"app_name":"none","app_title":"None","metadata":null}]
                """);

            Assert.Equal(new[] { "plain", "empty", "odd", "none" }, list.Select(game => game.AppName));
            Assert.All(list, game => { Assert.Null(game.CoverUrl); Assert.Null(game.HeroUrl); });
        }

        [Fact]
        public void AnEntryWithoutAnAppNameOrATitleIsLeftOut()
        {
            var list = LegendaryOwned.Parse("""
                [{"app_name":"","app_title":"No app"}, {"app_name":"notitle"}, {"app_title":"No name"}, {"app_name":5,"app_title":"Number"},
                 "text", {"app_name":"ok","app_title":"OK"}]
                """);

            Assert.Equal("ok", Assert.Single(list).AppName);
        }

        [Fact]
        public void AnythingButAListGivesNoGames()
        {
            Assert.Empty(LegendaryOwned.Parse("{}"));
            Assert.Empty(LegendaryOwned.Parse("[]"));
        }
    }
}
