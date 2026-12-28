using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class EpicHandoverTests : IDisposable
    {
        private const string App = "8769e24080ea413b8ebca3f1b8c50951", Version = "1.0.1158.16_v7", Guid = "0123456789ABCDEF0123456789ABCDEF";

        private readonly string _root = Path.Combine(Path.GetTempPath(), "scarlett-handover-" + System.Guid.NewGuid().ToString("N"));
        private readonly byte[] _build = Encoding.ASCII.GetBytes("a build's manifest, as the downloader keeps it");

        private string Config => Path.Combine(_root, "legendary");
        private string Data => Path.Combine(_root, "eglv2");
        private string ProgramData => Path.Combine(_root, "ProgramData");
        private string Manifests => Path.Combine(ProgramData, "Epic", "EpicGamesLauncher", "Data", "Manifests");
        private string Game => Path.Combine(_root, "Games", "GTAVEnhanced");
        private string Store => Path.Combine(Game, ".egstore");

        public EpicHandoverTests()
        {
            Directory.CreateDirectory(ProgramData);
            Directory.CreateDirectory(Data);
            Put(Path.Combine(Game, "PlayGTAV.exe"), "the game");
            Put(Path.Combine(Game, "x64", "data.rpf"), "its data");
            Put(Path.Combine(Config, "metadata", App + ".json"), Metadata("Rockstar Games"));
            Directory.CreateDirectory(Path.Combine(Config, "manifests"));
            File.WriteAllBytes(Path.Combine(Config, "manifests", $"{App}_Windows_{Version}.manifest"), _build);
        }

        public void Dispose() { try { Directory.Delete(_root, recursive: true); } catch { } }

        private static void Put(string file, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }

        private static string Metadata(string developer) =>
            "{\"app_name\":\"" + App + "\",\"metadata\":{\"developer\":\"" + developer
            + "\",\"namespace\":\"b0cd\",\"id\":\"122e\",\"customAttributes\":{\"FolderName\":{\"type\":\"STRING\",\"value\":\"GTAVEnhanced\"}}}}";

        private string Installed(string? change = null, string? to = null)
        {
            var json = "{\"" + App + "\":{\"app_name\":\"" + App + "\",\"install_path\":" + JsonSerializer.Serialize(Game)
                + ",\"title\":\"Grand Theft Auto V Enhanced\",\"version\":\"" + Version + "\",\"executable\":\"PlayGTAV.exe\",\"launch_parameters\":\"\","
                + "\"install_size\":103346963483,\"needs_verification\":false,\"platform\":\"Windows\",\"egl_guid\":\"\",\"requires_ot\":false,"
                + "\"can_run_offline\":true,\"install_tags\":[\"en\"],\"base_urls\":[\"https://e/a\"],\"is_dlc\":false}}";
            return change == null ? json : json.Replace(change, to);
        }

        private EpicHandover.Refusal Prepare(out EpicHandover.Plan? plan, string? installed = null, string app = App) =>
            EpicHandover.Prepare(app, installed ?? Installed(), Config, Data, Manifests, Guid, out plan);

        /// <summary>Every file and folder below the root with its content: what a handover may not change.</summary>
        private string[] Snapshot() => Directory.EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(_root, f) + (File.Exists(f) ? "=" + Convert.ToHexString(File.ReadAllBytes(f)) : "/")).OrderBy(f => f, StringComparer.Ordinal).ToArray();

        private EpicHandoverRecord HandOver()
        {
            Assert.Equal(EpicHandover.Refusal.None, Prepare(out var plan));
            EpicHandoverRecord? kept = null;
            EpicHandover.Write(plan!, DateTimeOffset.FromUnixTimeSeconds(1000), r => kept = r);
            return kept!;
        }

        [Fact]
        public void PreparingWritesNothing()
        {
            var before = Snapshot();
            Assert.Equal(EpicHandover.Refusal.None, Prepare(out var plan));
            Assert.NotNull(plan);
            Assert.Equal(before, Snapshot());
        }

        [Fact]
        public void TheRecordNamesTheGameAsTheOldLauncherDid()
        {
            HandOver();

            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Manifests, Guid + ".item")));
            var item = doc.RootElement;
            string S(string name) => item.GetProperty(name).GetString()!;
            Assert.Equal(App, S("AppName"));
            Assert.Equal(App, S("MainGameAppName"));
            Assert.Equal("b0cd", S("CatalogNamespace"));
            Assert.Equal("122e", S("CatalogItemId"));
            Assert.Equal(Version, S("AppVersionString"));
            Assert.Equal(Guid, S("InstallationGuid"));
            Assert.Equal(Game, S("InstallLocation"));
            Assert.Equal(Game + "/.egstore", S("ManifestLocation"));
            Assert.Equal("PlayGTAV.exe", S("LaunchExecutable"));
            Assert.Equal("GTAVEnhanced", S("MandatoryAppFolderName"));
            Assert.Equal(103346963483, item.GetProperty("InstallSize").GetInt64());
            Assert.Equal("en", item.GetProperty("InstallTags")[0].GetString());
            Assert.False(item.GetProperty("bIsIncompleteInstall").GetBoolean());

            // Scarlett's own reader of such records takes it for a finished game with that start link.
            var read = EpicManifest.Read(item.GetRawText())!;
            Assert.True(read.Finished);
            Assert.Equal(EpicManifest.LaunchTarget("b0cd", "122e", App), read.LaunchTarget);
        }

        [Fact]
        public void TheGamesFolderGetsTheBuildsManifestAndTheGamesName()
        {
            HandOver();

            Assert.Equal(_build, File.ReadAllBytes(Path.Combine(Store, Guid + ".manifest")));
            using var name = JsonDocument.Parse(File.ReadAllText(Path.Combine(Store, Guid + ".mancpn")));
            Assert.Equal(App, name.RootElement.GetProperty("AppName").GetString());
            Assert.Equal("122e", name.RootElement.GetProperty("CatalogItemId").GetString());
            Assert.Equal(2, Directory.GetFiles(Store).Length);
        }

        [Fact]
        public void NothingThatWasThereIsChangedMovedOrDeleted()
        {
            var before = Snapshot();
            var record = HandOver();
            Assert.Empty(before.Except(Snapshot()));
            Assert.Equal(3, record.Files.Count);

            Assert.True(EpicHandover.TakeBack(record));
            Assert.Equal(before, Snapshot()); // and taking it back leaves all as it was, the new folders included
        }

        [Fact]
        public void AnotherRecordAndAFolderSomethingElseUsesStay()
        {
            Put(Path.Combine(Manifests, "OTHER.item"), """{"AppName":"Sugar"}""");
            var before = Snapshot();

            var record = HandOver();
            Put(Path.Combine(Store, "bps", "x"), "Epic's");
            Assert.True(EpicHandover.TakeBack(record));

            Assert.Empty(before.Except(Snapshot()));
            Assert.True(File.Exists(Path.Combine(Store, "bps", "x")));
            Assert.Single(Directory.GetFiles(Manifests));
        }

        [Fact]
        public void AFileEpicHasChangedSinceIsEpics()
        {
            var record = HandOver();
            File.AppendAllText(Path.Combine(Manifests, Guid + ".item"), " ");

            Assert.True(EpicHandover.TakeBack(record));

            Assert.True(File.Exists(Path.Combine(Manifests, Guid + ".item")));
            Assert.False(Directory.Exists(Store));
        }

        [Fact]
        public void OnceEpicHasTheGameOnlyTheLaunchersRecordIsClearedAway()
        {
            var record = HandOver();

            Assert.True(EpicHandover.TakeBack(record, launchersPartOnly: true));

            Assert.False(Directory.Exists(Path.Combine(ProgramData, "Epic")));
            Assert.Equal(2, Directory.GetFiles(Store).Length);
        }

        [Fact]
        public void AFileThatIsThereIsNeverWrittenOver()
        {
            Assert.Equal(EpicHandover.Refusal.None, Prepare(out var plan));
            Put(Path.Combine(Manifests, Guid + ".item"), "Epic's own"); // since it was looked at
            var before = Snapshot();

            Assert.ThrowsAny<IOException>(() => EpicHandover.Write(plan!, DateTimeOffset.UtcNow, _ => { }));

            Assert.Equal(before, Snapshot()); // the two files before it went again
        }

        [Fact]
        public void WhatWillBeWrittenIsRememberedBeforeItIs()
        {
            Assert.Equal(EpicHandover.Refusal.None, Prepare(out var plan));
            var before = Snapshot();
            EpicHandover.Write(plan!, DateTimeOffset.UtcNow, record =>
            {
                Assert.Equal(before, Snapshot());
                Assert.Equal(plan!.Files.Select(f => f.Path), record.Files.Select(f => f.Path));
                Assert.Equal(Path.Combine(ProgramData, "Epic"), record.Folders.First(f => f.Contains("ProgramData")));
            });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AGameInEpicsOwnListIsRefused(bool complete)
        {
            Put(Path.Combine(Data, EpicNewLauncher.InstallLog), "{\"version\":1}\n{\"installationId\":\"A\",\"complete\":" + (complete ? "true" : "false")
                + ",\"dir\":\"D:\\\\x\",\"namespace\":\"b0cd\",\"itemId\":\"122e\",\"artifactId\":\"" + App + "\"}\n");
            var before = Snapshot();

            Assert.Equal(complete ? EpicHandover.EpicState.Installed : EpicHandover.EpicState.Unfinished, EpicHandover.InEpicsList(App, Data));
            Assert.Equal(EpicHandover.Refusal.EpicHasRecord, Prepare(out var plan));
            Assert.Null(plan);
            Assert.Equal(before, Snapshot());
        }

        [Fact]
        public void AnOldLaunchersRecordIsRefusedAndScarlettsOwnIsNotEpics()
        {
            HandOver();
            Assert.Equal(EpicHandover.EpicState.Nothing, EpicHandover.StateOf(App, Data, Manifests, Game, Guid));
            // The same files without knowing that they are Scarlett's.
            Assert.Equal(EpicHandover.EpicState.Installed, EpicHandover.StateOf(App, Data, Manifests, Game, own: null));
            Assert.Equal(EpicHandover.Refusal.EpicHasRecord, Prepare(out _));
        }

        [Fact]
        public void AnInstallEpicBeganInTheGamesFolderIsRefused()
        {
            Put(Path.Combine(Store, "FEDC.mancpn"), "{}");
            Assert.Equal(EpicHandover.EpicState.Unfinished, EpicHandover.StateOf(App, Data, Manifests, Game, own: Guid));
            Assert.Equal(EpicHandover.Refusal.EpicHasRecord, Prepare(out _));
        }

        [Fact]
        public void AGameThatIsntWholeIsRefused()
        {
            Assert.Equal(EpicHandover.Refusal.NotWhole, Prepare(out _, "{}"));
            Assert.Equal(EpicHandover.Refusal.NotWhole, Prepare(out _, "not json"));
            Assert.Equal(EpicHandover.Refusal.NotWhole, Prepare(out _, Installed("PlayGTAV.exe", "Gone.exe")));
            Assert.Equal(EpicHandover.Refusal.NotWhole, Prepare(out _, Installed("\"is_dlc\":false", "\"is_dlc\":true")));
            Assert.Equal(EpicHandover.Refusal.NotWhole, Prepare(out _, app: "..\\" + App));
            Put(Path.Combine(Config, "tmp", App + ".resume"), ""); // a download of it was cut off
            Assert.Equal(EpicHandover.Refusal.NotWhole, Prepare(out _));
        }

        [Fact]
        public void WithoutTheInstalledBuildsManifestOrTheCatalogsEntryItIsRefused()
        {
            Assert.Equal(EpicHandover.Refusal.NoManifest, Prepare(out _, Installed(Version, "1.0.9999")));
            File.Delete(Path.Combine(Config, "metadata", App + ".json"));
            Assert.Equal(EpicHandover.Refusal.NoManifest, Prepare(out _));
        }

        [Fact]
        public void TheManifestIsFoundByTheNamesTheDownloaderGivesIt()
        {
            var old = Path.Combine(Config, "manifests", "Sugar_1.02.manifest");
            Put(old, "x");
            Assert.Equal(old, EpicHandover.ManifestFile(Config, "Sugar", "1.0:2")); // characters no file name can have are left out
            Assert.Null(EpicHandover.ManifestFile(Config, "Sugar", "2"));
        }

        [Fact]
        public void AnIdIsNewEachTimeAndLooksLikeEpics()
        {
            Assert.Matches("^[0-9A-F]{32}$", EpicHandover.NewGuid());
            Assert.NotEqual(EpicHandover.NewGuid(), EpicHandover.NewGuid());
        }

        [Fact]
        public void TheRecordIsKeptInTheSettings()
        {
            var data = new ScarlettSettingsData { EpicHandovers = { [App] = HandOver() } };
            var back = JsonSerializer.Deserialize(JsonSerializer.Serialize(data, ScarlettJsonContext.Default.ScarlettSettingsData), ScarlettJsonContext.Default.ScarlettSettingsData)!;
            var record = Assert.Single(back.EpicHandovers).Value;
            Assert.Equal(Guid, record.Guid);
            Assert.True(EpicHandover.TakeBack(record));
            Assert.False(Directory.Exists(Store));
        }
    }

    public class EpicRockstarTests
    {
        [Theory]
        [InlineData("8769e24080ea413b8ebca3f1b8c50951", null, true)]
        [InlineData("9D2D0EB64D5C44529CECE33FE2A46482", null, true)]
        [InlineData("Heather", "", true)]
        [InlineData("something-new", "Rockstar Games", true)]
        [InlineData("something-new", "rockstar north", true)]
        [InlineData("e5f031908d2e460b8757387d1a136e48", "Housemarque", false)] // Returnal asks for Epic's launcher in its own way: left out on purpose
        [InlineData("Fortnite", "Epic Games", false)]
        [InlineData("Fortnite", null, false)]
        public void AGameIsRockstarsByItsMakerOrItsId(string app, string? developer, bool expected) =>
            Assert.Equal(expected, EpicRockstar.Is(app, developer));

        [Fact]
        public void TheCatalogsEntryGivesTheMakerAndEpicsIds()
        {
            var entry = EpicRockstar.Read("""{"app_name":"a","metadata":{"developer":"Rockstar Games","namespace":"n","id":"i","customAttributes":{"FolderName":{"value":"F"}}}}""");
            Assert.Equal(new EpicRockstar.Entry("Rockstar Games", "n", "i", "F"), entry);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("[]")]
        [InlineData("not json")]
        [InlineData("""{"metadata":null}""")]
        [InlineData("""{"metadata":{"developer":5,"customAttributes":[]}}""")]
        public void AnUnreadableEntryGivesNothing(string? json) => Assert.Equal(default, EpicRockstar.Read(json));

        [Fact]
        public void TheLinksNameTheGameAndWhatToDo()
        {
            Assert.Equal("com.epicgames.launcher://apps/n%3Ai%3Aa?action=install", EpicRockstar.Link("n", "i", "a", "install"));
            Assert.Equal("com.epicgames.launcher://apps/a?action=install", EpicRockstar.Link(null, null, "a", "install"));
            Assert.Equal("com.epicgames.launcher://apps/n%3Ai%3Aa?action=uninstall", EpicRockstar.Link(EpicManifest.LaunchTarget("n", "i", "a"), "uninstall"));
        }
    }
}
