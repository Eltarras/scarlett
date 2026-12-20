using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Library
{
    internal enum SaleSeason { Spring, Summer, Autumn, Winter }

    /// <summary>A store's seasonal sale while it runs: the Store leads with it (its shelf, its chip, the line beside the title).</summary>
    /// <param name="Starts">When it starts. For a sale without published dates, the start of the weeks it usually falls in.</param>
    /// <param name="Ends">When it ends; only told to the player when <paramref name="Dated"/>.</param>
    /// <param name="Dated">The store published these dates. False for a sale recognised by the season and by how much is discounted.</param>
    internal sealed record SaleEvent(GameSource Store, SaleSeason Season, DateTimeOffset Starts, DateTimeOffset Ends, bool Dated)
    {
        /// <summary>Its fixed English name, which is also its shelf's title (UnifiedStore.ShelfLabel shows it): "Steam Winter Sale".</summary>
        public string Title => SaleEvents.Title(Store, Season);
    }

    /// <summary>
    /// Which seasonal sale a store is running. Steam publishes its four a year ahead, so those are known to the day
    /// (<see cref="SteamPublished"/>). Past the last published one, a sale is recognised in the weeks it has fallen in
    /// every year, and only while Steam's own top sellers show it: most of them discounted.
    /// </summary>
    internal static class SaleEvents
    {
        /// <summary>
        /// Steam's seasonal sales as Valve published them (Steamworks, Upcoming Steam Events), first and last day. Add
        /// each year's as they are announced; until then <see cref="Steam"/> goes by the season.
        /// </summary>
        public static readonly IReadOnlyList<(SaleSeason Season, DateOnly First, DateOnly Last)> SteamPublished = new[]
        {
            (SaleSeason.Spring, new DateOnly(2026, 3, 19), new DateOnly(2026, 3, 26)),
            (SaleSeason.Summer, new DateOnly(2026, 6, 25), new DateOnly(2026, 7, 9)),
            (SaleSeason.Autumn, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 8)),
            (SaleSeason.Winter, new DateOnly(2026, 12, 17), new DateOnly(2027, 1, 4)),
            (SaleSeason.Spring, new DateOnly(2027, 3, 18), new DateOnly(2027, 3, 25)),
            (SaleSeason.Summer, new DateOnly(2027, 6, 24), new DateOnly(2027, 7, 8)),
        };

        /// <summary>The weeks each of Steam's sales has fallen in, as (month, day) of a first and a last day, a little wide of the published ones.</summary>
        private static readonly (SaleSeason Season, (int Month, int Day) First, (int Month, int Day) Last)[] SteamUsual =
        {
            (SaleSeason.Spring, (3, 12), (3, 27)),
            (SaleSeason.Summer, (6, 22), (7, 11)),
            (SaleSeason.Autumn, (9, 25), (10, 10)),
            (SaleSeason.Winter, (12, 15), (1, 6)),
        };

        /// <summary>A sale past the published ones counts only with at least this many of Steam's priced top sellers discounted, and at least half of them.</summary>
        public const int LeastDiscounted = 4;

        public static string Title(GameSource store, SaleSeason season) => $"{(store == GameSource.Steam ? "Steam" : store.ToString())} {season} Sale";

        /// <summary>
        /// Steam's seasonal sale running at <paramref name="now"/>, or null. Steam's sales start and end at 10 a.m. Pacific
        /// (17:00 or 18:00 UTC, by the time of year): a published sale counts from 18:00 UTC on its first day to 17:00 UTC
        /// on its last, so it is never shown early or late.
        /// </summary>
        /// <param name="discounted">How many of Steam's top sellers are discounted right now.</param>
        /// <param name="priced">How many of them have a price at all.</param>
        public static SaleEvent? Steam(DateTimeOffset now, int discounted, int priced)
        {
            foreach (var (season, first, last) in SteamPublished)
            {
                var starts = new DateTimeOffset(first.ToDateTime(new TimeOnly(18, 0)), TimeSpan.Zero);
                var ends = new DateTimeOffset(last.ToDateTime(new TimeOnly(17, 0)), TimeSpan.Zero);
                if (now >= starts && now < ends) return new SaleEvent(GameSource.Steam, season, starts, ends, Dated: true);
            }
            // While published dates still lie ahead, they are the whole truth: no sale between them.
            var lastPublished = SteamPublished.Max(sale => sale.Last);
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            if (today <= lastPublished) return null;
            if (discounted < LeastDiscounted || discounted * 2 < priced) return null;
            foreach (var (season, first, last) in SteamUsual)
            {
                // The winter sale runs over New Year: its weeks start in one year and end in the next.
                bool wraps = (last.Month, last.Day).CompareTo((first.Month, first.Day)) < 0;
                var day = (today.Month, today.Day);
                bool after = day.CompareTo((first.Month, first.Day)) >= 0, before = day.CompareTo((last.Month, last.Day)) <= 0;
                if (wraps ? !(after || before) : !(after && before)) continue;
                int startYear = wraps && !after ? today.Year - 1 : today.Year;
                var starts = new DateTimeOffset(startYear, first.Month, first.Day, 0, 0, 0, TimeSpan.Zero);
                var ends = new DateTimeOffset(wraps ? startYear + 1 : startYear, last.Month, last.Day, 0, 0, 0, TimeSpan.Zero).AddDays(1);
                return new SaleEvent(GameSource.Steam, season, starts, ends, Dated: false);
            }
            return null;
        }
    }
}
