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

        private enum Outcome
        {
            /// <summary>Read to its end.</summary>
            Complete,
            /// <summary>A version this code doesn't know: reading it again changes nothing.</summary>
            Unknown,
            /// <summary>Not there, or it couldn't be opened (Steam may be writing it).</summary>
            Unavailable,
            /// <summary>Opened, but cut short or with entries that make no sense (Steam may have been halfway through it).</summary>
            Damaged,
        }

        private sealed record Known(string File, DateTime Written, Dictionary<string, App> Apps, bool Settled, int Tries, long TriedAt);

        // A failed read is tried again, but no more often than this: callers ask on every change of the library.
        internal const long RetryMs = 5000;
        // Reading the file through is slow, so one that opens but stays damaged is given up on until Steam writes it again.
        internal const int DamagedTries = 3;

        /// <summary>Milliseconds now; tests set their own.</summary>
        internal static Func<long> Clock = () => Environment.TickCount64;

        private static Known? _known;
        private static readonly object Gate = new();

        /// <summary>
        /// Whether what <see cref="All(string)"/> last gave is final until Steam writes the file again. False after a failed
        /// read that is worth another try.
        /// </summary>
        public static bool Settled { get { lock (Gate) return _known?.Settled ?? true; } }

        /// <summary>Every app in the file, read once per change of the file (both library scans use it).</summary>
        public static Dictionary<string, App> All(string steamPath) => All(steamPath, out _);

        /// <summary>
        /// Every app in the file. When it can't be read, the apps known from before plus whatever could be read, with
        /// <paramref name="settled"/> false while another try may do better: don't keep the result then.
        /// </summary>
        public static Dictionary<string, App> All(string steamPath, out bool settled)
        {
            var file = Path.Combine(steamPath, "appcache", "appinfo.vdf");
            var written = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : default;
            lock (Gate)
            {
                var before = _known is { } known && known.File == file ? known : null;
                bool sameFile = before != null && before.Written == written;
                long now = Clock();
                if (sameFile && (before!.Settled || now - before.TriedAt < RetryMs))
                {
                    settled = before.Settled;
                    return before.Apps;
                }

                int tries = sameFile ? before!.Tries + 1 : 1;
                var apps = new Dictionary<string, App>();
                var outcome = Read(file, apps, log: tries == 1);
                settled = outcome is Outcome.Complete or Outcome.Unknown || (outcome == Outcome.Damaged && tries >= DamagedTries);
                if (outcome != Outcome.Complete && before != null)
                    foreach (var (id, app) in before.Apps) apps.TryAdd(id, app);
                if (outcome == Outcome.Complete && tries > 1) DebugLogger.Log($"[Steam] appinfo.vdf read on try {tries}");
                _known = new Known(file, written, apps, settled, tries, now);
                return apps;
            }
        }

        /// <summary>Adds every app that can be read from the file to <paramref name="result"/>.</summary>
        private static Outcome Read(string file, Dictionary<string, App> result, bool log)
        {
            void Log(string message) { if (log) DebugLogger.Log($"[Steam] appinfo.vdf {message}"); }

            byte[] b;
            try { b = Bytes(file); }
            catch (Exception ex)
            {
                Log($"unavailable: {ex.Message}");
                return Outcome.Unavailable;
            }
            try
            {
                int i = 0;
                uint magic = U32(b, ref i);
                // All zeros is a file Steam has made room for and not filled in yet.
                if (magic == 0) { Log("unreadable: empty"); return Outcome.Damaged; }
                if (magic is not (V27 or V28 or V29)) { Log($"unknown version 0x{magic:X8}"); return Outcome.Unknown; }
                i += 4; // universe
                string[]? strings = null;
                if (magic == V29)
                {
                    long table = BitConverter.ToInt64(b, i);
                    i += 8;
                    strings = StringTable(b, checked((int)table));
                }
                int header = magic == V27 ? 40 : 60; // after the size field: state, update time, token, SHA-1 (+ binary SHA-1)
                int bad = 0;
                while (true)
                {
                    uint appId = U32(b, ref i);
                    if (appId == 0) break;
                    int size = (int)U32(b, ref i);
                    if (size < 0 || size > b.Length - i) throw new InvalidDataException($"app {appId} runs past the end");
                    int next = i + size;
                    try
                    {
                        int k = i + header;
                        var root = Node(b, ref k, strings, next);
                        var common = (root.GetValueOrDefault("appinfo") as Dictionary<string, object>)?.GetValueOrDefault("common") as Dictionary<string, object>;
                        if (common?.GetValueOrDefault("name") is string name && name.Length > 0)
                            result[appId.ToString()] = new App(name, common.GetValueOrDefault("type") as string, Localized(common));
                    }
                    catch (Exception ex)
                    {
                        // Its size is known, so the apps after it can still be read.
                        if (bad++ == 0) Log($"app {appId} unreadable: {ex.Message}");
                    }
                    i = next;
                }
                return bad == 0 ? Outcome.Complete : Outcome.Damaged;
            }
            catch (Exception ex)
            {
                Log($"unreadable: {ex.Message}");
                return Outcome.Damaged;
            }
        }

        /// <summary>The whole file, also while Steam has it open for writing (File.ReadAllBytes refuses then).</summary>
        private static byte[] Bytes(string file)
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var b = new byte[checked((int)stream.Length)];
            stream.ReadExactly(b);
            return b;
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
