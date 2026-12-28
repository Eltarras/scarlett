using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>
    /// What FreeSync was on a screen before a game's preset changed it (ScarlettSettingsData.FreeSyncBefore, by
    /// MainScreen.Info.Id), so it is put back when the preset ends, when Scarlett closes, and after a crash at the next
    /// start. No screen or driver here: ScreenRates has those. The settings can be saved by another thread at any moment,
    /// so a change makes a new dictionary. Linked into the tests.
    /// </summary>
    internal static class FreeSyncKept
    {
        /// <summary>A preset is about to change it: kept as it is now, unless an earlier change of a preset's is still to be put back.</summary>
        public static Dictionary<string, bool> Changing(Dictionary<string, bool> kept, string screen, bool now) =>
            kept.ContainsKey(screen) ? kept : With(kept, screen, now);

        /// <summary>The normal setting is <paramref name="on"/> from now on, though the screen may not have it yet.</summary>
        public static Dictionary<string, bool> With(Dictionary<string, bool> kept, string screen, bool on) => new(kept) { [screen] = on };

        /// <summary>The screen has the normal setting.</summary>
        public static Dictionary<string, bool> Without(Dictionary<string, bool> kept, string screen)
        {
            if (!kept.ContainsKey(screen)) return kept;
            var next = new Dictionary<string, bool>(kept);
            next.Remove(screen);
            return next;
        }

        /// <summary>
        /// Puts a screen's FreeSync back. What the driver turns down stays kept, for the next start of Scarlett or the next
        /// preset's end. The answer is null when there was nothing to write.
        /// </summary>
        /// <param name="now">FreeSync as it is; null when it can't be told, and then nothing is done.</param>
        public static (Dictionary<string, bool> Kept, FreeSyncAnswer? Answer) PutBack(Dictionary<string, bool> kept, string screen, bool? now, Func<bool, FreeSyncAnswer> set)
        {
            if (now is not bool on || !kept.TryGetValue(screen, out bool before)) return (kept, null);
            if (on == before) return (Without(kept, screen), null);
            var answer = set(before);
            return (answer == FreeSyncAnswer.Taken ? Without(kept, screen) : kept, answer);
        }
    }
}
