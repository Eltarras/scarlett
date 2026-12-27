using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// What Scarlett wrote to hand a game over to Epic's launcher, kept in the settings so that exactly that can be taken
    /// away again and nothing else.
    /// </summary>
    public sealed class EpicHandoverRecord
    {
        /// <summary>The install's ID in the record: 32 upper-case hex digits, new for each handover. Epic keeps it.</summary>
        public string Guid { get; set; } = "";
        /// <summary>The game's folder.</summary>
        public string Folder { get; set; } = "";
        /// <summary>The files written, in the order they were.</summary>
        public List<EpicHandoverFile> Files { get; set; } = new();
        /// <summary>Folders that weren't there before, outermost first.</summary>
        public List<string> Folders { get; set; } = new();
        /// <summary>When it was written (Unix seconds).</summary>
        public long WrittenAt { get; set; }
        /// <summary>When Epic's own list was first seen to have the game (Unix seconds); 0 while it hasn't.</summary>
        public long TakenOverAt { get; set; }
    }

    public sealed class EpicHandoverFile
    {
        public string Path { get; set; } = "";
        /// <summary>The content's SHA-256: a file that Epic has changed since is Epic's and stays.</summary>
        public string Sha256 { get; set; } = "";
    }

    /// <summary>
    /// Hands a finished game of Scarlett's downloader (Legendary) over to the Epic Games Launcher: writes the record the old
    /// launcher kept of an install, which the new one looks for with Settings → Library → "Scan for installed games". It is a
    /// file in ProgramData (<c>&lt;guid&gt;.item</c>) and two in the game's <c>.egstore</c> folder: the build's own manifest,
    /// which Legendary keeps, and a small one naming the game. The game's files are neither read, moved, changed nor deleted;
    /// nothing that is there is ever written over; and a game Epic has any record of is refused.
    /// Which fields a record has is known from the old launcher's own files and from Legendary's documented exchange with
    /// it; what the new launcher makes of them from other projects' reading of 0.137. Epic documents none of it.
    /// No WinUI here: linked into the tests, and every folder is passed in.
    /// </summary>
    internal static class EpicHandover
    {
        internal enum Refusal
        {
            None,
            /// <summary>Not in the downloader's list, or its folder or program is gone, or a download of it was cut off.</summary>
            NotWhole,
            /// <summary>The downloader's copy of the build's manifest or of the catalog's entry is missing.</summary>
            NoManifest,
            /// <summary>Epic has a record of it already.</summary>
            EpicHasRecord,
        }

        /// <summary>What Epic's launcher has on a game.</summary>
        internal enum EpicState { Nothing, Unfinished, Installed }

        internal sealed record PlannedFile(string Path, byte[] Bytes);
        internal sealed record Plan(string AppName, string Folder, string Guid, IReadOnlyList<PlannedFile> Files);

        internal const string StoreFolder = ".egstore";

        public static string NewGuid() => System.Guid.NewGuid().ToString("N").ToUpperInvariant();

        // ── What Epic has ───────────────────────────────────────────────

        /// <summary>What the launcher's own list says about a game; an unreadable list throws, as "nothing" would be a guess.</summary>
        /// <param name="dataDir">The new launcher's folder (<see cref="EpicNewLauncher.DataDir"/>).</param>
        public static EpicState InEpicsList(string appName, string dataDir)
        {
            var installs = EpicNewLauncher.Installs(dataDir).Where(i => !i.AddOn && i.AppName.Equals(appName, StringComparison.OrdinalIgnoreCase)).ToList();
            return installs.Count == 0 ? EpicState.Nothing : installs.Any(i => i.Complete) ? EpicState.Installed : EpicState.Unfinished;
        }

        /// <summary>
        /// As <see cref="InEpicsList"/>, and also the old launcher's records and what either leaves in the game's folder once
        /// it has begun with it. What Scarlett itself wrote (<paramref name="own"/>) doesn't count.
        /// </summary>
        public static EpicState StateOf(string appName, string dataDir, string manifestDir, string? gameFolder, string? own)
        {
            var state = InEpicsList(appName, dataDir);
            if (state != EpicState.Nothing) return state;
            if (Directory.Exists(manifestDir))
                foreach (var file in Directory.EnumerateFiles(manifestDir, "*.item"))
                {
                    if (IsOwn(file, own)) continue;
                    var (name, incomplete) = ItemName(file);
                    if (name?.Equals(appName, StringComparison.OrdinalIgnoreCase) == true) return incomplete ? EpicState.Unfinished : EpicState.Installed;
                }
            if (gameFolder is { Length: > 0 } && Path.Combine(gameFolder, StoreFolder) is var store && Directory.Exists(store)
                && Directory.EnumerateFiles(store).Any(f => Path.GetExtension(f).ToLowerInvariant() is ".manifest" or ".mancpn" or ".item" && !IsOwn(f, own)))
                return EpicState.Unfinished;
            return EpicState.Nothing;
        }

        private static bool IsOwn(string file, string? own) =>
            own is { Length: > 0 } && Path.GetFileNameWithoutExtension(file).Equals(own, StringComparison.OrdinalIgnoreCase);

        private static (string? AppName, bool Incomplete) ItemName(string file)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return default;
                return (Text(r, "AppName"), r.TryGetProperty("bIsIncompleteInstall", out var v) && v.ValueKind == JsonValueKind.True);
            }
            catch (JsonException) { return default; }
        }

        // ── Writing it ──────────────────────────────────────────────────

        /// <summary>What would be written for a game, or why it can't be handed over. Reads only.</summary>
        /// <param name="installedJson">Legendary's list of installs.</param>
        /// <param name="configDir">Legendary's folder.</param>
        /// <param name="dataDir">The new launcher's folder.</param>
        /// <param name="manifestDir">Where the old launcher kept its records.</param>
        public static Refusal Prepare(string appName, string? installedJson, string configDir, string dataDir, string manifestDir, string guid, out Plan? plan)
        {
            plan = null;
            if (!EpicRockstar.IsPlain(appName) || string.IsNullOrWhiteSpace(installedJson)) return Refusal.NotWhole;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(installedJson); }
            catch (JsonException) { return Refusal.NotWhole; }
            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty(appName, out var game)
                    || game.ValueKind != JsonValueKind.Object || Text(game, "install_path") is not { Length: > 0 } folder
                    || Text(game, "version") is not { Length: > 0 } version || Text(game, "executable") is not { Length: > 0 } program)
                    return Refusal.NotWhole;
                if (True(game, "is_dlc") || (Text(game, "platform") ?? "Windows") != "Windows") return Refusal.NotWhole;
                if (File.Exists(Path.Combine(configDir, "tmp", appName + ".resume")) || !Directory.Exists(folder)
                    || !File.Exists(Path.Combine(folder, program.TrimStart('/', '\\')))) return Refusal.NotWhole;
                if (StateOf(appName, dataDir, manifestDir, folder, own: null) != EpicState.Nothing) return Refusal.EpicHasRecord;

                var metadata = Path.Combine(configDir, "metadata", appName + ".json");
                var entry = File.Exists(metadata) ? EpicRockstar.Read(File.ReadAllText(metadata)) : default;
                var manifest = ManifestFile(configDir, appName, version);
                if (entry.Namespace is not { Length: > 0 } || entry.ItemId is not { Length: > 0 } || manifest == null) return Refusal.NoManifest;
                var build = File.ReadAllBytes(manifest);
                if (build.Length == 0) return Refusal.NoManifest;

                var store = Path.Combine(folder, StoreFolder);
                // The launcher's record last: until it is there, Epic finds nothing half-written.
                plan = new Plan(appName, folder, guid, new PlannedFile[]
                {
                    new(Path.Combine(store, guid + ".manifest"), build),
                    new(Path.Combine(store, guid + ".mancpn"), NameFile(appName, entry)),
                    new(Path.Combine(manifestDir, guid + ".item"), Item(appName, game, entry, folder, version, program, guid)),
                });
                return Refusal.None;
            }
        }

        /// <summary>Legendary's copy of the installed build's manifest, by the name it gives the file (older versions left the platform out).</summary>
        internal static string? ManifestFile(string configDir, string appName, string version)
        {
            foreach (var name in new[] { $"{appName}_Windows_{version}", $"{appName}_{version}" })
            {
                var file = Path.Combine(configDir, "manifests", string.Concat(name.Where(c => !"<>:\"/\\|?*".Contains(c))) + ".manifest");
                if (File.Exists(file)) return file;
            }
            return null;
        }

        /// <summary>
        /// Writes the plan. <paramref name="remember"/> is given what will be written before anything is, so that a Scarlett
        /// that ends half-way can still take it back. When a file can't be written, what was is taken back and the error goes on.
        /// </summary>
        public static void Write(Plan plan, DateTimeOffset now, Action<EpicHandoverRecord> remember)
        {
            var record = new EpicHandoverRecord
            {
                Guid = plan.Guid,
                Folder = plan.Folder,
                Files = plan.Files.Select(f => new EpicHandoverFile { Path = f.Path, Sha256 = Convert.ToHexString(SHA256.HashData(f.Bytes)) }).ToList(),
                Folders = plan.Files.SelectMany(f => MissingFolders(Path.GetDirectoryName(f.Path)!)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                WrittenAt = now.ToUnixTimeSeconds(),
            };
            remember(record);
            try
            {
                foreach (var folder in record.Folders) Directory.CreateDirectory(folder);
                foreach (var file in plan.Files) WriteNew(file);
            }
            catch
            {
                TakeBack(record);
                throw;
            }
        }

        /// <summary>A new file or none: one that is there is never touched, and one that couldn't be finished goes again.</summary>
        private static void WriteNew(PlannedFile file)
        {
            using (var stream = new FileStream(file.Path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                try
                {
                    stream.Write(file.Bytes);
                    stream.Flush(flushToDisk: true);
                    return;
                }
                catch { } // it is ours, begun just now
            }
            File.Delete(file.Path);
            throw new IOException("A file of the handover couldn't be written.");
        }

        private static List<string> MissingFolders(string folder)
        {
            var missing = new List<string>();
            for (string? at = folder; at is { Length: > 0 } && !Directory.Exists(at); at = Path.GetDirectoryName(at)) missing.Insert(0, at);
            return missing;
        }

        // ── Taking it back ──────────────────────────────────────────────

        /// <summary>
        /// Removes what Scarlett wrote: each file while its content is still the one written, then the folders Scarlett made,
        /// while they are empty. False when something of it couldn't be deleted now and is worth another try.
        /// </summary>
        /// <param name="launchersPartOnly">Only the record outside the game's folder: Epic has taken the game over, and what is in the game's folder is its own now.</param>
        public static bool TakeBack(EpicHandoverRecord record, bool launchersPartOnly = false)
        {
            bool all = true;
            // The launcher's record first: without it, Epic makes nothing of the rest.
            foreach (var file in Enumerable.Reverse(record.Files))
            {
                if (launchersPartOnly && !Path.GetExtension(file.Path).Equals(".item", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    if (!File.Exists(file.Path) || !Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file.Path))).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) continue;
                    File.Delete(file.Path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { all = false; }
            }
            foreach (var folder in Enumerable.Reverse(record.Folders))
            {
                try
                {
                    // Not recursive: Windows itself refuses for a folder with anything in it.
                    if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return all;
        }

        // ── The files' content ──────────────────────────────────────────

        private static byte[] NameFile(string appName, EpicRockstar.Entry entry) => Json(w =>
        {
            w.WriteNumber("FormatVersion", 0);
            w.WriteString("AppName", appName);
            w.WriteString("CatalogItemId", entry.ItemId);
            w.WriteString("CatalogNamespace", entry.Namespace);
        });

        private static byte[] Item(string appName, JsonElement game, EpicRockstar.Entry entry, string folder, string version, string program, string guid) => Json(w =>
        {
            w.WriteNumber("FormatVersion", 0);
            w.WriteBoolean("bIsIncompleteInstall", false);
            w.WriteString("LaunchCommand", Text(game, "launch_parameters") ?? "");
            w.WriteString("LaunchExecutable", program);
            w.WriteString("ManifestLocation", folder + "/" + StoreFolder);
            w.WriteBoolean("bIsApplication", true);
            w.WriteBoolean("bIsExecutable", true);
            w.WriteBoolean("bIsManaged", false);
            w.WriteBoolean("bNeedsValidation", True(game, "needs_verification"));
            w.WriteBoolean("bRequiresAuth", true);
            w.WriteBoolean("bCanRunOffline", True(game, "can_run_offline"));
            w.WriteString("AppName", appName);
            Strings(w, "BaseURLs", game, "base_urls");
            w.WriteString("BuildLabel", "Live");
            w.WriteString("CatalogItemId", entry.ItemId);
            w.WriteString("CatalogNamespace", entry.Namespace);
            w.WriteStartArray("AppCategories");
            foreach (var category in new[] { "public", "games", "applications" }) w.WriteStringValue(category);
            w.WriteEndArray();
            foreach (var none in new[] { "ChunkDbs", "CompatibleApps", "InstallComponents", "PrereqIds", "ProcessNames" })
            {
                w.WriteStartArray(none);
                w.WriteEndArray();
            }
            w.WriteString("DisplayName", Text(game, "title") ?? appName);
            w.WriteString("InstallationGuid", guid);
            w.WriteString("InstallLocation", folder);
            w.WriteString("InstallSessionId", "");
            Strings(w, "InstallTags", game, "install_tags");
            w.WriteString("HostInstallationGuid", "");
            w.WriteString("StagingLocation", folder + "/" + StoreFolder + "/bps");
            w.WriteString("TechnicalType", "");
            w.WriteString("VaultThumbnailUrl", "");
            w.WriteString("VaultTitleText", "");
            w.WriteNumber("InstallSize", game.TryGetProperty("install_size", out var size) && size.TryGetInt64(out long bytes) ? bytes : 0);
            w.WriteString("MainWindowProcessName", "");
            w.WriteString("MainGameAppName", appName);
            w.WriteString("MandatoryAppFolderName", entry.FolderName ?? "");
            w.WriteString("OwnershipToken", True(game, "requires_ot") ? "true" : "false");
            w.WriteString("AppVersionString", version);
            w.WriteString("FullAppName", appName);
        });

        private static byte[] Json(Action<Utf8JsonWriter> write)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                write(writer);
                writer.WriteEndObject();
            }
            return stream.ToArray();
        }

        private static void Strings(Utf8JsonWriter writer, string name, JsonElement from, string property)
        {
            writer.WriteStartArray(name);
            if (from.TryGetProperty(property, out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var value in list.EnumerateArray())
                    if (value.ValueKind == JsonValueKind.String) writer.WriteStringValue(value.GetString());
            writer.WriteEndArray();
        }

        private static string? Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static bool True(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    }
}
