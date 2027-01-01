using Scarlett.Models;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;
using static Scarlett.Services.QuickResumeJournal;
using Sample = Scarlett.Services.ResumeHealth.Sample;

namespace Scarlett.Tests
{
    public sealed class QuickResumeRecoveryTests : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("Scarlett-Resume-").FullName;
        private QuickResumeJournal Journal => new(_root);
        private readonly SuspendedGame _game = new()
        {
            Name = "Game", Key = "steam:1", At = DateTime.UtcNow, WindowPid = 7, WindowStart = 123,
            Pids = new() { 7, 8 }, Starts = new() { 123, 456 }, FrozenForSleep = true
        };

        private QuickResumeJournal.Record Start()
        {
            Assert.True(Journal.Begin(_game, 7, new[] { new ProcessId(7, 123), new ProcessId(8, 456) }));
            return Read();
        }

        private QuickResumeJournal.Record Read()
        {
            var record = Assert.Single(Journal.Read(out var damaged));
            Assert.False(damaged);
            return record;
        }

        [Fact]
        public void RunningWindowWithAnUnreadableHelperCannotKeepAStaleCloseAction()
        {
            Start();
            Assert.True(Journal.Mark(_game, Phase.Releasing));
            var games = new List<SuspendedGame> { _game };
            Assert.Equal(Result.Uncertain, Reconcile(Read(), games, p => p.Pid == 7 ? Observation.Running : Observation.Unknown));
            Assert.Empty(games);
            Assert.Equal(Phase.Releasing, Read().State);
        }

        [Fact]
        public void OldSettingsForAnExitedLaunchDoNotBlockRecoveryOfTheNewOne()
        {
            var record = Start();
            var old = new SuspendedGame { JournalId = Guid.NewGuid(), Key = _game.Key, Pids = new() { 7 }, Starts = new() { 10 } };
            var games = new List<SuspendedGame> { old };
            Assert.Equal(Result.Restored, Reconcile(record, games, p => p.Start == 10 ? Observation.Gone : Observation.Frozen));
            Assert.Equal(record.Id, Assert.Single(games).JournalId);
        }

        [Theory]
        [InlineData((int)Observation.Unknown)]
        [InlineData((int)Observation.Running)]
        [InlineData((int)Observation.Frozen)]
        public void RecoveryLeavesConflictingLiveOrUnverifiedLaunchAlone(int status)
        {
            var record = Start();
            var old = new SuspendedGame { JournalId = Guid.NewGuid(), Key = _game.Key, Pids = new() { 7 }, Starts = new() { 10 } };
            var games = new List<SuspendedGame> { old };
            Assert.Equal(Result.Uncertain, Reconcile(record, games, p => p.Start == 10 ? (Observation)status : Observation.Frozen));
            Assert.Same(old, Assert.Single(games));
        }

        [Fact]
        public void FrozenHelperAloneMustNotBeOfferedAsTheGame()
        {
            var record = Start();
            var games = new List<SuspendedGame>();
            Assert.Equal(Result.Uncertain, Reconcile(record, games, p => p.Pid == 7 ? Observation.Running : Observation.Frozen));
            Assert.Empty(games);
        }

        [Fact]
        public void DamagedOrMismatchedSettingsCannotClaimAnotherGameById()
        {
            var record = Start();
            var other = new SuspendedGame { JournalId = record.Id, Key = "another" };
            var games = new List<SuspendedGame> { other };
            Assert.Equal(Result.Uncertain, Reconcile(record, games, _ => Observation.Gone));
            Assert.Same(other, Assert.Single(games));
        }

        [Fact]
        public void RecoveryRemembersThreadsStoppedIndividuallyOnTheExperimentalChannel()
        {
            Start();
            _game.Threads.Add(42);
            Assert.True(Journal.Mark(_game, Phase.Held));
            var games = new List<SuspendedGame>();
            Assert.Equal(Result.Restored, Reconcile(Read(), games, _ => Observation.Frozen));
            Assert.Equal(_game.Threads, Assert.Single(games).Threads);
        }

        [Fact]
        public void CrashBeforeAnyFreezeDoesNotCreateACard()
        {
            var games = new List<SuspendedGame>();
            Assert.Equal(Result.Retired, Reconcile(Start(), games, _ => Observation.Running));
            Assert.Empty(games);
        }

        [Theory]
        [InlineData((int)Phase.Preparing)]
        [InlineData((int)Phase.Held)]
        [InlineData((int)Phase.Releasing)]
        public void InterruptedOperationRecoversOnlyStillFrozenProcesses(int phase)
        {
            Start();
            if ((Phase)phase != Phase.Preparing) Assert.True(Journal.Mark(_game, (Phase)phase));
            var record = Read();
            Assert.Equal((Phase)phase, record.State);
            var games = new List<SuspendedGame>();
            Observation Probe(ProcessId p) => p.Pid == 7 ? Observation.Frozen : Observation.Running;
            Assert.Equal(Result.Restored, Reconcile(record, games, Probe));
            var restored = Assert.Single(games);
            Assert.Equal(new[] { 7 }, restored.Pids);
            Assert.Equal(new long[] { 123 }, restored.Starts);
            Assert.Equal(7, restored.WindowPid);
            Assert.False(restored.Paused);
            Assert.True(restored.FrozenForSleep);
            Assert.Equal(Result.Unchanged, Reconcile(record, games, Probe));
            Assert.Single(games);
        }

