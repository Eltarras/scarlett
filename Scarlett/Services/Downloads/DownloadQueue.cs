using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Downloads
{
    public enum DownloadState { Queued, WaitingForGame, Starting, Downloading, Installing, Paused, Done, Failed, Canceled }

    /// <summary>What the queue's rules need to know of a download (<see cref="DownloadQueue"/>).</summary>
    /// <param name="Started">Its installer has been started: it is past waiting its turn.</param>
    /// <param name="Held">Pause all left it where it was in the queue: it doesn't start until the player sets the queue going again.</param>
    /// <param name="CanPause">Its store lets Scarlett pause it (Steam doesn't).</param>
    /// <param name="InTurn">Paused, but Resume all was chosen: it goes on when its turn comes.</param>
    /// <param name="Waits">An update that has started but not begun: it waits for its game or for a free turn, and takes it by itself.</param>
    internal readonly record struct QueueEntry(DownloadState State, bool Started, bool Held, bool CanPause, bool InTurn = false, bool Waits = false);

    /// <summary>The download queue's decisions, kept free of WinUI and the stores so they can be tested on their own.</summary>
    internal static class DownloadQueue
    {
        /// <summary>
        /// The download to start, or to resume when it is paused, by its place in the queue; -1 while one is running or
        /// none may start. Several can be paused at once (Download now pauses the current one): after Resume all they go
        /// on one after the other, not together.
        /// </summary>
        public static int Next(IReadOnlyList<QueueEntry> jobs)
        {
            if (jobs.Any(j => Running(j.State))) return -1;
            for (int i = 0; i < jobs.Count; i++)
                if (Coming(jobs[i])) return i;
            return -1;
        }

        /// <summary>
        /// Whether "Pause all / Resume all" resumes: something is paused or held, and nothing is left that it could pause.
        /// A Steam download that can't be paused doesn't count, or the rest could never be resumed while it runs.
        /// </summary>
        public static bool ResumesAll(IReadOnlyList<QueueEntry> jobs) =>
            jobs.Any(j => j.State == DownloadState.Paused || (Waiting(j) || WaitsAgain(j)) && j.Held)
            && !PausesAny(jobs);

        /// <summary>Whether Pause all has anything to pause, or to hold in the queue.</summary>
        public static bool PausesAny(IReadOnlyList<QueueEntry> jobs) =>
            jobs.Any(j => Coming(j) || WaitsAgain(j) && !j.Held || j.CanPause && j.State is (DownloadState.Downloading or DownloadState.Starting));

        /// <summary>
        /// The download's state as the sleep flow should count it: one held by Pause all is paused, not work to stay
        /// awake for. Nothing would ever finish it, so download mode would keep the device up until the battery ran out.
        /// One that Resume all lets go on in its turn is queued.
        /// </summary>
        public static DownloadState WorkState(QueueEntry job) =>
            Coming(job) ? DownloadState.Queued : Waiting(job) || WaitsAgain(job) && job.Held ? DownloadState.Paused : job.State;

        /// <summary>The Downloads page's order: what is running first (the large card), then the queue as it stands.</summary>
        public static List<T> Listed<T>(IEnumerable<T> jobs, Func<T, DownloadState> state) =>
            jobs.OrderBy(j => Running(state(j)) ? 0 : 1).ToList();

        private static bool Running(DownloadState state) => state is DownloadState.Starting or DownloadState.Downloading or DownloadState.Installing;

        /// <summary>Starts, or goes on, by itself when its turn comes.</summary>
        private static bool Coming(QueueEntry job) => Waiting(job) ? !job.Held : job.State == DownloadState.Paused && job.InTurn;

        /// <summary>
        /// An update waiting for its turn though it has started (<see cref="QueueEntry.Waits"/>): it looks after its turn
        /// itself, so the queue doesn't start it, but Pause all holds it as it does the queued ones.
        /// </summary>
        private static bool WaitsAgain(QueueEntry job) => 
            job.Started && job.Waits && job.State is (DownloadState.Queued or DownloadState.WaitingForGame);

        private static bool Waiting(QueueEntry job) => !job.Started && job.State == DownloadState.Queued;
    }
}
