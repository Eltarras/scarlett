using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class SteamAchievementDataTests
    {
        private static Dictionary<string, object> Node(params (string Key, object Value)[] items)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in items) d[k] = v;
            return d;
        }

        [Theory]
        [InlineData("8a3f.jpg", "https://cdn.akamai.steamstatic.com/steamcommunity/public/images/apps/440/8a3f.jpg")]
        [InlineData("8a3f", "https://cdn.akamai.steamstatic.com/steamcommunity/public/images/apps/440/8a3f.jpg")]
        [InlineData("icons/a.png", "https://cdn.akamai.steamstatic.com/steamcommunity/public/images/apps/440/icons/a.png")]
        [InlineData("https://example.com/x.jpg", "https://example.com/x.jpg")]
        public void IconFilesBecomeCommunityImageLinks(string file, string url) => Assert.Equal(url, SteamAchievementData.IconUrl("440", file));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void NoIconFileNoLink(string? file) => Assert.Null(SteamAchievementData.IconUrl("440", file));

        [Theory]
        [InlineData("0", "76561197960265728")]
        [InlineData("22202", "76561197960287930")]
        [InlineData("4294967295", "76561202255233023")]
        public void AccountNumbersBecomeSteamIds(string account, string id) => Assert.Equal(id, SteamAchievementData.SteamId64(account));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("-1")]
        [InlineData("abc")]
        [InlineData("4294967296")]
        public void NotAnAccountNumberNoSteamId(string? account) => Assert.Null(SteamAchievementData.SteamId64(account));

        [Fact]
        public void ReadsIdsIconsUnlocksAndOnlyRealProgress()
        {
            var win = Node(("name", "ACH_WIN"), ("display", Node(("name", Node(("english", "Win"))), ("desc", "Win a game"), ("icon", "aa.jpg"), ("icon_gray", "bb"))));
            var secret = Node(("name", "ACH_SECRET"), ("display", Node(("name", "Secret"), ("hidden", 1))));
            var killsValue = Node(("operation", "statvalue"), ("operand1", "STAT_KILLS"));
            var kills = Node(("name", "ACH_KILLS"), ("display", Node(("name", "Hunter"))), ("progress", Node(("min_val", "0"), ("max_val", "50"), ("value", killsValue))));
            var missingValue = Node(("operation", "statvalue"), ("operand1", "STAT_UNKNOWN"));
            var missing = Node(("name", "ACH_MISSING"), ("display", Node(("name", "Missing"))), ("progress", Node(("max_val", 10), ("value", missingValue))));
            var bits = Node(("0", win), ("1", secret), ("2", kills), ("3", missing));
            var stats = Node(("1", Node(("type", 4), ("bits", bits))), ("2", Node(("type", 1), ("name", "STAT_KILLS"))));
            var times = Node(("0", 1_700_000_000));
            var user = Node(("1", Node(("data", 0b0001), ("AchievementTimes", times))), ("2", Node(("data", 12))));

            var list = SteamAchievementData.FromStats("440", stats, user);

            Assert.Equal(new[] { "ACH_WIN", "ACH_SECRET", "ACH_KILLS", "ACH_MISSING" }, list.Select(a => a.Id));
            var won = list[0];
            Assert.True(won.Unlocked);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), won.UnlockedAt);
            Assert.Equal("https://cdn.akamai.steamstatic.com/steamcommunity/public/images/apps/440/aa.jpg", won.IconUrl);
            Assert.Equal("https://cdn.akamai.steamstatic.com/steamcommunity/public/images/apps/440/bb.jpg", won.LockedIconUrl);
            Assert.True(list[1].Hidden);
            Assert.False(list[1].Unlocked);
            Assert.Equal(12, list[2].Current);
            Assert.Equal(50, list[2].Target);
            Assert.True(list[2].ShowsProgress);
            // The stat it names isn't in the schema: no progress rather than a made-up one.
            Assert.Null(list[3].Current);
            Assert.Null(list[3].Target);
        }

        [Fact]
        public void NoUserCacheNoProgress()
        {
            var progress = Node(("max_val", "5"), ("value", Node(("operand1", "S"))));
            var bits = Node(("0", Node(("name", "A"), ("progress", progress))));
            var stats = Node(("1", Node(("bits", bits))), ("2", Node(("name", "S"))));
            var a = Assert.Single(SteamAchievementData.FromStats("1", stats, null));
            Assert.Null(a.Current);
            Assert.False(a.Unlocked);
        }

        [Fact]
        public void ReadsTheWebApisUnlocks()
        {
            var json = """{"playerstats":{"steamID":"1","gameName":"G","achievements":[{"apiname":"A","achieved":1,"unlocktime":1700000000},{"apiname":"B","achieved":0,"unlocktime":0},{"apiname":"C","achieved":1,"unlocktime":0}],"success":true}}""";
            var unlocked = SteamAchievementData.ParsePlayerAchievements(json)!;
            Assert.Equal(new[] { "A", "C" }, unlocked.Keys.OrderBy(k => k));
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), unlocked["A"]);
            Assert.Null(unlocked["C"]);
        }

        [Theory]
        [InlineData("""{"playerstats":{"error":"Profile is not public","success":false}}""")]
        [InlineData("""{"other":1}""")]
        [InlineData("not json")]
        public void AnUnusableWebApiAnswerIsNull(string json) => Assert.Null(SteamAchievementData.ParsePlayerAchievements(json));
    }

    public sealed class EpicAchievementDataTests
    {
        [Fact]
        public void DefinitionsWithIconsAreRead()
        {
            var json = """
                {"data":{"Achievement":{"productAchievementsRecordBySandbox":{"achievements":[
                  {"achievement":{"name":"a1","hidden":false,"unlockedDisplayName":"First","unlockedDescription":"Do it","unlockedIconLink":"https://cdn.example/a1.png","lockedIconLink":"https://cdn.example/a1-locked.png"}},
                  {"achievement":{"name":"a2","hidden":true,"unlockedDisplayName":"","unlockedDescription":null,"unlockedIconLink":"not a link"}}
                ]}}}}
                """;
            var (ok, list) = EpicAchievementData.ParseDefinitions(json);
            Assert.True(ok);
            Assert.Equal(2, list.Count);
            Assert.Equal(new EpicDefinition("a1", "First", "Do it", false, "https://cdn.example/a1.png", "https://cdn.example/a1-locked.png"), list[0]);
            // No name: the id stands in. A value that isn't a web link is no icon.
            Assert.Equal(new EpicDefinition("a2", "a2", "", true, null, null), list[1]);
        }

        [Fact]
        public void GraphQlErrorsMeanAskAgainWithoutIcons()
        {
            var json = """{"errors":[{"message":"Cannot query field \"unlockedIconLink\" on type \"Achievement\"."}],"data":null}""";
            Assert.False(EpicAchievementData.ParseDefinitions(json).Ok);
        }

        [Theory]
        [InlineData("""{"data":{"Achievement":null}}""")]
        [InlineData("""[]""")]
        [InlineData("<html>")]
        public void AnAnswerOfTheWrongShapeMeansAskAgain(string json) => Assert.False(EpicAchievementData.ParseDefinitions(json).Ok);

        [Fact]
        public void AGameWithoutAchievementsIsAnEmptyList()
        {
            var (ok, list) = EpicAchievementData.ParseDefinitions("""{"data":{"Achievement":{"productAchievementsRecordBySandbox":{"achievements":null}}}}""");
            Assert.True(ok);
            Assert.Empty(list);
        }

        [Fact]
        public void PlayerUnlocksCombineWithDefinitions()
        {
            var json = """
                {"data":{"PlayerAchievement":{"playerAchievementGameRecordsBySandbox":{"records":[{"playerAchievements":[
                  {"playerAchievement":{"achievementName":"a1","unlocked":true,"unlockDate":"2026-12-01T10:00:00.000Z"}},
                  {"playerAchievement":{"achievementName":"a2","unlocked":false,"unlockDate":null}}
                ]}]}}}}
                """;
            var mine = EpicAchievementData.ParsePlayer(json)!;
            Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), Assert.Single(mine).Value);
            var list = EpicAchievementData.Combine(
                new[] { new EpicDefinition("a1", "First", "", false, "https://x/1.png", null), new EpicDefinition("a2", "Second", "", true, null, null) }, mine);
            Assert.True(list[0].Unlocked);
            Assert.Equal("https://x/1.png", list[0].IconUrl);
            Assert.False(list[1].Unlocked);
        }

        [Fact]
        public void PlayerErrorsAreNull() => Assert.Null(EpicAchievementData.ParsePlayer("""{"errors":[{"message":"no"}]}"""));
    }

    public sealed class AchievementLedgerTests
    {
        private static readonly DateTimeOffset Now = new(2026, 12, 7, 20, 0, 0, TimeSpan.Zero);

        private static Achievement A(string id, bool unlocked, DateTimeOffset? at = null, bool hidden = false, string? name = null) =>
            new(id, name ?? id.ToUpperInvariant(), "desc " + id, unlocked, at, hidden, "https://x/" + id + ".png");

        [Fact]
        public void RecordsOnlyUnlocksAndNeverTwice()
        {
            var data = new AchievementLedgerData();
            var first = new[] { A("a", true, Now.AddDays(-3)), A("b", false) };
            var added = AchievementLedger.Merge(data, "steam:1", "steam:440", "Game", first, AchievementLedger.Import, Now, out bool changed);
            Assert.True(changed);
            var record = Assert.Single(added);
            Assert.Equal("a", record.Id);
            Assert.Equal("Game", record.GameName);
            Assert.Equal("steam:440", record.GameKey);
            Assert.Equal(Now.AddDays(-3), record.UnlockedAt);
            Assert.Equal(Now, record.FirstSeenAt);
            Assert.Equal(AchievementLedger.Import, record.Source);
            Assert.Equal(2, data.Accounts["steam:1"].Games["steam:440"].Total);

            // Seen again, live this time and with different details: the first record stays as it was.
            var again = new[] { A("a", true, Now, name: "Renamed") };
            Assert.Empty(AchievementLedger.Merge(data, "steam:1", "steam:440", "Game", again, AchievementLedger.Live, Now.AddHours(1), out changed));
            Assert.False(changed);
            var kept = data.Accounts["steam:1"].Games["steam:440"].Unlocks["a"];
            Assert.Same(record, kept);
            Assert.Equal("A", kept.Name);
            Assert.Equal(AchievementLedger.Import, kept.Source);
            Assert.Equal(Now, kept.FirstSeenAt);
            // A live unlock alone doesn't change the count.
            Assert.Equal(2, data.Accounts["steam:1"].Games["steam:440"].Total);
        }

        [Fact]
        public void AHiddenAchievementStillLockedIsNeverWrittenDown()
        {
            var data = new AchievementLedgerData();
            var list = new[] { A("open", true), A("secret", false, hidden: true, name: "The Real Secret Name") };
            AchievementLedger.Merge(data, "epic:x", "epic:Game", "Game", list, AchievementLedger.Import, Now, out _);
            Assert.DoesNotContain("secret", data.Accounts["epic:x"].Games["epic:Game"].Unlocks.Keys);
            var json = JsonSerializer.Serialize(data);
            Assert.DoesNotContain("The Real Secret Name", json);

            // Once unlocked it is revealed, and recorded with its name.
            var added = AchievementLedger.Merge(data, "epic:x", "epic:Game", "Game", new[] { A("secret", true, hidden: true, name: "The Real Secret Name") },
                AchievementLedger.Live, Now, out _);
            Assert.Equal("The Real Secret Name", Assert.Single(added).Name);
        }

        [Fact]
        public void AGameWithNothingUnlockedIsntWrittenDown()
        {
            var data = new AchievementLedgerData();
            AchievementLedger.Merge(data, "steam:1", "steam:2", "Game", new[] { A("a", false) }, AchievementLedger.Import, Now, out bool changed);
            Assert.False(changed);
            Assert.Empty(data.Accounts);
        }

        [Fact]
        public void AccountsAreKeptApart()
        {
            var data = new AchievementLedgerData();
            AchievementLedger.Merge(data, "steam:1", "steam:440", "Game", new[] { A("a", true) }, AchievementLedger.Import, Now, out _);
            Assert.Single(AchievementLedger.Merge(data, "steam:2", "steam:440", "Game", new[] { A("a", true) }, AchievementLedger.Import, Now, out _));
            Assert.Single(AchievementLedger.Recent(data, new[] { "steam:1" }, 10));
            Assert.Equal(2, AchievementLedger.Recent(data, Array.Empty<string>(), 10).Count);
        }

        [Fact]
        public void RecentIsNewestFirstAndGamesByLatestUnlock()
        {
            var data = new AchievementLedgerData();
            AchievementLedger.Merge(data, "s", "steam:1", "Old", new[] { A("a", true, Now.AddDays(-10)), A("b", false) }, AchievementLedger.Import, Now, out _);
            AchievementLedger.Merge(data, "s", "steam:2", "New", new[] { A("c", true, Now.AddDays(-1)), A("d", true, null) }, AchievementLedger.Import, Now.AddMinutes(-5), out _);
            var recent = AchievementLedger.Recent(data, new[] { "s" }, 10);
            // d has no store time: when it was first seen counts.
            Assert.Equal(new[] { "d", "c", "a" }, recent.Select(u => u.Id));
            var games = AchievementLedger.Games(data, new[] { "s" });
            Assert.Equal(new[] { "steam:2", "steam:1" }, games.Select(g => g.GameKey));
            Assert.Equal((1, 2), (games[1].Unlocked, games[1].Total));
        }
    }

    public sealed class LiveUnlockTests
    {
        private static readonly DateTimeOffset Start = new(2026, 12, 7, 20, 0, 0, TimeSpan.Zero);

        private static Achievement A(string id, bool unlocked, DateTimeOffset? at = null) => new(id, id, "", unlocked, at, false);

        [Fact]
        public void OnlyWhatIsNewSinceTheSnapshotCounts()
        {
            var known = new HashSet<string> { "a" };
            var now = new[] { A("a", true, Start.AddHours(-5)), A("b", true, Start.AddMinutes(10)), A("c", false), A("d", true) };
            Assert.Equal(new[] { "b", "d" }, LiveUnlocks.New(known, now, Start).Select(a => a.Id));
        }

        [Fact]
        public void AnOldUnlockThatOnlyNowAppearsIsntLive()
        {
            // A first play: Steam only fills in its cache during the session, with unlocks from long ago.
            var now = new[] { A("old", true, Start.AddDays(-30)), A("justBefore", true, Start.AddMinutes(-1)), A("fresh", true, Start.AddSeconds(30)) };
            Assert.Equal(new[] { "justBefore", "fresh" }, LiveUnlocks.New(new HashSet<string>(), now, Start).Select(a => a.Id));
        }

        [Fact]
        public void WebApiUnlocksAreAddedToTheDefinitions()
        {
            var definitions = new[] { A("a", true, Start.AddDays(-1)), A("b", false), A("c", false) };
            var unlocked = new Dictionary<string, DateTimeOffset?> { ["a"] = Start, ["b"] = Start.AddMinutes(3) };
            var list = LiveUnlocks.WithUnlocks(definitions, unlocked);
            Assert.Equal(Start.AddDays(-1), list[0].UnlockedAt); // already unlocked: its own time stays
            Assert.True(list[1].Unlocked);
            Assert.Equal(Start.AddMinutes(3), list[1].UnlockedAt);
            Assert.False(list[2].Unlocked);
            Assert.Equal(new[] { "b" }, LiveUnlocks.New(new HashSet<string> { "a" }, list, Start).Select(a => a.Id));
        }
    }

    public sealed class AchievementPopupRuleTests
    {
        [Theory]
        [InlineData("off", "off")]
        [InlineData("auto", "auto")]
        [InlineData("always", "always")]
        [InlineData(null, "auto")]
        [InlineData("", "auto")]
        [InlineData("sometimes", "auto")]
        public void AnUnknownSavedChoiceIsTheDefault(string? saved, string mode) => Assert.Equal(mode, AchievementPopupRule.ModeFor(saved));

        [Theory]
        [InlineData(GameSource.Steam, false, false, true)]
        [InlineData(GameSource.Epic, false, true, false)]
        [InlineData(GameSource.Epic, false, false, true)]
        [InlineData(GameSource.Manual, true, false, true)]
        [InlineData(GameSource.Manual, false, false, false)]
        public void WhichStoresShowTheirOwn(GameSource source, bool steamShortcut, bool viaLegendary, bool own) =>
            Assert.Equal(own, AchievementPopupRule.StoreShowsOwn(source, steamShortcut, viaLegendary));

        [Theory]
        // The default: Steam's overlay shows its own; Epic through Legendary has none; Epic through its launcher does.
        [InlineData("auto", GameSource.Steam, false, false)]
        [InlineData("auto", GameSource.Epic, true, true)]
        [InlineData("auto", GameSource.Epic, false, false)]
        [InlineData(null, GameSource.Epic, true, true)]
        [InlineData("always", GameSource.Steam, false, true)]
        [InlineData("always", GameSource.Epic, false, true)]
        [InlineData("off", GameSource.Epic, true, false)]
        public void TheSettingDecides(string? saved, GameSource source, bool viaLegendary, bool shown) =>
            Assert.Equal(shown, AchievementPopupRule.Show(saved, false, AchievementPopupRule.StoreShowsOwn(source, false, viaLegendary)));

        [Fact]
        public void NoPopUpsWhileAchievementsAreHidden() => Assert.False(AchievementPopupRule.Show("always", playStatsHidden: true, storeShowsOwn: false));
    }
    public sealed class AchievementPopupLookTests
    {
        [Theory]
        [InlineData(null, "capsule")]
        [InlineData("tile", "tile")]
        [InlineData("banner", "capsule")]
        public void AnUnknownStyleIsTheCapsule(string? saved, string style) => Assert.Equal(style, AchievementPopupLook.StyleFor(saved));

        [Theory]
        [InlineData(null, "bottom")]
        [InlineData("top-right", "top-right")]
        [InlineData("middle", "bottom")]
        public void AnUnknownPositionIsBottomCentre(string? saved, string position) => Assert.Equal(position, AchievementPopupLook.PositionFor(saved));

        [Theory]
        [InlineData("top-left", 24, 28)]
        [InlineData("top", 760, 28)]
        [InlineData("top-right", 1496, 28)]
        [InlineData("bottom-left", 24, 980)]
        [InlineData("bottom", 760, 980)]
        [InlineData("bottom-right", 1496, 980)]
        public void PlacesAPopUpOnEachSpot(string position, int x, int y) =>
            Assert.Equal((x, y), AchievementPopupLook.Place(position, 0, 0, 1920, 1080, 400, 72, 28, 24));

        [Fact]
        public void PlacesOnASecondDisplay() =>
            Assert.Equal((1920 + 760, 100 + 980), AchievementPopupLook.Place("bottom", 1920, 100, 1920, 1080, 400, 72, 28, 24));

        [Fact]
        public void APopUpWiderThanTheDisplayStaysOnIt() =>
            Assert.Equal((0, 28), AchievementPopupLook.Place("top-right", 0, 0, 300, 600, 400, 72, 28, 24));
    }
}

