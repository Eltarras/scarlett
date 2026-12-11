using Scarlett.Layout;
using Scarlett.Authoring;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// theme-check as the program runs it: the bundled themes check as Scarlett loads them, a theme's mistakes are
    /// reported by file and field in the validator's words, and packing holds the files theme.json names.
    /// </summary>
    public sealed class ThemeCheckTests
    {
        private static readonly FolderPackageFiles ScarlettDefault = new(LayoutCatalogTests.DefaultPackageFolder());

        private static IPackageFiles? Official(string id) => id == ThemeLoader.DefaultId ? ScarlettDefault : null;

        [Theory]
        [MemberData(nameof(ThemeSchemaTests.BundledThemes), MemberType = typeof(ThemeSchemaTests))]
        public void ABundledThemeChecksAsScarlettLoadsIt(string id)
        {
            string folder = Path.Combine(ThemeSchemaTests.RepoRoot(), "Scarlett", "Themes", id);
            var checkedByTool = ThemeCheck.Check(new FolderPackageFiles(folder), Official);
            var loadedByScarlett = ThemeLoader.LoadAndValidate(new FolderPackageFiles(folder), Official);

            Assert.Equal(loadedByScarlett.Problems.Select(ThemeCheck.Line), checkedByTool.Problems.Select(ThemeCheck.Line));
            Assert.False(checkedByTool.HasErrors, string.Join("\n", checkedByTool.Problems.Select(ThemeCheck.Line)));
            Assert.Equal(id, checkedByTool.Theme!.Id);
            if (id == ThemeLoader.DefaultId) Assert.Equal("Scarlett Default (scarlett.default 1.0.0): no problems.", ThemeCheck.Summary(checkedByTool));
        }

        private const string Manifest =
            """{ "schemaVersion": 1, "kind": "theme", "apiVersion": 1, "id": "example.midnight", "name": "Midnight", "version": "1.0.0", "theme": "theme.json" }""";

        [Fact]
        public void MistakesAreReportedByFileAndField()
        {
            using var folder = new TemporaryFolder(new Dictionary<string, string>
            {
                ["manifest.json"] = Manifest,
                ["theme.json"] = """
                    { "apiVersion": 1, "colors": { "acent": "#E0313B", "surface": "dark" },
                      "templates": { "game-card": "templates/card.json" }, "layouts": { "home": "layouts/home.json" } }
                    """,
                ["templates/card.json"] = """{ "name": "game-card", "root": { "type": "text", "field": "art.cover" } }""",
                ["layouts/home.json"] = """
                    { "surface": "home", "variants": { "default": { "type": "stack", "children": [
                      { "type": "stak" },
                      { "type": "text", "feed": "home.gmes" },
                      { "type": "text", "text": "Hi", "colour": "accent" } ] } } }
                    """,
            });

            var result = ThemeCheck.Check(new FolderPackageFiles(folder.Path), Official);
            var lines = result.Problems.Select(ThemeCheck.Line).ToList();

            Assert.True(result.HasErrors);
            AssertLine(lines, "theme.json: $.colors.acent: error: \"acent\" isn't a color token. Did you mean \"accent\"?");
            AssertLine(lines, "theme.json: $.colors.surface: error: A color token's value is \"#RRGGBB\" or \"#AARRGGBB\", not \"dark\".");
            AssertLine(lines, "templates/card.json: $.root.field: error: \"art.cover\" isn't text, so a text can't show it.");
            AssertLine(lines, "layouts/home.json: $.variants.default.children[0].type: error: \"stak\" isn't a node type. Did you mean \"stack\"?");
            AssertLine(lines, "layouts/home.json: $.variants.default.children[1].feed: error: \"home.gmes\" isn't a feed of home. Did you mean \"home.games\"?");
            AssertLine(lines, "layouts/home.json: $.variants.default.children[2].colour: warning: A \"text\" has no property \"colour\", so it is ignored.");
            Assert.Matches(@"^Midnight \(example\.midnight 1\.0\.0\): \d+ errors, \d+ warnings\.$", ThemeCheck.Summary(result));
        }

        /// <summary>Asserts a line starts as given: the rest is the validator's hint, which may name more.</summary>
        private static void AssertLine(List<string> lines, string start) =>
            Assert.True(lines.Any(l => l.StartsWith(start, StringComparison.Ordinal)), $"No line starts \"{start}\". The lines:\n{string.Join("\n", lines)}");

        [Fact]
        public void PackingHoldsTheNamedFilesAndTextFilesAndNothingElse()
        {
            using var folder = new TemporaryFolder(new Dictionary<string, string>
            {
                ["manifest.json"] = Manifest,
                ["theme.json"] = """{ "apiVersion": 1, "colors": { "accent": "#E0313B" }, "templates": { "game-card": "templates/card.json" } }""",
                ["templates/card.json"] = """{ "name": "game-card", "root": { "type": "text", "field": "title" } }""",
                ["templates/unused.json"] = """{ "name": "unused", "root": { "type": "spacer" } }""",
                ["README.md"] = "Midnight, a dark theme.",
                ["art/sketch.psd"] = "not a theme file",
                [".DS_Store"] = "",
            });
            var package = new FolderPackageFiles(folder.Path);
            var result = ThemeCheck.Check(package, Official);
            Assert.Empty(result.Problems.Select(ThemeCheck.Line));

            var contents = ThemeCheck.Contents(folder.Path, result.Theme!);
            Assert.Equal(new[] { "README.md", "manifest.json", "templates/card.json", "theme.json" }, contents.Files);
            Assert.Equal(new[] { "art/sketch.psd", "templates/unused.json" }, contents.LeftOut);

            string first = Path.Combine(folder.Path, "..", Guid.NewGuid().ToString("N") + ThemeCheck.Extension);
            string second = Path.Combine(folder.Path, "..", Guid.NewGuid().ToString("N") + ThemeCheck.Extension);
            try
            {
                Assert.Null(ThemeCheck.Pack(package, contents.Files, first));
                Assert.Null(ThemeCheck.Pack(package, contents.Files, second));
                using (var zip = ZipFile.OpenRead(first))
                {
                    Assert.Equal(contents.Files, zip.Entries.Select(e => e.FullName));
                    using var reader = new StreamReader(zip.GetEntry("theme.json")!.Open());
                    Assert.Contains("#E0313B", reader.ReadToEnd());
                }
                // The same files give the same archive, byte for byte.
                Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(second));
            }
            finally
            {
                File.Delete(first);
                File.Delete(second);
            }
        }

        /// <summary>A theme folder written to the temporary folder for one test and deleted after it.</summary>
        private sealed class TemporaryFolder : IDisposable
        {
            public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scarlett-theme-check-" + Guid.NewGuid().ToString("N"));

            public TemporaryFolder(Dictionary<string, string> files)
            {
                foreach (var (name, text) in files)
                {
                    string full = System.IO.Path.Combine(Path, name);
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
                    File.WriteAllText(full, text);
                }
            }

            public void Dispose() => Directory.Delete(Path, recursive: true);
        }
    }
}
