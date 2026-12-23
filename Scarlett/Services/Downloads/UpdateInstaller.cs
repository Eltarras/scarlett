using Scarlett.Models;
using Scarlett.Services.Power;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Downloads
{
    /// <summary>
    /// An update of an installed game: the store's own way of doing it, kept back until the game is closed. A game that runs,
    /// is suspended in Quick Resume or is just starting is never updated, and while the update waits for that the other
    /// downloads go on; it then takes its turn when none of them runs. The launch looks at <see cref="DownloadJob.Begun"/>
    /// the other way round, so the two never overlap (both decide on the UI thread).
    /// </summary>
    internal sealed class UpdateInstaller(Game game, IInstaller inner) : IInstaller
    {
        /// <summary>A launch cancelled on the loading screen may still go through, so one counts for a while after it was seen.</summary>
        private static readonly TimeSpan LaunchCounts = TimeSpan.FromSeconds(60);
        private DateTime? _launchSeen;
        private bool _paused;

        public bool CanPause => inner.CanPause;

        public async Task RunAsync(DownloadJob job, Action report, CancellationToken ct)
        {
            job.State = DownloadState.Starting; // its place in the queue is taken while the processes are looked through
            job.Message = null;
            bool said = false;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                bool open = Open();
                if (!open)
                {
                    bool files = await Task.Run(() => FilesInUse(game), ct);
                    open = Open() || files;
                }
                // From here to the store's first step nothing is awaited: no launch and no other download comes between.
                if (!open && !_paused && !Launching() && DownloadManager.MayBegin(job)) break;
                if (_paused) job.State = DownloadState.Paused;
                else if (open)
                {
                    if (!said) { said = true; DebugLogger.Log($"[Updates] {job.Title} waits for the game to close"); }
                    job.WaitingFor = game.Name;
                    job.WaitingForSuspended = QuickResume.IsSuspended(game.Key);
                    job.State = DownloadState.WaitingForGame;
                }
                else
                {
                    job.WaitingFor = null;
                    job.State = DownloadState.Queued;
                }
                report();
                await Task.Delay(open ? 5000 : 2000, ct);
            }
            job.WaitingFor = null;
            job.WaitingForSuspended = false;
            job.Begun = true;
            job.State = DownloadState.Starting; // the slot is its own before the store has done anything
            await inner.RunAsync(job, report, ct);
        }

        /// <summary>The game is running or suspended: known without looking through the processes.</summary>
        private bool Open() => PowerService.ForegroundGame?.Key == game.Key || QuickResume.IsSuspended(game.Key);

        /// <summary>A game is starting (this one, for all that is known here).</summary>
        private bool Launching()
        {
            if (SteamInstaller.GameLaunching?.Invoke() == true) _launchSeen = DateTime.UtcNow;
            return _launchSeen is { } seen && (DateTime.UtcNow - seen).Duration() < LaunchCounts;
        }

        /// <summary>
        /// Something of the game's still runs. Epic's downloader swaps the files itself, so there anything started from the
        /// game's folder counts; the other stores look after that on their own.
        /// </summary>
        private static bool FilesInUse(Game game) =>
            game.Source == GameSource.Epic ? PowerService.GameProcessIds(game).Any() : PowerService.IsGameRunning(game);

        public void Pause(DownloadJob job)
        {
            _paused = true;
            if (job.Begun) inner.Pause(job);
        }

        public void Resume(DownloadJob job)
        {
            _paused = false;
            if (job.Begun) inner.Resume(job);
        }

        public void Cancel(DownloadJob job) { if (job.Begun) inner.Cancel(job); }
    }
}
