using Scarlett.Models;
using Scarlett.Services.Library;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Scarlett.Tests
{
    public class StorePageTests
    {
        // ── Which page ──────────────────────────────────────────────────

        [Fact]
        public void A_Steam_page_comes_from_the_installed_game_the_owned_item_the_offer_or_the_titles_app_ID()
        {
            Assert.Equal("292030", StorePage.Of(GameSource.Steam, "The Witcher 3", game: new Game { Source = GameSource.Steam, SourceId = "292030" })!.Id);
            Assert.Equal("292030", StorePage.Of(GameSource.Steam, "The Witcher 3", item: new StoreItem { Source = GameSource.Steam, Id = "292030" })!.Id);
            Assert.Equal("292030", StorePage.Of(GameSource.Steam, "The Witcher 3", offer: new StoreOffer { Source = GameSource.Steam, CheckoutUri = "steam://store/292030" })!.Id);
            Assert.Equal("292030", StorePage.Of(GameSource.Steam, "The Witcher 3", steamAppId: "292030")!.Id);
        }

        [Fact]
        public void A_Steam_copy_with_no_app_ID_has_no_page()
        {
            Assert.Null(StorePage.Of(GameSource.Steam, "The Witcher 3"));
            Assert.Null(StorePage.Of(GameSource.Steam, "Shortcut", game: new Game { Source = GameSource.Steam, SourceId = "not-an-id" }));
        }

        [Fact]
        public void Another_stores_records_are_not_taken_for_this_one()
        {
            // A Game Pass item's ID is a Microsoft Store product ID, not a Steam app ID.
            var gamePass = new StoreItem { Source = GameSource.Xbox, Id = "9NBLGGH4R315" };
            Assert.Null(StorePage.Of(GameSource.Steam, "Halo", item: gamePass));
            Assert.Equal("9NBLGGH4R315", StorePage.Of(GameSource.Xbox, "Halo", item: gamePass)!.Id);
        }

        [Fact]
        public void An_Xbox_page_uses_the_product_ID_and_else_the_package_family()
        {
            var withId = new Game { Source = GameSource.Xbox, SourceId = "Microsoft.Halo_8wekyb3d8bbwe", StoreId = "9nblggh4r315" };
            var info = StorePage.Of(GameSource.Xbox, "Halo", game: withId)!;
            Assert.Equal("9NBLGGH4R315", info.Id);
            Assert.Null(info.PackageFamily);

            var noId = new Game { Source = GameSource.Xbox, SourceId = "Microsoft.Halo_8wekyb3d8bbwe" };
            info = StorePage.Of(GameSource.Xbox, "Halo", game: noId)!;
            Assert.Null(info.Id);
            Assert.Equal("Microsoft.Halo_8wekyb3d8bbwe", info.PackageFamily);

            Assert.Equal("9NBLGGH4R315", StorePage.Of(GameSource.Xbox, "Halo",
                offer: new StoreOffer { Source = GameSource.Xbox, CheckoutUri = "ms-windows-store://pdp/?productid=9NBLGGH4R315" })!.Id);
        }

        [Theory]
        [InlineData(GameSource.Manual)]
        [InlineData(GameSource.Emulated)]
        public void Games_added_by_hand_and_emulated_games_have_no_page(GameSource source)
        {
            Assert.False(StorePage.Has(source));
            Assert.Null(StorePage.Of(source, "Tetris", game: new Game { Source = source, SourceId = "C:/roms/tetris.gb" }));
        }

        [Fact]
        public void An_Epic_free_game_with_no_page_of_its_own_is_searched_for_by_title()
        {
            var info = StorePage.Of(GameSource.Epic, "Brotato", offer: new StoreOffer { Source = GameSource.Epic, CheckoutUri = "https://store.epicgames.com/" })!;
            Assert.Null(info.Web);
            Assert.Equal(new[] { "https://store.epicgames.com/browse?q=Brotato" }, StorePage.Links(info));
        }

        // ── The links, app first ────────────────────────────────────────

        [Fact]
        public void Steam_opens_the_client_first_and_the_web_page_after()
        {
            Assert.Equal(new[] { "steam://store/292030", "https://store.steampowered.com/app/292030/" },
                StorePage.Links(new StorePageInfo(GameSource.Steam, "The Witcher 3") { Id = "292030" }));
        }

        [Fact]
        public void Xbox_opens_the_Xbox_app_then_the_Microsoft_Store_then_the_web()
        {
            Assert.Equal(new[]
                {
                    "msxbox://game/?productId=9NBLGGH4R315",
                    "ms-windows-store://pdp/?productid=9NBLGGH4R315",
                    "https://apps.microsoft.com/detail/9NBLGGH4R315",
                },
                StorePage.Links(new StorePageInfo(GameSource.Xbox, "Halo") { Id = "9NBLGGH4R315" }));
            Assert.Equal(new[] { "ms-windows-store://pdp/?PFN=Microsoft.Halo_8wekyb3d8bbwe" },
                StorePage.Links(new StorePageInfo(GameSource.Xbox, "Halo") { PackageFamily = "Microsoft.Halo_8wekyb3d8bbwe" }));
        }

        [Fact]
        public void Epic_with_a_store_page_opens_the_launcher_first()
        {
            var info = StorePage.Of(GameSource.Epic, "Hades",
                offer: new StoreOffer { Source = GameSource.Epic, CheckoutUri = "https://store.epicgames.com/en-US/p/hades" })!;
            Assert.Equal(new[] { "com.epicgames.launcher://store/p/hades", "https://store.epicgames.com/p/hades" }, StorePage.Links(info));
        }

        [Fact]
        public void A_deal_link_is_opened_as_it_is_when_the_page_can_not_be_found()
        {
            const string deal = "https://www.cheapshark.com/redirect?dealID=abc";
            Assert.Equal(new[] { deal }, StorePage.Links(StorePage.Of(GameSource.Epic, "Hades", offer: new StoreOffer { Source = GameSource.Epic, CheckoutUri = deal })!));
            Assert.Equal(new[] { deal }, StorePage.Links(StorePage.Of(GameSource.Gog, "Hades", offer: new StoreOffer { Source = GameSource.Gog, CheckoutUri = deal })!));
        }

        [Fact]
        public void GOG_with_nothing_but_a_title_opens_its_search()
        {
            Assert.Equal(new[] { "https://www.gog.com/en/games?query=The%20Witcher%203" },
                StorePage.Links(new StorePageInfo(GameSource.Gog, "The Witcher 3")));
        }

        // ── Pages Scarlett doesn't keep ─────────────────────────────────

        [Theory]
        [InlineData("https://store.epicgames.com/en-US/p/hades", "hades")]
        [InlineData("https://store.epicgames.com/p/the-witcher-3-wild-hunt?epic_affiliate=x", "the-witcher-3-wild-hunt")]
        [InlineData("https://www.epicgames.com/store/en-US/p/fortnite", "fortnite")]
        [InlineData("https://store.epicgames.com/en-US/", null)]
        [InlineData("https://store.epicgames.com/en-US/bundles/hades", null)]
        [InlineData("https://www.cheapshark.com/redirect?dealID=abc", null)]
        [InlineData("com.epicgames.launcher://store/p/hades", null)]
        [InlineData(null, null)]
        public void The_Epic_slug_is_read_from_a_store_page_link(string? link, string? slug) => Assert.Equal(slug, StorePage.EpicSlug(link));

        [Fact]
        public void GOGs_product_record_gives_the_page()
        {
            Assert.Equal("https://www.gog.com/game/the_witcher_3_wild_hunt",
                StorePage.GogPage("""{"id":1207664663,"slug":"the_witcher_3_wild_hunt","links":{"product_card":"https://www.gog.com/game/the_witcher_3_wild_hunt"}}"""));
            Assert.Equal("https://www.gog.com/en/game/the_witcher_3_wild_hunt", StorePage.GogPage("""{"slug":"the_witcher_3_wild_hunt","links":{}}"""));
            Assert.Null(StorePage.GogPage("""{"links":{"product_card":"https://example.com/x"}}"""));
            Assert.Null(StorePage.GogPage("not json"));
        }

        [Fact]
        public async Task An_Epic_deal_link_is_followed_to_the_store_page_for_the_launcher()
        {
            using var http = new HttpClient(new Redirects("https://store.epicgames.com/en-US/p/hades?epic_affiliate=cheapshark"));
            var info = StorePage.Of(GameSource.Epic, "Hades", offer: new StoreOffer { Source = GameSource.Epic, CheckoutUri = "https://www.cheapshark.com/redirect?dealID=abc" })!;
            var full = await StorePage.CompleteAsync(info, http);
            Assert.Equal(new[] { "com.epicgames.launcher://store/p/hades", "https://store.epicgames.com/p/hades" }, StorePage.Links(full));
        }

        [Fact]
        public async Task A_GOG_library_game_is_looked_up_by_its_ID()
        {
            using var http = new HttpClient(new Answers("""{"slug":"x","links":{"product_card":"https://www.gog.com/game/the_witcher_3_wild_hunt"}}"""));
            var info = StorePage.Of(GameSource.Gog, "The Witcher 3", game: new Game { Source = GameSource.Gog, SourceId = "1207664663" })!;
            var full = await StorePage.CompleteAsync(info, http);
            Assert.Equal(new[] { "https://www.gog.com/game/the_witcher_3_wild_hunt" }, StorePage.Links(full));
        }

        [Fact]
        public async Task A_failed_look_up_keeps_what_was_known()
        {
            using var http = new HttpClient(new Fails());
            var info = StorePage.Of(GameSource.Gog, "The Witcher 3", game: new Game { Source = GameSource.Gog, SourceId = "1207664663" })!;
            Assert.Same(info, await StorePage.CompleteAsync(info, http));
            Assert.Equal(new[] { "https://www.gog.com/en/games?query=The%20Witcher%203" }, StorePage.Links(info));
        }

        [Fact]
        public async Task Pages_already_known_are_not_looked_up()
        {
            using var http = new HttpClient(new Fails(throwIfCalled: true));
            var steam = new StorePageInfo(GameSource.Steam, "The Witcher 3") { Id = "292030" };
            Assert.Same(steam, await StorePage.CompleteAsync(steam, http));
            var epic = new StorePageInfo(GameSource.Epic, "Hades") { Web = "https://store.epicgames.com/p/hades" };
            Assert.Same(epic, await StorePage.CompleteAsync(epic, http));
        }

        /// <summary>Answers as if the request had been redirected to <paramref name="final"/>.</summary>
        private sealed class Redirects(string final) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                request.RequestUri = new System.Uri(final);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request });
            }
        }

        private sealed class Answers(string body) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body), RequestMessage = request });
        }

        private sealed class Fails(bool throwIfCalled = false) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                if (throwIfCalled) throw new System.InvalidOperationException("no request was expected");
                throw new HttpRequestException("offline");
            }
        }
    }
}
