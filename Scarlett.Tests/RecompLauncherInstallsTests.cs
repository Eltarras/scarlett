using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>RecompLauncher's installed games, from made-up files: every game, project and password in here is invented.</summary>
    public sealed class RecompLauncherInstallsTests : IDisposable
    {
        private const string Secret = "hunter2-made-up-proxy-password";

        private readonly string _data = Directory.CreateTempSubdirectory("scarlett-recomp-").FullName;

        public void Dispose() => Directory.Delete(_data, recursive: true);

        // ── Made-up files ───────────────────────────────────────────────────

        private static string Json(object value) => JsonSerializer.Serialize(value);

        private static object Game(string name, string path, long played = 0, long last = 0, object? games = null, string? cover = null) =>
            new { id = "x", name, tag = "v1", path, played_secs = played, last_played = last, installed_at = 1_790_000_000L, games, cover_file = cover, args = "--key " + Secret };

        private static string Library(string installed, bool settingsFirst = false)
        {
            string settings = $$""" "settings": { "library_dir": "C:\\Games", "proxy_user": "me", "proxy_pass": "{{Secret}}", "ui": { "installed": { "not-a-game": {} } } } """;
            string games = $""" "installed": {installed} """;
            return "{ \"format\": 3, \"project_aliases\": { \"installed\": \"x\" }, " + (settingsFirst ? settings + "," + games : games + "," + settings) + " }";
        }

        private static MemoryStream File(string text) => new(Encoding.UTF8.GetBytes(text));

        private void Write(string name, string text)
        {
            string path = Path.Combine(_data, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, text);
        }

        private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_data, "games", name)).FullName;

        private static List<RecompLauncherInstalls.Entry> Entries(string installed) => RecompLauncherInstalls.Entries(Encoding.UTF8.GetBytes(installed));

        private static List<RecompLauncherInstalls.Install> Resolve(RecompLauncherInstalls.Entry entry, RecompLauncherInstalls.Listing? listing = null,
            IReadOnlyList<RecompLauncherInstalls.Part>? own = null, Func<string, bool>? folder = null, Func<string, bool>? picture = null, List<string>? leftOut = null) =>
            RecompLauncherInstalls.Resolve(entry, listing, @"C:\Data", folder ?? (_ => true), picture ?? (_ => false), _ => own,
                (id, reason) => leftOut?.Add($"{id}: {reason}")).ToList();

        // ── Only the games part ─────────────────────────────────────────────

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OnlyTheGamesPartIsTaken(bool settingsFirst)
        {
            string games = """{ "moon-farm": { "name": "Moon Farm", "path": "C:\\G\\moon-farm" } }""";
            string part = Encoding.UTF8.GetString(JsonSection.Read(File(Library(games, settingsFirst)), "installed"));

            Assert.Equal(games, part);
            Assert.DoesNotContain(Secret, part);
        }

        /// <summary>A file that says how far it was read, and gives a few bytes at a time.</summary>
        private sealed class Counted(byte[] content, int atOnce) : MemoryStream(content)
        {
            public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, atOnce));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(7)]
        [InlineData(100_000)]
        public void WhatComesAfterTheGamesIsNotRead(int atOnce)
        {
            string text = Library("""{ "moon-farm": { "name": "Moon Farm" } }""");
            using var file = new Counted(Encoding.UTF8.GetBytes(text.Replace("\"settings\"", new string(' ', 40_000) + "\"settings\"")), atOnce);
            Assert.Contains("Moon Farm", Encoding.UTF8.GetString(JsonSection.Read(file, "installed")));
            Assert.True(file.Position < 40_000, $"read {file.Position} bytes, into what comes after the games");
        }

        [Theory]
        [InlineData(1)]
        [InlineData(4099)]
        public void ALongListIsReadWhole(int atOnce)
        {
            var games = Enumerable.Range(0, atOnce == 1 ? 30 : 2000).ToDictionary(i => "game-" + i, i => Game("Game é " + i, @"C:\G\" + i, i));
            using var file = new Counted(Encoding.UTF8.GetBytes(Library(Json(games), settingsFirst: true)), atOnce);
            var entries = RecompLauncherInstalls.Entries(JsonSection.Read(file, "installed"));
            Assert.Equal(games.Keys, entries.Select(entry => entry.Id));
            Assert.Equal(games.Count - 1, entries[^1].Seconds);
        }

        [Fact]
        public void AValueLongerThanTheBufferIsReadToo()
        {
            string name = new('n', 200_000);
            Assert.Equal(name, Assert.Single(RecompLauncherInstalls.Entries(JsonSection.Read(File(Library(Json(new { a = Game(name, @"C:\G\a") }))), "installed"))).Name);
        }

        [Fact]
        public void ABrokenOrChangedFileGivesNoGamesAndTellsTheLogNothingOfIt()
        {
            var lines = new ConcurrentQueue<string>();
            void Listen(string line) { if (line.Contains("RecompLauncher")) lines.Enqueue(line); }
            string whole = Library(Json(new { a = Game("Moon Farm", _data) }), settingsFirst: true);
            DebugLogger.Logged += Listen;
            try
            {
                foreach (var broken in new[]
                         {
                             "", "   ", "null", "[]", "42", Secret, $"\"{Secret}\"", "{ \"" + Secret, whole[..(whole.Length / 2)], whole[..^30],
                             whole.Replace("\"path\"", Secret), $"{{ \"settings\": {{ \"proxy_pass\": {Secret} }}, \"installed\": {{}} }}",
                             Library("null"), Library("[]"), Library($"\"{Secret}\""), $"{{ \"games\": {{ \"proxy_pass\": \"{Secret}\" }} }}",
                         })
                {
                    Write("library.json", broken);
                    Assert.Empty(RecompLauncherInstalls.Scan(_data, againAfter: 0));
                    Assert.Null(RecompLauncherInstalls.Playtime(_data, againAfter: 0));
                }
            }
            finally { DebugLogger.Logged -= Listen; }

            var line = Assert.Single(lines.Where(line => line.Contains("can't be read")));
            Assert.Equal("[Library] RecompLauncher left out: its list of games can't be read (InvalidDataException)", line);
            Assert.All(lines, line => Assert.DoesNotContain(Secret, line));
            Assert.All(lines, line => Assert.DoesNotContain("Moon Farm", line));
        }

        [Fact]
        public void NoMessageHoldsAnythingOfTheFile()
        {
            foreach (var broken in new[] { Secret, $"{{ \"a\": {Secret} }}", $"{{ \"{Secret}\": 1 }}", $"{{ \"installed\": \"{Secret}\" }}", $"{{ \"installed\": {{ \"{Secret}\": {Secret}" })
                Assert.DoesNotContain(Secret[..4], Assert.Throws<InvalidDataException>(() => JsonSection.Read(File(broken), "installed")).ToString());
        }

        [Fact]
        public void WithoutAFileNothingIsInstalledYet()
        {
            Assert.Empty(RecompLauncherInstalls.Scan(_data));
            Assert.Empty(RecompLauncherInstalls.Playtime(_data)!);
        }

        // ── Its games ───────────────────────────────────────────────────────

        [Fact]
        public void ReadsAGame()
        {
            var entry = Assert.Single(Entries(Json(new Dictionary<string, object> { ["moon-farm"] = Game("Moon Farm", "C:/Recomp Library/moon-farm/", 7300, 1_795_000_000) })));
            var install = Assert.Single(Resolve(entry));
            Assert.Equal(("moon-farm", "Moon Farm", @"C:\Recomp Library\moon-farm", null, 1_795_000_000L, 1_790_000_000L),
                (install.Id, install.Name, install.Folder, install.Original, install.LastPlayed, install.Added));
        }

        [Fact]
        public void OneThatIsNotWhatItWasIsLeftOutAndTheOthersStay()
        {
            var entries = Entries("""
                { "a": 5, "b": { "name": 7, "path": ["C:\\G"] }, "c": { "name": "Moon Farm", "path": "C:\\G\\c", "played_secs": "many", "last_played": -4, "games": [] },
                  "d d": { "name": "X", "path": "C:\\G\\d" }, "e\" --other": { "name": "X", "path": "C:\\G\\e" }, "f": { "name": " ", "path": "C:\\G\\f" },
                  "g": { "name": "Gone", "path": "D:\\Gone" }, "h": { "name": "Root", "path": "C:\\" } }
                """);
            var leftOut = new List<string>();
            var installs = entries.SelectMany(entry => Resolve(entry, folder: path => path != @"D:\Gone", leftOut: leftOut)).ToList();

            var install = Assert.Single(installs);
            Assert.Equal(("c", 0L), (install.Id, install.LastPlayed));
            Assert.Equal(new[] { "b: no folder", ": a record without a usable id", ": a record without a usable id", "f: no name", "g: its folder is gone", "h: no folder" }, leftOut);
        }

        [Theory]
        [InlineData("moon-farm", true)]
        [InlineData("local-3f_2", true)]
        [InlineData("pack--second", true)]
        [InlineData("", false)]
        [InlineData("--play", false)]
        [InlineData("a b", false)]
        [InlineData("a\"b", false)]
        [InlineData("../a", false)]
        [InlineData("é", false)]
        public void AnIdIsSafeInACommandLine(string id, bool safe) => Assert.Equal(safe, RecompLauncherInstalls.IsId(id));

        [Fact]
        public void ShowsItsOwnNameAndKnowsTheOriginals()
        {
            var entry = Assert.Single(Entries(Json(new { harvest = Game("Harvest Reborn", @"C:\G\h") })));
            var listing = RecompLauncherInstalls.Listings(Encoding.UTF8.GetBytes(Catalog), new HashSet<string> { "harvest" })["harvest"];
            var install = Assert.Single(Resolve(entry, listing));
            Assert.Equal(("Harvest Reborn", "Moon Farm 64"), (install.Name, install.Original));

            var same = Assert.Single(Entries(Json(new { harvest = Game("moon farm 64", @"C:\G\h") })));
            Assert.Null(Assert.Single(Resolve(same, listing)).Original);
        }

        // ── The catalog ─────────────────────────────────────────────────────

        private const string Catalog = """
            { "catalogVersion": 1, "titles": [ { "apps": [ { "id": "harvest", "game": "Wrong" } ] } ], "apps": [
              { "id": "other", "name": "Other", "game": "Not Asked For", "about": { "id": "harvest" } },
              7,
              { "name": "Harvest Reborn", "about": { "id": "nested" }, "id": "harvest", "game": "Moon Farm 64",
                "cover": "https://example.test/cover.jpg", "grid": "https://example.test/grid.jpg", "project_grid": "https://example.test/own-grid.jpg", "hero": null },
              { "id": "pack", "name": "Star Pack", "game": "Star Pack collection", "cover": "https://example.test/pack.jpg",
                "games": [ { "id": "one", "name": "Star One", "cover": "https://example.test/one.jpg" }, { "id": "two", "name": "Star Two", "logo": "https://example.test/two.png" } ] },
              { "id": "editions", "name": "Twin Moons", "games": [ { "id": "a", "name": "Twin Moons" }, { "id": "b", "name": "Twin Moons HD", "edition_of": "a" } ] }
            ], "banner": [] }
            """;

        [Fact]
        public void TakesOnlyTheGamesAskedFor()
        {
            var found = RecompLauncherInstalls.Listings(Encoding.UTF8.GetBytes(Catalog), new HashSet<string> { "harvest", "nested", "missing" });
            Assert.Equal("Moon Farm 64", Assert.Single(found).Value.Original);
            Assert.Equal(new[] { "https://example.test/own-grid.jpg", "https://example.test/grid.jpg" }, found["harvest"].Art.Wide);
            Assert.Empty(found["harvest"].Art.Hero);
        }

        [Fact]
        public void AGameIsListedWithoutTheCatalog()
        {
            Write("library.json", Library(Json(new { harvest = Game("Harvest Reborn", Folder("harvest")) })));
            Write(@"cache\pc-catalog.json", "{ \"apps\": [ { \"id\": \"har");
            Assert.Equal("Harvest Reborn", Assert.Single(RecompLauncherInstalls.Scan(_data)).Name);
        }

        // ── Several games in one ────────────────────────────────────────────

        [Fact]
        public void EachGameOfAPackIsAGame()
        {
            string folder = Folder("pack");
            Write("library.json", Library(Json(new { pack = Game("Star Pack", folder, 900, games: new { two = new { played_secs = 600, last_played = 1_795_000_000 } }) })));
            Write(@"cache\pc-catalog.json", Catalog);

            var installs = RecompLauncherInstalls.Scan(_data);
            Assert.Equal(new[] { ("pack--one", "Star One", folder, 0L), ("pack--two", "Star Two", folder, 1_795_000_000L) },
                installs.Select(install => (install.Id, install.Name, install.Folder, install.LastPlayed)));
            Assert.Equal(600, RecompLauncherInstalls.Playtime(_data)!["pack--two"]);
            Assert.False(RecompLauncherInstalls.Playtime(_data)!.ContainsKey("pack--one"));
        }

        [Fact]
        public void TheReleasesOwnListCountsFirst()
        {
            string folder = Folder("pack");
            Write("library.json", Library(Json(new { pack = Game("Star Pack", folder) })));
            Write(@"cache\pc-catalog.json", Catalog);
            Write(@"games\pack\recomplauncher.json", """{ "format": 1, "games": [ { "id": "star1", "name": "star one" }, { "id": "two" }, { "id": "three" } ] }""");
            string cover = RecompLauncherInstalls.CachedPicture(_data, "https://example.test/one.jpg");
            Directory.CreateDirectory(Path.GetDirectoryName(cover)!);
            System.IO.File.WriteAllBytes(cover, new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0 });

            // The first goes by another id in the catalog and is found by its name, the second is named there; nothing names the third.
            var installs = RecompLauncherInstalls.Scan(_data);
            Assert.Equal(new[] { ("pack--star1", "star one"), ("pack--two", "Star Two") }, installs.Select(install => (install.Id, install.Name)));
            Assert.Equal(cover, installs[0].Art!.Cover);
        }

        [Fact]
        public void EditionsOfOneGameAreThatGame()
        {
            var listing = RecompLauncherInstalls.Listings(Encoding.UTF8.GetBytes(Catalog), new HashSet<string> { "editions" })["editions"];
            var entry = Assert.Single(Entries(Json(new { editions = Game("Twin Moons", @"C:\G\t") })));
            Assert.Equal("editions", Assert.Single(Resolve(entry, listing)).Id);
        }

        [Fact]
        public void OnlyTheLastStartedGameOfAPackIsRunning()
        {
            Game Of(string id, string folder, long played) => new() { Key = "recomplauncher:" + id, Source = GameSource.RecompLauncher, SourceId = id, InstallDir = folder, LaunchTarget = @"C:\RL\recomplauncher.exe", LastPlayed = played };
            var older = Of("pack--one", @"C:\G\pack", 10);
            var newer = Of("pack--two", @"c:\g\pack", 20);
            var other = Of("harvest", @"C:\G\harvest", 5);
            Assert.Equal(new[] { newer, other }, Emulators.RunningOnly(new[] { older, newer, other }));
        }

        // ── Pictures ────────────────────────────────────────────────────────

        [Fact]
        public void ThePlayersOwnPictureComesFirstThenTheOneOnDisk()
        {
            var listing = RecompLauncherInstalls.Listings(Encoding.UTF8.GetBytes(Catalog), new HashSet<string> { "harvest" })["harvest"];
            var entry = Assert.Single(Entries(Json(new { harvest = Game("Harvest Reborn", @"C:\G\h", cover: @"C:\Data\covers\harvest.png") })));
            string cached = RecompLauncherInstalls.CachedPicture(@"C:\Data", "https://example.test/cover.jpg");

            Assert.Equal(@"C:\Data\covers\harvest.png", Resolve(entry, listing, picture: _ => true)[0].Art!.Cover);
            Assert.Equal(cached, Resolve(entry, listing, picture: path => path == cached)[0].Art!.Cover);
            Assert.Equal(new RecompLauncherInstalls.Pictures(null, null, null, null), Resolve(entry, listing)[0].Art);
        }

        [Fact]
        public void APictureElsewhereIsNotTaken()
        {
            var entry = Assert.Single(Entries(Json(new { a = Game("A", @"C:\G\a", cover: @"C:\Data\covers\..\..\Users\me\private.png") })));
            Assert.Null(Resolve(entry, picture: _ => true)[0].Art!.Cover);
        }

        [Fact]
        public void KnowsAPictureByHowItBegins()
        {
            Assert.True(RecompLauncherInstalls.IsPicture(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D }));
            Assert.True(RecompLauncherInstalls.IsPicture(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }));
            Assert.True(RecompLauncherInstalls.IsPicture("RIFF\0\0\0\0WEBPVP8 "u8));
            Assert.False(RecompLauncherInstalls.IsPicture("<html><body>"u8));
            Assert.False(RecompLauncherInstalls.IsPicture(ReadOnlySpan<byte>.Empty));
        }

        // ── Its program ─────────────────────────────────────────────────────

        [Fact]
        public void KeepsItsDataBesideAPortableCopy()
        {
            const string exe = @"D:\Tools\RL\recomplauncher.exe", roaming = @"C:\Users\me\AppData\Roaming";
            Assert.Equal(@"C:\Users\me\AppData\Roaming\com.recomplauncher.app", RecompLauncherInstalls.DataFolder(exe, roaming, _ => false));
            Assert.Equal(@"D:\Tools\RL\data", RecompLauncherInstalls.DataFolder(exe, roaming, path => path == @"D:\Tools\RL\portable.txt"));
        }

        [Fact]
        public void StartsAndUninstallsThroughIt()
        {
            Assert.Equal("--play pack--two", RecompLauncherInstalls.Arguments("pack--two"));
            Assert.Equal("recomplauncher://uninstall/pack", RecompLauncherInstalls.UninstallLink("pack--two"));
            Assert.Equal("recomplauncher://uninstall/moon-farm", RecompLauncherInstalls.UninstallLink("moon-farm"));
        }

        [Theory]
        [InlineData(@"C:\RL\RecompLauncher.exe", null, "--play harvest", "harvest")]
        [InlineData(@"C:\RL\recomplauncher.exe", null, "--play \"pack--two\" --bigpicture", "pack--two")]
        [InlineData(@"C:\RL\recomplauncher.exe", null, "", null)]               // the launcher itself
        [InlineData(@"C:\Other\game.exe", null, "--play harvest", null)]
        [InlineData(null, "recomplauncher://launch/harvest", "", "harvest")]
        [InlineData(null, "recomplauncher://game/harvest", "", null)]
        [InlineData(@"C:\G\harvest\bin\harvest.exe", null, "", "harvest")]       // the game's own program
        [InlineData(@"C:\G\pack\star.exe", null, "", null)]                      // one of several: nothing says which
        public void AGameAddedByHandStays(string? program, string? link, string arguments, string? id)
        {
            Game Of(string name, string folder) => new() { Key = "recomplauncher:" + name, Source = GameSource.RecompLauncher, SourceId = name, InstallDir = folder };
            var games = new[] { Of("harvest", @"C:\G\harvest"), Of("pack--one", @"C:\G\pack"), Of("pack--two", @"C:\G\pack") };
            var own = new OwnTitle("manual:a", program == null ? Array.Empty<string>() : new[] { program }, link == null ? Array.Empty<string>() : new[] { link }, arguments);
            Assert.Equal(id, LauncherGames.AddedByHand(games, new[] { own }).GetValueOrDefault("manual:a")?.SourceId);
        }

        [Fact]
        public void EveryGameOfAPackStaysListedAndTwoVersionsOfOneGameAreTwoTiles()
        {
            Game Of(string id, string name, string folder) => new() { Key = "recomplauncher:" + id, Source = GameSource.RecompLauncher, SourceId = id, Name = name, OriginalName = "Moon Farm 64", InstallDir = folder };
            var games = new[] { Of("pack--one", "Star One", @"C:\G\pack"), Of("pack--two", "Star Two", @"C:\G\pack"), Of("a", "Harvest Reborn", @"C:\G\a"), Of("b", "Harvest Again", @"C:\G\b") };
            Assert.Equal(games, LauncherGames.WithoutDoubles(games));
            Assert.Equal(4, LibraryCatalog.Build(games, Array.Empty<Game>(), new Dictionary<GameSource, List<StoreItem>>()).Count);
            Assert.All(games, game => Assert.Equal("Moon Farm 64", game.LookupName));
        }
    }
}
