using System;
using System.IO;
using Windows.Data.Json;
using Windows.Storage;

namespace ScarlettWidget
{
    /// <summary>
    /// The widget's side of the link with Scarlett (see CommandCenterBridge in Scarlett): both apps share the publisher
    /// folder "ScarlettShared". The widget says it's open (widget-alive), reads state.json, and drops cmd-*.json files
    /// (a "hello" as it opens, so Scarlett writes fresh state straight away).
    /// </summary>
    internal static class Bridge
    {
        private static string _dir;
        private static long _seq;

        public static string Dir
        {
            get
            {
                if (_dir == null)
                {
                    try { _dir = ApplicationData.Current.GetPublisherCacheFolder("ScarlettShared").Path; }
                    catch (Exception ex) { Log.Write("shared folder unavailable: " + ex.Message); }
                }
                return _dir;
            }
        }

        public static void Heartbeat()
        {
            if (Dir == null) return;
            try { File.WriteAllText(Path.Combine(Dir, "widget-alive"), DateTime.UtcNow.ToString("o")); }
            catch { }
        }

        /// <summary>
        /// The last state Scarlett wrote, however old (null if there is none or it can't be read), and when it was written.
        /// The widget shows an old one while it opens, and decides itself when it is too old.
        /// </summary>
        public static JsonObject ReadState(out DateTime writtenUtc)
        {
            writtenUtc = DateTime.MinValue;
            if (Dir == null) return null;
            try
            {
                var path = Path.Combine(Dir, "state.json");
                if (!File.Exists(path)) return null;
                writtenUtc = File.GetLastWriteTimeUtc(path);
                return JsonObject.TryParse(File.ReadAllText(path), out var o) ? o : null;
            }
            catch { return null; }
        }

        /// <summary>When Scarlett last wrote state.json (DateTime.MinValue if never): a cheap look before reading it again.</summary>
        public static DateTime StateWritten()
        {
            if (Dir == null) return DateTime.MinValue;
            try
            {
                var path = Path.Combine(Dir, "state.json");
                return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            }
            catch { return DateTime.MinValue; }
        }

        public static void Send(JsonObject command)
        {
            if (Dir == null) return;
            try
            {
                var name = "cmd-" + DateTime.UtcNow.Ticks.ToString("D19") + "-" + (++_seq) + ".json";
                var tmp = Path.Combine(Dir, name + ".tmp");
                File.WriteAllText(tmp, command.Stringify());
                File.Move(tmp, Path.Combine(Dir, name));
            }
            catch (Exception ex) { Log.Write("send failed: " + ex.Message); }
        }

        // ── small JSON helpers ──
        public static JsonObject Obj(this JsonObject o, string key) =>
            o != null && o.ContainsKey(key) && o[key].ValueType == JsonValueType.Object ? o[key].GetObject() : null;

        public static double? Num(this JsonObject o, string key) =>
            o != null && o.ContainsKey(key) && o[key].ValueType == JsonValueType.Number ? o[key].GetNumber() : (double?)null;

        public static int? Int(this JsonObject o, string key) => o.Num(key) is double d ? (int)Math.Round(d) : (int?)null;

        public static bool? Bool(this JsonObject o, string key) =>
            o != null && o.ContainsKey(key) && o[key].ValueType == JsonValueType.Boolean ? o[key].GetBoolean() : (bool?)null;

        public static string Str(this JsonObject o, string key) =>
            o != null && o.ContainsKey(key) && o[key].ValueType == JsonValueType.String ? o[key].GetString() : null;

        public static JsonArray Arr(this JsonObject o, string key) =>
            o != null && o.ContainsKey(key) && o[key].ValueType == JsonValueType.Array ? o[key].GetArray() : null;

        public static JsonObject Cmd(string type)
        {
            var o = new JsonObject();
            o["t"] = JsonValue.CreateStringValue(type);
            return o;
        }

        public static JsonObject With(this JsonObject o, string key, string value) { o[key] = JsonValue.CreateStringValue(value); return o; }
        public static JsonObject With(this JsonObject o, string key, double value) { o[key] = JsonValue.CreateNumberValue(value); return o; }
        public static JsonObject With(this JsonObject o, string key, bool value) { o[key] = JsonValue.CreateBooleanValue(value); return o; }
    }
}