        [Fact]
        public void CrashBetweenThawAndSettingsFlushRemovesOnlyTheMatchingStaleEntry()
        {
            Start();
            Assert.True(Journal.Mark(_game, Phase.Releasing));
            var other = new SuspendedGame { JournalId = Guid.NewGuid(), Key = _game.Key };
            var games = new List<SuspendedGame> { _game, other };
            Assert.Equal(Result.Retired, Reconcile(Read(), games, _ => Observation.Running));
            Assert.Same(other, Assert.Single(games));
        }

        [Fact]
        public void RecycledPidIsGoneAndAccessDeniedDoesNotDropTheCard()
        {
            var record = Start();
            var games = new List<SuspendedGame> { _game };
            Assert.Equal(Result.Uncertain, Reconcile(record, games, _ => Observation.Unknown));
            Assert.Same(_game, Assert.Single(games));
            Assert.Equal(Result.Retired, Reconcile(record, games, _ => Observation.Gone));
            Assert.Empty(games);
        }

        [Fact]
        public void NoDoubleOwnershipOfAProcessOrTitle()
        {
            var record = Start();
            var games = new List<SuspendedGame> { new() { Key = "other", Pids = new() { 7 } } };
            Assert.Equal(Result.Uncertain, Reconcile(record, games, _ => Observation.Frozen));
            games[0] = new SuspendedGame { Key = _game.Key };
            Assert.Equal(Result.Uncertain, Reconcile(record, games, _ => Observation.Frozen));
            Assert.Single(games);
        }

        [Fact]
        public void FailedPublishKeepsLastCompleteRecordAndDoesNotTouchGameFiles()
        {
            var record = Start();
            var save = Path.Combine(_root, "game.sav");
            File.WriteAllText(save, "player edits");
            var path = Directory.GetFiles(_root, "*.qr").Single();
            Directory.CreateDirectory(path + ".tmp");
            Assert.False(Journal.Mark(_game, Phase.Held));
            Assert.Equal(record.Id, Read().Id);
            Assert.Equal(Phase.Preparing, Read().State);
            Assert.Equal("player edits", File.ReadAllText(save));
            Assert.False(new QuickResumeJournal(save).Begin(_game, 7, record.Processes));
            Assert.Equal("player edits", File.ReadAllText(save));
        }

        [Fact]
        public void RetryNeverResumesAnUnverifiedOrAlreadyReleasedProcess()
        {
            var done = new HashSet<ProcessId>();
            var id = new ProcessId(7, 123);
            int attempts = 0;
            bool Release(ProcessId _) => ++attempts == 2;
            Assert.False(RetryProcess(id, done, _ => Observation.Unknown, Release));
            Assert.False(RetryProcess(id, done, _ => Observation.Frozen, Release));
            Assert.True(RetryProcess(id, done, _ => Observation.Frozen, Release));
            Assert.True(RetryProcess(id, done, _ => Observation.Frozen, Release));
            Assert.True(RetryProcess(new ProcessId(8, 456), done, _ => Observation.Running, Release));
            Assert.True(RetryProcess(new ProcessId(9, 789), done, _ => Observation.Gone, Release));
            Assert.Equal(2, attempts);
        }

        [Fact]
        public void RecoveredCloseRequiresPositiveEvidenceOfSuspension()
        {
            Assert.True(VerifiedForClose(_game, _ => Observation.Frozen));
            Assert.False(VerifiedForClose(_game, _ => Observation.Unknown));
            Assert.False(VerifiedForClose(_game, p => p.Pid == 7 ? Observation.Running : Observation.Frozen));
            Assert.False(VerifiedForClose(_game, p => p.Pid == 7 ? Observation.Gone : Observation.Frozen));
        }

        [Fact]
        public void FailedHeldWriteDoesNotEraseSavedThreads()
        {
            Start();
            _game.Threads.Add(42);
            Directory.CreateDirectory(Directory.GetFiles(_root, "*.qr").Single() + ".tmp");
            Assert.False(Journal.Mark(_game, Phase.Held));
            var games = new List<SuspendedGame> { _game };
            Assert.Equal(Result.Unchanged, Reconcile(Read(), games, _ => Observation.Frozen));
            Assert.Equal(new[] { 42 }, Assert.Single(games).Threads);
        }

