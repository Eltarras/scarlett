using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Profiles for the people who share the device: what is each one's, what changes hands on a switch, and what a removed one leaves.</summary>
    public class ProfileRulesTests
    {
        private const string Sam = "0123456789abcdef0123456789abcdef", Alex = "fedcba9876543210fedcba9876543210";
        private static readonly string Root = Path.Combine("data", "LocalState");

        /// <summary>Someone who has used Scarlett for a while.</summary>
        private static ScarlettSettingsData Mine() => new()
        {
            ProfileName = "Robin", LinkedSteamId = "765-robin", SteamChatAccount = "765-robin", SteamChatKeepStatus = true,
            HiddenGames = { "steam:1", "steam:2" }, MessagePopups = "off",
        };

        private static ScarlettSettingsData WithSam()
        {
            var d = Mine();
            ProfileRules.Add(d, Sam, "Sam", "765-sam-steam", "765-robin-steam");
            return d;
        }

        [Fact]
        public void WithoutProfilesEverythingIsWhereItAlwaysWas()
        {
            var d = Mine();
            Assert.Equal(ProfileRules.MainId, ProfileRules.ActiveId(d));
            Assert.Empty(ProfileRules.All(d));
            Assert.Equal(Root, ProfileRules.Folder(Root, ProfileRules.MainId));
        }

        [Fact]
        public void AddingAProfileChangesNothingForWhoIsPlaying()
        {
            var d = WithSam();
            Assert.Equal(ProfileRules.MainId, ProfileRules.ActiveId(d));
            Assert.Equal(("Robin", "765-robin"), (d.ProfileName, d.LinkedSteamId));
            Assert.Equal(new[] { "steam:1", "steam:2" }, d.HiddenGames);
            Assert.Equal(new[] { "Robin", "Sam" }, ProfileRules.All(d).Select(p => ProfileRules.NameOf(d, p, "Windows")));
            // Steam as it was signed in becomes the first one's, so switching back finds it again.
            Assert.Equal(new[] { "765-robin-steam", "765-sam-steam" }, ProfileRules.All(d).Select(p => p.SteamAccount));
        }

        [Fact]
        public void ANewProfileStartsWithNothingOfTheOthers()
        {
            var d = WithSam();
            Assert.True(ProfileRules.Switch(d, Sam));
            Assert.Equal(Sam, ProfileRules.ActiveId(d));
            Assert.Equal("Sam", d.ProfileName);
            Assert.Null(d.LinkedSteamId);
            Assert.Null(d.SteamChatAccount);
            Assert.False(d.SteamChatKeepStatus);
            Assert.Empty(d.HiddenGames);
            Assert.Equal("off", d.MessagePopups); // everything else is shared
        }

        [Fact]
        public void SwitchingBackFindsEverythingAsItWasLeft()
        {
            var d = WithSam();
            ProfileRules.Switch(d, Sam);
            d.HiddenGames.Add("steam:9");
            d.LinkedSteamId = "765-sam";
            d.ProfileName = "Sammy"; // Settings → Accounts → Your name

            Assert.True(ProfileRules.Switch(d, ProfileRules.MainId));
            Assert.Equal(("Robin", "765-robin", "765-robin", true), (d.ProfileName, d.LinkedSteamId, d.SteamChatAccount, d.SteamChatKeepStatus));
            Assert.Equal(new[] { "steam:1", "steam:2" }, d.HiddenGames);
            d.HiddenGames.Add("steam:3");

            Assert.True(ProfileRules.Switch(d, Sam));
            Assert.Equal(("Sammy", "765-sam"), (d.ProfileName, d.LinkedSteamId));
            Assert.Equal(new[] { "steam:9" }, d.HiddenGames);
            Assert.True(ProfileRules.Switch(d, ProfileRules.MainId));
            Assert.Equal(new[] { "steam:1", "steam:2", "steam:3" }, d.HiddenGames);
        }

        [Fact]
        public void ASwitchSurvivesTheRestartThatFollowsIt()
        {
            var d = WithSam();
            ProfileRules.Switch(d, Sam);
            d.HiddenGames.Add("steam:9");
            var read = JsonSerializer.Deserialize(JsonSerializer.Serialize(d, ScarlettJsonContext.Default.ScarlettSettingsData), ScarlettJsonContext.Default.ScarlettSettingsData)!;
            Assert.Equal(Sam, ProfileRules.ActiveId(read));
            Assert.Equal(new[] { "steam:9" }, read.HiddenGames);
            Assert.True(ProfileRules.Switch(read, ProfileRules.MainId));
            Assert.Equal(("Robin", "765-robin"), (read.ProfileName, read.LinkedSteamId));
            Assert.Equal(new[] { "steam:1", "steam:2" }, read.HiddenGames);
        }

        [Fact]
        public void SwitchingToTheOneInUseOrToNobodyDoesNothing()
        {
            var d = WithSam();
            Assert.False(ProfileRules.Switch(d, ProfileRules.MainId));
            Assert.False(ProfileRules.Switch(d, Alex));
            Assert.False(ProfileRules.Switch(Mine(), Sam));
            Assert.Equal("Robin", d.ProfileName);
        }

        [Fact]
        public void RenamingTheOneInUseChangesTheNameAtTheTopOfHome()
        {
            var d = WithSam();
            Assert.True(ProfileRules.Rename(d, ProfileRules.MainId, "  Robin H.  "));
            Assert.Equal("Robin H.", d.ProfileName);
            Assert.True(ProfileRules.Rename(d, Sam, "Samuel"));
            Assert.Equal("Robin H.", d.ProfileName);
            Assert.Equal("Samuel", ProfileRules.NameOf(d, ProfileRules.Find(d, Sam)!, "Windows"));
            Assert.True(ProfileRules.Rename(d, Sam, " "));
            Assert.Equal("Windows", ProfileRules.NameOf(d, ProfileRules.Find(d, Sam)!, "Windows"));
        }

        [Fact]
        public void TheFirstProfileAndTheOneInUseCantBeRemoved()
        {
            var d = WithSam();
            ProfileRules.Add(d, Alex, "Alex", null, null);
            ProfileRules.Switch(d, Sam);
            Assert.False(ProfileRules.Remove(d, ProfileRules.MainId));
            Assert.False(ProfileRules.Remove(d, Sam));
            Assert.True(ProfileRules.Remove(d, Alex));
            Assert.Equal(new[] { ProfileRules.MainId, Sam }, ProfileRules.All(d).Select(p => p.Id));
        }

        [Fact]
        public void WithTheLastOtherRemovedThereAreNoProfilesAgain()
        {
            var d = WithSam();
            Assert.True(ProfileRules.Remove(d, Sam));
            Assert.Null(d.Profiles);
            Assert.Equal("Robin", d.ProfileName);
            Assert.Equal(new[] { Sam }, ProfileRules.ToDelete(d));
        }

        [Theory]
        [InlineData("main")]
        [InlineData("")]
        [InlineData("..")]
        [InlineData(".")]
        [InlineData(@"..\..")]
        [InlineData("../../aaaaaaaaaaaaaaaaaaaaaaaaaa")] // 32 characters
        [InlineData("0123456789ABCDEF0123456789ABCDEF")]
        [InlineData(@"C:\Users")]
        [InlineData(null)] // stands for the absolute path of a folder beside
        public void OnlyAFolderScarlettMadeIsEverDeleted(string? id)
        {
            string home = Directory.CreateTempSubdirectory("scarlett-profiles-").FullName;
            try
            {
                string root = Path.Combine(home, "LocalState");
                string Add(params string[] at)
                {
                    string file = Path.Combine(at.Prepend(home).ToArray());
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.WriteAllText(file, "keep");
                    return file;
                }
                var stay = new[]
                {
                    Add("keep.txt"), Add("outside", "keep.txt"), Add("LocalState", "scarlett-settings.json"), Add("LocalState", "profiles", "keep.txt"),
                    Add("LocalState", "profiles", Alex, "played.json"), Add("LocalState", "aaaaaaaaaaaaaaaaaaaaaaaaaa", "keep.txt"), Add("aaaaaaaaaaaaaaaaaaaaaaaaaa", "keep.txt"),
                };
                string theirs = Add("LocalState", "profiles", Sam, "browser", "Cookies");
                id ??= Path.Combine(home, "outside");
                var d = Mine();
                d.RemovedProfiles = new() { id };
                Assert.Empty(ProfileRules.ToDelete(d));
                Assert.Equal(root, ProfileRules.Folder(root, id));
                ProfileRules.DeleteFolder(root, id);
                Assert.All(stay.Append(theirs), f => Assert.True(File.Exists(f), f));

                // The one that was removed goes, with its Steam sign-in, and nothing beside it.
                ProfileRules.DeleteFolder(root, Sam);
                Assert.False(Directory.Exists(ProfileRules.Folder(root, Sam)));
                Assert.All(stay, f => Assert.True(File.Exists(f), f));
                ProfileRules.DeleteFolder(root, Sam); // gone already
            }
            finally { Directory.Delete(home, recursive: true); }
        }

        [Fact]
        public void AProfileStillThereIsntDeleted()
        {
            var d = WithSam();
            d.RemovedProfiles = new() { Sam };
            Assert.Empty(ProfileRules.ToDelete(d));
        }

        [Fact]
        public void EveryNewProfileHasAFolderOfItsOwn()
        {
            var folders = Enumerable.Range(0, 20).Select(_ => ProfileRules.Folder(Root, ProfileRules.NewId())).ToList();
            Assert.Equal(20, folders.Distinct().Count());
            Assert.DoesNotContain(Root, folders);
        }

        [Fact]
        public void AProfileInUseThatIsntThereIsTheFirstOne()
        {
            var d = WithSam();
            d.Profiles!.Active = Alex;
            Assert.Equal(ProfileRules.MainId, ProfileRules.ActiveId(d));
            d.Profiles = new() { Active = Sam, List = null! }; // a settings file changed by hand
            Assert.Equal(ProfileRules.MainId, ProfileRules.ActiveId(d));
            Assert.Empty(ProfileRules.All(d));
        }

        // ── Recently played ────────────────────────────────────────────

        private static Game Steam(string app, long lastPlayed) => new() { Key = "steam:" + app, Source = GameSource.Steam, SourceId = app, LastPlayed = lastPlayed };

        [Fact]
        public void WhatAnotherPersonPlayedIsntRecentlyPlayed()
        {
            // Steam's manifests say when anyone on the PC played; the account's own record knows nothing of 20.
            var (mine, theirs, viaScarlett) = (Steam("10", 900), Steam("20", 1000), Steam("30", 1000));
            ProfileRules.TakeOwnTimes(new[] { mine, theirs, viaScarlett }, new Dictionary<string, long> { [viaScarlett.Key] = 700 },
                new Dictionary<string, long> { ["10"] = 500 }, new Dictionary<string, long>());
            Assert.Equal((500, 0, 700), (mine.LastPlayed, theirs.LastPlayed, viaScarlett.LastPlayed));
        }

        [Fact]
        public void AGameAddedByHandIsRecentOnlyForWhoPlayedIt()
        {
            var (theirs, mine) = (new Game { Key = "manual:a", Source = GameSource.Manual, LastPlayed = 1000 }, new Game { Key = "manual:b", Source = GameSource.Manual, LastPlayed = 1000 });
            ProfileRules.TakeOwnTimes(new[] { theirs, mine }, new Dictionary<string, long> { [mine.Key] = 700 }, null, new Dictionary<string, long>());
            Assert.Equal((0, 700), (theirs.LastPlayed, mine.LastPlayed));
        }

        [Fact]
        public void WhatWasKnownStaysWhileSteamsFileCantBeRead()
        {
            var game = Steam("10", 900);
            ProfileRules.TakeOwnTimes(new[] { game }, new Dictionary<string, long>(), null, new Dictionary<string, long> { [game.Key] = 400 });
            Assert.Equal(400, game.LastPlayed);
        }

        [Fact]
        public void TheFirstProfileKeepsItsRecentGamesWhenASecondIsAdded()
        {
            var (old, launched, never) = (Steam("10", 900), Steam("20", 300), Steam("30", 0));
            var record = new Dictionary<string, long> { [launched.Key] = 600 };
            ProfileRules.KeepTimes(new[] { old, launched, never }, record);
            Assert.Equal(new Dictionary<string, long> { [old.Key] = 900, [launched.Key] = 600 }, record);
        }

        [Fact]
        public void SteamsRecordOfAnAccountSaysWhenItPlayed()
        {
            const string config = """
                "UserLocalConfigStore" { "Software" { "Valve" { "Steam" { "apps" {
                    "10" { "LastPlayed" "1700000000" "Playtime" "12" }
                    "20" { "Playtime" "3" }
                    "30" { "LastPlayed" "0" } } } } } }
                """;
            Assert.Equal(new Dictionary<string, long> { ["10"] = 1700000000 }, SteamLocalConfig.LastPlayed(config));
            Assert.Null(SteamLocalConfig.LastPlayed("\"UserLocalConfigStore\" { }")); // being written
        }
    }
}
