using Scarlett.Models;
using System;
using System.Collections.Generic;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// When each store game first came into the library, by game key (unix seconds), for the Library's Date added. The first
    /// date noted stays: an update, a move to another drive, a new install or an SD card taken out and put back doesn't make a
    /// game new again. That date is when the game was installed, as its folder or Windows has it, so the games that were there
    /// before Scarlett kept this record don't all share one, and a lost record comes back much as it was. Without an install
    /// date it is the day Scarlett first saw the game. No WinUI: linked into the tests.
    /// </summary>
    internal static class AddedDates
    {
        /// <summary>Gives each game its date and notes the ones not in the record yet. True when it noted any, so the record is to be saved.</summary>
        /// <param name="now">Unix seconds. An install date after it (a clock that was wrong) isn't used.</param>
        public static bool Note(IDictionary<string, long> record, IEnumerable<Game> games, long now)
        {
            bool noted = false;
            foreach (var game in games)
            {
                if (!record.TryGetValue(game.Key, out long at))
                {
                    record[game.Key] = at = game.Added > 0 && game.Added <= now ? game.Added : now;
                    noted = true;
                }
                game.FirstAdded = at;
            }
            return noted;
        }

        /// <summary>The date a game is sorted by: the record's, or for a game you added yourself the day you did. 0: not known.</summary>
        public static long Of(Game game) => game.FirstAdded > 0 ? game.FirstAdded : game.Added;
    }
}
