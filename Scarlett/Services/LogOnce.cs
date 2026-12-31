using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>
    /// Keeps something that repeats every few seconds from filling the log: what is known about a thing (a sensor's error, a
    /// limit's value) is worth a line the first time and whenever it changes, not each time it is found again. The caller
    /// writes the line. Any thread. No WinUI: linked into the tests.
    /// </summary>
    /// <param name="againAfterMs">
    /// After this long without hearing of a thing, the same is worth a line again: a limit written after a sleep shows, one
    /// written again every six seconds doesn't.
    /// </param>
    internal sealed class LogOnce(long againAfterMs = long.MaxValue)
    {
        private readonly record struct Known(string What, long At, int Repeats);
        private readonly Dictionary<string, Known> _known = new();

        /// <summary>
        /// Whether <paramref name="what"/> is news about <paramref name="thing"/>. <paramref name="repeats"/>: how many times
        /// what was known before came again without a line.
        /// </summary>
        public bool IsNews(string thing, string what, long now, out int repeats)
        {
            lock (_known)
            {
                bool known = _known.TryGetValue(thing, out var last);
                repeats = last.Repeats;
                bool news = !known || last.What != what || now - last.At >= againAfterMs;
                _known[thing] = new Known(what, now, news ? 0 : repeats + 1);
                return news;
            }
        }

        /// <summary>What was known about <paramref name="thing"/> is over (a sensor answers again): true when there was something.</summary>
        public bool IsOver(string thing, out int repeats)
        {
            lock (_known)
            {
                bool known = _known.Remove(thing, out var last);
                repeats = last.Repeats;
                return known;
            }
        }
    }
}
