using Scarlett.Services.Library;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// What Steam's log says about a game's cloud saves. "Up to date" said wrongly, the player goes on from old saves and
    /// loses what they played elsewhere; "not in the cloud" said wrongly, it comes after every game.
    /// </summary>
    public sealed class SteamCloudLogTests
    {
        private static readonly DateTime Start = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        private string _new = "";
        private bool _anew, _hasCloud = true;
        private bool _asked, _wentOn;
        private readonly SteamCloudLog _log;

        public SteamCloudLogTests() => _log = new SteamCloudLog("504230", () => { var text = _new; _new = ""; return text; },
            () => { var anew = _anew; _anew = false; return anew; }, () => _hasCloud);

        private static string Lines(params string[] said) => string.Concat(said.Select(s => $"[2026-12-30 12:00:00] [AppID 504230] {s}\r\n"));

        // Seen in a real client's log, December 2026.
        private const string Down = "Starting sync (down,)", Up = "Starting sync (up,)", Already = "Currently already synced to global change number '105', should be nothing to download",
            Downloaded = "Download complete in build list", UploadedNone = "Upload complete in build list", Synced = "Successfully synced to ChangeNumber 0",
            Kept = @"YldWriteCacheDirectoryToFile - saved to 'C:\Program Files (x86)\Steam\userdata\1\504230\remotecache.vdf'",
            DownList = "BYieldingBuildFileListToSync Failed for 'down,'", DownFailed = "Failed sync for 'down,' [login=false][offlineMode=false]",
            LaunchOff = "Starting sync (AC Launch,Sync Disabled,)", ExitOff = "Starting sync (AC Exit,Sync Disabled,)",
            ExitOffFailed = "Failed sync for 'AC Exit,Sync Disabled,' [login=false][offlineMode=false]",
            NotNow = "Need to sync from local change number '0' to global change number '0' (full), but not attempting now";
        // Seen in a player's log on Steam's forum, 2022.
        private const string LaunchDown = "Starting sync (AC Launch,down,)", ExitUp = "Starting sync (up,AC Exit,)", AutoCloudDone = "AutoCloud complete";
        // Only in other projects' code, never seen in a log by us.
        private const string UploadedOk = "Upload complete, result OK", UploadedNot = "Upload complete, result Timeout",
            OtherDevice = "BYieldingAppLaunchIntent returned 1 pending remote operations:", NoOtherDevice = "BYieldingAppLaunchIntent returned 0 pending remote operations";
        // Put together from the lines above; never seen in this form.
        private const string UpFailed = "Failed sync for 'up,AC Exit,' [login=true][offlineMode=false]", DownFailedOnline = "Failed sync for 'down,' [login=true][offlineMode=false]";

        private CloudSaves AtStart(double seconds, params string[] said)
        {
            _new += Lines(said);
            return _log.LookAtStart(Start.AddSeconds(seconds), _asked, _wentOn);
        }

        // ── At the start ───────────────────────────────────────────────

        [Theory]
        [InlineData(Down)]
        [InlineData(LaunchDown)]
        public void UpToDateOnlyOnceSteamComparedThemAndWentOn(string start)
        {
            Assert.Equal(CloudSaves.Unknown, AtStart(0, "Starting sync (init,)", start, Already, Downloaded, Synced, Kept));
            _wentOn = true;
            Assert.Equal(CloudSaves.UpToDate, AtStart(1));
            Assert.Equal(CloudSaves.UpToDate, AtStart(60));
        }

        [Fact]
        public void CheckingIsSaidOnlyWhenItTakesAWhile()
        {
            Assert.Equal(CloudSaves.Unknown, AtStart(0, Down));
            Assert.Equal(CloudSaves.Unknown, AtStart(1.5));
            Assert.Equal(CloudSaves.Checking, AtStart(2, "Need to download file saves/0.celeste"));
            Assert.Equal(CloudSaves.Checking, AtStart(30));
            Assert.Equal(CloudSaves.Unknown, AtStart(31, "Download complete, result OK", Synced));
            _wentOn = true;
            Assert.Equal(CloudSaves.UpToDate, AtStart(32));
        }

        [Fact]
        public void ACheckThatEndedInWordsNotKnownIsNeitherGoingOnNorFine()
        {
            AtStart(0, Down);
            Assert.Equal(CloudSaves.Unknown, AtStart(5, "Something Steam never wrote before", Kept));
            _wentOn = true;
            Assert.Equal(CloudSaves.Unknown, AtStart(6));
        }

        [Fact]
        public void WithoutACheckAtThisStartNothingIsSaid()
        {
            _wentOn = true;
            Assert.Equal(CloudSaves.Unknown, AtStart(0));
            Assert.Equal(CloudSaves.Unknown, AtStart(1, "Starting sync (init,)", NotNow, Synced, "Eval complete", "File is in sync saves/0.celeste"));
        }

        [Theory]
        [InlineData(OtherDevice, false)]
        [InlineData(NoOtherDevice, true)]
        public void AnotherDevicesSavesOnTheWayAreNotUpToDateWhateverTheOrder(string line, bool fine)
        {
            _wentOn = true;
            Assert.Equal(CloudSaves.UpToDate, AtStart(0, Down, Synced));
            Assert.Equal(fine ? CloudSaves.UpToDate : CloudSaves.Unknown, AtStart(1, line));
            Assert.Equal(fine ? CloudSaves.UpToDate : CloudSaves.Unknown, AtStart(2, Down, Synced));
        }

        [Fact]
        public void WhatSteamAskedAboutIsNeverUpToDate()
        {
            (_asked, _wentOn) = (true, true);
            Assert.Equal(CloudSaves.Unknown, AtStart(0, Down, Synced));
            Assert.Equal(CloudSaves.Unknown, AtStart(5, Down));
            Assert.Equal(CloudSaves.Unknown, AtStart(9, DownFailed));
        }

        [Fact]
        public void OfflineIsSaidWhenSteamGoesOnAnyway()
        {
            Assert.Equal(CloudSaves.Unknown, AtStart(0, Down, DownList, DownFailed, Kept));
            _wentOn = true;
            Assert.Equal(CloudSaves.NotChecked, AtStart(1));
        }

        [Fact]
        public void AFailureWithSteamOnlineIsNotCalledOffline()
        {
            _wentOn = true;
            Assert.Equal(CloudSaves.Unknown, AtStart(0, Down, DownFailedOnline));
            Assert.Equal(CloudSaves.Unknown, AtStart(1, Synced)); // of whatever came after it
        }

        [Fact]
        public void SavesThatCouldntBeSentAtTheStartAreNotUpToDate()
        {
            _wentOn = true;
            Assert.Equal(CloudSaves.Unknown, AtStart(0, Down, Synced, Up, "Failed sync for 'up,' [login=true][offlineMode=false]"));
        }

        [Fact]
        public void SyncOffIsSaidAndItsFailureIsNone()
        {
            Assert.Equal(CloudSaves.NotSynced, AtStart(0, LaunchOff, "AutoCloud is disabled. Run \"testappcloudpaths 504230\" in the console to enable it"));
            _wentOn = true;
            Assert.Equal(CloudSaves.NotSynced, AtStart(1, "Failed sync for 'AC Launch,Sync Disabled,' [login=false][offlineMode=false]", Kept));
        }

        [Fact]
        public void AnotherGamesLinesAndSteamsOwnDontCount()
        {
            _wentOn = true;
            _new = Lines(Down, Synced).Replace("504230", "50423") + Lines(Down, Synced).Replace("504230", "7") + "[2026-12-30 12:00:00] [Roaming Config] Starting sync (down,)\r\n";
            Assert.Equal(CloudSaves.Unknown, AtStart(1));
        }

        [Fact]
        public void AGameWithoutSteamCloudSaysNothing()
        {
            (_hasCloud, _wentOn) = (false, true);
            Assert.Equal(CloudSaves.Unknown, AtStart(0, Down, Synced));
            Assert.Equal(CloudUpload.Over, _log.LookAfterwards());
        }

        [Fact]
        public void ALogStartedAnewCountsFromItsOwnCheck()
        {
            _wentOn = true;
            AtStart(0, Down);
            _anew = true;
            Assert.Equal(CloudSaves.Unknown, AtStart(1, Synced));
            Assert.Equal(CloudSaves.UpToDate, AtStart(2, Down, Synced));
        }

        // ── After it closed ────────────────────────────────────────────

        /// <summary>Looks until it is over: what became of it, and after how many looks.</summary>
        private (CloudUpload Upload, int Looks) Afterwards(params string[] said)
        {
            _new += Lines(said);
            for (int look = 1; look <= SteamCloudLog.AtMost; look++)
                if (_log.LookAfterwards() is not CloudUpload.Watching and var upload) return (upload, look);
            return (CloudUpload.Watching, SteamCloudLog.AtMost);
        }

        [Theory]
        [InlineData(ExitUp, AutoCloudDone, UploadedNone)]
        [InlineData(ExitUp, AutoCloudDone, UploadedOk)]
        [InlineData(Up, UploadedNone, Synced)]
        [InlineData(Up, Synced, Kept)]
        public void AnUploadThatWorkedIsNotTold(params string[] said) => Assert.Equal((CloudUpload.Over, SteamCloudLog.Settled + 1), Afterwards(said));

        [Theory]
        [InlineData(ExitUp, UploadedNot, Kept)]
        [InlineData(ExitUp, UpFailed, Kept)]
        [InlineData(ExitUp, "BYieldingBuildFileListToSync Failed for 'up,AC Exit,'", Kept)]
        public void AnUploadThatFailedIsTold(params string[] said) => Assert.Equal((CloudUpload.Failed, SteamCloudLog.Settled + 1), Afterwards(said));

        [Fact]
        public void NoResultAfterAMinuteWithoutNewsIsToldToo()
        {
            Assert.Equal(TimeSpan.FromMinutes(1), SteamCloudLog.GivenUp * SteamCloudLog.Pace);
            _new = Lines(ExitUp, AutoCloudDone);
            for (int look = 0; look < 20; look++) Assert.Equal(CloudUpload.Watching, _log.LookAfterwards());
            Assert.Equal((CloudUpload.Failed, SteamCloudLog.GivenUp + 1), Afterwards("Need to upload file saves/0.celeste")); // still at it: the minute starts again
        }

        [Fact]
        public void SyncOffIsNoFailedUpload() =>
            Assert.Equal(CloudUpload.Over, Afterwards(ExitOff, "AutoCloud is disabled. Run \"testappcloudpaths 504230\" in the console to enable it", ExitOffFailed, Kept).Upload);

        [Theory]
        [InlineData("Eval complete")]
        [InlineData(NotNow, "Failed sync for 'eval,' [login=false][offlineMode=false]", DownFailed)]
        [InlineData(ExitUp, "Words Steam never used before", Kept)]
        public void WhatIsntKnownIsNotTold(params string[] said) => Assert.Equal(CloudUpload.Over, Afterwards(said).Upload);

        [Fact]
        public void OnlyTheLastUploadCounts()
        {
            // One during the game failed; Steam starts again as it closes, a few seconds later.
            _new = Lines(Up, "Failed sync for 'up,' [login=true][offlineMode=false]");
            for (int look = 0; look < 3; look++) Assert.Equal(CloudUpload.Watching, _log.LookAfterwards());
            Assert.Equal(CloudUpload.Over, Afterwards(ExitUp, UploadedOk).Upload);
        }

        [Fact]
        public void AnEarlierSuccessDoesntHideALaterFailure()
        {
            _new = Lines(Up, UploadedOk);
            Assert.Equal(CloudUpload.Watching, _log.LookAfterwards());
            Assert.Equal(CloudUpload.Failed, Afterwards(ExitUp, UpFailed).Upload);
        }

        [Fact]
        public void ALogStartedAnewMeansNotKnown()
        {
            _new = Lines(ExitUp);
            Assert.Equal(CloudUpload.Watching, _log.LookAfterwards());
            _anew = true;
            Assert.Equal(CloudUpload.Over, _log.LookAfterwards());
        }

        [Fact]
        public void TheStartsOwnLinesAreNotTheUploads()
        {
            AtStart(0, Up, "Failed sync for 'up,' [login=false][offlineMode=false]");
            Assert.Equal(CloudUpload.Over, Afterwards().Upload);
        }

        [Fact]
        public void AGameThatKeepsWritingIsNotFollowedForever()
        {
            for (int look = 1; look < SteamCloudLog.AtMost; look++)
            {
                _new = Lines("File is in sync saves/0.celeste");
                Assert.Equal(CloudUpload.Watching, _log.LookAfterwards());
            }
            _new = Lines("File is in sync saves/0.celeste");
            Assert.Equal(CloudUpload.Over, _log.LookAfterwards());
        }
    }
}
