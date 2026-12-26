using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Services.SaveBackups;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>When a game's saves are backed up, and what a restore must have made sure of first.</summary>
    public sealed class SaveBackupRulesTests
    {
        private static readonly DateTimeOffset Noon = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

        private static SaveRun Run(params (string Path, string Change)[] files) =>
            new(true, false, files.Select(f => new SaveItem(f.Path, 1, f.Change, false)).ToList(), []);

        [Fact]
        public void OnlyGamesAddedByHand()
        {
            Assert.True(SaveBackupRules.Covers(new Game { Source = GameSource.Manual }));
            Assert.False(SaveBackupRules.Covers(new Game { Source = GameSource.Manual, IsApp = true }));
            foreach (var other in Enum.GetValues<GameSource>().Where(s => s != GameSource.Manual))
                Assert.False(SaveBackupRules.Covers(new Game { Source = other }));
        }

        [Fact]
        public void RestoringACopyMadeBeforeARestoreNeverPushesItOut()
        {
            Assert.Equal(5, SaveBackupRules.KeptBeforeRestoring(puttingOneBack: false));
            Assert.Equal(255, SaveBackupRules.KeptBeforeRestoring(puttingOneBack: true)); // as many as Ludusavi takes
        }

        [Fact]
        public void NeverWhileTheGameRunsIsSuspendedOrStarts()
        {
            static bool Due(bool played = true, bool running = false, bool suspended = false, bool starting = false, bool canTell = true, bool tried = false) =>
                SaveBackupRules.IsDue(played, running, suspended, starting, canTell, tried);
            Assert.True(Due());
            Assert.False(Due(played: false));
            Assert.False(Due(running: true));
            Assert.False(Due(suspended: true));
            Assert.False(Due(starting: true));
            Assert.False(Due(canTell: false)); // it could be running unseen
            Assert.False(Due(tried: true));    // no notice every half a minute
        }

        [Fact]
        public void TheListIsFetchedOnceADay()
        {
            Assert.True(SaveBackupRules.ListIsOld(null, null, Noon));
            Assert.True(SaveBackupRules.ListIsOld(null, Noon.AddMinutes(-1), Noon)); // none at all: nothing works without
            Assert.False(SaveBackupRules.ListIsOld(Noon.AddHours(-23), null, Noon));
            Assert.True(SaveBackupRules.ListIsOld(Noon.AddHours(-25), null, Noon));
            Assert.False(SaveBackupRules.ListIsOld(Noon.AddHours(-25), Noon.AddMinutes(-10), Noon));
            Assert.True(SaveBackupRules.ListIsOld(Noon.AddHours(-25), Noon.AddHours(-2), Noon));
            Assert.True(SaveBackupRules.ListIsOld(Noon.AddHours(5), null, Noon)); // the clock was set back
        }

        [Fact]
        public void SaysWhatThereIsToCopy()
        {
            DateTimeOffset? New(string _) => Noon.AddMinutes(1);
            Assert.Equal(SaveLook.Unknown, SaveBackupRules.Look(Run() with { Known = false }, null, New));
            Assert.Equal(SaveLook.Nothing, SaveBackupRules.Look(Run(), Noon, New));
            Assert.Equal(SaveLook.Nothing, SaveBackupRules.Look(Run(("a", "Removed")), Noon, New)); // all gone: the copies stay
            Assert.Equal(SaveLook.Changed, SaveBackupRules.Look(Run(("a", "New")), null, _ => Noon.AddYears(-1)));
            Assert.Equal(SaveLook.Same, SaveBackupRules.Look(Run(("a", "Same")), Noon, New));
            Assert.Equal(SaveLook.Changed, SaveBackupRules.Look(Run(("a", "Same"), ("b", "Different")), Noon, New));
        }

        [Fact]
        public void OlderSavesDontPushNewerCopiesOut()
        {
            var run = Run(("a", "Different"), ("b", "Same"));
            Assert.Equal(SaveLook.Older, SaveBackupRules.Look(run, Noon, _ => Noon.AddDays(-2)));
            Assert.Equal(SaveLook.Older, SaveBackupRules.Look(run, Noon, _ => null));
            // One file written since is a session played on from the older save.
            Assert.Equal(SaveLook.Changed, SaveBackupRules.Look(run, Noon, path => path == "a" ? Noon.AddMinutes(5) : Noon.AddDays(-2)));
            // Saves in the registry have no date to go by.
            var registry = new SaveRun(true, false, [], [new SaveItem("HKCU/x", 0, "Different", false)]);
            Assert.Equal(SaveLook.Changed, SaveBackupRules.Look(registry, Noon, _ => null));
        }

        [Fact]
        public void ARestoreWritesOverNothingThatIsNotKept()
        {
            var restore = Run(("C:/s/a.sav", "Different"), ("C:/s/b.sav", "New"));
            bool Exists(string path) => path == "C:/s/a.sav";
            Assert.Empty(SaveBackupRules.NotKept(restore, Run((@"c:\S\a.sav", "Same")), Exists));
            Assert.Equal(new[] { "C:/s/a.sav" }, SaveBackupRules.NotKept(restore, null, Exists));
            Assert.Equal(new[] { "C:/s/a.sav" }, SaveBackupRules.NotKept(restore, Run(("C:/s/other.sav", "New")), Exists));
            // Listed, but it couldn't be read; or the preview calls a file new that is there (it was held by a program).
            var failed = new SaveRun(true, true, [new SaveItem("C:/s/a.sav", 1, "Different", true)], []);
            Assert.Single(SaveBackupRules.NotKept(restore, failed, Exists));
            Assert.Equal(2, SaveBackupRules.NotKept(restore, null, _ => true).Count);
            Assert.Empty(SaveBackupRules.NotKept(restore, null, _ => false));
        }

        [Fact]
        public void ARestoreKeepsTheRegistryToo()
        {
            var restore = new SaveRun(true, false, [], [new SaveItem("HKCU/a", 0, "Different", false), new SaveItem("HKCU/b", 0, "New", false)]);
            Assert.Equal(new[] { "HKCU/a" }, SaveBackupRules.NotKept(restore, null, _ => false));
            var kept = new SaveRun(true, false, [], [new SaveItem("HKCU/a", 0, "New", false)]);
            Assert.Empty(SaveBackupRules.NotKept(restore, kept, _ => false));
        }

        [Theory]
        [InlineData("Celeste", "Celeste")]
        [InlineData("Nier: Automata?", "Nier_ Automata_")]
        [InlineData("Dots...", "Dots")]
        [InlineData("..", "Game")]
        [InlineData("con", "_con")]
        [InlineData("COM1.x", "_COM1.x")]
        [InlineData("Taken", "Taken (3)")]
        public void AGamesFolderIsAName(string game, string folder) =>
            Assert.Equal(folder, SaveBackupRules.FolderName(game, new[] { "taken", "Taken (2)" }));

        [Fact]
        public void TheNumberOfCopiesStaysInItsRange() =>
            Assert.Equal(new[] { 1, 1, 5, 20 }, new[] { -3, 0, 5, 300 }.Select(SaveBackupRules.Copies));

        [Fact]
        public void CopiesAndSavesAreApart()
        {
            Assert.True(SaveBackupRules.Apart(@"C:\Saves", @"C:\Saves of mine"));
            Assert.False(SaveBackupRules.Apart(@"C:\Saves", @"c:\saves\Backups"));
            Assert.False(SaveBackupRules.Apart(@"C:\Backups\x\", @"C:/Backups"));
            Assert.False(SaveBackupRules.Apart(@"C:\Same", @"C:\Same\"));
        }

        [Theory]
        [InlineData(@"C:\Users\someone\Scarlett Save Backups", @"C:\Users\someone\Scarlett Save Backups")]
        [InlineData(@"C:\Users\someone\OneDrive\Games\Scarlett Save Backups", @"…\Games\Scarlett Save Backups")]
        [InlineData(@"C:\Users\someone\A cloud folder with a long name\Scarlett Save Backups", @"…\Scarlett Save Backups")]
        public void ALongPathIsShortened(string path, string shown) => Assert.Equal(shown, SaveBackupRules.ShortPath(path));

        // ── What is kept ───────────────────────────────────────────────

        [Fact]
        public void EveryFolderUsedIsRememberedOnce()
        {
            var state = new SaveBackupState();
            foreach (var folder in new[] { @"C:\A", @"C:\A", @"D:\B", @"c:\a" }) state.Use(folder);
            Assert.Equal(new[] { @"D:\B", @"c:\a" }, state.Folders);
        }

        [Fact]
        public void AGameAddedAgainTakesUpItsCopies()
        {
            var state = new SaveBackupState();
            Assert.Equal("Celeste", state.For("manual:1", "Celeste", _ => true).Folder);
            Assert.Equal("Celeste (2)", state.For("manual:2", "Celeste", _ => true).Folder); // both are in the library
            Assert.Equal("Celeste", state.For("manual:3", "Celeste", key => key == "manual:3").Folder); // the others were removed
            Assert.Equal("Celeste", state.For("manual:1", "Renamed since", _ => true).Folder);
        }

        [Fact]
        public void ACopyOfAnEarlierFolderIsPutBackThere()
        {
            var game = new SaveBackupGame();
            Assert.Null(game.Source(@"C:\G"));
            game.Choose("Celeste", null);
            Assert.Equal("Celeste", game.Source(@"C:\G")!.Title);
            game.Choose(null, @"C:\One");
            game.Choose(null, @"C:\Two");
            Assert.Equal(new[] { @"C:\Two" }, game.Source(null)!.OwnFolders);
            game.Choose("Celeste", null);
            Assert.Null(game.OwnFolder);
            Assert.Equal(new[] { @"C:\One", @"C:\Two" }, game.SourceOf(SaveSource.OwnTitle, null).OwnFolders);
            Assert.Null(game.SourceOf("Celeste", null).OwnFolders);
        }

        [Fact]
        public void ACopyWithAMissingSaveIsNotOffered()
        {
            var game = new SaveBackupGame();
            game.Incomplete.Add(SaveBackupGame.CopyName("Celeste", "backup-1.zip"));
            Assert.False(game.IsWhole("Celeste", "backup-1.zip"));
            Assert.True(game.IsWhole("Celeste", "backup-2.zip"));
            Assert.True(game.IsWhole("Celeste 2", "backup-1.zip"));
        }

        // ── The game's folder ──────────────────────────────────────────

        private static string? Folder(string? program, string? runsAs = null, string? workingDir = null, string? installed = null, string[]? there = null) =>
            SaveGameFolder.Find(installed, program, runsAs, workingDir, f => f is @"C:\Users\x\Desktop" or @"C:\Program Files",
                GameFolderScan.IsGamePartName, f => there?.Contains(f) == true);

        [FactOnWindows]
        public void TheGamesFolderIsTheTopOne()
        {
            Assert.Equal(@"D:\Games\Celeste", Folder(@"D:\Games\Celeste\Celeste.exe"));
            Assert.Equal(@"D:\Games\W3", Folder(@"D:\Games\W3\bin\x64\witcher3.exe"));
            Assert.Equal(@"D:\Games\W3", Folder(@"D:\Games\W3\launcher.exe", @"D:\Games\W3\bin\x64\witcher3.exe"));
            Assert.Equal(@"D:\Games\W3", Folder(@"C:\Tools\Launcher\l.exe", @"D:\Games\W3\bin\w.exe"));
            Assert.Equal(@"D:\Store\G", Folder(@"D:\Games\W3\bin\w.exe", installed: @"D:\Store\G\"));
        }

        [FactOnWindows]
        public void AnUnrealGameIsAboveItsProject()
        {
            const string program = @"D:\Games\Hero\Project\Binaries\Win64\Hero-Win64-Shipping.exe";
            Assert.Equal(@"D:\Games\Hero", Folder(program, there: [@"D:\Games\Hero\Engine"]));
            Assert.Equal(@"D:\Games\Hero\Project", Folder(program));
        }

        [FactOnWindows]
        public void AFolderManyProgramsShareIsNoGames()
        {
            Assert.Null(Folder(@"C:\Users\x\Desktop\game.exe"));
            Assert.Null(Folder(@"C:\game.exe"));
            Assert.Null(Folder(null));
            Assert.Null(Folder("steam://rungameid/1"));
            Assert.Equal(@"C:\Program Files\bin", Folder(@"C:\Program Files\bin\x64\g.exe")); // never up into the shared one
            Assert.Equal(@"D:\Games\Old", Folder(null, workingDir: @"D:\Games\Old"));
        }
    }

    /// <summary>
    /// Scarlett's own code never writes a save, a copy or their folders: Windows would put a new folder it makes in AppData
    /// into the package's own data, where the game doesn't look and which goes with Scarlett. Ludusavi does all of it.
    /// </summary>
    public sealed class SaveBackupWritesTests
    {
        [Fact]
        public void OnlyLudusaviWritesSavesAndCopies()
        {
            string app = Path.Combine(Path.GetDirectoryName(Here())!, "..", "Scarlett");
            var files = Directory.GetFiles(Path.Combine(app, "Services", "SaveBackups"), "*.cs")
                .Append(Path.Combine(app, "Surfaces", "GameOptions", "GameOptionsPanels.Saves.cs"))
                .Append(Path.Combine(app, "Surfaces", "Settings", "Rows", "LibrarySettingsRows.Saves.cs")).ToList();
            Assert.True(files.Count > 6);
            var writes = new Regex(@"\b(Directory\.(CreateDirectory|Move|Delete)|File\.(Write\w*|Append\w*|Create\w*|Copy|Move|Replace|Delete|Open\w*)|FileMode\.(Create\w*|OpenOrCreate|Append|Truncate)|StreamWriter|ExtractTo\w+)\b[^;]*");
            var found = files.SelectMany(f => writes.Matches(File.ReadAllText(f)).Select(m => $"{Path.GetFileName(f)}: {Regex.Replace(m.Value, @"\s+", " ")}")).ToList();
            // All of these are in Scarlett's own data folder: the program, and its settings.
            var allowed = new[] { "Ludusavi.cs: Directory.CreateDirectory(ToolsDir)", "Ludusavi.cs: Directory.CreateDirectory(ConfigDir)",
                "Ludusavi.cs: File.WriteAllTextAsync(Path.Combine(ConfigDir,", "Ludusavi.cs: ExtractToFile(Exe +", "Ludusavi.cs: File.Move(Exe +" };
            Assert.Equal(new List<string>(), found.Where(f => !allowed.Any(a => f.StartsWith(a, StringComparison.Ordinal))).ToList());

            static string Here([CallerFilePath] string path = "") => path;
        }
    }
}
