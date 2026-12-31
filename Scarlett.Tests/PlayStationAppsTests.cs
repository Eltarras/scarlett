using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The PlayStation's tile (<see cref="PlayStationApps"/>): finding Sony's app and chiaki-ng, and which of them it opens.</summary>
    public sealed class PlayStationAppsTests
    {
        private const string ProgramFiles = @"C:\Program Files", ProgramFilesX86 = @"C:\Program Files (x86)";
        private const string SonyProgram = @"C:\Program Files\Sony\PS Remote Play\RemotePlay.exe", ChiakiProgram = @"C:\Program Files\chiaki-ng\chiaki.exe";

        /// <summary>As Sony's installer writes it (Windows Installer: an ID that changes with every version, and often no folder).</summary>
        private static WindowsApp Sony(string? folder = null) =>
            new("{42157B2B-9D71-4C0A-B491-C1D20503BDCC}", "PS Remote Play", folder, "MsiExec.exe /X{42157B2B-9D71-4C0A-B491-C1D20503BDCC}");

        /// <summary>As chiaki-ng's installer writes it (Inno Setup, scripts/chiaki-ng.iss).</summary>
        private static WindowsApp Chiaki(string? folder = @"C:\Program Files\chiaki-ng\", string version = "1.10.1") =>
            new("{A329DCDE-074D-4C82-959A-3CFAC9A26B1F}_is1", "chiaki-ng version " + version, folder, "\"C:\\Program Files\\chiaki-ng\\unins000.exe\"");

        private static readonly WindowsApp Other = new("Steam", "Steam", @"C:\Program Files (x86)\Steam", @"C:\Program Files (x86)\Steam\uninstall.exe");

        private static List<PlayStationInstall> Find(IReadOnlyCollection<WindowsApp> records, params string[] programs) =>
            PlayStationApps.Find(records, [ProgramFiles, ProgramFilesX86], path => programs.Contains(path, StringComparer.OrdinalIgnoreCase));

        // ── Finding them ────────────────────────────────────────────────

        [Fact]
        public void BothAreFoundByTheirInstallersRecordsSonysFirst() =>
            Assert.Equal(new[] { new PlayStationInstall(PlayStationApps.Sony, SonyProgram), new PlayStationInstall(PlayStationApps.Chiaki, ChiakiProgram) },
                Find([Other, Chiaki(), Sony()], SonyProgram, ChiakiProgram));

        [Fact]
        public void NothingIsFoundWithoutARecordOrWithoutTheProgram()
        {
            Assert.Empty(Find([Other], SonyProgram, ChiakiProgram)); // a folder that is only there (the copy without an installer)
            Assert.Empty(Find([Sony(), Chiaki()])); // uninstalled badly
            Assert.Empty(Find([]));
        }

        [Theory]
        [InlineData(null, @"C:\Program Files (x86)\Sony\PS Remote Play\RemotePlay.exe")] // before version 9.5
        [InlineData(@"D:\Apps\Remote\", @"D:\Apps\Remote\RemotePlay.exe")]
        [InlineData("\"D:\\Apps\\Remote\"", @"D:\Apps\Remote\RemotePlay.exe")]
        [InlineData("", SonyProgram)]
        public void SonysAppIsWhereItsRecordSaysOrInTheUsualFolder(string? folder, string program) =>
            Assert.Equal(program, Assert.Single(Find([Sony(folder)], program)).Program);

        [Fact]
        public void ChiakiIsFoundWhereverItWasInstalled()
        {
            Assert.Equal(@"D:\Games\chiaki\chiaki.exe", Assert.Single(Find([Chiaki(@"D:\Games\chiaki\")], @"D:\Games\chiaki\chiaki.exe")).Program);
            // No folder in the record: beside its uninstaller.
            Assert.Equal(ChiakiProgram, Assert.Single(Find([Chiaki(folder: null)], ChiakiProgram)).Program);
        }

        [Fact]
        public void AnotherVersionOfChiakiIsFoundToo()
        {
            Assert.Single(Find([Chiaki(version: "2.0.0")], ChiakiProgram)); // the same installer
            Assert.Single(Find([Chiaki() with { Id = "chiaki-ng", Name = "chiaki-ng" }], ChiakiProgram)); // another one
            Assert.Equal(@"C:\Program Files\chiaki-ng\chiaki-ng.exe", Assert.Single(Find([Chiaki()], @"C:\Program Files\chiaki-ng\chiaki-ng.exe")).Program);
        }

        [Fact]
        public void TwoRecordsOfOneAppAreOneAndTheOneThatIsThereCounts()
        {
            var forMe = Chiaki(@"C:\Users\Player\AppData\Local\Programs\chiaki-ng\") with { Uninstall = null };
            Assert.Equal(ChiakiProgram, Assert.Single(Find([forMe, Chiaki()], ChiakiProgram)).Program);
        }

        [Theory]
        [InlineData("PS Remote Play Helper")]
        [InlineData("Chiaki4deck")]
        [InlineData("chiaki-ngx")]
        [InlineData(null)]
        public void AnotherProgramIsNotTakenForOne(string? name) =>
            Assert.Empty(Find([new WindowsApp("other", name, @"C:\Program Files\chiaki-ng", null)], ChiakiProgram, SonyProgram));

        // ── Which one ───────────────────────────────────────────────────

        private static readonly PlayStationInstall SonyHere = new(PlayStationApps.Sony, SonyProgram), ChiakiHere = new(PlayStationApps.Chiaki, ChiakiProgram);

        [Fact]
        public void TheOnlyOneOpensWithoutAQuestion()
        {
            Assert.Equal(SonyHere, PlayStationApps.InUse([SonyHere], null));
            Assert.Equal(ChiakiHere, PlayStationApps.InUse([ChiakiHere], null));
            Assert.Null(PlayStationApps.InUse([], "chiaki-ng"));
        }

        [Fact]
        public void WithBothThePlayerIsAskedOnce()
        {
            PlayStationInstall[] both = [SonyHere, ChiakiHere];
            Assert.Null(PlayStationApps.InUse(both, null));
            Assert.Equal(ChiakiHere, PlayStationApps.InUse(both, "chiaki-ng"));
            Assert.Equal(SonyHere, PlayStationApps.InUse(both, "ps-remote-play"));
            Assert.Null(PlayStationApps.InUse(both, "something else"));
        }

        [Fact]
        public void APickThatWasUninstalledGivesWayToTheOther() => Assert.Equal(SonyHere, PlayStationApps.InUse([SonyHere], "chiaki-ng"));

        // ── What is kept ────────────────────────────────────────────────

        [Fact]
        public void OnlyTheSwitchAndThePickAreSaved()
        {
            var saved = JsonSerializer.SerializeToElement(new StreamingSettings { PlayStationApp = PlayStationApps.Chiaki.Id });
            Assert.Equal(new[] { "PlayStation", "PlayStationApp" }, saved.EnumerateObject().Select(p => p.Name).Where(n => n.Contains("PlayStation")));
            Assert.True(saved.GetProperty("PlayStation").GetBoolean());
            Assert.Equal("chiaki-ng", saved.GetProperty("PlayStationApp").GetString());
            // The settings of a Scarlett without it: on, and nothing picked.
            var before = JsonSerializer.Deserialize<StreamingSettings>("{\"XboxCloud\":false}")!;
            Assert.True(before.PlayStation);
            Assert.Null(before.PlayStationApp);
        }

        [Fact]
        public void TheAppIsStartedWithNothingSaidToItAndItsOwnSettingsAreNeverRead()
        {
            string app = Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett");
            string start = File.ReadAllText(Path.Combine(app, "Services", "Streaming", "PlayStationRemote.cs"));
            Assert.Contains("new ProcessStartInfo(install.Program) {", start);
            Assert.DoesNotContain("Arguments", start);
            foreach (var file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories))
                Assert.DoesNotContain(@"Software\Chiaki", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void TheAppIsAskedToCloseAndOnlyOneWithoutAWindowIsEnded()
        {
            string session = File.ReadAllText(Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett", "Services", "Streaming", "StreamSession.cs")).ReplaceLineEndings("\n");
            // Where every process of the stream's is ended, the player's app isn't among them.
            Assert.Contains("foreach (var pid in OwnIds())", session);
            Assert.DoesNotContain("foreach (var pid in ProcessIds())", session);
            string own = session[session.IndexOf("private static List<int> OwnIds()", StringComparison.Ordinal)..];
            Assert.DoesNotContain("_playStation", own[..own.IndexOf("return ids;", StringComparison.Ordinal)]);
            // Its own closing ends only the process Scarlett started, and only if there was no window to ask.
            Assert.Contains("if (ids.Count > 0 && !asked && app.Own is { } own)\n            {\n                try { own.Kill(); }", session);
            Assert.Equal(2, session.Split(".Kill()").Length - 1);
        }

        [Fact]
        public void OnlyTheExperimentalChannelHasItsTileAndItsRow()
        {
            string Source(params string[] path) => File.ReadAllText(Path.Combine([LayoutCatalogTests.RepoRoot(), "Scarlett", .. path]));
            string remote = Source("Services", "Streaming", "PlayStationRemote.cs");
            Assert.Contains("public static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.PlayStationTile);", remote);
            Assert.Contains("TileShows => On && StreamRoutes.Settings.PlayStation", remote);
            Assert.Contains("if (!On) return;", remote); // nothing is looked for
            Assert.Contains(".. PlayStationRemote.On ? new[] { PlayStationRow() } : [],", Source("Surfaces", "Settings", "Rows", "StreamingSettingsRows.cs"));
        }

        [Fact]
        public void ItIsNeverOfferedForAGame()
        {
            string routes = File.ReadAllText(Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett", "Services", "Streaming", "StreamRoutes.cs"));
            Assert.DoesNotContain("PlayStation", routes);
            var route = PlayStationApps.Route(PlayStationApps.Sony);
            Assert.Equal(("PlayStation:ps-remote-play", "PS Remote Play", false), (route.Id, route.TargetName, route.Detected));
            Assert.Equal("remoteplay:playstation", PlayStationApps.Title("PlayStation").Key);
        }

        [Fact]
        public void TheDownloadPagesAreTheMakersOwn() =>
            Assert.Equal(new[] { "remoteplay.dl.playstation.net", "github.com" }, PlayStationApps.All.Select(app => new Uri(app.DownloadPage).Host));
    }
}
