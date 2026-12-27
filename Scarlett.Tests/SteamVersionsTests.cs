using Scarlett.Services.Library;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Which version of a Steam game to play, from Steam's launch lists as they were on 25 December 2026. Asked wrongly, a
    /// game starts something the player didn't pick, or asks about versions Steam doesn't offer.
    /// </summary>
    public sealed class SteamVersionsTests
    {
        private static Dictionary<string, object> Entry(string program, string? description = null, string? type = null, string? arguments = null,
            string? os = null, string? arch = null, string? beta = null, string? dlc = null, (string Language, string Text)? localized = null)
        {
            var entry = new Dictionary<string, object> { ["executable"] = program };
            if (description != null) entry["description"] = description;
            if (type != null) entry["type"] = type;
            if (arguments != null) entry["arguments"] = arguments;
            if (localized is { } words) entry["description_loc"] = new Dictionary<string, object> { [words.Language] = words.Text };
            var config = new Dictionary<string, object>();
            if (os != null) config["oslist"] = os;
            if (arch != null) config["osarch"] = arch;
            if (beta != null) config["betakey"] = beta;
            if (dlc != null) config["ownsdlc"] = dlc;
            if (config.Count > 0) entry["config"] = config;
            return entry;
        }

        private static Dictionary<string, object> App(params Dictionary<string, object>[] entries) => new()
        {
            ["config"] = new Dictionary<string, object>
            {
                ["launch"] = entries.Select((e, n) => (Key: (n * 3).ToString(), e)).ToDictionary(p => p.Key, p => (object)p.e),
            },
        };

        private static SteamVersionQuestion Ask(Dictionary<string, object> app, string name = "The game", string? branch = null, string? language = "english") =>
            SteamVersions.Ask(SteamVersions.FromAppInfo(app), branch, language, name);

        private static string[] Labels(SteamVersionQuestion question) => question.Choices.Select(c => c.Label).ToArray();

        private static readonly Dictionary<string, object> Origins = App(
            Entry(@"SinglePlayer\Binaries\Win32\BatmanOrigins.exe", "Single-Player"),
            Entry(@"Online\Binaries\Win32\BatmanOriginsOnline.exe", "Batman™: Arkham Origins Online"));

        [Fact]
        public void ArkhamOriginsAsksForItsStoryOrOnline()
        {
            var question = Ask(Origins);
            Assert.True(question.Asks);
            Assert.False(question.SteamAsks);
            Assert.Equal(new[] { "Single-Player", "Batman™: Arkham Origins Online" }, Labels(question));
            Assert.Equal(new[] { "steam://launch/209000/version/0", "steam://launch/209000/version/1" },
                question.Choices.Select(c => SteamVersions.Link(209000, c)));
        }

        [Fact]
        public void OtherSystemsEntriesAreLeftOutButCounted()
        {
            var question = Ask(App(
                Entry("jre/bin/javaw.exe", type: "default", arguments: "-jar desktop-1.0.jar", os: "windows"),
                Entry("SlayTheSpire.app/Contents/MacOS/SlayTheSpire", type: "default", os: "macos"),
                Entry("SlayTheSpire", type: "default", os: "linux"),
                Entry("jre/bin/javaw.exe", "With Mods", "option1", "-jar mts-launcher.jar", os: "windows"),
                Entry("jre/bin/java", "With Mods", "option1", "-jar mts-launcher.jar", os: "linux"),
                Entry("SlayTheSpire.exe", "With Troubleshoot Mode", "option2", os: "windows", beta: "troubleshoot")), "Slay the Spire");
            Assert.Equal(new[] { "Slay the Spire", "With Mods" }, Labels(question));
            Assert.Equal("steam://launch/646570/option1/3", SteamVersions.Link(646570, question.Choices[1]));
        }

        [Fact]
        public void ABranchsVersionsAreOnlyOfferedOnIt()
        {
            var civ = App(
                Entry("LaunchPad.exe", "Launcher", "default", beta: "old", arch: "64"),
                Entry("2KLauncher.exe", "2K Launcher", "option1", beta: "old", arch: "64"),
                Entry("CivilizationVI_DX12.exe", "Civilization VI (DX12)", "option1", arch: "64"),
                Entry("CivilizationVI.exe", "Civilization VI (DX11)", "option2", arch: "64"));
            Assert.Equal(new[] { "Civilization VI (DX12)", "Civilization VI (DX11)" }, Labels(Ask(civ)));
            Assert.Equal(4, Ask(civ, branch: "old").Choices.Count);

            var halfLife = App(Entry("hl2.exe", beta: "default", os: "windows"), Entry("hl2.exe", beta: "steam_legacy", os: "windows"));
            Assert.Equal(SteamVersionQuestion.None, Ask(halfLife));
            Assert.Equal(SteamVersionQuestion.None, Ask(halfLife, branch: "steam_legacy"));
        }

        [Fact]
        public void OneVersionAsksNothing()
        {
            Assert.Null(SteamVersions.FromAppInfo(null));
            Assert.Null(SteamVersions.FromAppInfo(new Dictionary<string, object>()));
            Assert.Null(SteamVersions.FromAppInfo(App(Entry("Terraria.exe", os: "windows"), Entry("Terraria.app", os: "macos"))));
            Assert.Null(SteamVersions.FromAppInfo(App(Entry("game.exe", arch: "64"), Entry("game32.exe", arch: "32"))));
            Assert.Equal(SteamVersionQuestion.None, SteamVersions.Ask(null, null, "english", "Hades"));
        }

        [Fact]
        public void TheGamesOwnEntryGoesByItsName()
        {
            var question = Ask(App(
                Entry("PlayGTAV.exe", "Launch", "none", os: "windows"),
                Entry("PlayGTAV.exe", "GTA Online", "option1", "-StraightIntoFreemode", os: "windows")), "Grand Theft Auto V Legacy");
            Assert.Equal(new[] { "Grand Theft Auto V Legacy", "GTA Online" }, Labels(question));
            Assert.NotEqual(question.Choices[0].Id, question.Choices[1].Id); // the same program, told apart by its arguments
        }

        [Fact]
        public void SteamAsksWhereScarlettCantBeSure()
        {
            var first = Entry("a.exe", "Story");
            foreach (var other in new[]
            {
                Entry("b.exe", "Expansion", dlc: "12345"),  // whether the player owns it isn't known
                Entry("b.exe", type: "vr"),                 // no words for it
                Entry("b.exe", "story"),                    // told apart by nothing the player could see
            })
            {
                var question = Ask(App(first, other));
                Assert.True(question.SteamAsks);
                Assert.False(question.Asks);
            }
        }

        [Fact]
        public void VersionsAreNamedInThePlayersLanguage()
        {
            var app = App(Entry("a.exe", "Story", localized: ("spanish", "Historia")), Entry("b.exe", localized: ("english", "Online"), type: "option1"));
            Assert.Equal(new[] { "Historia", "Online" }, Labels(Ask(app, language: "spanish")));
            Assert.Equal(new[] { "Story", "Online" }, Labels(Ask(app, language: "french")));
            Assert.Equal(new[] { "Story", "Online" }, Labels(Ask(app, language: null)));
        }

        [Fact]
        public void AnOddTypeNeverChangesTheLink() =>
            Assert.Equal("steam://launch/10/version/2", SteamVersions.Link(10, new SteamVersion("", "", 2, "option/../../run")));

        [Theory]
        [InlineData("\"AppState\" { \"UserConfig\" { \"BetaKey\" \"steam_legacy\" } }", "steam_legacy")]
        [InlineData("\"AppState\" { \"UserConfig\" { \"BetaKey\" \"public\" } }", null)]
        [InlineData("\"AppState\" { \"UserConfig\" { \"BetaKey\" \"\" } }", null)]
        [InlineData("\"AppState\" { \"UserConfig\" { \"language\" \"english\" } }", null)]
        [InlineData("\"AppState\" { }", null)]
        [InlineData("", null)]
        public void TheBranchIsReadFromTheGamesManifest(string text, string? branch) =>
            Assert.Equal(branch, SteamVersions.Branch(SteamManifest.Record(text)));
    }
}
