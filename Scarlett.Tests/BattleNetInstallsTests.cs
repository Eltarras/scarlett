using Scarlett.Models;
using Scarlett.Services.FrameLimiter;
using Scarlett.Services.Library;
using Scarlett.Services.MouseControls;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class BattleNetInstallsTests
    {
        private static readonly string[] None = Array.Empty<string>();

        /// <summary>A record as Battle.net's Agent writes it.</summary>
        private static byte[] Record(string uid, string kind, string? folder, string? part = null, bool? playable = true)
        {
            var record = new ProtoWriter().Text(1, uid).Text(2, kind);
            if (folder != null) record.Bytes(3, new ProtoWriter().Text(1, folder).Text(2, "eu").Text(13, part ?? "").ToArray());
            if (playable is bool ready)
                record.Bytes(4, new ProtoWriter().Bytes(1, new ProtoWriter().Flag(1, true).Number(2, ready ? 1UL : 0, always: true).Flag(3, ready).ToArray())
                    .Bytes(4, new ProtoWriter().Fixed64(2, (ulong)BitConverter.DoubleToInt64Bits(0.5)).ToArray()).ToArray());
            return record.ToArray();
        }

        private static byte[] File(params byte[][] records)
        {
            var file = new ProtoWriter();
            foreach (var record in records) file.Bytes(1, record);
            return file.Bytes(6, new ProtoWriter().Text(1, "something else").ToArray()).ToArray();
        }

        private static List<BattleNetInstalls.Install> Resolve(byte[] file, IReadOnlyCollection<string>? known = null, Func<string, bool>? exists = null, List<string>? left = null) =>
            BattleNetInstalls.Resolve(BattleNetInstalls.Read(file), exists ?? (_ => true), known ?? None, (id, why) => left?.Add($"{id}: {why}"));

        // ── The records ─────────────────────────────────────────────────────

        [Fact]
        public void ReadsTheGamesAndLeavesBattleNetsOwnPartsOut()
        {
            var left = new List<string>();
            var games = Resolve(File(
                Record("agent", "agent", "C:/ProgramData/Battle.net/Agent"),
                Record("battle.net", "bna", "C:/Program Files (x86)/Battle.net"),
                Record("fenris", "fenris", "C:/Program Files (x86)/Diablo IV"),
                Record("hs_beta", "hs_beta", "D:/Games/Hearthstone/")), left: left);

            Assert.Equal(new BattleNetInstalls.Install[]
            {
                new("Fen", "Diablo IV", @"C:\Program Files (x86)\Diablo IV"), new("WTCG", "Hearthstone", @"D:\Games\Hearthstone"),
            }, games);
            Assert.Empty(left);
        }

        [Fact]
        public void TheVersionsInOneFolderAreToldApartByTheirPart()
        {
            const string folder = "C:/Program Files (x86)/World of Warcraft";
            var games = Resolve(File(Record("wow", "wow", folder, "_retail_"), Record("wow_classic_era", "wow_classic_era", folder, "_classic_era_"),
                Record("wow_classic", "wow_classic", folder, "_classic_"), Record("wowf", "wowf", folder, "_forever_")));

            Assert.Equal(new[] { "WoW", "WoWC", "WoWF" }, games.Select(game => game.Code)); // the Classic versions start by one code
            Assert.Equal(new[] { "_retail_", "_classic_era_", "_forever_" }, games.Select(game => LauncherGames.FolderName(game.Folder)));
        }

        [Fact]
        public void AGameWithoutAKnownCodeIsLeftOutWithALine()
        {
            var left = new List<string>();
            Assert.Empty(Resolve(File(Record("newgame", "newgame", "C:/Games/New")), left: left));
            Assert.Equal("newgame: how to start it isn't known", Assert.Single(left));
        }

        [Fact]
        public void OneStillDownloadingIsLeftOutAndOneBeingUpdatedStays()
        {
            var file = File(Record("fenris", "fenris", "C:/Games/Diablo IV", playable: false));
            Assert.Empty(Resolve(file));
            Assert.Equal("Fen", Assert.Single(Resolve(file, known: new[] { "Fen" })).Code);
        }

        [Fact]
        public void OneWithoutAStateIsTakenAsInstalled() =>
            Assert.Equal("S2", Assert.Single(Resolve(File(Record("s2", "s2", "C:/Games/StarCraft II", playable: null)))).Code);

        [Fact]
        public void WithoutAFolderOrWithOneThatIsGoneItIsLeftOut()
        {
            var left = new List<string>();
            Assert.Empty(Resolve(File(Record("s2", "s2", null), Record("fenris", "fenris", "C:/Gone")), exists: _ => false, left: left));
            Assert.Equal(new[] { "s2: no folder", "fenris: its folder is gone" }, left);
        }

        [Fact]
        public void ABrokenRecordDoesntTakeTheOthersWithIt()
        {
            var games = Resolve(File(Record("s2", "s2", "C:/Games/StarCraft II"), new byte[] { 0x0A, 0x50, 0x01 }, Record("fenris", "fenris", "C:/Games/Diablo IV")));
            Assert.Equal(new[] { "S2", "Fen" }, games.Select(game => game.Code));
        }

        [Fact]
        public void AFileCutShortIsAnExceptionSoTheGamesKnownStay()
        {
            var file = File(Record("fenris", "fenris", "C:/Games/Diablo IV"));
            Assert.Throws<InvalidDataException>(() => BattleNetInstalls.Read(file[..^5]));
            Assert.Throws<InvalidDataException>(() => BattleNetInstalls.Read("<html>"u8.ToArray()));
        }

        [Fact]
        public void WithoutTheFileWindowsInstalledAppsSayWhatIsThere()
        {
            var products = BattleNetInstalls.FromWindows(Apps);
            var games = BattleNetInstalls.Resolve(products, _ => true, None, (_, _) => { });
            Assert.Equal(new[] { "Fen", "WoW" }, games.Select(game => game.Code));
        }

        private const string BlizzardUninstaller = @"""C:\ProgramData\Battle.net\Agent\Blizzard Uninstaller.exe""";
        private static readonly WindowsApp[] Apps =
        {
            new("Diablo IV", "Diablo IV", @"C:\Program Files (x86)\Diablo IV", BlizzardUninstaller + " --lang=enUS --uid=fenris --displayname=\"Diablo IV\""),
            new("World of Warcraft", "World of Warcraft", @"C:\Program Files (x86)\World of Warcraft", BlizzardUninstaller + " --lang=enUS --uid=wow --displayname=\"World of Warcraft\""),
            new("World of Warcraft Forever Beta", "World of Warcraft Forever Beta", @"C:\X", BlizzardUninstaller + " --uid=wowf_beta"),
            new("Battle.net", "Battle.net", @"C:\Program Files (x86)\Battle.net", BlizzardUninstaller + " --lang=enUS --uid=battle.net --displayname=\"Battle.net\""),
            new("Other", "Other", @"C:\Other", @"C:\Other\uninstall.exe --uid=fenris"),
        };

        // ── The codes ───────────────────────────────────────────────────────

        [Fact]
        public void EveryCodeIsThereOnceAndFitsACommand()
        {
            Assert.Equal(BattleNetInstalls.Titles.Count, BattleNetInstalls.Titles.Select(title => title.Code.ToLowerInvariant()).Distinct().Count());
            Assert.Equal(BattleNetInstalls.Titles.Count, BattleNetInstalls.Titles.Select(title => title.Name).Distinct().Count());
            Assert.All(BattleNetInstalls.Titles, title => Assert.All(title.Code, c => Assert.True(char.IsAsciiLetterOrDigit(c))));
            var products = BattleNetInstalls.Titles.SelectMany(title => title.Products.Append(title.Code.ToLowerInvariant())).ToList();
            Assert.Equal(products.Count, products.Distinct().Count());
        }

        [Theory]
        [InlineData("wow", "WoW")]
        [InlineData("WOW", "WoW")]
        [InlineData("prometheus", "Pro")]
        [InlineData("diablo3", "D3")]
        [InlineData("wow_ptr", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void FindsTheCodeOfAnInstall(string? product, string? code) => Assert.Equal(code, BattleNetInstalls.TitleOf(product)?.Code);

        // ── Starting ────────────────────────────────────────────────────────

        [Fact]
        public void StartsThroughBattleNet() => Assert.Equal("--exec=\"launch WoWF\"", BattleNetInstalls.Arguments("WoWF"));

        private static bool Starts(string code, string? program, string arguments, string? link = null) => BattleNetInstalls.Starts(code,
            new OwnTitle("manual:a", program == null ? None : new[] { program }, link == null ? None : new[] { link }, arguments));

        [Fact]
        public void KnowsAGameAddedByHandByWhatBattleNetIsStartedWith()
        {
            const string client = @"C:\Program Files (x86)\Battle.net\Battle.net.exe";
            Assert.True(Starts("WoWF", client, "--exec=\"launch WoWF\""));
            Assert.True(Starts("WoWF", client, "\"--exec=launch wowf\""));
            Assert.True(Starts("WoWF", client, "--foo " + BattleNetInstalls.Arguments("WoWF")));
            Assert.False(Starts("WoW", client, "--exec=\"launch WoWF\""));
            Assert.False(Starts("WoWF", client, ""));
            Assert.False(Starts("WoWF", @"C:\Games\other.exe", "--exec=\"launch WoWF\""));
            Assert.True(Starts("Fen", null, "", "battlenet://Fen"));
            Assert.False(Starts("Fen", null, "", "battlenet://"));
        }

        [Fact]
        public void TheProgramAboveASharedFolderIsTheGameOnlyWhereItIsTheOnlyOne()
        {
            static Game Warcraft(string code, string part) => new()
                { Key = "battlenet:" + code, Source = GameSource.BattleNet, SourceId = code, InstallDir = @"C:\Games\World of Warcraft\" + part };
            var retail = Warcraft("WoW", "_retail_");
            var classic = Warcraft("WoWC", "_classic_");
            var own = new[] { new OwnTitle("manual:a", new[] { @"C:\Games\World of Warcraft\World of Warcraft Launcher.exe" }, None, "") };

            Assert.Same(retail, LauncherGames.AddedByHand(new[] { retail }, own)["manual:a"]);
            Assert.Empty(LauncherGames.AddedByHand(new[] { retail, classic }, own));
            own = new[] { new OwnTitle("manual:a", new[] { @"C:\Games\World of Warcraft\_classic_\WowClassic.exe" }, None, "") };
            Assert.Same(classic, LauncherGames.AddedByHand(new[] { retail, classic }, own)["manual:a"]);
        }

        [Fact]
        public void DifferentGamesInOneFolderAllStay()
        {
            var games = new[] { "AUKS", "PNTA" }.Select(code => new Game { Key = "battlenet:" + code, Source = GameSource.BattleNet, SourceId = code, InstallDir = @"C:\Games\Call of Duty" }).ToArray();
            Assert.Equal(games, LauncherGames.WithoutDoubles(games));
        }

        // ── Waiting for Battle.net ──────────────────────────────────────────

        [Fact]
        public void TheGameIsAskedForOnceTheMainWindowHasSettled()
        {
            var start = new BattleNetStart();
            Assert.Equal(BattleNetStep.Wait, start.Look(TimeSpan.FromSeconds(1), 0));
            Assert.Equal(BattleNetStep.Wait, start.Look(TimeSpan.FromSeconds(4), 380));   // signing in
            Assert.Equal(BattleNetStep.Wait, start.Look(TimeSpan.FromSeconds(10), 1200));
            Assert.Equal(BattleNetStep.Wait, start.Look(TimeSpan.FromSeconds(14), 1200));
            Assert.Equal(BattleNetStep.Send, start.Look(TimeSpan.FromSeconds(15), 1200));
        }

        [Fact]
        public void AMainWindowThatClosesAgainStartsTheWaitOver()
        {
            var start = new BattleNetStart();
            start.Look(TimeSpan.FromSeconds(10), 1200);
            start.Look(TimeSpan.FromSeconds(12), 0); // it updated itself and starts again
            Assert.Equal(BattleNetStep.Wait, start.Look(TimeSpan.FromSeconds(16), 1200));
            Assert.Equal(BattleNetStep.Send, start.Look(TimeSpan.FromSeconds(21), 1200));
        }

        [Fact]
        public void WithoutAMainWindowItIsAskedForOnceAndAgainWhenOneComes()
        {
            var start = new BattleNetStart();
            Assert.Equal(BattleNetStep.Wait, start.Look(TimeSpan.FromSeconds(89), 380));
            Assert.Equal(BattleNetStep.SendAndWait, start.Look(TimeSpan.FromSeconds(90), 380));
            Assert.Equal(BattleNetStep.Wait, start.Look(TimeSpan.FromSeconds(91), 380));
            start.Look(TimeSpan.FromSeconds(200), 1200); // the player signed in
            Assert.Equal(BattleNetStep.Send, start.Look(TimeSpan.FromSeconds(205), 1200));
        }

        // ── Uninstalling ────────────────────────────────────────────────────

        [Fact]
        public void OpensBlizzardsOwnUninstaller()
        {
            Assert.Equal((@"C:\ProgramData\Battle.net\Agent\Blizzard Uninstaller.exe", (string?)"--lang=enUS --uid=fenris --displayname=\"Diablo IV\""),
                BattleNetInstalls.Uninstaller(Apps, "Fen", @"C:\Program Files (x86)\Diablo IV"));
            Assert.Null(BattleNetInstalls.Uninstaller(Apps, "S2", @"C:\Games\StarCraft II"));
        }

        [Fact]
        public void OfSeveralEntriesTheOneOfTheGamesFolderCounts()
        {
            WindowsApp Classic(string uid, string folder) => new(uid, uid, folder, BlizzardUninstaller + " --uid=" + uid);
            var apps = new[] { Classic("wow_classic", @"C:\A"), Classic("wow_classic_era", @"D:\World of Warcraft") };
            Assert.Equal("--uid=wow_classic_era", BattleNetInstalls.Uninstaller(apps, "WoWC", @"D:\World of Warcraft\_classic_era_")!.Value.Arguments);
        }

        // ── What stays off ──────────────────────────────────────────────────

        [Fact]
        public void NothingIsLoadedIntoItsGamesAndMouseControlsStayOff()
        {
            var facts = new AntiCheatFacts { Source = GameSource.BattleNet, SourceId = "WTCG", Folder = @"C:\Games\Hearthstone", Files = new FolderScan(FolderOutcome.Clean) };
            var verdict = AntiCheatCheck.Decide(facts);

            Assert.True(verdict.Refuse);
            Assert.Equal(AntiCheatFact.BattleNet, verdict.Fact);
            Assert.Equal(MouseControlsAllowed.AntiCheat, GameControlsRules.ForMouse(facts, vac: false));
            Assert.False(AntiCheatCheck.Decide(facts with { Source = GameSource.Ubisoft }).Refuse);
            Assert.False(AntiCheatCheck.Decide(facts with { Source = GameSource.Ea }).Refuse);
        }

        [Fact]
        public void TheFrameLimiterSaysItCantRatherThanAntiCheat() =>
            Assert.Equal(LimiterReason.BattleNet, LimiterDecision.Decide(new LimiterFacts
            {
                SwitchOn = true, GameInFront = true, Pid = 10, Limit = 60, LibraryInBuild = true,
                AntiCheat = new AntiCheatVerdict(true, "Battle.net", AntiCheatFact.BattleNet),
            }).Reason);
    }
}
