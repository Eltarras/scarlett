using Scarlett.Services.MouseControls;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Names and types of Steam apps from Steam's own cache in <c>appcache</c>: everything the client knows about the apps in
    /// your library, kept on the PC, so naming uninstalled games needs no network or API key.
    /// </summary>
    /// <remarks>
    /// Two binary formats, both of which hold each app's facts as binary KeyValues.
    /// One file, <c>appinfo.vdf</c>: a header (magic, universe; version 29 adds the offset of a string table), then one entry
    /// per app (app id, size, state, update time, PICS token, two SHA-1s, change number) followed by its KeyValues, and an
    /// app id of 0 at the end. Version 29 writes key names as indexes into the string table instead of inline text.
    /// Since December 2026 (seen 2026-12-17, client 1797451042) Steam turns that into 256 files, <c>appinfo\appinfo_00.vdf</c>
    /// to <c>appinfo_ff.vdf</c>, and removes the old one. Each is a header of eleven numbers (magic, universe, this file's
    /// number, how many files, apps, size of the index, number of strings, size of the strings, size of the data, two
    /// checksums), an index entry per app (app id, place in the data, size, length of what follows and that many bytes), the
    /// key names one after another, and the data: per app a SHA-1 and its KeyValues, with key names as in version 29.
    /// </remarks>
    internal static class SteamAppInfo
    {
        private const uint V27 = 0x07564427, V28 = 0x07564428, V29 = 0x07564429, Split = 0x0756442A;

        /// <param name="Controls">What Steam says about controllers and its own anti-cheat for it.</param>
        /// <param name="Launch">Its launch list, when more than one entry could start on this PC (<see cref="SteamVersions"/>).</param>
        /// <param name="HasLicense">It has a license of its own, which Steam asks to accept before the first start; some only in certain countries.</param>
        /// <param name="Parent">The app it belongs to: a demo's or playtest's full game, a soundtrack's or DLC's game.</param>
        /// <param name="HasCloud">Its store page has the Steam Cloud mark, and Steam shows how its saves are doing (it hides that for a few).</param>
        public sealed record App(string Name, string? Type, IReadOnlyDictionary<string, string>? LocalizedNames = null, SteamControls Controls = default,
            IReadOnlyList<SteamLaunchEntry>? Launch = null, bool HasLicense = false, string? Parent = null, bool HasCloud = false)
        {
            /// <summary>
            /// Steam calls it a game, as it does mods and most test servers. Software ("Application"), demos, playtests, tools, DLC,
            /// soundtracks and videos aren't.
            /// </summary>
            public bool IsGame => Type == null || Type.Equals("game", StringComparison.OrdinalIgnoreCase);
            public bool IsSoftware => Type != null && Type.Equals("application", StringComparison.OrdinalIgnoreCase);
            public bool IsDemo => Type != null && Type.Equals("demo", StringComparison.OrdinalIgnoreCase);
            /// <summary>A playtest, which Steam's list calls "Beta".</summary>
            public bool IsPlaytest => Type != null && Type.Equals("beta", StringComparison.OrdinalIgnoreCase);
            /// <summary>The game a demo or playtest is of; null for everything else.</summary>
            public string? FullGame => IsDemo || IsPlaytest ? Parent : null;
        }

        /// <summary>What one of Steam's files said.</summary>
        /// <param name="Whole">It could be made out to its end.</param>
        /// <param name="Of">How many files the list is split into, by its own word.</param>
        private sealed record Part(DateTime Written, long Length, bool Whole, int Of, Dictionary<string, App> Apps);

        private static (string Steam, Dictionary<string, Part> Parts, Dictionary<string, App> Apps)? _all;
        private static readonly object Gate = new();

        /// <summary>
        /// Every app in Steam's list; a file is read once per change of it (both library scans use this). When one isn't there or
        /// can't be opened (Steam is replacing it), what was said before, and the next call tries again; what can't be made out
        /// is as it was said before.
        /// </summary>
        public static Dictionary<string, App> All(string steamPath)
        {
            var files = Files(steamPath);
            lock (Gate)
            {
                var last = _all is { } kept && kept.Steam == steamPath ? _all : null;
                if (files.Count == 0) return last?.Apps ?? new();
                if (last is { } same && same.Parts.Count == files.Count && files.All(f => Same(same.Parts.GetValueOrDefault(f.FullName), f))) return same.Apps;

                var timer = Stopwatch.StartNew();
                var parts = new Dictionary<string, Part>();
                bool gaps = false;
                foreach (var file in files)
                {
                    var before = last?.Parts.GetValueOrDefault(file.FullName);
                    var part = Same(before, file) ? before : ReadPart(file, null) ?? before;
                    if (part != null) parts[file.FullName] = part;
                    gaps |= part is not { Whole: true } || part.Of > files.Count;
                }
                var apps = new Dictionary<string, App>();
                foreach (var part in parts.Values)
                    foreach (var (id, app) in part.Apps) apps[id] = app;
                if (gaps && last is { } earlier)
                    foreach (var (id, app) in earlier.Apps) apps.TryAdd(id, app);
                if (last == null || last.Value.Parts.Count != parts.Count)
                    DebugLogger.Log($"[Steam] app list: {apps.Count} apps in {parts.Count} of {files.Count} files, {timer.ElapsedMilliseconds} ms{(gaps ? ", incomplete" : "")}");
                _all = (steamPath, parts, apps);
                return apps;
            }
        }

        private static bool Same(Part? part, FileInfo file) => part != null && part.Written == file.LastWriteTimeUtc && part.Length == file.Length;

        /// <summary>When Steam last wrote its list; default when there is none.</summary>
        public static DateTime Written(string steamPath) => Files(steamPath).Select(f => f.LastWriteTimeUtc).DefaultIfEmpty().Max();

        /// <summary>Name and type of each wanted app found in the list (all apps when <paramref name="wanted"/> is null).</summary>
        public static Dictionary<string, App> Read(string steamPath, ICollection<string>? wanted)
        {
            var result = new Dictionary<string, App>();
            foreach (var file in Files(steamPath))
                if (ReadPart(file, wanted) is { } part)
                    foreach (var (id, app) in part.Apps) result[id] = app;
            return result;
        }

        /// <summary>The files Steam's list is in now: the many, or the one of an older client. Where both are left, the last written.</summary>
        private static List<FileInfo> Files(string steamPath)
        {
            try
            {
                var one = new FileInfo(Path.Combine(steamPath, "appcache", "appinfo.vdf"));
                var folder = new DirectoryInfo(Path.Combine(steamPath, "appcache", "appinfo"));
                var many = folder.Exists ? folder.GetFiles("appinfo_*.vdf").OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList() : new List<FileInfo>();
                if (many.Count > 0 && !(one.Exists && one.LastWriteTimeUtc > many.Max(f => f.LastWriteTimeUtc))) return many;
                return one.Exists ? new List<FileInfo> { one } : new List<FileInfo>();
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Steam] the app list can't be found: {ex.Message}");
                return new List<FileInfo>();
            }
        }

        /// <summary>What a file says about the wanted apps (all when null), or null when it isn't there or Windows wouldn't let it be read.</summary>
        private static Part? ReadPart(FileInfo file, ICollection<string>? wanted)
        {
            // As it was when it was looked for: written again since, it doesn't count as read.
            var (written, length) = (file.LastWriteTimeUtc, file.Length);
            byte[] b;
            try { b = File.ReadAllBytes(file.FullName); }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Steam] {file.Name} can't be opened: {ex.Message}");
                return null;
            }
            var apps = new Dictionary<string, App>();
            bool whole = false;
            int of = 1;
            try
            {
                int i = 0;
                uint magic = U32(b, ref i);
                if (magic == Split) whole = ReadSplit(b, wanted, apps, out of);
                else if (magic is V27 or V28 or V29) whole = ReadOne(b, magic, wanted, apps);
                else DebugLogger.Log($"[Steam] {file.Name}: unknown version 0x{magic:X8}");
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Steam] {file.Name} unreadable: {ex.Message}");
            }
            return new Part(written, length, whole, of, apps);
        }

        /// <summary>The one file with every app. False when its end is missing.</summary>
        private static bool ReadOne(byte[] b, uint magic, ICollection<string>? wanted, Dictionary<string, App> apps)
        {
            int i = 8; // magic, universe
            string[]? strings = null;
            if (magic == V29)
            {
                int table = (int)BitConverter.ToInt64(b, i);
                i += 8;
                strings = Strings(b, table + 4, BitConverter.ToInt32(b, table));
            }
            int header = magic == V27 ? 40 : 60; // after the size field: state, update time, token, SHA-1 (+ binary SHA-1)
            while (i + 4 <= b.Length)
            {
                uint appId = U32(b, ref i);
                if (appId == 0) return true;
                int size = (int)U32(b, ref i);
                int next = i + size;
                Add(apps, appId, b, i + header, strings, next, wanted);
                i = next;
            }
            return false;
        }

        /// <summary>One of the many files. False when it is shorter than it says.</summary>
        /// <param name="of">How many files there are.</param>
        private static bool ReadSplit(byte[] b, ICollection<string>? wanted, Dictionary<string, App> apps, out int of)
        {
            const int Header = 44, Sha1 = 20;
            of = BitConverter.ToInt32(b, 12);
            int count = BitConverter.ToInt32(b, 16), index = BitConverter.ToInt32(b, 20);
            int names = BitConverter.ToInt32(b, 24), namesSize = BitConverter.ToInt32(b, 28), dataSize = BitConverter.ToInt32(b, 32);
            var strings = Strings(b, Header + index, names);
            int data = Header + index + namesSize;
            int i = Header;
            for (int n = 0; n < count; n++)
            {
                uint appId = U32(b, ref i);
                int start = data + (int)U32(b, ref i);
                int end = start + (int)U32(b, ref i);
                int extra = (int)U32(b, ref i);
                i += extra;
                if (end <= b.Length) Add(apps, appId, b, start + Sha1, strings, end, wanted);
            }
            return data + dataSize == b.Length;
        }

        private static void Add(Dictionary<string, App> apps, uint appId, byte[] b, int at, string[]? strings, int end, ICollection<string>? wanted)
        {
            var id = appId.ToString();
            if (wanted != null && !wanted.Contains(id)) return;
            var appInfo = Node(b, ref at, strings, end).GetValueOrDefault("appinfo") as Dictionary<string, object>;
            var common = appInfo?.GetValueOrDefault("common") as Dictionary<string, object>;
            if (common?.GetValueOrDefault("name") is string name && name.Length > 0)
                apps[id] = new App(name, common.GetValueOrDefault("type") as string, Localized(common), SteamControls.FromAppInfo(common),
                    SteamVersions.FromAppInfo(appInfo), common.GetValueOrDefault("eulas") is Dictionary<string, object> { Count: > 0 },
                    common.GetValueOrDefault("parent")?.ToString() is { Length: > 0 } parent ? parent : null,
                    (common.GetValueOrDefault("category") as Dictionary<string, object>)?.ContainsKey("category_23") == true && !HidesCloud(appInfo));
        }

        private static bool HidesCloud(Dictionary<string, object>? appInfo) =>
            (appInfo?.GetValueOrDefault("ufs") as Dictionary<string, object>)?.GetValueOrDefault("hidecloudui") is { } hides && hides.ToString() != "0";

        /// <summary>The names Steam keeps per language ("schinese", "japanese", …), or null when the app has none.</summary>
        private static IReadOnlyDictionary<string, string>? Localized(Dictionary<string, object> common)
        {
            if (common.GetValueOrDefault("name_localized") is not Dictionary<string, object> raw) return null;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (language, value) in raw)
                if (value is string text && text.Length > 0) map[language] = text;
            return map.Count > 0 ? map : null;
        }

        private static uint U32(byte[] b, ref int i) { uint v = BitConverter.ToUInt32(b, i); i += 4; return v; }

        /// <summary>The key names, one after another from <paramref name="at"/>.</summary>
        private static string[] Strings(byte[] b, int at, int count)
        {
            if (count < 0 || count > b.Length) throw new InvalidDataException($"{count} key names");
            var list = new string[count];
            for (int n = 0; n < count; n++) list[n] = Text(b, ref at);
            return list;
        }

        private static Dictionary<string, object> Node(byte[] b, ref int i, string[]? strings, int end)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            while (i < end)
            {
                byte type = b[i++];
                if (type is 8 or 11) return d;
                string key = strings != null ? strings[BitConverter.ToInt32(b, (i += 4) - 4)] : Text(b, ref i);
                object value = type switch
                {
                    0 => Node(b, ref i, strings, end),
                    1 => Text(b, ref i),
                    2 or 4 or 6 => BitConverter.ToInt32(b, (i += 4) - 4),
                    3 => BitConverter.ToSingle(b, (i += 4) - 4),
                    5 => WideText(b, ref i),
                    7 or 10 => BitConverter.ToInt64(b, (i += 8) - 8),
                    _ => throw new InvalidDataException($"unknown value type {type} at {i}"),
                };
                d[key] = value;
            }
            return d;
        }

        private static string Text(byte[] b, ref int i)
        {
            int end = Array.IndexOf(b, (byte)0, i);
            if (end < 0) throw new InvalidDataException("unterminated string");
            var s = Encoding.UTF8.GetString(b, i, end - i);
            i = end + 1;
            return s;
        }

        private static string WideText(byte[] b, ref int i)
        {
            int start = i;
            while (i + 1 < b.Length && (b[i] != 0 || b[i + 1] != 0)) i += 2;
            var s = Encoding.Unicode.GetString(b, start, i - start);
            i += 2;
            return s;
        }
    }
}
