using Scarlett.Services.Library;
using System;
using System.IO;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class GameMetadataTests
    {
        // ── Steam ───────────────────────────────────────────────────────

        private const string SteamJson = """
            { "620": { "success": true, "data": {
                "name": "Portal 2",
                "about_the_game": "<h2>Story</h2><p>Think &amp; play.</p><br><ul><li>Co-op</li></ul>",
                "short_description": "Short &amp; sweet",
                "screenshots": [ { "path_thumbnail": "t.jpg", "path_full": "https://cdn/ss_1.1920x1080.jpg" } ],
                "movies": [
                    { "name": "Hls", "thumbnail": "m1.jpg", "hls_h264": "https://v/1.m3u8", "dash_h264": "https://v/1.mpd", "mp4": { "max": "https://v/1.mp4" } },
                    { "name": "Dash", "thumbnail": "m2.jpg", "hls_h264": "", "dash_h264": "https://v/2.mpd" },
                    { "name": "Mp4", "thumbnail": "m3.jpg", "mp4": { "max": "https://v/3.mp4" } },
                    { "name": "Nothing", "thumbnail": "m4.jpg" }
                ] } } }
            """;

        [Fact]
        public void ParsesSteamDetails()
        {
            var d = GameMetadata.ParseSteam("620", SteamJson);

            Assert.NotNull(d);
            Assert.Equal("steam", d!.Source);
            Assert.Equal("620", d.Id);
            Assert.Equal("Portal 2", d.Title);
            Assert.Equal("Story\nThink & play.\n\n• Co-op", d.Description);
            var shot = Assert.Single(d.Screenshots);
            Assert.Equal("https://cdn/ss_1.600x338.jpg", shot.Thumb);
            Assert.Equal("https://cdn/ss_1.1920x1080.jpg", shot.Url);
            Assert.Equal(new[] { "https://v/1.m3u8", "https://v/2.mpd", "https://v/3.mp4" }, d.Videos.ConvertAll(v => v.Url));
            Assert.Equal("Hls", d.Videos[0].Name);
            Assert.Equal("m1.jpg", d.Videos[0].Thumb);
            Assert.True(d.HasContent);
        }

        [Fact]
        public void SteamFallsBackToTheShortDescription()
        {
            var d = GameMetadata.ParseSteam("1", """{ "1": { "success": true, "data": { "about_the_game": " ", "short_description": "Short &amp; sweet" } } }""");

            Assert.Equal("Short & sweet", d!.Description);
            Assert.Empty(d.Screenshots);
            Assert.Empty(d.Videos);
        }

        [Theory]
        [InlineData("""{ "620": { "success": false } }""")]
        [InlineData("""{ "999": { "success": true, "data": {} } }""")]
        [InlineData("""[]""")]
        [InlineData("""not json""")]
        public void SteamWithoutARecordIsNull(string json) => Assert.Null(GameMetadata.ParseSteam("620", json));

        [Theory]
        [InlineData("https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/1245620/page_bg_raw.jpg?t=1748630784", true)]
        [InlineData("https://cdn.akamai.steamstatic.com/steam/apps/620/page_bg_raw.jpg", true)]
        [InlineData("https://store.akamai.steamstatic.com/images/storepagebackground/app/620", false)]
        [InlineData("https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/620/page_bg_generated_v6b.jpg", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void OnlyAPagesOwnBackgroundCounts(string? url, bool own) => Assert.Equal(own, GameMetadata.IsSteamPageBackground(url));

        [Fact]
        public void ReadsTheStorePageBackground()
        {
            const string url = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/1245620/page_bg_raw.jpg?t=1748630784";
            var json = $$"""{ "1245620": { "success": true, "data": { "background_raw": "{{url}}" } } }""";

            Assert.Equal(url, GameMetadata.ParseSteamBackground("1245620", json));
        }

        [Theory]
        [InlineData("""{ "620": { "success": true, "data": { "background_raw": "https://store.akamai.steamstatic.com/images/storepagebackground/app/620" } } }""")]
        [InlineData("""{ "620": { "success": true, "data": { "name": "Portal 2" } } }""")]
        [InlineData("""{ "620": { "success": true, "data": { "background_raw": 5 } } }""")]
        [InlineData("""{ "620": { "success": false } }""")]
        [InlineData("""null""")]
        [InlineData("""not json""")]
        public void SteamsStandInBackgroundIsNone(string json) => Assert.Null(GameMetadata.ParseSteamBackground("620", json));

        // ── Xbox ────────────────────────────────────────────────────────

        private const string XboxJson = """
            { "Products": [ { "ProductId": "9NBLGGH4R315", "LocalizedProperties": [ {
                "ProductTitle": "Forza",
                "ProductDescription": "A long description.",
                "ShortDescription": "Short.",
                "Images": [
                    { "ImagePurpose": "Screenshot", "Uri": "//store-images.s-microsoft.com/image/a" },
                    { "ImagePurpose": "BoxArt", "Uri": "//store-images.s-microsoft.com/image/box" },
                    { "ImagePurpose": "Screenshot", "Uri": "https://not-protocol-relative" }
                ],
                "CMSVideos": [
                    { "HLS": "https://v/x.m3u8", "DASH": "https://v/x.mpd", "Caption": "Launch trailer", "PreviewImage": { "Uri": "//img/p" }, "VideoPurpose": "HeroTrailer" },
                    { "HLS": null, "DASH": "https://v/y.mpd", "Caption": null, "PreviewImage": null },
                    { "HLS": "", "DASH": "" }
                ] } ] } ] }
            """;

        [Fact]
        public void ParsesXboxDetails()
        {
            var d = GameMetadata.ParseXbox(XboxJson);

            Assert.NotNull(d);
            Assert.Equal("xbox", d!.Source);
            Assert.Equal("9NBLGGH4R315", d.Id);
            Assert.Equal("Forza", d.Title);
            Assert.Equal("A long description.", d.Description);
            var shot = Assert.Single(d.Screenshots);
            Assert.Equal("https://store-images.s-microsoft.com/image/a?w=600", shot.Thumb);
            Assert.Equal("https://store-images.s-microsoft.com/image/a?w=1920", shot.Url);
            Assert.Equal(2, d.Videos.Count);
            Assert.Equal(new MetadataVideo("Launch trailer", "https://img/p?w=600", "https://v/x.m3u8"), d.Videos[0]);
            Assert.Equal(new MetadataVideo("Trailer", "", "https://v/y.mpd"), d.Videos[1]);
        }

        [Fact]
        public void XboxToleratesNoVideosAndFallsBackToTheShortDescription()
        {
            var d = GameMetadata.ParseXbox("""
                { "Products": [ { "ProductId": "X1", "LocalizedProperties": [ { "ProductTitle": "T", "ProductDescription": "", "ShortDescription": "Short.", "CMSVideos": null } ] } ] }
                """);

            Assert.Equal("Short.", d!.Description);
            Assert.Empty(d.Videos);
            Assert.Empty(d.Screenshots);
        }

        [Theory]
        [InlineData("""{ "Products": [] }""")]
        [InlineData("""{ "Products": [ { "ProductId": "X1", "LocalizedProperties": [] } ] }""")]
        [InlineData("""{}""")]
        public void XboxWithoutAProductIsNull(string json) => Assert.Null(GameMetadata.ParseXbox(json));

        // ── GOG ─────────────────────────────────────────────────────────

        [Fact]
        public void ParsesGogDetails()
        {
            var d = GameMetadata.ParseGog("""
                { "id": 1207658924, "title": "The Witcher",
                  "description": { "lead": "Lead text", "full": "<p><img src=\"https://banner.png\"></p>\n<hr>\n&nbsp;\n<p>The <a href=\"x\">story</a> begins.</p>" },
                  "screenshots": [ { "image_id": "abc", "formatter_template_url": "https://images-4.gog-statics.com/abc_{formatter}.png" } ],
                  "videos": [ { "video_url": "https://www.youtube.com/embed/xyz", "provider": "youtube" } ] }
                """);

            Assert.NotNull(d);
            Assert.Equal("gog", d!.Source);
            Assert.Equal("1207658924", d.Id);
            Assert.Equal("The Witcher", d.Title);
            Assert.Equal("The story begins.", d.Description);
            var shot = Assert.Single(d.Screenshots);
            Assert.Equal("https://images-4.gog-statics.com/abc_ggvgm_2x.jpg", shot.Thumb);
            Assert.Equal("https://images-4.gog-statics.com/abc_ggvgl_2x.jpg", shot.Url);
            Assert.Empty(d.Videos);
        }

        [Fact]
        public void GogFallsBackToTheLead()
        {
            var d = GameMetadata.ParseGog("""{ "id": 5, "title": "T", "description": { "lead": "<b>Lead</b> text", "full": "" } }""");

            Assert.Equal("Lead text", d!.Description);
        }

        [Fact]
        public void GogWithoutAnIdIsNull() => Assert.Null(GameMetadata.ParseGog("""{ "title": "T" }"""));

        [Fact]
        public void ParsesGogSearch()
        {
            var results = GameMetadata.ParseGogSearch("""
                { "products": [
                    { "id": "1207658924", "title": "The Witcher: Enhanced Edition", "coverHorizontal": "https://img/w.jpg" },
                    { "id": 42, "title": "Numbered", "coverHorizontal": null },
                    { "id": "7", "title": "" }
                ] }
                """);

            Assert.NotNull(results);
            Assert.Equal(2, results!.Count);
            Assert.Equal(new GogSearchResult("1207658924", "The Witcher: Enhanced Edition", "https://img/w.jpg"), results[0]);
            Assert.Equal(new GogSearchResult("42", "Numbered", null), results[1]);
            Assert.Null(GameMetadata.ParseGogSearch("""{ "items": [] }"""));
        }

        // ── HTML ────────────────────────────────────────────────────────

        [Theory]
        [InlineData(null, null)]
        [InlineData("   ", null)]
        [InlineData("<img src=\"a.png\"><hr>", null)]
        [InlineData("One<br/>Two<br />Three", "One\nTwo\nThree")]
        [InlineData("<p>A</p><p></p><p></p><p></p><p>B</p>", "A\n\nB")]
        [InlineData("<p>A</p>\n&nbsp;\n \n<p>B</p>", "A\n\nB")]
        [InlineData("Fish &amp; chips &quot;here&quot;", "Fish & chips \"here\"")]
        [InlineData("<a href=\"x\">Link</a> text", "Link text")]
        public void TurnsHtmlIntoText(string? html, string? text) => Assert.Equal(text, GameMetadata.HtmlToText(html));

        // ── Picks ───────────────────────────────────────────────────────

        [Fact]
        public void ChoicesAreKeptOnDisk()
        {
            var folder = TempFolder();
            try
            {
                var path = Path.Combine(folder, "sub", "metadata-choices.json");
                var choices = new MetadataChoices(path);
                choices.SetMatch("epic:a", new MetadataMatch("gog", "5", "Five"));
                choices.SetMatch("xbox:b", new MetadataMatch("none", "", ""));
                choices.SetDescription("epic:a", "  My own words\nsecond line  ");

                var reloaded = new MetadataChoices(path);
                Assert.Equal(new MetadataMatch("gog", "5", "Five"), reloaded.Match(new[] { "steam:x", "epic:a", "xbox:b" }));
                Assert.Equal(new MetadataMatch("none", "", ""), reloaded.Match(new[] { "xbox:b", "epic:a" }));
                Assert.Null(reloaded.Match(new[] { "steam:x" }));
                Assert.Equal("My own words\nsecond line", reloaded.Description(new[] { "xbox:b", "epic:a" }));

                reloaded.SetDescription("epic:a", "   ");
                Assert.Null(new MetadataChoices(path).Description(new[] { "epic:a" }));

                reloaded.SetDescription("epic:a", "Back again");
                reloaded.Clear("epic:a");
                var cleared = new MetadataChoices(path);
                Assert.Null(cleared.Match(new[] { "epic:a" }));
                Assert.Null(cleared.Description(new[] { "epic:a" }));
                Assert.NotNull(cleared.Match(new[] { "xbox:b" }));

                reloaded.SetMatch("xbox:b", null);
                Assert.Null(new MetadataChoices(path).Match(new[] { "xbox:b" }));
            }
            finally { Directory.Delete(folder, true); }
        }

        [Fact]
        public void ChoicesStartEmptyWhenTheFileIsMissingOrBroken()
        {
            var folder = TempFolder();
            try
            {
                Assert.Null(new MetadataChoices(Path.Combine(folder, "missing.json")).Match(new[] { "a" }));
                var broken = Path.Combine(folder, "broken.json");
                File.WriteAllText(broken, "{ not json");
                Assert.Null(new MetadataChoices(broken).Description(new[] { "a" }));
            }
            finally { Directory.Delete(folder, true); }
        }

        // ── Cache ───────────────────────────────────────────────────────

        [Fact]
        public void CacheRoundTrips()
        {
            var folder = TempFolder();
            try
            {
                var cache = new MetadataCache(Path.Combine(folder, "metadata"));
                Assert.Null(cache.Load("thewitcher"));
                var details = new GameDetails
                {
                    Source = "page", Id = "thewitcher", Title = "The Witcher", Description = "Text",
                    Screenshots = { new MetadataMedia("t", "u") }, Videos = { new MetadataVideo("n", "t", "u") },
                    Fetched = new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc),
                };
                cache.Save("thewitcher", details);

                var loaded = new MetadataCache(Path.Combine(folder, "metadata")).Load("thewitcher");
                Assert.NotNull(loaded);
                Assert.Equal("Text", loaded!.Description);
                Assert.Equal(new MetadataMedia("t", "u"), Assert.Single(loaded.Screenshots));
                Assert.Equal(new MetadataVideo("n", "t", "u"), Assert.Single(loaded.Videos));
                Assert.Equal(details.Fetched, loaded.Fetched);

                cache.Remove("thewitcher");
                Assert.Null(cache.Load("thewitcher"));
            }
            finally { Directory.Delete(folder, true); }
        }

        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("..")]
        [InlineData("a/b")]
        [InlineData("a\\b")]
        public void CacheIgnoresBadKeys(string key)
        {
            var folder = TempFolder();
            try
            {
                var cache = new MetadataCache(folder);
                cache.Save(key, new GameDetails { Description = "x" });
                Assert.Null(cache.Load(key));
                cache.Remove(key);
                Assert.Empty(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
            }
            finally { Directory.Delete(folder, true); }
        }

        private static string TempFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "scarlett-metadata-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
