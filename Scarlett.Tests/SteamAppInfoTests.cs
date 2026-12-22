using Scarlett.Services.Library;
using System;
using System.IO;
using System.Text;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class SteamAppInfoTests : IDisposable
    {
        private readonly string _steam = Path.Combine(Path.GetTempPath(), "scarlett-appinfo-" + Guid.NewGuid().ToString("N"));
        private string Info => Path.Combine(_steam, "appcache", "appinfo.vdf");
        private DateTime _written = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

        public SteamAppInfoTests() => Directory.CreateDirectory(Path.Combine(_steam, "appcache"));

        public void Dispose() => Directory.Delete(_steam, recursive: true);

        /// <summary>Steam's file (version 27) with these apps, cut short by <paramref name="cut"/> bytes; written a minute after the last.</summary>
        private void Write(int cut, params (uint Id, string Name, string Type)[] apps)
        {
            var file = new MemoryStream();
            var w = new BinaryWriter(file);
            w.Write(0x07564427u);
            w.Write(1u);
            foreach (var (id, name, type) in apps)
            {
                var values = new MemoryStream();
                var v = new BinaryWriter(values);
                void Text(string text) { v.Write(Encoding.UTF8.GetBytes(text)); v.Write((byte)0); }
                v.Write((byte)0); Text("appinfo");
                v.Write((byte)0); Text("common");
                v.Write((byte)1); Text("name"); Text(name);
                v.Write((byte)1); Text("type"); Text(type);
                v.Write(new byte[] { 8, 8, 8 });
                w.Write(id);
                w.Write((uint)(40 + values.Length));
                w.Write(new byte[40]);
                w.Write(values.ToArray());
            }
            w.Write(0u);
            File.WriteAllBytes(Info, file.ToArray()[..^cut]);
            File.SetLastWriteTimeUtc(Info, _written = _written.AddMinutes(1));
        }

        [Fact]
        public void SoftwareIsToldFromGames()
        {
            Write(0, (993090, "Lossless Scaling", "Application"), (1030300, "Silksong", "Game"));
            var apps = SteamAppInfo.All(_steam);
            Assert.True(apps["993090"].IsSoftware);
            Assert.False(apps["1030300"].IsSoftware);
        }

        [Fact]
        public void AFileCutShortKeepsWhatItSaidBeforeAndIsReadAgainOnceItIsWhole()
        {
            Write(0, (993090, "Lossless Scaling", "Application"));
            Assert.True(SteamAppInfo.All(_steam)["993090"].IsSoftware);

            // Steam is half way through writing it: the new game is in, Lossless Scaling isn't yet.
            Write(30, (1030300, "Silksong", "Game"), (993090, "Lossless Scaling", "Application"));
            var half = SteamAppInfo.All(_steam);
            Assert.True(half["993090"].IsSoftware);
            Assert.Equal("Silksong", half["1030300"].Name);

            Write(0, (1030300, "Silksong", "Game"), (993090, "Lossless Scaling 3", "Application"));
            Assert.Equal("Lossless Scaling 3", SteamAppInfo.All(_steam)["993090"].Name);
        }

        [Fact]
        public void AFileCutBetweenTwoAppsOrNotThereOrEmptyKeepsWhatItSaidBefore()
        {
            Write(0, (993090, "Lossless Scaling", "Application"));
            Assert.True(SteamAppInfo.All(_steam)["993090"].IsSoftware);

            Write(4, (1030300, "Silksong", "Game")); // the end mark is missing
            Assert.True(SteamAppInfo.All(_steam)["993090"].IsSoftware);
            File.Delete(Info);
            Assert.True(SteamAppInfo.All(_steam)["993090"].IsSoftware);
            File.WriteAllBytes(Info, new byte[64]); // made, not written yet
            Assert.True(SteamAppInfo.All(_steam)["993090"].IsSoftware);
        }

        [Fact]
        public void AFileSteamHasOpenIsTriedAgainAtTheNextCall()
        {
            Write(0, (993090, "Lossless Scaling", "Application"));
            Assert.True(SteamAppInfo.All(_steam)["993090"].IsSoftware);
            Write(0, (993090, "Lossless Scaling 3", "Application"));
            using (new FileStream(Info, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Equal("Lossless Scaling", SteamAppInfo.All(_steam)["993090"].Name);
            Assert.Equal("Lossless Scaling 3", SteamAppInfo.All(_steam)["993090"].Name);
        }
    }
}
