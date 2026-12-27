using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    /// <summary>One image in a SteamGridDB answer, with what the automatic choice judges it by.</summary>
    public sealed record SgdbImage(string Url, string Thumb, string? Style, int Width, int Height, string? Mime,
        bool Nsfw, bool Humor, bool Epilepsy, int Score, int Upvotes, string? Language);

    /// <summary>A game on SteamGridDB, and the year it came out when the site knows it: games share names.</summary>
    public sealed record SgdbGame(int Id, string Name, int? Year)
    {
        /// <summary>The year of a release date as SteamGridDB gives it, in seconds since 1970; null for none (it gives 0 too).</summary>
        public static int? YearOf(long? released) =>
            released is long at and > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(at).Year : null;
    }

    /// <summary>
    /// The rules for using SteamGridDB art without being asked: which hero a game gets when it has no official banner,
    /// and which SteamGridDB game a title stands for.
    /// </summary>
    public static class SgdbPick
    {
        /// <summary>A hero narrower than this is too soft for Home's full-width banner.</summary>
        public const int MinHeroWidth = 1920;

        /// <summary>
        /// The heroes a game may get on its own, most popular first: still pictures at least <see cref="MinHeroWidth"/>
        /// wide, with nothing marked adult, joke or flashing, and not the "blurred" style (a smeared copy of other art).
        /// Popular is SteamGridDB's score (up votes less down votes), then the up votes.
        /// </summary>
        public static List<SgdbImage> AutomaticHeroes(IEnumerable<SgdbImage> heroes) => heroes
            .Where(hero => !hero.Nsfw && !hero.Humor && !hero.Epilepsy && !Animated(hero)
                           && !string.Equals(hero.Style, "blurred", StringComparison.OrdinalIgnoreCase)
                           && hero.Width >= MinHeroWidth)
            .OrderByDescending(hero => hero.Score).ThenByDescending(hero => hero.Upvotes)
            .ToList();

        /// <summary>
        /// A moving picture: a video, or a GIF or WebP, which SteamGridDB uses for its animated art. Home shows a still
        /// banner.
        /// </summary>
        public static bool Animated(SgdbImage image) =>
            image.Url.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)
            || image.Url.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
            || image.Url.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)
            || image.Url.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
            || image.Mime is "image/gif" or "image/webp" or "video/webm" or "video/mp4";

        /// <summary>
        /// The SteamGridDB game a title stands for when art is chosen without asking: the one game whose name is the same
        /// as the title's (compared by <paramref name="key"/>). None when no game has that name, or when more than one
        /// does: a remake and its original share a name, and the wrong one's art is worse than none.
        /// </summary>
        public static int? SingleExact(IEnumerable<(int Id, string Name)> matches, string title, Func<string, string> key)
        {
            var wanted = key(title);
            if (wanted.Length == 0) return null;
            return matches.Where(match => match.Id > 0 && key(match.Name) == wanted).Select(match => match.Id)
                .Distinct().Take(2).ToArray() is [var id] ? id : null;
        }

        /// <summary>
        /// The sizes of a tall cover the artwork picker asks for: every one SteamGridDB has. A cover chosen without asking
        /// is only ever the first, which fits a cover's shape exactly.
        /// </summary>
        public const string CoverSizes = "600x900,660x930,342x482", AutomaticCoverSize = "600x900";

        /// <summary>The pages of one search the artwork picker reads at most, 50 images each, a third of a second apart.</summary>
        public const int MostPages = 10;

        /// <summary>
        /// Whether to ask for the next page of a game's images: SteamGridDB gives them in pages, and says how many there are
        /// in all. <paramref name="read"/>: the pages read so far; <paramref name="fresh"/>: the images on the last one that
        /// weren't on an earlier one; <paramref name="have"/>: the images so far; <paramref name="total"/>: what the site says
        /// there are, null when it doesn't. Without a total, a page with nothing new is the end.
        /// </summary>
        public static bool AnotherPage(int read, int fresh, int have, int? total, int most) =>
            read < most && fresh > 0 && (total is not int all || have < all);

        /// <summary>
        /// The images of a game a page at a time, each once: <paramref name="page"/> gets a page by its number, and gives null
        /// when there is no answer, which ends it. The next page is only asked for when the reader wants it, so one that has
        /// gone (another search, the picker closed) stops the asking.
        /// </summary>
        public static async IAsyncEnumerable<List<SgdbImage>> PagesAsync(Func<int, Task<(List<SgdbImage> Images, int? Total)?>> page, int most)
        {
            var urls = new HashSet<string>(StringComparer.Ordinal);
            for (int read = 0; ;)
            {
                if (await page(read) is not { } answer) yield break;
                var fresh = answer.Images.Where(image => urls.Add(image.Url)).ToList();
                if (fresh.Count > 0) yield return fresh;
                if (!AnotherPage(++read, fresh.Count, urls.Count, answer.Total, most)) yield break;
            }
        }

        /// <summary>
        /// The games of a search as the player chooses from them: the ones with exactly the name searched for first, the
        /// rest in SteamGridDB's order, each once.
        /// </summary>
        public static List<SgdbGame> Choices(IEnumerable<SgdbGame> found, string title, Func<string, string> key)
        {
            var wanted = key(title);
            return found.Where(game => game.Id > 0).DistinctBy(game => game.Id).OrderByDescending(game => key(game.Name) == wanted).ToList();
        }

        /// <summary>The first game with the title's name, for the artwork picker, where the player sees what they get.</summary>
        public static int? FirstExact(IEnumerable<(int Id, string Name)> matches, string title, Func<string, string> key)
        {
            var wanted = key(title);
            if (wanted.Length == 0) return null;
            var first = matches.FirstOrDefault(match => match.Id > 0 && key(match.Name) == wanted);
            return first.Id > 0 ? first.Id : null;
        }
    }

    /// <summary>
    /// Spaces requests to one service: each waits its turn, at most one per <c>spacing</c>, and a "too many requests"
    /// answer holds everyone back until the service said to come back. Thread-safe.
    /// </summary>
    public sealed class RequestPacer
    {
        private readonly TimeSpan _spacing;
        private readonly object _gate = new();
        private DateTime _next = DateTime.MinValue;

        public RequestPacer(TimeSpan spacing) => _spacing = spacing;

        /// <summary>Takes the next turn: how long to wait from <paramref name="now"/> before sending.</summary>
        public TimeSpan Reserve(DateTime now)
        {
            lock (_gate)
            {
                var start = _next > now ? _next : now;
                _next = start + _spacing;
                return start - now;
            }
        }

        /// <summary>The service asked for a pause: no turn starts before <paramref name="now"/> + <paramref name="pause"/>.</summary>
        public void Hold(DateTime now, TimeSpan pause)
        {
            lock (_gate)
            {
                var until = now + pause;
                if (until > _next) _next = until;
            }
        }

        /// <summary>
        /// How long to stay away after "too many requests": what the service asked, kept between 5 seconds and 5 minutes,
        /// or a minute when it didn't say.
        /// </summary>
        public static TimeSpan BackOff(TimeSpan? asked)
        {
            if (asked is not TimeSpan wait) return TimeSpan.FromMinutes(1);
            if (wait < TimeSpan.FromSeconds(5)) return TimeSpan.FromSeconds(5);
            return wait > TimeSpan.FromMinutes(5) ? TimeSpan.FromMinutes(5) : wait;
        }
    }
}
