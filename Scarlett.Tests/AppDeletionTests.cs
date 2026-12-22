using Scarlett.Extensions;
using Scarlett.Plugins;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// What the app deletes by a name it read or by a pattern: only what is Scarlett's goes, whatever the name says. Each test
    /// puts files that must stay all around. A folder deleted with everything in it is only allowed in the files listed at the end.
    /// </summary>
    public sealed class AppDeletionTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "scarlett-deletion-" + Guid.NewGuid().ToString("N"));

        // Three folders down, so a name that climbs out of the store still stays in this test's own folder.
        private string Store => Path.Combine(_root, "player", "app", "store");

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }

        private string Add(params string[] path)
        {
            string file = Path.Combine(path.Prepend(_root).ToArray());
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "keep");
            return file;
        }

        private static void AllThere(IEnumerable<string> files, string after)
        {
            var gone = files.Where(f => !File.Exists(f)).ToList();
            Assert.True(gone.Count == 0, $"{after} deleted files that aren't its own:\n" + string.Join("\n", gone));
        }

        // ── Themes and plugins ───────────────────────────────────────────

        private const string Outside = "<an absolute path>";

        public static TheoryData<string> NamesThatLeadElsewhere() => new()
        {
            "", " ", ".", "..", @"..\..\outside", "../../outside", @"..\outside", @"a\..\..\outside", @"a\..\..\..\outside", "a/../../outside", @"..\..\..\outside",
            // Windows drops trailing dots and spaces and ignores case, so these are the good package's folder.
            "example.good.", "example.good ", "EXAMPLE.GOOD", @"example.good\", @".\example.good", "example.good::$INDEX_ALLOCATION",
            "C:", @"\", "staging", "data", Outside,
        };

        [Theory]
        [MemberData(nameof(NamesThatLeadElsewhere))]
        public void AThemeWithAnIdThatLeadsElsewhereDeletesNothing(string id)
        {
            var (name, stay) = Surround(id, ThemeStore.ThemesFolder);
            File.WriteAllText(Path.Combine(Store, "index.json"), Index("themes", name));
            var store = new ThemeStore(Store, PackageArchiveTests.Official);
            Assert.Equal(new[] { "example.good" }, store.Index.Themes.Keys);
            Assert.Equal(StoreResult.NotInstalled, store.Remove(name));
            AllThere(stay, $"Removing the theme \"{name}\"");
            store.CleanUp();
            AllThere(stay, $"The themes' clean-up with \"{name}\" in the index");
        }

        [Theory]
        [MemberData(nameof(NamesThatLeadElsewhere))]
        public void APluginWithAnIdThatLeadsElsewhereDeletesNothing(string id)
        {
            var (name, stay) = Surround(id, "");
            File.WriteAllText(Path.Combine(Store, "index.json"), Index("plugins", name));
            var store = new PluginStore(Store);
            Assert.Equal(new[] { "example.good" }, store.Index.Plugins.Keys);
            Assert.Equal(StoreResult.NotInstalled, store.Remove(name));
            AllThere(stay, $"Removing the plugin \"{name}\"");
            store.CleanUp();
            AllThere(stay, $"The plugins' clean-up with \"{name}\" in the index");
        }

        [Theory]
        [InlineData("")]
        [InlineData(".")]
        [InlineData("..")]
        [InlineData(@"..\..\outside")]
        [InlineData("../1-aaaaaaaa")]
        [InlineData("1-aaaaaaaa.")]
        [InlineData("1-aaaaaaaa ")]
        [InlineData(@"C:\1-aaaaaaaa")]
        public void AKeptVersionInAFolderElsewhereIsForgotten(string folder)
        {
            string version(string name) => $$"""{ "folder": {{JsonSerializer.Serialize(name)}}, "version": "1", "hash": "{{new string('a', 64)}}" }""";
            byte[] index(string list) => System.Text.Encoding.UTF8.GetBytes($$"""
                { "format": 1, "{{list}}": { "example.good": { "name": "G", "current": {{version("2-aaaaaaaa")}}, "previous": {{version(folder)}} } } }
                """);
            Assert.Null(ThemeIndex.Parse(index("themes"))!.Themes["example.good"].Previous);
            Assert.Null(PluginIndex.Parse(index("plugins"))!.Plugins["example.good"].Previous);
        }

        /// <summary>The name to try, and the files around the store and inside its good package, all of which must stay.</summary>
        private (string Name, string[] Stay) Surround(string id, string packages)
        {
            var stay = new[]
            {
                Add("keep.txt"), Add("outside", "keep.txt"), Add("player", "keep.txt"), Add("player", "outside", "keep.txt"), Add("player", "app", "keep.txt"),
                Add("player", "app", "outside", "keep.txt"), Add("player", "app", "store", "keep.txt"),
                Path.Combine(Store, packages, "example.good", "1-aaaaaaaa", "keep.txt"),
            };
            Add(Path.GetRelativePath(_root, stay[^1]));
            return (id == Outside ? Path.Combine(_root, "outside") : id, stay);
        }

        private static string Index(string list, string id)
        {
            string entry = $$"""{ "name": "X", "current": { "folder": "1-aaaaaaaa", "version": "1", "hash": "{{new string('a', 64)}}" } }""";
            return $$"""{ "format": 1, "{{list}}": { {{JsonSerializer.Serialize(id)}}: {{entry}}, "example.good": {{entry}} } }""";
        }

        // ── Files by a pattern ───────────────────────────────────────────

        [Fact]
        public void OnlyDownloadedSetupFilesGoAfterAnUpdate()
        {
            var go = new[] { Add("ScarlettSetup-0.2.7-x64.exe"), Add("ScarlettSetup-0.2.8.75-arm64.exe") };
            var stay = new[]
            {
                Add("ScarlettSetup.exe"), Add("MyScarlettSetup-0.2.7-x64.exe"), Add("ScarlettSetup-0.2.7-x64.exe.log"), Add("ScarlettSetup-notes.txt"), Add("scarlett-settings.json"),
                Add("Drivers", "ScarlettSetup-0.2.7-x64.exe"), Add("ScarlettSetup-folder.exe", "keep.txt"),
            };
            Assert.Equal(2, UpdateInstallers.DeleteOld(_root));
            AllThere(stay, "Clearing old setup files");
            Assert.All(go, f => Assert.False(File.Exists(f), $"{Path.GetFileName(f)} (110 MB) was left behind."));
            Assert.Equal(0, UpdateInstallers.DeleteOld(Path.Combine(_root, "missing")));
        }

        [Fact]
        public void BuildingTheLaunchBoxIndexClearsOnlyItsOwnUnfinishedFiles()
        {
            string name = LaunchBoxMetadataIndex.IndexFileName;
            string left = Add("index", name + ".0123.tmp");
            var stay = new[]
            {
                Add("index", "other.0123.tmp"), Add("index", name + ".tmp.bak"), Add("index", "my-" + name + ".0123.tmp"), Add("index", "keep.txt"),
                Add("index", "more", name + ".0123.tmp"), Add(name + ".0123.tmp"),
            };
            string archive = Path.Combine(_root, "Metadata.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            using (var metadata = new StreamWriter(zip.CreateEntry("Metadata.xml").Open()))
                metadata.Write("<LaunchBox><Game><Name>Alpha</Name><DatabaseID>1</DatabaseID><Platform>Windows</Platform></Game></LaunchBox>");
            LaunchBoxMetadataIndex.BuildFromArchive(archive, Path.Combine(_root, "index"));
            AllThere(stay.Append(archive), "Building the LaunchBox index");
            Assert.False(File.Exists(left), "An unfinished index of an earlier build was left behind.");
        }

        // ── Whole folders ────────────────────────────────────────────────

        /// <summary>The files that delete a folder with everything in it, and what proves they take the right one.</summary>
        private static readonly Dictionary<string, string> WholeFolders = new(StringComparer.Ordinal)
        {
            ["Scarlett/Extensions/PackageFolders.cs"] = "the stores' folders: this file, ThemeStoreTests, PluginStoreTests",
            ["Scarlett/Extensions/ThemeStore.cs"] = "a version folder an install left: this file, ThemeStoreTests",
            ["Scarlett/Plugins/PluginStore.cs"] = "a version folder an install left: this file, PluginStoreTests",
            ["Scarlett/Services/ClipRecorder.cs"] = "one clip in the cache folder, its name kept to letters, digits and _",
            ["Scarlett/Services/Downloads/Uninstaller.cs"] = "a Steam game's own folder",
            ["Scarlett/Services/Downloads/SteamGameFolder.cs"] = "a Steam game's own folder: SteamGameFolderTests",
            ["Installer/Setup.cs"] = "the installer's own temporary folder, made by that run",
        };

        [Fact]
        public void AFolderIsDeletedWithEverythingInItOnlyWhereATestSaysWhatGoes()
        {
            var whole = new Regex(@"\bDelete\(\s*(true|recursive:\s*true|[^;]*,\s*(recursive:\s*)?true)\s*\)", RegexOptions.CultureInvariant);
            var found = ElevatedScripts.Sources().Where(f => whole.IsMatch(string.Join("\n", f.Lines))).ToList();
            Assert.Contains(found, f => f.Path == "Scarlett/Extensions/PackageFolders.cs"); // the search itself works
            var unknown = found.Where(f => !WholeFolders.ContainsKey(f.Path)).SelectMany(f => f.Lines.Where(l => whole.IsMatch(l)).DefaultIfEmpty("").Select(l => $"{f.Path}: {l}")).ToList();
            Assert.True(unknown.Count == 0, "A folder is deleted here with everything in it, and a wrong path would take a player's files:\n" + string.Join("\n", unknown)
                + "\nAdd a test that proves what it can delete (also for an empty name, \"..\" and an absolute path), then add the file to WholeFolders in AppDeletionTests.");
        }
    }
}