        [Fact]
        public void WindowlessRunningProcessIsNotAForceCloseTarget()
        {
            _game.WindowPid = 0;
            _game.WindowStart = 0;
            var record = Start() with { WindowPid = 0 };
            var games = new List<SuspendedGame> { _game };
            Assert.Equal(Result.Uncertain, Reconcile(record, games, p =>
                p.Pid == 7 ? Observation.Running : Observation.Unknown));
            Assert.Empty(games);
        }

        [Fact]
        public void PartialReleaseKeepsOnlyTheFrozenHelperForRetry()
        {
            Start();
            Assert.True(Journal.Mark(_game, Phase.Releasing));
            var games = new List<SuspendedGame> { _game };
            var retry = new List<SuspendedGame>();
            Assert.Equal(Result.Uncertain, Reconcile(Read(), games, p =>
                p.Pid == 7 ? Observation.Running : Observation.Frozen, retry.Add));
            Assert.Empty(games);
            var helper = Assert.Single(retry);
            Assert.Equal(new[] { 8 }, helper.Pids);
            Assert.Equal(new long[] { 456 }, helper.Starts);
            Assert.Equal(0, helper.WindowPid);
            Assert.Equal(_game.JournalId, helper.JournalId);
        }

        [Fact]
        public void DamageAndPartialFilesCannotBeReplayedOrDestroyAnotherGame()
        {
            Start();
            var file = Directory.GetFiles(_root, "*.qr").Single();
            var bytes = File.ReadAllBytes(file);
            bytes[^3] ^= 1;
            File.WriteAllBytes(file, bytes);
            File.WriteAllText(file + ".tmp", "partial");
            var valid = new SuspendedGame { Key = "other", Name = "Other" };
            Assert.True(Journal.Begin(valid, 0, new[] { new ProcessId(12, 123) }));
            Assert.Equal(valid.JournalId, Assert.Single(Journal.Read(out var damaged)).Id);
            Assert.True(damaged);
            Journal.Forget(valid.JournalId);
            Assert.True(File.Exists(file));
            Assert.Empty(Journal.Read(out _));
        }

        [Fact]
        public void InvalidIdentitiesNeverAuthorizeAFreeze()
        {
            Assert.False(Journal.Begin(_game, 7, new[] { new ProcessId(7, 0) }));
            Assert.False(Journal.Begin(_game, 7, new[] { new ProcessId(8, 1) }));
            Assert.False(Journal.Begin(_game, 7, new[] { new ProcessId(7, 1), new ProcessId(7, 2) }));
            Assert.Empty(Journal.Read(out _));
        }

        [Fact]
        public void HealthAndJournalIdentitySurviveSettingsRoundTripButWakeTriggerDoesNot()
        {
            Start();
            _game.CheckAfterWake = true;
            var data = new ScarlettSettingsData();
            data.Suspended.Add(_game);
            data.QuickResumeHealth[_game.Key] = new ResumeHealth { Last = Sample.Timeout, ConsecutiveTimeouts = 2 };
            var context = ScarlettJsonContext.Default.ScarlettSettingsData;
            var copy = JsonSerializer.Deserialize(JsonSerializer.Serialize(data, context), context)!;
            Assert.Equal(_game.JournalId, Assert.Single(copy.Suspended).JournalId);
            Assert.False(copy.Suspended[0].CheckAfterWake);
            Assert.True(copy.QuickResumeHealth[_game.Key].RecommendExclusion);
            Assert.Empty(copy.QuickResumeExcluded);
        }

        [Fact]
        public void OnlyTwoTimeoutsInOneWakeCountAsAFailedCheck()
        {
            Assert.Equal(Sample.Timeout, ResumeHealth.Evaluate(Sample.Timeout, Sample.Timeout));
            Assert.Equal(Sample.Answered, ResumeHealth.Evaluate(Sample.Timeout, Sample.Answered));
            Assert.Equal(Sample.Unknown, ResumeHealth.Evaluate(Sample.Answered, Sample.Timeout));
            Assert.Equal(Sample.Unknown, ResumeHealth.Evaluate(Sample.Timeout, Sample.Unknown));
            Assert.Equal(Sample.Ended, ResumeHealth.Evaluate(Sample.Timeout, Sample.Ended));
        }

        [Fact]
        public void RecommendOnlyAfterRepeatedFailuresAndClearOnRecovery()
        {
            var h = new ResumeHealth();
            var now = DateTime.UtcNow;
            Assert.True(h.Record(Sample.Timeout, now));
            Assert.False(h.RecommendExclusion);
            Assert.False(h.Record(Sample.Unknown, now.AddMinutes(1)));
            Assert.Equal(now, h.CheckedUtc);
            h.Record(Sample.Ended, now.AddMinutes(2));
            Assert.False(h.RecommendExclusion);
            h.Record(Sample.Timeout, now.AddMinutes(3));
            Assert.True(h.RecommendExclusion);
            h.Record(Sample.Answered, now.AddMinutes(4));
            Assert.False(h.RecommendExclusion);
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
