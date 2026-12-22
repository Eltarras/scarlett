using Scarlett.Services.Library;
using System;
using System.IO;
using System.Text;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Steam's appinfo.vdf: what is a game and what an app, and a failed read that isn't kept.</summary>
    public sealed class SteamAppInfoTests : IDisposable
    {
        private readonly string _steam = Path.Combine(Path.GetTempPath(), "scarlett-appinfo-" + Guid.NewGuid().ToString("N"));
        private readonly DateTime _written = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        private readonly Func<long> _clock = SteamAppInfo.Clock;
        private long _now = 1_000_000;

        public SteamAppInfoTests()
        {
            Directory.CreateDirectory(Path.Combine(_steam, "appcache"));
            SteamAppInfo.Clock = () => _now;
        }

        public void Dispose()
        {
            SteamAppInfo.Clock = _clock;
            Directory.Delete(_steam, true);
        }

        private string FilePath => Path.Combine(_steam, "appcache", "appinfo.vdf");

        /// <summary>Writes the file with the same time every time, so only a retry can notice new contents.</summary>
        private void Put(byte[] bytes, int minutes = 0)
        {
            File.WriteAllBytes(FilePath, bytes);
            File.SetLastWriteTimeUtc(FilePath, _written.AddMinutes(minutes));
        }

        private static byte[] Vdf(params (uint Id, string Name, string Type)[] apps)
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            w.Write(0x07564428u);
            w.Write(1u);
            foreach (var (id, name, type) in apps)
            {
                using var body = new MemoryStream();
                using var e = new BinaryWriter(body);
                void Text(string s) { e.Write(Encoding.UTF8.GetBytes(s)); e.Write((byte)0); }
                e.Write(new byte[60]);
                e.Write((byte)0); Text("appinfo");
                e.Write((byte)0); Text("common");
                e.Write((byte)1); Text("name"); Text(name);
                e.Write((byte)1); Text("type"); Text(type);
                e.Write(new byte[] { 8, 8, 8 });
                w.Write(id);
                w.Write((uint)body.Length);
                w.Write(body.ToArray());
            }
            w.Write(0u);
            return stream.ToArray();
        }

        private static readonly byte[] Whole = Vdf((620, "Portal 2", "Game"), (993090, "Lossless Scaling", "Application"));

        [Fact]
        public void TellsAppsFromGames()
        {
            Put(Whole);
            var apps = SteamAppInfo.All(_steam, out bool settled);
            Assert.True(settled);
            Assert.True(apps["620"].IsGame);
            Assert.True(apps["993090"].IsSoftware);
            Assert.Same(apps, SteamAppInfo.All(_steam)); // read once per change
        }

        [Fact]
        public void AFileCutShortIsReadAgainThoughItsTimeIsTheSame()
        {
            Put(Whole[..^30]);
            var apps = SteamAppInfo.All(_steam, out bool settled);
            Assert.False(settled);
            Assert.False(SteamAppInfo.Settled);
            Assert.True(apps.ContainsKey("620"));
            Assert.False(apps.ContainsKey("993090"));

            Put(Whole);
            Assert.False(SteamAppInfo.All(_steam).ContainsKey("993090")); // not on every call
            _now += SteamAppInfo.RetryMs;
            Assert.True(SteamAppInfo.All(_steam, out settled)["993090"].IsSoftware);
            Assert.True(settled);
        }

        [Fact]
        public void AFailedReadKeepsWhatWasKnown()
        {
            Put(Whole);
            SteamAppInfo.All(_steam);
            Put(new byte[100], minutes: 1);
            Assert.True(SteamAppInfo.All(_steam, out bool settled)["993090"].IsSoftware);
            Assert.False(settled);
        }

        [Fact]
        public void AMissingFileIsLookedForAgain()
        {
            Assert.Empty(SteamAppInfo.All(_steam, out bool settled));
            Assert.False(settled);
            Put(Whole);
            Assert.Equal(2, SteamAppInfo.All(_steam, out settled).Count);
            Assert.True(settled);
        }

        [Fact]
        public void AFileThatStaysDamagedIsGivenUpOnUntilItChanges()
        {
            Put(Whole[..^30]);
            bool settled = false;
            for (int n = 0; n < SteamAppInfo.DamagedTries; n++)
            {
                Assert.False(settled);
                SteamAppInfo.All(_steam, out settled);
                _now += SteamAppInfo.RetryMs;
            }
            Assert.True(settled);
            Put(Whole, minutes: 1);
            Assert.True(SteamAppInfo.All(_steam).ContainsKey("993090"));
        }

        [Fact]
        public void OneBadEntryDoesNotLoseTheAppsAfterIt()
        {
            var bytes = (byte[])Whole.Clone();
            bytes[8 + 8 + 60] = 99; // the first app's first value type
            Put(bytes);
            var apps = SteamAppInfo.All(_steam, out bool settled);
            Assert.False(settled);
            Assert.False(apps.ContainsKey("620"));
            Assert.True(apps["993090"].IsSoftware);
        }

        [Fact]
        public void ReadsWhileSteamHasTheFileOpenForWriting()
        {
            Put(Whole);
            using var steam = new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            Assert.Equal(2, SteamAppInfo.All(_steam, out bool settled).Count);
            Assert.True(settled);
        }
    }
}
