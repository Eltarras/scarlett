using Scarlett.Services.Downloads;
using Scarlett.Services.Sleep;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class DownloadQueueTests
    {
        private static QueueEntry Queued(bool held = false) => new(DownloadState.Queued, Started: false, held, CanPause: true);
        private static QueueEntry Started(DownloadState state, bool canPause = true) => new(state, Started: true, Held: false, canPause);

        [Fact]
        public void OneRunsAtATimeAndPausingOneByItselfStartsTheNext()
        {
            Assert.Equal(-1, DownloadQueue.Next(new[] { Started(DownloadState.Downloading), Queued() }));
            Assert.Equal(-1, DownloadQueue.Next(new[] { Started(DownloadState.Installing), Queued() }));
            Assert.Equal(1, DownloadQueue.Next(new[] { Started(DownloadState.Paused), Queued(), Queued() }));
            Assert.Equal(1, DownloadQueue.Next(new[] { Started(DownloadState.WaitingForGame, canPause: false), Queued() }));
        }

        [Fact]
        public void AfterPauseAllNothingStartsUntilLetGo()
        {
            Assert.Equal(-1, DownloadQueue.Next(new[] { Started(DownloadState.Paused), Queued(held: true), Queued(held: true) }));
            // A game installed afterwards isn't held with them.
            Assert.Equal(2, DownloadQueue.Next(new[] { Started(DownloadState.Paused), Queued(held: true), Queued() }));
        }

        [Fact]
        public void TheButtonPausesWhileAnythingCanBePaused()
        {
            Assert.False(DownloadQueue.ResumesAll(new QueueEntry[0]));
            Assert.False(DownloadQueue.ResumesAll(new[] { Started(DownloadState.Downloading), Queued() }));
            Assert.False(DownloadQueue.ResumesAll(new[] { Started(DownloadState.Paused), Started(DownloadState.Starting) }));
            // The current one is installing, which can't be paused, but the queue behind it can be held.
            Assert.False(DownloadQueue.ResumesAll(new[] { Started(DownloadState.Installing), Queued() }));
            Assert.False(DownloadQueue.ResumesAll(new[] { Started(DownloadState.Downloading, canPause: false) }));
        }

        [Fact]
        public void TheButtonResumesOnceEverythingIsPausedOrHeld()
        {
            Assert.True(DownloadQueue.ResumesAll(new[] { Started(DownloadState.Paused), Queued(held: true) }));
            Assert.True(DownloadQueue.ResumesAll(new[] { Queued(held: true) }));
            // Steam's download goes on, as Scarlett can't pause it: the others can still be resumed.
            Assert.True(DownloadQueue.ResumesAll(new[] { Started(DownloadState.Downloading, canPause: false), Queued(held: true) }));
        }

        [Fact]
        public void AfterResumeAllThePausedOnesGoOnOneAtATimeInTheirOrder()
        {
            var turn = Started(DownloadState.Paused) with { InTurn = true };
            // Two paused (Download now paused the first): only the first goes on, the queue behind them waits.
            Assert.Equal(0, DownloadQueue.Next(new[] { turn, turn, Queued() }));
            Assert.Equal(-1, DownloadQueue.Next(new[] { Started(DownloadState.Downloading), turn, Queued() }));
            Assert.Equal(0, DownloadQueue.Next(new[] { turn, Queued() }));
            // One the player paused by itself afterwards is passed over.
            Assert.Equal(1, DownloadQueue.Next(new[] { Started(DownloadState.Paused), turn }));
            // Waiting its turn is something Pause all can pause, and work to stay awake for.
            Assert.False(DownloadQueue.ResumesAll(new[] { Started(DownloadState.Downloading, canPause: false), turn }));
            Assert.Equal(DownloadState.Queued, DownloadQueue.WorkState(turn));
        }

        [Fact]
        public void PauseAllHasNothingToPauseWithOnlySteam()
        {
            Assert.False(DownloadQueue.PausesAny(new[] { Started(DownloadState.Downloading, canPause: false), Started(DownloadState.WaitingForGame, canPause: false) }));
            Assert.True(DownloadQueue.PausesAny(new[] { Started(DownloadState.Downloading, canPause: false), Queued() }));
        }

        [Fact]
        public void AHeldQueueDoesNotKeepTheDeviceAwakeInDownloadMode()
        {
            static bool Awake(params QueueEntry[] jobs) => SleepModeDecision.IsDownloadMode(jobs.Select(job => DownloadQueue.WorkState(job).ToString()));
            Assert.False(Awake(Started(DownloadState.Paused), Queued(held: true)));
            Assert.True(Awake(Started(DownloadState.Paused), Queued()));
            Assert.True(Awake(Started(DownloadState.Downloading), Queued(held: true)));
        }

        [Fact]
        public void PauseAllHoldsAnUpdateThatWaitsForItsTurn()
        {
            // The queue let it start, but it waits for its game or for a free turn, and takes that by itself.
            var waits = Started(DownloadState.Queued) with { Waits = true };
            Assert.Equal(-1, DownloadQueue.Next(new[] { waits }));
            Assert.True(DownloadQueue.PausesAny(new[] { waits }));
            Assert.True(DownloadQueue.PausesAny(new[] { waits with { State = DownloadState.WaitingForGame } }));
            Assert.Equal(DownloadState.Queued, DownloadQueue.WorkState(waits));

            var held = waits with { Held = true };
            Assert.False(DownloadQueue.PausesAny(new[] { held }));
            Assert.True(DownloadQueue.ResumesAll(new[] { held }));
            Assert.Equal(DownloadState.Paused, DownloadQueue.WorkState(held));
        }

        [Fact]
        public void TheListPutsWhatRunsFirstThenTheQueueAsItStands()
        {
            var states = new Dictionary<string, DownloadState>
            {
                ["a"] = DownloadState.Paused, ["b"] = DownloadState.Queued, ["c"] = DownloadState.Downloading, ["d"] = DownloadState.Queued,
            };
            Assert.Equal(new[] { "c", "a", "b", "d" }, DownloadQueue.Listed(new[] { "a", "b", "c", "d" }, id => states[id]));
            // Moved up: the same downloads, listed in another order.
            Assert.Equal(new[] { "c", "a", "d", "b" }, DownloadQueue.Listed(new[] { "a", "d", "b", "c" }, id => states[id]));
        }
    }
}
