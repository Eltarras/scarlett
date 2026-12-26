using System;
using System.Linq;
using Scarlett.Services.SaveBackups;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The settings Scarlett writes for Ludusavi, and its answers (taken from version 0.32.1).</summary>
    public sealed class LudusaviTests
    {
        [FactOnWindows]
        public void AListedGameIsFoundByItsRealFolder()
        {
            string config = LudusaviConfig.Write(SaveSource.Listed("Tom's Game", @"D:\Ga[m]es\RPG\Tom's {x} [GOG]\"));
            Assert.Equal("""
                manifest:
                  enable: true
                release:
                  check: false
                cloud:
                  synchronize: false
                roots:
                  - store: other
                    path: 'D:/Ga[[]m[]]es'
                customGames:
                  - name: 'Tom''s Game'
                    integration: extend
                    files: []
                    registry: []
                    installDir: ['RPG/Tom''s {x} [GOG]']

                """.ReplaceLineEndings("\n"), config);
        }

        [FactOnWindows]
        public void AFolderOnTheDriveItselfHasTheDriveAsRoot()
        {
            Assert.Equal(("C:/", "Game"), LudusaviConfig.Root(@"C:\Game"));
            Assert.Equal(("C:/", "Games/Game"), LudusaviConfig.Root(@"C:\Games\Game"));
            Assert.Null(LudusaviConfig.Root(@"C:\"));
        }

        [Fact]
        public void AFolderOfTheirOwnNeedsNoList()
        {
            string config = LudusaviConfig.Write(SaveSource.Own(@"C:\Users\x\Saves [1]", @"D:\Old"));
            Assert.Contains("  enable: false\n", config);
            Assert.Contains("roots: []\n", config);
            Assert.Contains("    integration: override\n    files: ['C:/Users/x/Saves [[]1[]]', 'D:/Old']\n", config);
        }

        [Fact]
        public void AGameWhoseFolderIsNotKnownStillHasItsEntry()
        {
            string config = LudusaviConfig.Write(SaveSource.Listed("Celeste", null));
            Assert.Contains("roots: []\ncustomGames: []\n", config);
        }

        [Fact]
        public void ANameCantAddSettings()
        {
            string config = LudusaviConfig.Write(SaveSource.Listed("x'\nbackup:\n  path: 'y", @"C:\a\b\c"));
            Assert.DoesNotContain("\nbackup:", config);
        }

        [Fact]
        public void ReadsAPreview()
        {
            var run = LudusaviOutput.ReadRun("""
                {"overall":{"totalGames":1},"games":{"G":{"decision":"Processed","change":"Different","files":{
                  "C:/s/a.sav":{"change":"Different","bytes":5},"C:/s/b.sav":{"change":"Removed","bytes":0},
                  "C:/s/c.sav":{"change":"Same","bytes":7,"ignored":true}},
                  "registry":{"HKEY_CURRENT_USER/Software/G":{"change":"Same"}}}}}
                """)!;
            Assert.True(run is { Known: true, Failed: false, Nothing: false, Same: false, Bytes: 5 });
            Assert.Equal(new[] { "C:/s/a.sav" }, run.Present.Select(f => f.Path));
            Assert.Single(run.Registry);
        }

        [Fact]
        public void ReadsWhatFailed()
        {
            var run = LudusaviOutput.ReadRun("""
                {"errors":{"someGamesFailed":true},"games":{"G":{"decision":"Processed","change":"Different","failed":true,"files":{
                  "C:/s/a.sav":{"failed":true,"error":{"message":"used by another process"},"change":"Different","bytes":5}},"registry":{}}}}
                """)!;
            Assert.True(run.Failed);
            Assert.True(run.Files[0].Failed);
        }

        [Fact]
        public void TellsAnUnknownNameFromNoSaves()
        {
            Assert.True(LudusaviOutput.ReadRun("""{"errors":{"unknownGames":["G"]},"games":{}}""") is { Known: false, Nothing: true });
            Assert.True(LudusaviOutput.ReadRun("""{"games":{}}""") is { Known: true, Nothing: true });
        }

        [Theory]
        [InlineData("")]
        [InlineData("Error: Unable to prepare backup target")]
        [InlineData("[]")]
        [InlineData("{}")]
        public void AnythingElseIsNoAnswer(string text)
        {
            Assert.Null(LudusaviOutput.ReadRun(text));
            Assert.Null(LudusaviOutput.ReadCopies(text));
            Assert.Null(LudusaviOutput.ReadFound(text));
        }

        [Fact]
        public void ReadsTheCopiesNewestFirst()
        {
            var copies = LudusaviOutput.ReadCopies("""
                {"games":{"A":{"backupPath":"C:/o/A","backups":[
                  {"name":"backup-1.zip","when":"2026-12-26T07:16:59.550971500Z","os":"windows","locked":false},
                  {"name":"backup-1-2.zip","when":"2026-12-26T07:16:59.834929Z","os":"windows","locked":false}]},
                 "Save folder":{"backupPath":"C:/o/S","backups":[{"name":"backup-0.zip","when":"2026-12-25T00:00:00Z"}]}}}
                """)!;
            Assert.Equal(new[] { ("A", "backup-1-2.zip"), ("A", "backup-1.zip"), ("Save folder", "backup-0.zip") }, copies.Select(c => (c.Title, c.Id)));
            Assert.Equal(new DateTimeOffset(2026, 12, 26, 7, 16, 59, TimeSpan.Zero).AddTicks(5509715), copies[1].When);
        }

        [Fact]
        public void OnlyOneFoundNameCounts()
        {
            Assert.Equal("A", LudusaviOutput.ReadFound("""{"games":{"A":{"score":1.0}}}"""));
            Assert.Null(LudusaviOutput.ReadFound("""{"games":{"A":{},"B":{}}}"""));
            Assert.Null(LudusaviOutput.ReadFound("""{"errors":{"unknownGames":["x"]},"games":{}}"""));
        }
    }
}
