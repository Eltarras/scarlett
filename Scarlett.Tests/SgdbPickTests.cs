using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Scarlett.Tests
{
    public class SgdbPickTests
    {
        private static SgdbImage Hero(string name, int score = 0, int up = 0, string style = "alternate", int width = 1920,
            string mime = "image/png", bool nsfw = false, bool humor = false, bool epilepsy = false, string extension = ".png") =>
            new($"https://cdn2.steamgriddb.com/hero/{name}{extension}", "", style, width, width * 620 / 1920, mime,
                nsfw, humor, epilepsy, score, up, null);

        // Lower case and letters only, as UnifiedStore.Key compares titles.
        private static string Key(string title) => new string(title.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

        [Fact]
        public void The_most_popular_hero_comes_first()
        {
            var picked = SgdbPick.AutomaticHeroes(new[] { Hero("low", score: 2, up: 9), Hero("top", score: 7, up: 7), Hero("tie", score: 2, up: 12) });
            Assert.Equal(new[] { "top", "tie", "low" }, picked.Select(h => h.Url.Split('/')[^1].Split('.')[0]));
        }

        [Fact]
        public void Adult_joke_flashing_blurred_and_small_heroes_are_left_out()
        {
            var picked = SgdbPick.AutomaticHeroes(new[]
            {
                Hero("nsfw", score: 99, nsfw: true), Hero("humor", score: 98, humor: true), Hero("epilepsy", score: 97, epilepsy: true),
                Hero("blurred", score: 96, style: "Blurred"), Hero("small", score: 95, width: 1600), Hero("kept", score: 1),
                Hero("material", score: 0, style: "material"), Hero("big", score: 0, width: 3840),
            });
            Assert.Equal(new[] { "kept", "material", "big" }, picked.Select(h => h.Url.Split('/')[^1].Split('.')[0]));
        }

        [Theory]
        [InlineData("image/webp", ".webp")]
        [InlineData("image/gif", ".gif")]
        [InlineData("image/png", ".webm")]
        [InlineData("video/mp4", ".mp4")]
        public void Animated_heroes_are_left_out(string mime, string extension) =>
            Assert.Empty(SgdbPick.AutomaticHeroes(new[] { Hero("moving", score: 50, mime: mime, extension: extension) }));

        [Fact]
        public void No_hero_left_gives_none() => Assert.Empty(SgdbPick.AutomaticHeroes(Array.Empty<SgdbImage>()));

        [Fact]
        public void A_title_matches_the_one_game_with_its_exact_name()
        {
            var matches = new[] { (11, "Hades II"), (12, "Hades"), (13, "Hades: Battle Out of Hell") };
            Assert.Equal(12, SgdbPick.SingleExact(matches, "HADES", Key));
            Assert.Equal(11, SgdbPick.SingleExact(matches, "Hades II", Key));
            Assert.Null(SgdbPick.SingleExact(matches, "Hades 2", Key));
        }

        [Fact]
        public void A_close_name_is_no_match()
        {
            var matches = new[] { (21, "Hollow Knight: Silksong"), (22, "Hollow Knight Voidheart Edition") };
            Assert.Null(SgdbPick.SingleExact(matches, "Hollow Knight", Key));
            Assert.Null(SgdbPick.SingleExact(matches, "", Key));
        }

        [Fact]
        public void Two_games_with_the_same_name_are_no_match_by_themselves_but_the_picker_gets_the_first()
        {
            var matches = new[] { (31, "DOOM"), (32, "Doom"), (31, "DOOM") };
            Assert.Null(SgdbPick.SingleExact(matches, "Doom", Key));
            Assert.Equal(31, SgdbPick.FirstExact(matches, "Doom", Key));
        }

        [Fact]
        public void The_same_game_listed_twice_is_still_one_match() =>
            Assert.Equal(41, SgdbPick.SingleExact(new[] { (41, "Celeste"), (41, "Celeste") }, "Celeste", Key));

        [Theory]
        [InlineData(1, 50, 50, 173, true)] // a popular game: more than the first page
        [InlineData(4, 23, 173, 173, false)] // all of them
        [InlineData(1, 12, 12, 12, false)] // one page is all there is: nothing more is asked
        [InlineData(1, 0, 0, 0, false)]
        [InlineData(2, 0, 50, 173, false)] // the same page again: asking on would never end
        [InlineData(1, 50, 50, null, true)] // no total: until a page brings nothing new
        [InlineData(2, 0, 50, null, false)]
        [InlineData(10, 50, 500, 900, false)] // the most the picker reads
        public void The_picker_reads_every_page(int read, int fresh, int have, int? total, bool another) =>
            Assert.Equal(another, SgdbPick.AnotherPage(read, fresh, have, total, SgdbPick.MostPages));

        /// <summary>A site with pages of these heroes ("" for a page without an answer), and the pages it was asked for.</summary>
        private static Func<int, Task<(List<SgdbImage> Images, int? Total)?>> Site(List<int> asked, int? total, params string[] pages) => page =>
        {
            asked.Add(page);
            return Task.FromResult<(List<SgdbImage> Images, int? Total)?>(pages[page].Length == 0 ? null
                : (pages[page].Split(' ').Select(name => Hero(name)).ToList(), total));
        };

        private static string Names(List<SgdbImage> images) => string.Join(' ', images.Select(h => h.Url.Split('/')[^1].Split('.')[0]));

        [Fact]
        public async Task The_first_page_is_there_before_the_second_is_asked_for()
        {
            var asked = new List<int>();
            var got = new List<string>();
            await foreach (var page in SgdbPick.PagesAsync(Site(asked, 5, "a b", "c d", "e"), SgdbPick.MostPages))
            {
                got.Add(Names(page));
                Assert.Equal(got.Count, asked.Count);
            }
            Assert.Equal(new[] { "a b", "c d", "e" }, got);
            Assert.Equal(new[] { 0, 1, 2 }, asked);
        }

        [Fact]
        public async Task A_reader_that_leaves_stops_the_asking()
        {
            var asked = new List<int>();
            await foreach (var page in SgdbPick.PagesAsync(Site(asked, 5, "a b", "c d", "e"), SgdbPick.MostPages)) break;
            Assert.Equal(new[] { 0 }, asked);
        }

        [Theory]
        [InlineData("a b|b c", "a b|c")] // moved to the next page while reading: shown once
        [InlineData("a b||c d", "a b")] // a page without an answer ends it with what there is
        [InlineData("", "")] // no answer at all
        [InlineData("a b|a b|c", "a b")] // the same page again
        public async Task Each_image_comes_once_and_a_failed_page_ends_it(string site, string expected)
        {
            var got = new List<string>();
            await foreach (var page in SgdbPick.PagesAsync(Site(new(), site == "a b|b c" ? 3 : 99, site.Split('|')), SgdbPick.MostPages)) got.Add(Names(page));
            Assert.Equal(expected, string.Join('|', got));
        }

        [Fact]
        public async Task No_more_pages_are_read_than_the_most()
        {
            var asked = new List<int>();
            await foreach (var _ in SgdbPick.PagesAsync(Site(asked, null, "a", "b", "c", "d"), most: 3)) { }
            Assert.Equal(new[] { 0, 1, 2 }, asked);
        }

        [Fact]
        public void The_picker_has_every_size_of_cover_and_the_automatic_choice_only_the_fitting_one()
        {
            Assert.Equal(new[] { "600x900", "660x930", "342x482" }, SgdbPick.CoverSizes.Split(','));
            Assert.Equal("600x900", SgdbPick.AutomaticCoverSize);
        }

        [Fact]
        public void Every_game_of_the_name_is_offered_the_exact_ones_first()
        {
            var found = new SgdbGame[] { new(51, "Resident Evil 4 HD", 2014), new(52, "Resident Evil 4", 2005), new(53, "Resident Evil", 1996),
                new(54, "RESIDENT EVIL 4", 2023), new(52, "Resident Evil 4", 2005), new(0, "Resident Evil 4", null) };
            Assert.Equal(new[] { 52, 54, 51, 53 }, SgdbPick.Choices(found, "Resident Evil 4", Key).Select(game => game.Id));
            Assert.Empty(SgdbPick.Choices(Array.Empty<SgdbGame>(), "Resident Evil 4", Key));
        }

        [Theory]
        [InlineData(1679616000L, 2023)]
        [InlineData(0L, null)]
        [InlineData(-1L, null)]
        [InlineData(long.MaxValue, null)]
        [InlineData(null, null)]
        public void A_game_has_the_year_it_came_out(long? released, int? year) => Assert.Equal(year, SgdbGame.YearOf(released));

        [Fact]
        public void Requests_are_spaced_and_a_burst_waits_its_turn()
        {
            var pacer = new RequestPacer(TimeSpan.FromMilliseconds(334));
            var now = new DateTime(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
            Assert.Equal(TimeSpan.Zero, pacer.Reserve(now));
            Assert.Equal(TimeSpan.FromMilliseconds(334), pacer.Reserve(now));
            Assert.Equal(TimeSpan.FromMilliseconds(668), pacer.Reserve(now));
            // Idle for a while: the next goes at once.
            Assert.Equal(TimeSpan.Zero, pacer.Reserve(now.AddSeconds(5)));
        }

        [Fact]
        public void Too_many_requests_holds_everyone_back()
        {
            var pacer = new RequestPacer(TimeSpan.FromMilliseconds(334));
            var now = new DateTime(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
            pacer.Hold(now, TimeSpan.FromSeconds(30));
            Assert.Equal(TimeSpan.FromSeconds(30), pacer.Reserve(now));
            // A shorter pause doesn't shorten a longer one.
            pacer.Hold(now, TimeSpan.FromSeconds(1));
            Assert.Equal(TimeSpan.FromSeconds(30) + TimeSpan.FromMilliseconds(334), pacer.Reserve(now));
        }

        [Fact]
        public void The_back_off_is_what_was_asked_within_bounds()
        {
            Assert.Equal(TimeSpan.FromMinutes(1), RequestPacer.BackOff(null));
            Assert.Equal(TimeSpan.FromSeconds(5), RequestPacer.BackOff(TimeSpan.FromSeconds(1)));
            Assert.Equal(TimeSpan.FromSeconds(42), RequestPacer.BackOff(TimeSpan.FromSeconds(42)));
            Assert.Equal(TimeSpan.FromMinutes(5), RequestPacer.BackOff(TimeSpan.FromHours(1)));
        }
    }
}
