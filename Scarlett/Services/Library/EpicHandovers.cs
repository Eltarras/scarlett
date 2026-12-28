using Scarlett.Models;
using Scarlett.Services.Downloads;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// The Epic games that only Epic's launcher can start (<see cref="EpicRockstar"/>): new ones are installed by it, one
    /// Scarlett's downloader has installed is stopped at Play and can be handed over (<see cref="EpicHandover"/>), and one
    /// Epic has is started, updated and uninstalled by Epic. The first three are Experimental
    /// (<see cref="ExperimentalFeature.EpicHandover"/>); the last holds on both channels, as nothing else works for them,
    /// and so does looking after a record that is written.
    /// </summary>
    internal static class EpicHandovers
    {
        /// <summary>Where a game is on its way to Epic, as the handover's page says it.</summary>
        internal enum Stage
        {
            /// <summary>It can be handed over.</summary>
            Offer,
            /// <summary>The record is written; Epic hasn't looked for it yet.</summary>
            Waiting,
            /// <summary>Epic has begun with the game and isn't done with it.</summary>
            EpicUnfinished,
            /// <summary>Epic has it.</summary>
            EpicHasIt,
            NoLauncher,
            /// <summary>Only the old launcher is here, or the new one was never opened.</summary>
            LauncherNotReady,
        }

        /// <summary>
        /// How long the launcher's record stays once Epic has the game: the launcher is still reading it, and files it away
        /// by itself. What is left of it after that is removed, so that a later search doesn't find it again.
        /// </summary>
        private static readonly TimeSpan TidyAfter = TimeSpan.FromMinutes(10);

        private static readonly object Gate = new();
        private static readonly ConcurrentDictionary<string, bool> Rockstar = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Epic's own list has a game that Scarlett handed over: its name. On the scan's thread.</summary>
        public static event Action<string>? TakenOver;

        public static bool Offered => ExperimentalFeatures.IsOn(ExperimentalFeature.EpicHandover);

        private static Dictionary<string, EpicHandoverRecord> Records => SettingsStore.Data.EpicHandovers;

        // ── Which games ─────────────────────────────────────────────────

        /// <summary>An Epic game that starts through Rockstar's launcher. Reads a small file the first time a game is asked about.</summary>
        public static bool IsRockstar(string appName)
        {
            if (Rockstar.TryGetValue(appName, out bool known)) return known;
            var metadata = Metadata(appName);
            bool rockstar = EpicRockstar.Is(appName, EpicRockstar.Read(metadata).Developer);
            if (metadata != null) Rockstar[appName] = rockstar; // else asked again: the downloader writes the file as it lists the games
            return rockstar;
        }

        private static string? Metadata(string appName)
        {
            if (!EpicRockstar.IsPlain(appName)) return null;
            try
            {
                var file = Path.Combine(Legendary.ConfigDir, "metadata", appName + ".json");
                return File.Exists(file) ? File.ReadAllText(file) : null;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Epic] catalog entry of {appName} unreadable: {ex.GetType().Name}");
                return null;
            }
        }

        /// <summary>Epic's launcher has it and nothing but Epic can start it: the start, updates and uninstall are Epic's.</summary>
        public static bool ThroughEpic(Game game) =>
            game is { Source: GameSource.Epic, LaunchKind: LaunchKind.Uri } && IsRockstar(game.SourceId);

        /// <summary>Play does nothing for it yet: the downloader has it, and Epic doesn't.</summary>
        public static bool StopsPlay(Game game) => Offered && InstalledHere(game);

        /// <summary>≡ Options offers the handover, or shows how one stands (on Stable too: what is written there can be taken back).</summary>
        public static bool HasPage(Game game) => InstalledHere(game) && (Offered || Waits(game.SourceId));

        private static bool InstalledHere(Game game) =>
            game is { Source: GameSource.Epic, LaunchKind: not LaunchKind.Uri } && IsRockstar(game.SourceId);

        /// <summary>An owned game that Epic's launcher is to install, as Scarlett couldn't start it otherwise.</summary>
        public static bool InstallsThroughEpic(StoreItem item) => Offered && item.Source == GameSource.Epic && IsRockstar(item.Id);

        internal static readonly IReadOnlySet<string> None = new HashSet<string>();

        /// <summary>
        /// The games (app names) Epic's own list has an unfinished first install of, as of the last look through the stores.
        /// The list doesn't say how far one is, nor whether it is paused.
        /// </summary>
        internal static IReadOnlySet<string> Unfinished { get; set; } = None;

        /// <summary>An owned game that Epic's launcher has begun to install and isn't done with.</summary>
        public static bool EpicInstalls(StoreItem item) => Unfinished.Contains(item.Id) && InstallsThroughEpic(item);

        // ── Epic's launcher ─────────────────────────────────────────────

        /// <summary>Epic's launcher is on this device.</summary>
        public static bool LauncherInstalled => WindowsApps.LinkProgram("com.epicgames.launcher") != null;

        /// <summary>Its settings, where "Scan for installed games" is.</summary>
        public const string SettingsLink = "com.epicgames.launcher://settings";
        public const string LauncherLink = "com.epicgames.launcher://library";

        public static string InstallLink(StoreItem item)
        {
            var entry = EpicRockstar.Read(Metadata(item.Id));
            return entry.ItemId == null && item.InstallUri.Length > 0 ? item.InstallUri
                : EpicRockstar.Link(entry.Namespace, entry.ItemId, item.Id, "install");
        }

        public static string UninstallLink(Game game) => EpicRockstar.Link(game.LaunchTarget, "uninstall");

        // ── The handover ────────────────────────────────────────────────

        /// <summary>A record is written that Epic hasn't taken over.</summary>
        public static bool Waits(string appName) => Records.TryGetValue(appName, out var record) && record.TakenOverAt == 0;

        /// <summary>
        /// Any record of Scarlett's may still be in the old launcher's folder: the downloader's own exchange with that
        /// launcher (egl-sync) must not run then, as it would write one for each of its games there.
        /// </summary>
        public static bool RecordsOut => Records.Count > 0;

        /// <summary>A file of the old launcher's that Scarlett wrote: it doesn't mean that Epic has the game.</summary>
        public static bool IsOwn(string itemFile) =>
            Records.Values.Any(r => r.Guid.Equals(Path.GetFileNameWithoutExtension(itemFile), StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Its updates aren't the downloader's: Epic has it, or has been given a record that names the version it has now.
        /// </summary>
        public static HashSet<string> NotUpdatedHere() => LibraryService.Games.Concat(LibraryService.Apps).Where(ThroughEpic).Select(g => g.SourceId)
            .Concat(Records.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);

        /// <summary>How it stands now, by the files. Not for the UI thread.</summary>
        public static Stage Look(Game game)
        {
            var own = Records.GetValueOrDefault(game.SourceId);
            switch (EpicHandover.StateOf(game.SourceId, EpicNewLauncher.DataDir, GameSources.EpicManifestDir, game.InstallDir, own?.Guid))
            {
                case EpicHandover.EpicState.Installed: return Stage.EpicHasIt;
                case EpicHandover.EpicState.Unfinished: return Stage.EpicUnfinished;
            }
            if (own != null) return Stage.Waiting; // first: it can be taken back without the launcher too
            if (!LauncherInstalled) return Stage.NoLauncher;
            return Directory.Exists(EpicNewLauncher.DataDir) ? Stage.Offer : Stage.LauncherNotReady;
        }

        /// <summary>Whether Epic's launcher has any record of the game. Not for the UI thread.</summary>
        public static bool EpicHas(Game game) => EpicHandover.StateOf(game.SourceId, EpicNewLauncher.DataDir, GameSources.EpicManifestDir,
            game.InstallDir, Records.GetValueOrDefault(game.SourceId)?.Guid) != EpicHandover.EpicState.Nothing;

        /// <summary>Writes the record. Throws when a file couldn't be written; nothing is left behind then.</summary>
        public static Task<EpicHandover.Refusal> HandOverAsync(Game game) => Task.Run(() =>
        {
            lock (Gate)
            {
                if (Records.ContainsKey(game.SourceId)) return EpicHandover.Refusal.None; // pressed twice
                var refusal = EpicHandover.Prepare(game.SourceId, Legendary.ReadInstalledJson(), Legendary.ConfigDir, EpicNewLauncher.DataDir,
                    GameSources.EpicManifestDir, EpicHandover.NewGuid(), out var plan);
                if (plan == null)
                {
                    DebugLogger.Log($"[Epic] {game.Key} isn't handed over: {refusal}");
                    return refusal;
                }
                try { EpicHandover.Write(plan, DateTimeOffset.UtcNow, record => Keep(game.SourceId, record)); }
                catch (Exception ex)
                {
                    DebugLogger.Log($"[Epic] {game.Key}: the record couldn't be written: {ex.GetType().Name} {ex.Message}");
                    TakeBackNow(game.SourceId);
                    throw;
                }
                DebugLogger.Log($"[Epic] {game.Key}: record {plan.Guid} written for Epic's launcher ({string.Join(", ", plan.Files.Select(f => $"{f.Path} {f.Bytes.Length} bytes"))})");
                return EpicHandover.Refusal.None;
            }
        });

        /// <summary>Removes what was written, as long as Epic hasn't begun with it. False when it stays, or some of it couldn't go.</summary>
        public static Task<bool> TakeBackAsync(string appName) => Task.Run(() =>
        {
            lock (Gate)
            {
                if (!Records.ContainsKey(appName)) return true;
                if (EpicHandover.InEpicsList(appName, EpicNewLauncher.DataDir) != EpicHandover.EpicState.Nothing) return false;
                return TakeBackNow(appName);
            }
        });

        private static bool TakeBackNow(string appName, bool launchersPartOnly = false)
        {
            if (!Records.TryGetValue(appName, out var record)) return true;
            bool all = EpicHandover.TakeBack(record, launchersPartOnly);
            DebugLogger.Log($"[Epic] {appName}: {(launchersPartOnly ? "what was left of the" : "the")} record {record.Guid} {(all ? "is removed" : "couldn't all be removed; tried again later")}");
            if (all) Keep(appName, null);
            return all;
        }

        /// <summary>
        /// After each look through the stores: notes that Epic has a game that was handed over, and clears away what isn't
        /// needed any more. An unreadable list changes nothing.
        /// </summary>
        public static void Settle()
        {
            if (Records.Count == 0) return;
            foreach (var appName in Records.Keys.ToList())
            {
                try
                {
                    lock (Gate)
                    {
                        if (!Records.TryGetValue(appName, out var record)) continue;
                        var state = EpicHandover.InEpicsList(appName, EpicNewLauncher.DataDir);
                        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        if (record.TakenOverAt == 0)
                        {
                            if (state == EpicHandover.EpicState.Installed)
                            {
                                DebugLogger.Log($"[Epic] {appName} is in Epic's own list now");
                                Keep(appName, new EpicHandoverRecord
                                {
                                    Guid = record.Guid, Folder = record.Folder, Files = record.Files, Folders = record.Folders,
                                    WrittenAt = record.WrittenAt, TakenOverAt = now,
                                });
                            }
                            else
                            {
                                // The game itself has gone: there is nothing left to take over.
                                if (state == EpicHandover.EpicState.Nothing && !Directory.Exists(record.Folder)) TakeBackNow(appName);
                                continue;
                            }
                        }
                        else
                        {
                            if (state == EpicHandover.EpicState.Nothing || Math.Abs(now - record.TakenOverAt) > TidyAfter.TotalSeconds)
                                TakeBackNow(appName, launchersPartOnly: true);
                            continue;
                        }
                    }
                    TakenOver?.Invoke(appName);
                }
                catch (Exception ex) { DebugLogger.Log($"[Epic] looking after the record of {appName}: {ex.GetType().Name} {ex.Message}"); }
            }
        }

        /// <summary>A new dictionary each time: others read the old one on their own thread.</summary>
        private static void Keep(string appName, EpicHandoverRecord? record)
        {
            var records = new Dictionary<string, EpicHandoverRecord>(Records);
            if (record == null) records.Remove(appName);
            else records[appName] = record;
            SettingsStore.Data.EpicHandovers = records;
            SettingsStore.Save();
        }
    }
}
