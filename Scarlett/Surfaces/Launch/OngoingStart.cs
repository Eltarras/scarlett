using Scarlett.Models;
using System;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// A game that is starting: from Play until its window is up, it failed or it was cancelled, whether its loading screen
    /// shows or the player went elsewhere (<see cref="Away"/>). Home reads <see cref="Current"/> for the game's tile. UI
    /// thread only.
    /// </summary>
    internal sealed class OngoingStart(Game game, Func<TimeSpan> clock)
    {
        /// <summary>The start the player is away from; null while none is, or while its loading screen shows.</summary>
        public static OngoingStart? Current { get; private set; }

        /// <summary><see cref="Current"/> is another start, or what it says changed: its state, not its seconds.</summary>
        public static event Action? Changed;

        public Game Game { get; } = game;

        /// <summary>The player is on Home or in another program; the loading screen doesn't show.</summary>
        public bool Away { get; private set; }

        /// <summary>Who waits for an answer of the player's (Steam, Windows, the game); null while nobody does.</summary>
        public string? NeededBy { get; private set; }

        /// <summary>What the start is at, in the loading screen's words. Why it didn't work, once it has failed.</summary>
        public string Stage { get; set; } = "";

        /// <summary>It is over without the game: the reason stays for the player to see, with the way to try again.</summary>
        public bool Failed { get; init; }

        /// <summary>Since Play.</summary>
        public TimeSpan Elapsed => clock();

        /// <summary>This game's start goes on without its loading screen.</summary>
        public static bool GoesOn(string key) => Current?.Game.Key == key;

        public void Leave()
        {
            Away = true;
            Current = this;
            Changed?.Invoke();
        }

        /// <summary>The loading screen shows again, or the start is over.</summary>
        public void ComeBack()
        {
            Away = false;
            NeededBy = null;
            if (Current != this) return;
            Current = null;
            Changed?.Invoke();
        }

        /// <summary>Notes who needs the player. True when that is news to tell: once for each question.</summary>
        public bool Needs(string? who)
        {
            if (who == NeededBy) return false;
            NeededBy = who;
            if (Away) Changed?.Invoke();
            return who != null;
        }

        /// <summary>"0:34", "12:05", "1:02:03".</summary>
        public static string Time(TimeSpan time)
        {
            if (time < TimeSpan.Zero) time = TimeSpan.Zero;
            return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
        }
    }
}
