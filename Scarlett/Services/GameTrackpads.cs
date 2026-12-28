using Scarlett.Models;
using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>What was chosen for the trackpad per game (<see cref="GameTrackpad"/>), by Game.Key. Changed on the UI thread, read on any.</summary>
    internal static class GameTrackpads
    {
        private static readonly GameTrackpad None = new();

        /// <summary>What was chosen for a game, or the defaults when nothing was. Not to be changed.</summary>
        internal static GameTrackpad Of(string? gameKey) =>
            gameKey != null && SettingsStore.Data.GameTrackpads?.TryGetValue(gameKey, out var own) == true && own != null ? own : None;

        /// <summary>Enhanced trackpad may work in this game: unless the player turned it off there.</summary>
        internal static bool Enhanced(string? gameKey) => Of(gameKey).Enhanced != false;

        /// <summary>Change a game's choices and save.</summary>
        internal static void Change(string gameKey, Action<GameTrackpad> change)
        {
            var own = Of(gameKey).Copy();
            change(own);
            SettingsStore.Data.GameTrackpads = new Dictionary<string, GameTrackpad>(SettingsStore.Data.GameTrackpads ?? new()) { [gameKey] = own };
            SettingsStore.Save();
        }
    }
}
