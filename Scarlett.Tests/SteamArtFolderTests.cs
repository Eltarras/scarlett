using Scarlett.Services.Library;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class SteamArtFolderTests : IDisposable
    {
        private const string Account = "76561198000000001", Other = "76561198000000002";
        private readonly string _folder = Directory.CreateTempSubdirectory("scarlett-art").FullName;

        public void Dispose() => Directory.Delete(_folder, recursive: true);

        private string[] Yours(string[] art, string[] listed, bool complete, string? account = Account, string[]? keep = null) =>
            SteamArtFolder.Yours(_folder, account, art, listed, keep ?? [], complete).ToArray();

        [Fact]
        public void WithSteamsListOnlyWhatItNamesIsYours() =>
            Assert.Empty(Yours(["10", "620"], ["10"], complete: true));

        [Fact]
        public void WithoutAListEveryGameWithArtIsShownAsNothingElseIsKnown()
        {
            Assert.Equal(new[] { "10", "620" }, Yours(["10", "620"], [], complete: false));
            Assert.Equal(new[] { "10", "620" }, Yours(["10", "620"], [], complete: false, account: null));
        }

        [Fact]
        public void WhatIsNotYoursStaysOutWhenSteamGivesNoListLater()
        {
            Yours(["10", "620"], ["10"], complete: true);
            // Offline, or the sign-in expired. 730 is new since: bought meanwhile, as far as anyone can tell.
            Assert.Equal(new[] { "730" }, Yours(["10", "620", "730"], ["10"], complete: false));
            // Another account on the PC may own what this one doesn't.
            Assert.Equal(new[] { "10", "620" }, Yours(["10", "620"], [], complete: false, account: Other));
        }

        [Fact]
        public void WhatMayBeYoursStaysThoughSteamsListLacksIt()
        {
            Assert.Equal(new[] { "10" }, Yours(["10", "620"], ["20"], complete: true, keep: ["10"]));
            Assert.Equal(new[] { "10" }, Yours(["10", "620"], ["20"], complete: false)); // and wasn't remembered as someone else's
            Assert.Equal(new[] { "10", "620" }, Yours(["10", "620"], ["20"], complete: false, keep: ["620"]));
        }

        [Fact]
        public void AGamePlayedOnThisAccountIsKnownFromItsConfig()
        {
            const string Config = """
                "UserLocalConfigStore" { "Software" { "Valve" { "Steam" { "apps" {
                    "10" { "LastPlayed" "1700000000" "Playtime" "12" }
                    "20" { "LastPlayed" "1700000000" }
                    "30" { "LastPlayed" "0" "Playtime" "0" }
                    "40" { "cloud" { "last_sync_state" "synchronized" } }
                } } } } }
                """;
            Assert.Equal(new[] { "10", "20" }, SteamArtFolder.Played(Config).Order());
            Assert.Empty(SteamArtFolder.Played(""));
        }

        [Fact]
        public void ThePlayedGamesAreThoseOfTheAccountAsked()
        {
            var config = Directory.CreateDirectory(Path.Combine(_folder, "userdata", "39734273", "config")).FullName;
            File.WriteAllText(Path.Combine(config, "localconfig.vdf"),
                "\"UserLocalConfigStore\" { \"Software\" { \"Valve\" { \"Steam\" { \"apps\" { \"10\" { \"Playtime\" \"5\" } } } } } }");
            Assert.Equal(new[] { "10" }, SteamArtFolder.PlayedBy(_folder, Account).Order());
            Assert.Empty(SteamArtFolder.PlayedBy(_folder, Other));
            Assert.Empty(SteamArtFolder.PlayedBy(_folder, "not a SteamID"));
        }

        [Fact]
        public void AGameBoughtSinceIsYoursAgain()
        {
            Yours(["620"], ["10"], complete: true);
            Yours(["620"], ["10", "620"], complete: true);
            Assert.Equal(new[] { "620" }, Yours(["620"], [], complete: false));
        }
    }
}
