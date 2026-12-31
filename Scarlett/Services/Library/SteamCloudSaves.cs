using Scarlett.HostApi;
using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// The cloud saves of the Steam games Scarlett starts, from Steam's own log (<see cref="SteamCloudLog"/>): what the
    /// loading screen says about them, and a notice when they didn't reach the cloud after the game closed. Reading only, in
    /// the background: no start, sleep or shutdown waits for it. A game started outside Scarlett isn't followed.
    /// </summary>
    internal static class SteamCloudSaves
    {
        /// <summary>The log of each game started since Scarlett opened, by its id for others (<see cref="GameInfo.IdFor"/>), until its end was looked at.</summary>
        private static readonly Dictionary<string, SteamCloudLog> Followed = new();

        private static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.CloudSaveStatus);

        /// <summary>Call once. The notice is given on a pool thread.</summary>
        public static void Start(Action<string, NoticeKind> notice) =>
            HostEvents.Bus.Subscribe<GameExited>(e =>
            {
                SteamCloudLog? log;
                lock (Followed) log = Followed.GetValueOrDefault(e.Game.Id);
                if (log != null) _ = Task.Run(() => WatchUploadAsync(e.Game.Id, e.Game.Title, log, notice));
            });

        /// <summary>
        /// The game is about to be started: Steam's log from here on, or null for one that Steam doesn't start. It takes the
        /// place of the game's last start, whose upload isn't waited for any longer.
        /// </summary>
        public static SteamCloudLog? Starting(Game game)
        {
            string id = GameInfo.IdFor(game.Key);
            lock (Followed) Followed.Remove(id);
            if (!On || game.Source != GameSource.Steam || GameSources.SteamPath() is not { } steam) return null;
            var tail = LogTail.FromEnd(Path.Combine(steam, "logs", "cloud_log.txt"));
            var log = new SteamCloudLog(game.SourceId, tail.ReadNew, () => tail.StartedAnew,
                () => SteamAppInfo.All(steam).GetValueOrDefault(game.SourceId)?.HasCloud == true);
            lock (Followed) Followed[id] = log;
            return log;
        }

        private static async Task WatchUploadAsync(string id, string name, SteamCloudLog log, Action<string, NoticeKind> notice)
        {
            try
            {
                CloudUpload upload;
                while ((upload = log.LookAfterwards()) == CloudUpload.Watching)
                {
                    await Task.Delay(SteamCloudLog.Pace);
                    if (!Follows(id, log)) return; // started again
                }
                lock (Followed)
                {
                    if (Followed.GetValueOrDefault(id) != log) return;
                    Followed.Remove(id);
                }
                if (upload != CloudUpload.Failed || !On) return;
                DebugLogger.Log($"[Cloud] {name}: its saves didn't reach Steam's cloud after it closed");
                notice(L10n.Format("CloudSavesOf0NotUploaded", name), NoticeKind.Error);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Cloud] {name}: the upload can't be followed: {ex.GetType().Name} {ex.Message}");
            }
        }

        private static bool Follows(string id, SteamCloudLog log)
        {
            lock (Followed) return Followed.GetValueOrDefault(id) == log;
        }
    }
}
