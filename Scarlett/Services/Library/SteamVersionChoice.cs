using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>Which version of a Steam game starts: asked at Play, or the one the player always wants (≡ Options → Version).</summary>
    internal static class SteamVersionChoice
    {
        /// <summary>
        /// What starting the game asks. Nothing for a game with launch options of its own: those reach it through Steam's
        /// command line, which can't name a version.
        /// </summary>
        public static SteamVersionQuestion Question(Game game)
        {
            try
            {
                if (GameLaunchOptions.SteamAppId(game) is not uint appId || GameLaunchOptions.Get(game) != null) return SteamVersionQuestion.None;
                var id = appId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (GameDisplayName.Apps()?.GetValueOrDefault(id)?.Launch is not { } entries) return SteamVersionQuestion.None;
                return SteamVersions.Ask(entries, SteamVersions.Branch(Manifest(game, id)), GameDisplayName.Code(), game.Name);
            }
            catch (Exception ex)
            {
                // The game starts as it always did, and Steam asks.
                DebugLogger.Log($"[Library] {game.Key}: its versions can't be read: {ex.Message}");
                return SteamVersionQuestion.None;
            }
        }

        /// <summary>The version the player always wants, null to be asked (none kept, or the game no longer has it).</summary>
        public static SteamVersion? Always(Game game, SteamVersionQuestion question) =>
            SettingsStore.Data.GameSteamVersions.GetValueOrDefault(game.Key) is { } id ? question.Choices.FirstOrDefault(c => c.Id == id) : null;

        /// <param name="version">Null: ask each time.</param>
        public static void Choose(Game game, SteamVersion? version)
        {
            var saved = SettingsStore.Data.GameSteamVersions;
            if (version != null) saved[game.Key] = version.Id;
            else saved.Remove(game.Key);
            SettingsStore.Save();
        }

        private static VdfNode? Manifest(Game game, string id)
        {
            string dir = game.InstallDir ?? "";
            return GameSources.SteamAppsFolders()
                .OrderByDescending(folder => dir.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                .Select(folder => Path.Combine(folder, $"appmanifest_{id}.acf"))
                .Where(File.Exists)
                .Select(file => SteamManifest.Record(File.ReadAllText(file)))
                .FirstOrDefault();
        }
    }
}
