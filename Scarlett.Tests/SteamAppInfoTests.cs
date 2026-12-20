using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// #334: Steam's appinfo.vdf, read so that one unreadable app or a file cut short doesn't turn every Steam app into a
    /// game. The buffers are built here in the file's layout (version 28 with inline key names, 29 with a string table).
    /// </summary>
    public sealed class SteamAppInfoTests
    {
        private const uint V28 = 0x07564428, V29 = 0x07564429;

        /// <summary>One app: its keys under appinfo → common, as (value type, key, value) — type 1 is text.</summary>
        private sealed record Entry(uint Id, params (byte Type, string Key, string Value)[] Common);

        private static Entry App(uint id, string name, string? type) =>
            type == null ? new(id, (1, "name", name)) : new(id, (1, "name", name), (1, "type", type));

        private static byte[] File(uint magic, IEnumerable<Entry> entries, bool end = true)
        {
            bool v29 = magic == V29;
            var table = new List<string>();
            var o = new MemoryStream();
            void U32(uint v) => o.Write(BitConverter.GetBytes(v));
            void Text(MemoryStream to, string s) { to.Write(Encoding.UTF8.GetBytes(s)); to.WriteByte(0); }
            void Key(MemoryStream to, string key)
            {
                if (!v29) { Text(to, key); return; }
                int at = table.IndexOf(key);
                if (at < 0) { at = table.Count; table.Add(key); }
                to.Write(BitConverter.GetBytes(at));
            }

            U32(magic);
            U32(1); // universe
            long tableAt = o.Position;
            if (v29) o.Write(BitConverter.GetBytes(0L)); // filled in below
            foreach (var e in entries)
            {
                var kv = new MemoryStream();
                kv.Write(new byte[60]); // state, update time, token, SHA-1s, change number
                kv.WriteByte(0); Key(kv, "appinfo");
                kv.WriteByte(0); Key(kv, "common");
                foreach (var (type, key, value) in e.Common)
                {
                    kv.WriteByte(type);
                    Key(kv, key);
                    if (type == 1) Text(kv, value);
                    else kv.Write(BitConverter.GetBytes(0)); // an unknown type: whatever its value would be
                }
                kv.WriteByte(8); kv.WriteByte(8); kv.WriteByte(8);
                U32(e.Id);
                U32((uint)kv.Length);
                kv.WriteTo(o);
            }
            if (end) U32(0);
            if (v29)
            {
                long at = o.Position;
                U32((uint)table.Count);
                foreach (var s in table) Text(o, s);
                o.Position = tableAt;
                o.Write(BitConverter.GetBytes(at));
                o.Position = o.Length;
            }
            else U32(0); // what follows the end marker
            return o.ToArray();
        }

        private static Dictionary<string, SteamAppInfo.App> Parse(byte[] b, out bool complete, out bool truncated) =>
            SteamAppInfo.Parse(b, null, out complete, out truncated);

        [Theory]
        [InlineData(0x07564428u)]
        [InlineData(0x07564429u)]
        public void ReadsEachAppsNameAndType(uint magic)
        {
            var apps = Parse(File(magic, new[] { App(993090, "Lossless Scaling", "Application"), App(1145360, "Hades", "Game"), App(10, "No type", null) }),
                out bool complete, out bool truncated);

            Assert.True(complete);
            Assert.False(truncated);
            Assert.Equal("Lossless Scaling", apps["993090"].Name);
            Assert.True(apps["993090"].IsSoftware);
            Assert.False(apps["993090"].IsGame);
            Assert.True(apps["1145360"].IsGame);
            Assert.False(apps["1145360"].IsSoftware);
            Assert.True(apps["10"].IsGame); // Steam gave no type: a game, as before
        }

        [Theory]
        [InlineData(0x07564428u)]
        [InlineData(0x07564429u)]
        public void AnAppThatCantBeReadLosesOnlyItself(uint magic)
        {
            var bad = new Entry(20, (1, "name", "Broken"), (9, "odd", ""));
            var apps = Parse(File(magic, new[] { App(10, "First", "Game"), bad, App(993090, "Lossless Scaling", "Application") }),
                out bool complete, out bool truncated);

            Assert.False(complete);
            Assert.False(truncated); // the same bytes read the same way: worth keeping
            Assert.Equal(new[] { "10", "993090" }, apps.Keys.OrderBy(k => k));
            Assert.True(apps["993090"].IsSoftware);
        }

        [Fact]
        public void AnUnknownVersionReadsNothing()
        {
            var apps = Parse(File(0x07564430, new[] { App(10, "First", "Game") }), out bool complete, out bool truncated);
            Assert.Empty(apps);
            Assert.False(complete);
            Assert.False(truncated);
        }

        [Fact]
        public void AFileCutShortKeepsWhatItReadAndSaysSo()
        {
            var whole = File(V28, new[] { App(10, "First", "Game"), App(993090, "Lossless Scaling", "Application") }, end: false);
            var cut = whole[..^20]; // Steam was writing it

            var apps = Parse(cut, out bool complete, out bool truncated);

            Assert.False(complete);
            Assert.True(truncated);
            Assert.Equal("First", Assert.Single(apps).Value.Name);
        }

        [Fact]
        public void NoEndMarkerIsCutShort()
        {
            Parse(File(V28, new[] { App(10, "First", "Game") }, end: false), out bool complete, out bool truncated);
            Assert.False(complete);
            Assert.True(truncated);
        }

        [Fact]
        public void OnlyTheWantedAppsAreRead()
        {
            var b = File(V29, new[] { App(10, "First", "Game"), App(20, "Second", "Application") });
            var apps = SteamAppInfo.Parse(b, new HashSet<string> { "20" }, out bool complete, out _);
            Assert.True(complete);
            Assert.Equal("Second", Assert.Single(apps).Value.Name);
        }
    }
}
