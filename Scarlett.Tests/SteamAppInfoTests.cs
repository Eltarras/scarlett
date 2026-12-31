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
    /// Steam's own cache of the apps it knows (in appcache, binary: one file, or 256 since December 2026): it says which are games and which are software,
    /// and their names in other languages. Read wrongly, the Library loses games or fills with tools.
    /// </summary>
    public sealed class SteamAppInfoTests : IDisposable
    {
        private readonly string _steam = Path.Combine(Path.GetTempPath(), "scarlett-appinfo-" + Guid.NewGuid().ToString("N"));
        private string Info => Path.Combine(_steam, "appcache", "appinfo.vdf");
        private DateTime _written = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

        public SteamAppInfoTests() => Directory.CreateDirectory(Path.Combine(_steam, "appcache"));
        public void Dispose() => Directory.Delete(_steam, recursive: true);

        private const uint V27 = 0x07564427, V28 = 0x07564428, V29 = 0x07564429, Split = 0x0756442A;

        /// <summary>A file as Steam writes it, by the format's version: 29 keeps the key names in a table at the end, 2A before the apps.</summary>
        private sealed class CacheFile(uint version)
        {
            private readonly MemoryStream _apps = new();
            private readonly List<string> _keys = new();
            private readonly List<(int Id, int At, int Size)> _index = new();
            private bool ByTable => version is V29 or Split;

            private static void Text(BinaryWriter w, string text) { w.Write(Encoding.UTF8.GetBytes(text)); w.Write((byte)0); }

            private void Entry(BinaryWriter w, byte type, string key)
            {
                w.Write(type);
                if (!ByTable) { Text(w, key); return; }
                if (!_keys.Contains(key)) _keys.Add(key);
                w.Write(_keys.IndexOf(key));
            }

            /// <param name="launch">Its launch list, by the program each entry starts.</param>
            public CacheFile App(int id, string name, string? type, string? japanese = null, params string[] launch) => App(id, name, type, japanese, license: false, launch);

            public CacheFile App(int id, string name, string? type, string? japanese, bool license, params string[] launch) => App(id, name, type, japanese, license, parent: null, launch);

            /// <param name="cloud">It has the store's Steam Cloud mark; and when Steam hides its status, what it says for that.</param>
            public CacheFile App(int id, string name, string? type, string? japanese, bool license, string? parent, string[] launch, bool cloud = false, int? hides = null)
            {
                using var body = new MemoryStream();
                using var w = new BinaryWriter(body);
                w.Write(new byte[version == Split ? 20 : version == V27 ? 40 : 60]); // state, times, token, hashes (2A: a hash)
                Entry(w, 0, "appinfo");
                Entry(w, 2, "appid"); w.Write(id);
                Entry(w, 0, "common");
                Entry(w, 1, "name"); Text(w, name);
                if (type != null) { Entry(w, 1, "type"); Text(w, type); }
                if (parent != null) { Entry(w, 1, "parent"); Text(w, parent); }
                if (japanese != null)
                {
                    Entry(w, 0, "name_localized");
                    Entry(w, 1, "japanese"); Text(w, japanese);
                    w.Write((byte)8);
                }
                if (license)
                {
                    Entry(w, 0, "eulas");
                    Entry(w, 0, "0");
                    Entry(w, 1, "id"); Text(w, id + "_eula_0");
                    w.Write(new byte[] { 8, 8 });
                }
                Entry(w, 0, "category");
                Entry(w, 2, "category_2"); w.Write(1); // single-player
                if (cloud) { Entry(w, 2, "category_23"); w.Write(1); }
                w.Write((byte)8);
                Entry(w, 7, "store_asset_mtime"); w.Write(1765900000L);
                w.Write((byte)8);
                if (launch.Length > 0)
                {
                    Entry(w, 0, "config");
                    Entry(w, 0, "launch");
                    for (int n = 0; n < launch.Length; n++)
                    {
                        Entry(w, 0, (n * 2).ToString()); // Steam's names skip numbers
                        Entry(w, 1, "executable"); Text(w, launch[n]);
                        Entry(w, 1, "description"); Text(w, "Play " + launch[n]);
                        w.Write((byte)8);
                    }
                    w.Write(new byte[] { 8, 8 });
                }
                Entry(w, 0, "ufs");
                Entry(w, 2, "quota"); w.Write(1000000);
                if (hides is int value) { Entry(w, 2, "hidecloudui"); w.Write(value); }
                w.Write((byte)8);
                w.Write(new byte[] { 8, 8 }); // the ends of appinfo and the whole
                w.Flush();
                _index.Add((id, (int)_apps.Length, (int)body.Length));
                if (version != Split)
                {
                    _apps.Write(BitConverter.GetBytes(id));
                    _apps.Write(BitConverter.GetBytes((int)body.Length));
                }
                _apps.Write(body.ToArray());
                return this;
            }

            /// <summary>One of the many files the list is split into: number <paramref name="number"/> of <paramref name="of"/>.</summary>
            private byte[] SplitBytes(int number, int of)
            {
                using var names = new MemoryStream();
                using var n = new BinaryWriter(names);
                foreach (var key in _keys) Text(n, key);
                n.Flush();
                using var index = new MemoryStream();
                using var x = new BinaryWriter(index);
                foreach (var (id, at, size) in _index)
                {
                    int extra = id % 2 == 0 ? 0x40 : 0x44; // both are seen, in one file
                    foreach (int value in new[] { id, at, size, extra }) x.Write(value);
                    x.Write(new byte[extra]);
                }
                x.Flush();
                using var file = new MemoryStream();
                using var w = new BinaryWriter(file);
                w.Write(version);
                foreach (int value in new[] { 1, number, of, _index.Count, (int)index.Length, _keys.Count, (int)names.Length, (int)_apps.Length, 0, 0 }) w.Write(value);
                w.Write(index.ToArray());
                w.Write(names.ToArray());
                w.Write(_apps.ToArray());
                w.Flush();
                return file.ToArray();
            }

            public byte[] Bytes(int number = 0, int of = 1)
            {
                if (version == Split) return SplitBytes(number, of);
                using var file = new MemoryStream();
                using var w = new BinaryWriter(file);
                w.Write(version);
                w.Write(1); // universe
                if (version == V29) w.Write(16L + _apps.Length + 4);
                w.Write(_apps.ToArray());
                w.Write(0); // no more apps
                if (version == V29)
                {
                    w.Write(_keys.Count);
                    foreach (var key in _keys) Text(w, key);
                }
                w.Flush();
                return file.ToArray();
            }
        }

        [Theory]
        [InlineData(V29)]
        [InlineData(Split)]
        public void AGamesOwnLicenseIsKnown(uint version)
        {
            var apps = Read(new CacheFile(version).App(480, "Spacewar", "game", null, license: true).App(620, "Portal 2", "game").Bytes());
            Assert.True(apps["480"].HasLicense);
            Assert.False(apps["620"].HasLicense);
        }

        [Theory]
        [InlineData(V28)]
        [InlineData(V29)]
        [InlineData(Split)]
        public void ADemoAndAPlaytestKnowTheirFullGame(uint version)
        {
            CacheFile file = new(version);
            foreach (var (id, name, type) in new[] { (2941730, "Bloodthief Demo", "Demo"), (3098230, "Mithrall Playtest", "Beta"), (3000010, "Bloodthief Soundtrack", "Music") })
                file.App(id, name, type, null, license: false, parent: "2533600", launch: Array.Empty<string>());
            var apps = Read(file.App(2533600, "Bloodthief", "Game").Bytes());

            // None of them is a game of its own: the list of owned games leaves them out.
            Assert.Equal((false, true, false, "2533600"), (apps["2941730"].IsGame, apps["2941730"].IsDemo, apps["2941730"].IsPlaytest, apps["2941730"].FullGame));
            Assert.Equal((false, false, true, "2533600"), (apps["3098230"].IsGame, apps["3098230"].IsDemo, apps["3098230"].IsPlaytest, apps["3098230"].FullGame));
            Assert.Equal((false, false, false, (string?)null), (apps["3000010"].IsGame, apps["3000010"].IsDemo, apps["3000010"].IsPlaytest, apps["3000010"].FullGame));
            Assert.Equal((true, false, false, (string?)null), (apps["2533600"].IsGame, apps["2533600"].IsDemo, apps["2533600"].IsPlaytest, apps["2533600"].FullGame));
        }

        [Theory]
        [InlineData(V29)]
        [InlineData(Split)]
        public void AGameHasCloudSavesByItsStorePageUnlessSteamHidesThem(uint version)
        {
            var apps = Read(new CacheFile(version)
                .App(504230, "Celeste", "game", null, false, null, [], cloud: true)
                .App(322170, "Geometry Dash", "game", null, false, null, [], cloud: true, hides: 1)
                .App(480, "Spacewar", "game", null, false, null, [], cloud: true, hides: 0)
                .App(620, "Only storage", "game").Bytes());
            Assert.Equal((true, false, true, false), (apps["504230"].HasCloud, apps["322170"].HasCloud, apps["480"].HasCloud, apps["620"].HasCloud));
        }

        private Dictionary<string, SteamAppInfo.App> Read(byte[] file, params string[] wanted)
        {
            File.WriteAllBytes(Info, file);
            return SteamAppInfo.Read(_steam, wanted.Length == 0 ? null : wanted);
        }

        [Theory]
        [InlineData(V27)]
        [InlineData(V28)]
        [InlineData(V29)]
        [InlineData(Split)]
        public void EveryAppsNameTypeAndTranslationIsRead(uint version)
        {
            var apps = Read(new CacheFile(version)
                .App(1145360, "Hades", "Game", japanese: "ハデス")
                .App(431960, "Wallpaper Engine", "Application")
                .App(1493710, "Proton Experimental", "Tool")
                .App(70, "Half-Life é", null).Bytes());

            Assert.Equal(new[] { "1145360", "431960", "1493710", "70" }, apps.Keys);
            Assert.Equal(("Hades", true, false), (apps["1145360"].Name, apps["1145360"].IsGame, apps["1145360"].IsSoftware));
            Assert.Equal("ハデス", apps["1145360"].LocalizedNames?["japanese"]);
            Assert.Equal((false, true), (apps["431960"].IsGame, apps["431960"].IsSoftware));
            Assert.Null(apps["431960"].LocalizedNames);
            Assert.Equal((false, false), (apps["1493710"].IsGame, apps["1493710"].IsSoftware));
            Assert.Equal(("Half-Life é", true), (apps["70"].Name, apps["70"].IsGame)); // no type: better listed than lost
        }

        [Theory]
        [InlineData(V27)]
        [InlineData(V28)]
        [InlineData(V29)]
        [InlineData(Split)]
        public void TheVersionsOfAGameAreReadByTheirPlace(uint version)
        {
            var apps = Read(new CacheFile(version)
                .App(209000, "Batman: Arkham Origins", "game", launch: new[] { "BatmanOrigins.exe", "BatmanOriginsOnline.exe" })
                .App(1145360, "Hades", "game", launch: new[] { "Hades.exe" }).Bytes());

            Assert.Equal(new[] { (0, "BatmanOrigins.exe", "Play BatmanOrigins.exe"), (1, "BatmanOriginsOnline.exe", "Play BatmanOriginsOnline.exe") },
                apps["209000"].Launch!.Select(e => (e.Index, e.Program, e.Description!)));
            Assert.Null(apps["1145360"].Launch); // one version: nothing to ask, nothing kept
        }

        [Fact]
        public void OnlyTheAppsAskedForAreRead()
        {
            var file = new CacheFile(V28).App(10, "Counter-Strike", "game").App(70, "Half-Life", "game").App(440, "Team Fortress 2", "game").Bytes();
            Assert.Equal("Half-Life", Assert.Single(Read(file, "70", "999")).Value.Name);
        }

        [Fact]
        public void AFileCutShortKeepsTheAppsBeforeTheCut()
        {
            var file = new CacheFile(V28).App(70, "Half-Life", "game").App(440, new string('x', 200), "game").Bytes();
            Assert.Equal(new[] { "70" }, Read(file[..^150]).Keys);
        }

        [Fact]
        public void AFileOfAFormatNotKnownYetOrNoFileGivesNothing()
        {
            Assert.Empty(SteamAppInfo.Read(_steam, null));
            Assert.Empty(Read(new CacheFile(0x0756442B).App(70, "Half-Life", "game").Bytes()));
        }

        // ── All: what the file said before is kept while Steam writes it ──

        /// <summary>Writes Steam's file with these apps, cut short by <paramref name="cut"/> bytes; each a minute after the last.</summary>
        private void Write(int cut, params (int Id, string Name, string Type)[] apps)
        {
            var file = new CacheFile(V27);
            foreach (var (id, name, type) in apps) file.App(id, name, type);
            File.WriteAllBytes(Info, file.Bytes()[..^cut]);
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
        public void AnAppAWholeFileNoLongerHasIsNotKept()
        {
            void Now(CacheFile file)
            {
                File.WriteAllBytes(Info, file.Bytes());
                File.SetLastWriteTimeUtc(Info, _written = _written.AddMinutes(1));
            }
            Now(new CacheFile(V29).App(1030300, "Silksong", "Game").App(993090, "Lossless Scaling", "Application"));
            Assert.Equal(2, SteamAppInfo.All(_steam).Count);
            Now(new CacheFile(V29).App(1030300, "Silksong", "Game"));
            Assert.Equal(new[] { "1030300" }, SteamAppInfo.All(_steam).Keys);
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

        // ── The list in many files ──

        private string PartFile(int number) => Path.Combine(_steam, "appcache", "appinfo", $"appinfo_{number:x2}.vdf");

        /// <summary>Writes one of <paramref name="of"/> files, cut short by <paramref name="cut"/> bytes, a minute after the last.</summary>
        private void WritePart(int number, int of, int cut, params (int Id, string Name)[] apps)
        {
            var file = new CacheFile(Split);
            foreach (var (id, name) in apps) file.App(id, name, "Game");
            Directory.CreateDirectory(Path.GetDirectoryName(PartFile(number))!);
            File.WriteAllBytes(PartFile(number), file.Bytes(number, of)[..^cut]);
            File.SetLastWriteTimeUtc(PartFile(number), _written = _written.AddMinutes(1));
        }

        private string[] Names() => SteamAppInfo.All(_steam).Values.Select(a => a.Name).Order(StringComparer.Ordinal).ToArray();

        [Fact]
        public void TheListIsPutTogetherFromAllItsFiles()
        {
            WritePart(0x00, 3, 0, (70, "Half-Life"), (1030301, "Silksong"));
            WritePart(0x01, 3, 0); // no app falls into this one
            WritePart(0x02, 3, 0, (440, "Team Fortress 2"));
            Assert.Equal(new[] { "Half-Life", "Silksong", "Team Fortress 2" }, Names());
            Assert.Equal("Silksong", Assert.Single(SteamAppInfo.Read(_steam, new[] { "1030301" })).Value.Name);
            Assert.Equal(_written, SteamAppInfo.Written(_steam));
        }

        [Fact]
        public void AFileWrittenAgainChangesOnlyItsApps()
        {
            WritePart(0, 2, 0, (70, "Half-Life"), (80, "Gone soon"));
            WritePart(1, 2, 0, (440, "Team Fortress 2"));
            Assert.Equal(3, Names().Length);
            WritePart(0, 2, 0, (70, "Half-Life: Anniversary"));
            Assert.Equal(new[] { "Half-Life: Anniversary", "Team Fortress 2" }, Names());
        }

        [Fact]
        public void AFileCutShortOrMissingKeepsWhatWasSaidBefore()
        {
            WritePart(0, 2, 0, (70, "Half-Life"));
            WritePart(1, 2, 0, (440, "Team Fortress 2"));
            Assert.Equal(2, Names().Length);

            WritePart(1, 2, 30, (10, "Counter-Strike"), (440, "Team Fortress 2")); // half written
            Assert.Equal(new[] { "Counter-Strike", "Half-Life", "Team Fortress 2" }, Names());
            WritePart(0, 2, 0, (70, "Half-Life 1")); // the other one changes meanwhile
            Assert.Equal(new[] { "Counter-Strike", "Half-Life 1", "Team Fortress 2" }, Names());

            File.Delete(PartFile(1));
            Assert.Contains("Team Fortress 2", Names());
            WritePart(1, 2, 0, (10, "Counter-Strike"));
            Assert.Equal(new[] { "Counter-Strike", "Half-Life 1" }, Names());
        }

        [Fact]
        public void AnUpdateOfSteamThatSplitsTheListIsFollowed()
        {
            Write(0, (70, "Half-Life", "Game"), (440, "Team Fortress 2", "Game"));
            Assert.Equal(2, Names().Length);
            WritePart(0, 2, 0, (70, "Half-Life 1")); // the second file isn't there yet
            Assert.Equal(new[] { "Half-Life 1", "Team Fortress 2" }, Names());
            WritePart(1, 2, 0, (440, "Team Fortress"));
            File.Delete(Info);
            Assert.Equal(new[] { "Half-Life 1", "Team Fortress" }, Names());

            // An older client again, which writes the one file and leaves the folder.
            Write(0, (70, "Half-Life", "Game"));
            Assert.Equal(new[] { "Half-Life" }, Names());
        }
    }
}
