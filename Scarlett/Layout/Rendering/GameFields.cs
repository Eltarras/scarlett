using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System;

namespace Scarlett.Layout.Rendering
{
    /// <summary>
    /// A game's fields as the player reads them, in Home's own words: the store as Home's source pill names it, the
    /// state line and "last played" line as Home's hero writes them, time played as the hero's pill shows it, and the
    /// Quick Resume badge. Each uses the same translated strings and helpers as Home (L10n, RelativeTime, PlayStats,
    /// HomeFeed); nothing here is worded anew.
    /// </summary>
    internal static class GameFields
    {
        /// <param name="pausedKey">The game Scarlett paused before going Home (HomeFeed.PausedKey), for the state line's "paused".</param>
        public static GameProjection Create(Func<string?> pausedKey) => new(
            store: L10n.SourceLabel,
            subtitle: g => HomeFeed.RunState(g) switch
            {
                GameRunState.Suspended => L10n.Get("SuspendedResumesRightWhereYouLeftOff"),
                GameRunState.Running => L10n.Get("RunningInTheBackground") + (pausedKey() == g.Key ? L10n.Get("Paused2") : ""),
                _ => LastPlayed(g),
            },
            lastPlayed: LastPlayed,
            playTime: PlayStats.Describe,
            badge: g => HomeFeed.RunState(g) switch
            {
                GameRunState.Running => L10n.Get("Running"),
                GameRunState.Suspended => L10n.Get("Suspended"),
                _ => null,
            });

        private static string LastPlayed(Game g) =>
            g.LastPlayed > 0 ? L10n.Get("LastPlayed2") + RelativeTime.Ago(g.LastPlayed) : L10n.Get("NotPlayedYet");
    }
}
