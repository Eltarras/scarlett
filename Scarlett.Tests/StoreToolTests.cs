using Scarlett.Services.Downloads;
using System;
using System.Runtime.InteropServices;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>What Microsoft's Store tool prints (store --format jsonl, Store 22611), and when it takes over from Scarlett.</summary>
    public sealed class StoreToolTests
    {
        private static StoreToolReading Read(params string[] lines)
        {
            var reading = new StoreToolReading();
            foreach (var line in lines) reading.Read(line);
            return reading;
        }

        private const string Started = """{"schemaVersion":1,"command":"install","type":"result","data":{"productId":"9N8G5RFZ9XK3","productName":"Windows Terminal Preview","status":"Started","storeUrl":"ms-windows-store://pdp/?productid=9N8G5RFZ9XK3"}}""";

        private static string Progress(string state, string percent = "0", long done = 0, long total = 1, string hresult = "null") =>
            """{"schemaVersion":1,"command":"install","type":"progress","data":{"productId":"9N8G5RFZ9XK3","state":"STATE","percentComplete":PERCENT,"bytesDownloaded":DONE,"downloadSizeInBytes":TOTAL,"hresult":RESULT,"errorMessage":null}}"""
                .Replace("STATE", state).Replace("PERCENT", percent).Replace("DONE", done.ToString()).Replace("TOTAL", total.ToString()).Replace("RESULT", hresult);

        [Fact]
        public void AnInstallIsFollowedFromTheQueueToTheEnd()
        {
            var reading = Read("""{"schemaVersion":1,"command":"install","type":"message","data":{"message":"Installation started successfully"}}""");
            Assert.True(reading.Understood);
            Assert.False(reading.Begun);

            reading.Read(Started);
            Assert.True(reading.Begun);
            Assert.Equal(StoreToolStage.Starting, reading.Stage);

            reading.Read(Progress("AcquiringLicense"));
            Assert.Equal(StoreToolStage.License, reading.Stage);
            Assert.Equal(0, reading.BytesTotal);

            reading.Read(Progress("Downloading", "41.5", 4_150, 10_000));
            Assert.Equal((StoreToolStage.Downloading, 41.5, 4_150L, 10_000L), (reading.Stage, reading.Percent, reading.BytesDone, reading.BytesTotal));
            Assert.Null(reading.Succeeded);

            reading.Read(Progress("Installing", "90", 10_000, 10_000));
            Assert.Equal(StoreToolStage.Installing, reading.Stage);
            reading.Read("""{"schemaVersion":1,"command":"install","type":"completed","data":{"status":"succeeded","count":1,"partial":false}}""");
            Assert.True(reading.Succeeded);
            Assert.Null(reading.HResult);
        }

        [Theory]
        [InlineData(0, 1, 0)] // as printed while a download began
        [InlineData(6_900_157, 6_900_158, 0)]
        [InlineData(4_194_304, 29_649_122, 29_649_122)]
        [InlineData(7_475_699, 7_475_699, 7_475_699)]
        [InlineData(7_542_259, 7_276_019, 0)]
        public void ASizeWindowsDoesntKnowYetIsntShown(long done, long said, long shown) =>
            Assert.Equal(shown, Read(Progress("Downloading", "0", done, said)).BytesTotal);

        [Fact]
        public void AProductItCantFindIsAFailureThatNeverBegan()
        {
            var reading = Read(
                """{"schemaVersion":1,"command":"install","type":"error","data":{"code":"product_not_found","message":"No products found matching \u0027zzq\u0027."}}""",
                """{"schemaVersion":1,"command":"install","type":"completed","data":{"status":"failed","count":0,"partial":false}}""");

            Assert.True(reading.Understood);
            Assert.False(reading.Begun);
            Assert.False(reading.Succeeded);
            Assert.Equal("product_not_found", reading.ErrorCode);
            Assert.Equal("No products found matching 'zzq'.", reading.ErrorMessage);
        }

        [Theory]
        [InlineData("-2147024784")]
        [InlineData("2147942512")]
        [InlineData("\"0x80070070\"")]
        [InlineData("\"-2147024784\"")]
        public void AFullDiskIsKnownHoweverTheNumberIsWritten(string hresult)
        {
            Assert.True(DownloadFailures.IsDiskFull(Read(Progress("Error", hresult: hresult)).HResult));
        }

        [Theory]
        [InlineData("0")]
        [InlineData("null")]
        [InlineData("\"\"")]
        [InlineData("99999999999")]
        public void NoErrorNumberIsNone(string hresult) => Assert.Null(Read(Progress("Downloading", hresult: hresult)).HResult);

        [Theory]
        [InlineData("Paused", StoreToolStage.Paused)]
        [InlineData("PausedLowBattery", StoreToolStage.Paused)]
        [InlineData("PausedWiFiRequired", StoreToolStage.Paused)]
        [InlineData("RestoringData", StoreToolStage.Installing)]
        [InlineData("Pending", StoreToolStage.Starting)]
        [InlineData("ReadyToDownload", StoreToolStage.Starting)]
        [InlineData("SomethingNew", StoreToolStage.Starting)]
        public void EveryStateHasAStage(string state, object stage) => Assert.Equal((StoreToolStage)stage, Read(Progress(state)).Stage);

        [Fact]
        public void OneCancelledInTheStoreIsCancelled() => Assert.True(Read(Started, Progress("Canceled")).Canceled);

        [Fact]
        public void TablesBrokenLinesAndOtherJsonAreNotUnderstood()
        {
            // What a tool without --format prints: its text isn't read, nor its exit code trusted.
            var reading = Read("", "Description: Install an app from the Store", "| Name | Id |", "{", "{\"type\":5}", "{\"type\":\"progress\"}", "[1]", "{}");
            Assert.False(reading.Understood);
            Assert.False(reading.Begun);
            Assert.Null(reading.Succeeded);
        }

        [Fact]
        public void ATypeALaterVersionAddsIsPassedOver()
        {
            var reading = Read(Progress("Downloading", "20", 200, 1000));
            Assert.False(reading.Read("""{"schemaVersion":2,"command":"install","type":"telemetry","data":{"percentComplete":99}}"""));
            Assert.Equal(20, reading.Percent);
        }

        [Fact]
        public void AProductsPackagesAreReadFromItsPage()
        {
            var shown = Read("""{"schemaVersion":1,"command":"show","type":"result","data":{"productDetails":{"productId":"9N8G5RFZ9XK3","packageFamilyNames":["Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe"]}}}""");
            Assert.Equal(new[] { "Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe" }, StoreToolAnswers.Families(shown));
            Assert.Empty(StoreToolAnswers.Families(null));
            Assert.Empty(StoreToolAnswers.Families(Read("""{"type":"result","data":{"productDetails":{"packageFamilyNames":null}}}""")));
        }

        private const string OneUpdate = """{"schemaVersion":1,"command":"updates","type":"item","data":{"storeId":null,"packageId":"Microsoft.WindowsTerminal_8wekyb3d8bbwe","displayName":"Windows Terminal","publisher":"Microsoft Corporation","version":"1.25.3131.0","installedDate":"2026-12-07T03:36:37.2908536+02:00","status":"StoreUpdateAvailable"}}""";

        [Fact]
        public void TheUpdatesItFindsAreReadByPackage()
        {
            var found = StoreToolAnswers.Updates(Read(OneUpdate,
                """{"schemaVersion":1,"command":"updates","type":"item","data":{"packageId":"Some.Game_abc","version":"1.0.0.0","status":"AlreadyUpToDate"}}""",
                """{"schemaVersion":1,"command":"updates","type":"completed","data":{"status":"succeeded","count":2,"partial":false}}"""));

            Assert.NotNull(found);
            Assert.Equal("1.25.3131.0", Assert.Single(found!).Value);
            Assert.True(found!.ContainsKey("microsoft.windowsterminal_8WEKYB3D8BBWE"));
        }

        [Fact]
        public void NoAnswerIsNotTheSameAsNoUpdates()
        {
            Assert.Null(StoreToolAnswers.Updates(null));
            Assert.Null(StoreToolAnswers.Updates(Read(OneUpdate))); // cut off before it was through
            Assert.Null(StoreToolAnswers.Updates(Read("""{"type":"completed","data":{"status":"failed","count":0}}""")));
            Assert.Empty(StoreToolAnswers.Updates(Read("""{"type":"completed","data":{"status":"succeeded","count":0}}"""))!);
        }

        [Fact]
        public void AnUpdateThatWasDoneAlreadyIsASuccess()
        {
            var reading = Read("""{"schemaVersion":1,"command":"update","type":"result","data":{"storeId":"9N8G5RFZ9XK3","packageId":"Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe","version":"1.26.3552.0","status":"AlreadyUpToDate"}}""",
                """{"schemaVersion":1,"command":"update","type":"completed","data":{"status":"succeeded","count":1,"partial":false,"operationStatus":"AlreadyUpToDate"}}""");
            Assert.True(reading.Succeeded);
            Assert.True(reading.UpToDate);
            Assert.False(reading.Begun);
        }

        // ── When it takes over ──────────────────────────────────────────

        [Theory]
        [InlineData(unchecked((int)0x80070005))] // access denied
        [InlineData(unchecked((int)0x80040154))] // the class isn't registered
        public void TheToolTakesOverWhenWindowsRefusesScarlett(int hresult)
        {
            var refusal = new COMException("refused", hresult);
            Assert.True(XboxRoute.TakesOver(refusal, offered: true, toolInstalled: true, begun: false));
            Assert.True(XboxRoute.TakesOver(new TypeInitializationException("AppInstallManager", refusal), true, true, false));
        }

        [Fact]
        public void NeverOnceADownloadHasBegun() =>
            Assert.False(XboxRoute.TakesOver(new UnauthorizedAccessException(), offered: true, toolInstalled: true, begun: true));

        [Fact]
        public void NeverOnStableOrWithoutTheTool()
        {
            Assert.True(XboxRoute.TakesOver(new UnauthorizedAccessException(), true, true, false));
            Assert.False(XboxRoute.TakesOver(new UnauthorizedAccessException(), offered: false, toolInstalled: true, begun: false));
            Assert.False(XboxRoute.TakesOver(new UnauthorizedAccessException(), offered: true, toolInstalled: false, begun: false));
        }

        [Theory]
        [InlineData(unchecked((int)0x80070070))] // the disk is full
        [InlineData(unchecked((int)0x80072EE7))] // no connection
        [InlineData(unchecked((int)0x80244022))] // Microsoft's download service doesn't answer
        [InlineData(unchecked((int)0x80004005))] // anything else
        public void NotForAnythingTheToolWouldFailAtToo(int hresult) =>
            Assert.False(XboxRoute.TakesOver(new COMException("failed", hresult), true, true, false));

        [Fact]
        public void NotForACancelledDownloadOrAGameThatIsntAllowed()
        {
            Assert.False(XboxRoute.TakesOver(new OperationCanceledException(), true, true, false));
            Assert.False(XboxRoute.TakesOver(new InvalidOperationException("not on this account"), true, true, false));
        }

        // ── When it is no longer followed ───────────────────────────────

        private static readonly TimeSpan Limit = TimeSpan.FromMinutes(5);

        [Fact]
        public void OneThatNeverGetsAByteIsGivenUpAfterTheLimit()
        {
            foreach (var stage in new[] { StoreToolStage.Starting, StoreToolStage.License, StoreToolStage.Downloading })
            {
                Assert.False(XboxRoute.Stuck(stage, 0, 0, Limit, Limit));
                Assert.True(XboxRoute.Stuck(stage, 0, 0, Limit + TimeSpan.FromSeconds(1), Limit));
            }
        }

        [Fact]
        public void OneThatIsPausedInstallingOrUnderWayIsNot()
        {
            var long_ = TimeSpan.FromHours(3);
            Assert.False(XboxRoute.Stuck(StoreToolStage.Paused, 0, 0, long_, Limit));
            Assert.False(XboxRoute.Stuck(StoreToolStage.Installing, 0, 0, long_, Limit));
            Assert.False(XboxRoute.Stuck(StoreToolStage.Downloading, 1, 0, long_, Limit));
            Assert.False(XboxRoute.Stuck(StoreToolStage.Starting, 0, 12, long_, Limit));
        }
    }
}
