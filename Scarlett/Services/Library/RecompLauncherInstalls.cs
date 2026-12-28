using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// RecompLauncher's installed games: PC versions of console games that it sets up from the player's own copies. It keeps
    /// them in the "installed" section of library.json in its data folder. The same file holds its settings, a proxy
    /// password among them: only that section is ever read (<see cref="JsonSection"/>), and nothing of the file is logged.
    /// Names of the original games and the addresses of pictures come from the copy of its catalog beside it, and the
    /// pictures from the ones it has on disk. A game starts and is uninstalled through RecompLauncher, which sets it up,
    /// fetches its cloud save and counts its achievements. Nothing here goes online. Free of Windows calls.
    /// </summary>
    internal static class RecompLauncherInstalls
    {
        internal const string Name = "RecompLauncher", Link = "recomplauncher", Program = "recomplauncher.exe";

        /// <summary>Between a release with several games and one of them: "pack--second".</summary>
        private const string InPack = "--";

        /// <summary>One installed game.</summary>
        /// <param name="Id">What RecompLauncher starts it by.</param>
        /// <param name="Original">The game it is a version of, when that has a name of its own.</param>
        internal sealed record Install(string Id, string Name, string Folder, string? Original = null, long LastPlayed = 0, long Added = 0,
            Pictures? Art = null);

        /// <summary>Pictures of a game on this device, or null for each that isn't.</summary>
        internal sealed record Pictures(string? Cover, string? Wide, string? Hero, string? Logo);

        /// <summary>A game in the "installed" section. Everything else in it is left where it is.</summary>
        internal sealed record Entry(string Id, string? Name, string? Folder, string? Original, long Seconds, long LastPlayed, long Added,
            Pictures Own, IReadOnlyDictionary<string, (long Seconds, long LastPlayed)> Parts);

        /// <summary>What the catalog says of a game: the original's name, the addresses of its pictures, and the games in it.</summary>
        internal sealed record Listing(string? Original, Addresses Art, IReadOnlyList<Part> Parts);

        /// <summary>Where the web has a game's pictures. Only used to find RecompLauncher's own copies of them.</summary>
        internal sealed record Addresses(IReadOnlyList<string> Cover, IReadOnlyList<string> Wide, IReadOnlyList<string> Hero, IReadOnlyList<string> Logo);

        /// <summary>One game of a release that has several.</summary>
        internal sealed record Part(string Id, string? Name, Addresses Art);

        // ── Where it keeps them ─────────────────────────────────────────────

        /// <summary>Its data folder: beside its program for a portable one (a file named "portable" says so), else the user's.</summary>
        internal static string DataFolder(string program, string appData, Func<string, bool> fileExists)
        {
            string folder = Path.GetDirectoryName(program) ?? "";
            return fileExists(Path.Combine(folder, "portable")) || fileExists(Path.Combine(folder, "portable.txt"))
                ? Path.Combine(folder, "data") : Path.Combine(appData, "com.recomplauncher.app");
        }

        /// <summary>
        /// The installed games RecompLauncher can start. None when its file isn't there, can't be read or isn't what it was:
        /// that is one line in the log, without anything the file holds.
        /// </summary>
        internal static List<Install> Scan(string data, int againAfter = AgainAfter)
        {
            if (ReadEntries(data, againAfter) is not { Count: > 0 } entries) return new();
            var listings = Catalog(data, entries.Select(entry => entry.Id).ToHashSet());
            return entries.SelectMany(entry => Resolve(entry, listings.GetValueOrDefault(entry.Id), data, Directory.Exists,
                path => File.Exists(path) && IsPicture(path), OwnParts, (id, reason) => LauncherGames.LogOnce(Name, id, reason))).DistinctBy(install => install.Id).ToList();
        }

        /// <summary>How long after a failed look at its file the second one comes, in ms: RecompLauncher may be writing it.</summary>
        private const int AgainAfter = 300;

        /// <summary>The entries of its library, or null when they can't be read, now or a moment later.</summary>
        private static List<Entry>? ReadEntries(string data, int againAfter)
        {
            try { return Read(); }
            catch (Exception) { System.Threading.Thread.Sleep(againAfter); }
            try { return Read(); }
            catch (Exception ex)
            {
                // By kind, not by message: a message can quote the file.
                LauncherGames.LogOnce(Name, "", $"its list of games can't be read ({ex.GetType().Name})");
                return null;
            }

            List<Entry> Read()
            {
                string path = Path.Combine(data, "library.json");
                if (!File.Exists(path)) return new(); // set up, nothing installed yet
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
                return Entries(JsonSection.Read(file, "installed"));
            }
        }

        /// <summary>
        /// Its total of the time played in seconds, by id, for the games played at all. Null when its file can't be read just now.
        /// </summary>
        internal static Dictionary<string, long>? Playtime(string data, int againAfter = AgainAfter)
        {
            if (ReadEntries(data, againAfter) is not { } entries) return null;
            var seconds = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (entry.Seconds > 0) seconds[entry.Id] = entry.Seconds;
                foreach (var (part, played) in entry.Parts)
                    if (played.Seconds > 0) seconds[entry.Id + InPack + part] = played.Seconds;
            }
            return seconds;
        }

        // ── Its library ─────────────────────────────────────────────────────

        /// <summary>The games in the "installed" section. One that isn't what it was is passed over, the others stay.</summary>
        internal static List<Entry> Entries(byte[] section)
        {
            using var json = Parse(section);
            var entries = new List<Entry>();
            foreach (var game in json.RootElement.EnumerateObject())
            {
                if (game.Value.ValueKind != JsonValueKind.Object) continue;
                var parts = new Dictionary<string, (long, long)>(StringComparer.Ordinal);
                if (game.Value.TryGetProperty("games", out var played) && played.ValueKind == JsonValueKind.Object)
                    foreach (var part in played.EnumerateObject())
                        if (part.Value.ValueKind == JsonValueKind.Object)
                            parts[part.Name] = (Number(part.Value, "played_secs"), Number(part.Value, "last_played"));
                entries.Add(new Entry(game.Name, Text(game.Value, "name"), Text(game.Value, "path"), Text(game.Value, "game"),
                    Number(game.Value, "played_secs"), Number(game.Value, "last_played"), Number(game.Value, "installed_at"),
                    new Pictures(Text(game.Value, "cover_file"), Text(game.Value, "grid_file"), Text(game.Value, "hero_file"), Text(game.Value, "logo_file")), parts));
            }
            return entries;
        }

        /// <summary>
        /// The games an entry stands for: itself, or each game of a release that has several. <paramref name="ownParts"/> reads
        /// the list in the release's own folder, which counts before the catalog's.
        /// </summary>
        internal static IEnumerable<Install> Resolve(Entry entry, Listing? listing, string data, Func<string, bool> folderExists,
            Func<string, bool> pictureExists, Func<string, IReadOnlyList<Part>?> ownParts, Action<string, string> leftOut)
        {
            if (!IsId(entry.Id)) { leftOut("", "a record without a usable id"); yield break; }
            if (LauncherGames.Folder(entry.Folder) is not { } folder) { leftOut(entry.Id, "no folder"); yield break; }
            if (!folderExists(folder)) { leftOut(entry.Id, "its folder is gone"); yield break; }

            var known = listing?.Parts ?? Array.Empty<Part>();
            var parts = ownParts(folder) is { Count: > 0 } own ? own : known;
            if (parts.Count <= 1)
            {
                string? name = Clean(entry.Name) ?? Clean(listing?.Original);
                if (name == null) { leftOut(entry.Id, "no name"); yield break; }
                yield return new Install(entry.Id, name, folder, Other(Clean(listing?.Original) ?? Clean(entry.Original), name),
                    entry.LastPlayed, entry.Added, Find(entry.Own, listing?.Art, data, pictureExists));
                yield break;
            }
            foreach (var part in parts)
            {
                string id = entry.Id + InPack + part.Id;
                if (!IsId(part.Id)) { leftOut(entry.Id, "one of its games without a usable id"); continue; }
                // The two lists can give a game different ids; its name is the same in both.
                var listed = known.FirstOrDefault(other => other.Id == part.Id)
                    ?? known.FirstOrDefault(other => part.Name != null && string.Equals(other.Name, part.Name, StringComparison.OrdinalIgnoreCase));
                if ((Clean(part.Name) ?? Clean(listed?.Name)) is not { } name) { leftOut(id, "no name"); continue; }
                yield return new Install(id, name, folder, null, entry.Parts.GetValueOrDefault(part.Id).LastPlayed, entry.Added, Find(null, listed?.Art, data, pictureExists));
            }
        }

        /// <summary>
        /// The games of a release by its own file, recomplauncher.json in its folder. Entries that are another console's
        /// edition of one before them are that game: the player plays one edition at a time, under the first one's id.
        /// </summary>
        private static IReadOnlyList<Part>? OwnParts(string folder)
        {
            try
            {
                var file = new FileInfo(Path.Combine(folder, "recomplauncher.json"));
                if (!file.Exists || file.Length > 4 * 1024 * 1024) return null;
                using var json = Parse(File.ReadAllBytes(file.FullName));
                return Parts(json.RootElement);
            }
            catch (Exception) { return null; } // the catalog has the list as well
        }

        internal static IReadOnlyList<Part> Parts(JsonElement release)
        {
            if (release.ValueKind != JsonValueKind.Object || !release.TryGetProperty("games", out var games) || games.ValueKind != JsonValueKind.Array)
                return Array.Empty<Part>();
            var all = games.EnumerateArray().Where(game => game.ValueKind == JsonValueKind.Object && Text(game, "id") != null).ToList();
            var ids = all.Select(game => Text(game, "id")!).ToHashSet(StringComparer.Ordinal);
            return all.Where(game => Text(game, "edition_of") is not { } lead || !ids.Contains(lead))
                .Select(game => new Part(Text(game, "id")!, Text(game, "name"), ArtOf(game))).DistinctBy(part => part.Id).ToList();
        }

        // ── Its copy of the catalog ─────────────────────────────────────────

        private static readonly object CatalogGate = new();
        private static (string Path, DateTime Written, long Length, HashSet<string> Ids, Dictionary<string, Listing> Listings)? _catalog;

        /// <summary>
        /// What the catalog says of these games. The file is about 20 MB: it is read again only once it changed, or for other
        /// games than last time.
        /// </summary>
        private static Dictionary<string, Listing> Catalog(string data, HashSet<string> ids)
        {
            var file = new FileInfo(Path.Combine(data, "cache", "pc-catalog.json"));
            lock (CatalogGate)
            {
                try
                {
                    if (!file.Exists || file.Length > 256 * 1024 * 1024) return new();
                    if (_catalog is { } last && last.Path == file.FullName && last.Written == file.LastWriteTimeUtc && last.Length == file.Length
                        && last.Ids.SetEquals(ids)) return last.Listings;
                    var listings = Listings(File.ReadAllBytes(file.FullName), ids);
                    _catalog = (file.FullName, file.LastWriteTimeUtc, file.Length, ids, listings);
                    return listings;
                }
                catch (Exception ex)
                {
                    LauncherGames.LogOnce(Name, "", $"names and pictures from its catalog: unreadable ({ex.GetType().Name})");
                    return _catalog?.Path == file.FullName ? _catalog.Value.Listings : new();
                }
            }
        }

        /// <summary>The entries of these games in the catalog's "apps"; the thousands of others are passed over unread.</summary>
        internal static Dictionary<string, Listing> Listings(ReadOnlySpan<byte> catalog, IReadOnlySet<string> ids)
        {
            var found = new Dictionary<string, Listing>(StringComparer.Ordinal);
            if (catalog.StartsWith("\uFEFF"u8)) catalog = catalog[3..];
            var reader = new Utf8JsonReader(catalog);
            while (reader.Read())
            {
                if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName) continue;
                bool apps = reader.ValueTextEquals("apps"u8);
                reader.Read();
                if (!apps || reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.StartObject || IdOf(reader) is not { } id || !ids.Contains(id)) { reader.Skip(); continue; }
                    using var app = JsonDocument.ParseValue(ref reader);
                    found[id] = Describe(app.RootElement);
                    if (found.Count == ids.Count) return found;
                }
                return found;
            }
            return found;
        }

        /// <summary>The id of the entry the reader is at (a copy: the reader itself stays where it is).</summary>
        private static string? IdOf(Utf8JsonReader reader)
        {
            int depth = reader.CurrentDepth;
            while (reader.Read() && reader.CurrentDepth > depth)
            {
                bool id = reader.ValueTextEquals("id"u8);
                reader.Read();
                if (id) return reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                reader.Skip();
            }
            return null;
        }

        private static Listing Describe(JsonElement app)
        {
            // The project's own list first, as RecompLauncher has it; then the catalog's.
            var catalogued = Parts(app);
            var own = Parts(Property(app, "launcher")) is { Count: > 0 } any ? any : Parts(Property(Property(app, "launcher_for"), "windows"));
            var parts = own.Count == 0 ? catalogued : own.Select(part => part with
            {
                Art = (catalogued.FirstOrDefault(other => other.Id == part.Id)
                    ?? catalogued.FirstOrDefault(other => other.Name != null && string.Equals(other.Name, part.Name, StringComparison.OrdinalIgnoreCase)) ?? part).Art,
            }).ToList();
            return new Listing(Text(app, "game"), ArtOf(app), parts);
        }

        private static JsonElement Property(JsonElement of, string name) =>
            of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) ? value : default;

        // ── Pictures ────────────────────────────────────────────────────────

        private static Addresses ArtOf(JsonElement game)
        {
            return new Addresses(Of("cover"), Of("project_grid", "grid"), Of("hero", "hero_4k"), Of("logo"));
            IReadOnlyList<string> Of(params string[] names) => names.Select(name => Text(game, name)).OfType<string>().ToList();
        }

        /// <summary>The player's own picture, else RecompLauncher's copy of the catalog's. Neither is fetched when it isn't there.</summary>
        private static Pictures Find(Pictures? own, Addresses? art, string data, Func<string, bool> exists)
        {
            return new Pictures(Pick(own?.Cover, art?.Cover), Pick(own?.Wide, art?.Wide), Pick(own?.Hero, art?.Hero), Pick(own?.Logo, art?.Logo));
            string? Pick(string? chosen, IReadOnlyList<string>? addresses) =>
                (addresses ?? Array.Empty<string>()).Select(address => CachedPicture(data, address)).Prepend(Within(chosen, data)).FirstOrDefault(path => path != null && exists(path));
        }

        /// <summary>A picture the player chose is a copy in the data folder. Another place isn't one of them.</summary>
        private static string? Within(string? path, string data) =>
            LauncherGames.Folder(path) is { } full && full.StartsWith(data.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? full : null;

        /// <summary>Where RecompLauncher keeps a picture it has shown: named after its address.</summary>
        internal static string CachedPicture(string data, string address) =>
            Path.Combine(data, "cache", "img", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address)), 0, 16).ToLowerInvariant());

        /// <summary>Whether a file begins as a PNG, JPEG or WebP does: the cached ones have no extension to go by.</summary>
        private static bool IsPicture(string path)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
                Span<byte> start = stackalloc byte[12];
                return IsPicture(start[..file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false)]);
            }
            catch (Exception) { return false; }
        }

        internal static bool IsPicture(ReadOnlySpan<byte> start) =>
            start.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) || start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])
            || (start.Length >= 12 && start.StartsWith("RIFF"u8) && start[8..].StartsWith("WEBP"u8));

        // ── Starting and uninstalling ───────────────────────────────────────

        /// <summary>
        /// What its own shortcuts pass on. RecompLauncher stays open until the game closes, and asks nothing, as its "launch"
        /// link does.
        /// </summary>
        internal static string Arguments(string id) => "--play " + id;

        /// <summary>Its own question to uninstall. A release with several games is uninstalled as a whole.</summary>
        internal static string UninstallLink(string id) => $"{Link}://uninstall/{(id.IndexOf(InPack, StringComparison.Ordinal) is > 0 and var at ? id[..at] : id)}";

        /// <summary>Whether a title added by hand is this game: a shortcut RecompLauncher made, or its link.</summary>
        internal static bool Starts(string id, OwnTitle own)
        {
            if (own.Links.Any(link => link.TrimEnd('/').Equals($"{Link}://launch/{id}", StringComparison.OrdinalIgnoreCase))) return true;
            if (!own.Programs.Any(program => program[(program.LastIndexOf('\\') + 1)..].Equals(Program, StringComparison.OrdinalIgnoreCase))) return false;
            var words = own.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int play = Array.IndexOf(words, "--play");
            return play >= 0 && play + 1 < words.Length && words[play + 1].Trim('"').Equals(id, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Letters, numbers, dashes and underscores: it goes into a command line and a link, where nothing else may slip in.</summary>
        internal static bool IsId(string id) =>
            id.Length is > 0 and <= 160 && char.IsAsciiLetterOrDigit(id[0]) && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

        // ── Reading values ──────────────────────────────────────────────────

        private static JsonDocument Parse(byte[] json) =>
            JsonDocument.Parse(json.AsSpan().StartsWith("\uFEFF"u8) ? json.AsMemory(3) : json);

        private static string? Text(JsonElement of, string name) =>
            Property(of, name) is { ValueKind: JsonValueKind.String } value && value.GetString() is { Length: > 0 } text ? text : null;

        /// <summary>A count or a time; 0 for one that is missing, negative or beyond anything played.</summary>
        private static long Number(JsonElement of, string name) =>
            Property(of, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out long number) && number is > 0 and < 100_000_000_000 ? number : 0;

        private static string? Clean(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

        private static string? Other(string? original, string name) =>
            original != null && !original.Equals(name, StringComparison.OrdinalIgnoreCase) ? original : null;
    }
}
