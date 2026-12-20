using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Names and types of Steam apps from Steam's own cache, <c>appcache\appinfo.vdf</c>: everything the client knows about
    /// the apps in your library, kept on the PC, so naming uninstalled games needs no network or API key.
    /// </summary>
    /// <remarks>
    /// Binary format: a header (magic, universe; version 29 adds the offset of a string table), then one entry per app
    /// (app id, size, state, update time, PICS token, two SHA-1s, change number) followed by its binary KeyValues, and an
    /// app id of 0 at the end. Version 29 writes key names as indexes into the string table instead of inline text.
    /// </remarks>
    internal static class SteamAppInfo
    {
        private const uint V27 = 0x07564427, V28 = 0x07564428, V29 = 0x07564429;

        public sealed record App(string Name, string? Type, IReadOnlyDictionary<string, string>? LocalizedNames = null)
        {
            /// <summary>Steam calls it a game. Software ("Application"), tools, DLC, soundtracks and videos aren't.</summary>
            public bool IsGame => Type == null || Type.Equals("game", StringComparison.OrdinalIgnoreCase);
            public bool IsSoftware => Type != null && Type.Equals("application", StringComparison.OrdinalIgnoreCase);
        }

        private static (DateTime Written, Dictionary<string, App> Apps)? _all;
        private static readonly object Gate = new();

        /// <summary>
        /// Every app in the file, read once per change of the file (both library scans use it). A read that went wrong
        /// in a way the next one may not (the file couldn't be opened, or ended early while Steam was writing it) isn't
        /// kept, so the next scan reads it again; before, it was kept empty until Steam next wrote the file, and every
        /// Steam app counted as a game until then (#334).
        /// </summary>
        public static Dictionary<string, App> All(string steamPath)
        {
            var file = Path.Combine(steamPath, "appcache", "appinfo.vdf");
            var written = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : default;
            lock (Gate)
            {
                if (_all is { } cached && cached.Written == written) return cached.Apps;
                var apps = Read(steamPath, null, out bool again);
                if (again) _all = null;
                else _all = (written, apps);
                return apps;
            }
        }

        /// <summary>Name and type of each wanted app found in the file (all apps when <paramref name="wanted"/> is null).</summary>
        public static Dictionary<string, App> Read(string steamPath, ICollection<string>? wanted) => Read(steamPath, wanted, out _);

        /// <param name="again">The read went wrong in a way that reading again may not: don't keep what it found.</param>
        private static Dictionary<string, App> Read(string steamPath, ICollection<string>? wanted, out bool again)
        {
            again = false;
            var file = Path.Combine(steamPath, "appcache", "appinfo.vdf");
            if (!File.Exists(file)) return new();
            byte[] b;
            try
            {
                // Steam may have the file open to write it: share it rather than fail (File.ReadAllBytes shares reading only).
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var copy = new MemoryStream(stream.CanSeek ? (int)Math.Min(stream.Length, int.MaxValue) : 0);
                stream.CopyTo(copy);
                b = copy.ToArray();
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Steam] appinfo.vdf unreadable: {ex.Message}");
                again = true;
                return new();
            }
            var result = Parse(b, wanted, out _, out bool truncated);
            again = truncated;
            return result;
        }

        /// <summary>
        /// The apps in the file's bytes. An app whose entry can't be read is left out and the rest are still read.
        /// </summary>
        /// <param name="complete">Every entry was read: no unknown version, no entry left out, nothing cut short.</param>
        /// <param name="truncated">The bytes ended before the file's end marker (read while Steam was writing it).</param>
        internal static Dictionary<string, App> Parse(byte[] b, ICollection<string>? wanted, out bool complete, out bool truncated)
        {
            var result = new Dictionary<string, App>();
            complete = false;
            truncated = false;
            int skipped = 0;
            try
            {
                int i = 0;
                if (b.Length < 8) { truncated = true; return result; }
                uint magic = U32(b, ref i);
                if (magic is not (V27 or V28 or V29)) { DebugLogger.Log($"[Steam] appinfo.vdf: unknown version 0x{magic:X8}"); return result; }
                i += 4; // universe
                string[]? strings = null;
                if (magic == V29)
                {
                    long table = BitConverter.ToInt64(b, i);
                    i += 8;
                    if (table < i || table >= b.Length) { truncated = true; return result; }
                    strings = StringTable(b, (int)table);
                }
                int header = magic == V27 ? 40 : 60; // after the size field: state, update time, token, SHA-1 (+ binary SHA-1)
                bool ended = false;
                while (i + 8 <= b.Length)
                {
                    uint appId = U32(b, ref i);
                    if (appId == 0) { ended = true; break; }
                    int size = (int)U32(b, ref i);
                    long next = (long)i + size;
                    if (size < 0 || next > b.Length) break; // cut short
                    var id = appId.ToString();
                    if (wanted == null || wanted.Contains(id))
                    {
                        // One app that can't be read (a value type this doesn't know) loses that app, not every one after it.
                        try
                        {
                            int k = i + header;
                            var root = Node(b, ref k, strings, (int)next);
                            var common = (root.GetValueOrDefault("appinfo") as Dictionary<string, object>)?.GetValueOrDefault("common") as Dictionary<string, object>;
                            if (common?.GetValueOrDefault("name") is string name && name.Length > 0)
                                result[id] = new App(name, common.GetValueOrDefault("type") as string, Localized(common));
                        }
                        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException)
                        {
                            if (skipped++ == 0) DebugLogger.Log($"[Steam] appinfo.vdf: app {id} unreadable: {ex.Message}");
                        }
                    }
                    i = (int)next;
                }
                truncated = !ended;
                complete = ended && skipped == 0;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Steam] appinfo.vdf unreadable: {ex.Message}");
                truncated = true;
            }
            if (skipped > 1) DebugLogger.Log($"[Steam] appinfo.vdf: {skipped} apps unreadable");
            if (truncated) DebugLogger.Log($"[Steam] appinfo.vdf ended early: {result.Count} apps read");
            return result;
        }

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

        private static string[] StringTable(byte[] b, int at)
        {
            int count = (int)BitConverter.ToUInt32(b, at);
            int i = at + 4;
            var list = new string[count];
            for (int n = 0; n < count; n++) list[n] = Text(b, ref i);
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
