using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.IO;
using System.Text;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// What Steam waits for while it starts a game, from its own log. Missed, the player looks at a loading screen while
    /// Steam's license waits behind it; seen where there is none, "Steam needs you" comes up at every start.
    /// </summary>
    public sealed class SteamLaunchLogTests
    {
        private static readonly DateTime Start = new(2026, 12, 24, 0, 47, 39, DateTimeKind.Utc);
        private string _new = "";
        private readonly SteamLaunchLog _log;

        public SteamLaunchLogTests() => _log = new SteamLaunchLog("322170", () => { var text = _new; _new = ""; return text; });

        private static string Line(string what, string app = "322170") => $"[2026-12-24 00:47:39] GameAction [AppID {app}, ActionID 1] : LaunchApp {what}\r\n";
        private static string Waits(string step, string app = "322170") => Line($"waiting for user response to {step} \"\"", app);
        private static string Goes(string step) => Line($"continues with user response \"{step}\"");

        private SteamQuestion Look(double seconds, string written = "", bool progress = true)
        {
            _new += written;
            return _log.Look(Start.AddSeconds(seconds), progress);
        }

        [Theory]
        [InlineData("SynchronizingControllerConfig", nameof(SteamQuestion.Other))]
        [InlineData("ShowEula", nameof(SteamQuestion.License))]
        [InlineData("ShowLaunchOption", nameof(SteamQuestion.Version))]
        [InlineData("SynchronizingCloud", nameof(SteamQuestion.CloudSaves))]
        public void AQuestionCountsUntilItIsAnswered(string step, string question)
        {
            Assert.Equal(SteamQuestion.None, Look(0, Line($"changed task to {step} with \"\"") + Waits(step)));
            Assert.Equal(SteamQuestion.None, Look(1.5));
            Assert.Equal(question, Look(6).ToString());
            Assert.Equal(question, Look(90).ToString());
            Assert.Equal(SteamQuestion.None, Look(91, Goes(step)));
            Assert.Equal(SteamQuestion.None, Look(120));
        }

        [Fact]
        public void AnOrdinaryStartAsksNothing()
        {
            // As Steam wrote it on 24 December 2026.
            string start = Line("changed task to ShowInterstitials with \"\"") + Waits("ShowInterstitials") + Goes("ShowInterstitials")
                + Line("changed task to CreatingProcess with \"\"") + Waits("CreatingProcess");
            for (int second = 0; second < 60; second++) Assert.Equal(SteamQuestion.None, Look(second, second == 0 ? start : ""));
        }

        [Fact]
        public void AStepNotKnownIsAQuestionOnlyAfterLonger()
        {
            Look(-10, Waits("ShowEula"));
            Assert.Equal(SteamQuestion.License, Look(-7.5));
            Assert.Equal(SteamQuestion.None, Look(0, Waits("ShowSomethingNew")));
            Assert.Equal(SteamQuestion.None, Look(4));
            Assert.Equal(SteamQuestion.Other, Look(6));
        }

        [Fact]
        public void OneQuestionAfterAnotherIsTheSecondOne()
        {
            Look(0, Waits("ShowEula"));
            Assert.Equal(SteamQuestion.License, Look(3));
            Assert.Equal(SteamQuestion.None, Look(10, Goes("ShowEula") + Line("changed task to ShowLaunchOption with \"\"") + Waits("ShowLaunchOption")));
            Assert.Equal(SteamQuestion.Version, Look(13));
        }

        [Fact]
        public void AnotherGamesQuestionsAndOtherLinesDontCount()
        {
            Look(0, Waits("ShowEula", app: "32217") + "[2026-12-24 00:47:39] something else\r\n");
            Assert.Equal(SteamQuestion.None, Look(60));
            Look(61, Waits("ShowEula") + Line("continues with user response \"ShowEula\"", app: "70"));
            Assert.Equal(SteamQuestion.License, Look(65));
        }

        [Fact]
        public void AStartThatFailedOrWasGivenUpAsksNoMore()
        {
            Look(0, Waits("ShowEula"));
            Assert.Equal(SteamQuestion.License, Look(3));
            Assert.Equal(SteamQuestion.None, Look(4, Line("failed with AppError_18 with \"\"")));
        }

        [Fact]
        public void ACancelledQuestionLeavesNoLineButTheLaunchingWindowGoes()
        {
            // Assetto Corsa's first start on a Legion Go 2 on 28 December 2026: these two lines, and never another for it.
            Look(0, Line("changed task to ShowEula with \"\"") + Waits("ShowEula"));
            Assert.Equal(SteamQuestion.License, Look(3));
            Assert.Equal(SteamQuestion.License, Look(60, progress: false));
            Assert.Equal(SteamQuestion.License, Look(62)); // back: it had only been missed
            Assert.Equal(SteamQuestion.License, Look(70, progress: false));
            Assert.Equal((SteamQuestion.None, false), (Look(74, progress: false), _log.GivenUp));
            Assert.Equal((SteamQuestion.None, true), (Look(79, progress: false), _log.GivenUp));
            Assert.Equal(SteamQuestion.License, _log.GivenUpAt); // so the player is told it wasn't accepted
        }

        [Fact]
        public void WithoutALaunchingWindowTheLogAloneCounts()
        {
            Look(0, Waits("ShowEula"), progress: false);
            Assert.Equal((SteamQuestion.License, false), (Look(100, progress: false), _log.GivenUp));
        }

        [Fact]
        public void AStartThatGoesOnIsNotGivenUpWhenTheWindowCloses()
        {
            Look(0, Waits("CreatingProcess"));
            Look(1, progress: false);
            Assert.Equal((SteamQuestion.None, false), (Look(60, progress: false), _log.GivenUp));
        }

        [Fact]
        public void TheProgramStartsAfterTheCloudStepWhichIsNoQuestionByItself()
        {
            // The step's own name from Steam's interface code; the form of the lines as seen.
            Look(0, Line("changed task to SynchronizingCloud with \"\"") + Waits("SynchronizingCloud") + Goes("SynchronizingCloud"));
            Assert.Equal((false, false), (_log.AskedAboutCloud, _log.StartsProgram));
            Look(1, Line("changed task to CreatingProcess with \"\"", app: "70"));
            Assert.False(_log.StartsProgram);
            Look(2, Line("changed task to CreatingProcess with \"\""));
            Assert.Equal((false, true), (_log.AskedAboutCloud, _log.StartsProgram));
        }

        // From other projects' code and Steam's interface code; not seen in a log yet.
        [Theory]
        [InlineData("waiting for user response to SynchronizingCloud \"pendingcloudsessions\"", "continues with user response \"IgnorePendingCloudSessions\"")]
        [InlineData("waiting for user response to SynchronizingCloud \"syncfailed\"", "continues with user response \"IgnoreCloud\"")]
        [InlineData("waiting for user response to SynchronizingCloud \"cloudconflict\"", "continues with user response \"KeepLocal\"")]
        [InlineData("waiting for user response to SynchronizingCloud \"\"", "continues with user response \"IgnoreCloud\"")]
        public void AQuestionAboutCloudSavesIsRememberedThoughAnsweredAtOnce(string asks, string answered)
        {
            Look(0, Line(asks) + Line(answered) + Line("changed task to CreatingProcess with \"\""));
            Assert.Equal((true, true), (_log.AskedAboutCloud, _log.StartsProgram));
        }

        [Fact]
        public void ACloudStepThatWaitedWasAQuestion()
        {
            Look(0, Waits("SynchronizingCloud"));
            Look(3);
            Look(4, Goes("SynchronizingCloud"));
            Assert.True(_log.AskedAboutCloud);
        }

        [Fact]
        public void AnotherStepsAnswerIsNoQuestionAboutCloudSaves()
        {
            Look(0, Waits("ShowEula"));
            Look(9, Line("continues with user response \"EulaAccepted\""));
            Assert.False(_log.AskedAboutCloud);
        }

        [Fact]
        public void OnlyWhatIsWrittenAfterTheMarkIsReadLineByLine()
        {
            var path = Path.Combine(Path.GetTempPath(), "scarlett-log-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                Assert.Null(LogTail.FromEndOrNull(path));
                var fresh = LogTail.FromEnd(path);
                Assert.Equal("", fresh.ReadNew());
                File.WriteAllText(path, "old\n");
                Assert.Equal("old\n", fresh.ReadNew()); // not there at the mark: all of it is new

                var log = LogTail.FromEnd(path);
                using (var steam = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                {
                    void Write(string text) { steam.Write(Encoding.UTF8.GetBytes(text)); steam.Flush(); }
                    Write("one\ntw");
                    Assert.Equal("one\n", log.ReadNew());
                    Assert.Equal("", log.ReadNew());
                    Write("o\n");
                    Assert.Equal("two\n", log.ReadNew());
                    Assert.False(log.StartedAnew);
                }
                File.WriteAllText(path, "anew\n"); // Steam started the log again
                Assert.Equal("anew\n", log.ReadNew());
                Assert.True(log.StartedAnew);
                Assert.Equal("", log.ReadNew());
                Assert.False(log.StartedAnew);
            }
            finally { File.Delete(path); }
        }
    }
}
