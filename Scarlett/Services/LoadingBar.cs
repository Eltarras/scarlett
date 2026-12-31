using System;

namespace Scarlett.Services
{
    internal enum LoadingBarShows
    {
        /// <summary>What Windows or a launcher says is done.</summary>
        Progress,
        /// <summary>The time so far, against what this game usually takes.</summary>
        Time,
        /// <summary>Only that something goes on: a line that keeps moving.</summary>
        Line,
    }

    /// <param name="At">How full the bar is, 0 to 1. Nothing for the line.</param>
    /// <param name="Next">How full it is <see cref="LoadingBar.Ahead"/> from now, if all goes on as it does.</param>
    /// <param name="Still">Something waits for the player: nothing moves.</param>
    internal readonly record struct LoadingBarLook(LoadingBarShows Shows, double At = 0, double Next = 0, bool Still = false);

    /// <summary>
    /// The bar of the loading screen's quieter look (<see cref="ExperimentalFeature.LoadingScreenLook"/>) during one start.
    /// Reported progress comes first. Otherwise a game whose usual time is known fills the bar over that time, and any other
    /// has the moving line. No WinUI here.
    /// </summary>
    /// <param name="usual">What this game usually takes, in seconds (<see cref="LoadingTime.Usual"/>); null when that isn't known.</param>
    internal sealed class LoadingBar(int? usual)
    {
        /// <summary>A start that takes longer than usual waits here until the game is up.</summary>
        internal const double Waits = 0.95;

        /// <summary>
        /// The bar is drawn this far ahead of each look. Without a next look (the PC sleeps, or stands still) it stops there
        /// by itself.
        /// </summary>
        internal static readonly TimeSpan Ahead = TimeSpan.FromSeconds(2);

        private TimeSpan _last, _counted;
        private bool _still, _updated;

        /// <summary>One look at the start.</summary>
        /// <param name="sincePlay">The time since Play, with everything in it.</param>
        /// <param name="done">How far Windows or a launcher says it is.</param>
        public LoadingBarLook Look(TimeSpan sincePlay, LaunchDoing doing, double? done)
        {
            var since = sincePlay - _last;
            _last = sincePlay;
            if (!_still && since > TimeSpan.Zero && since <= LaunchClock.Away) _counted += since;
            _still = doing == LaunchDoing.NeedsYou;
            // A start with an update in it isn't like the others: the usual time says nothing about the rest of it either.
            _updated |= done != null || doing == LaunchDoing.Updating;
            if (done is double fraction) return new(LoadingBarShows.Progress, Math.Clamp(fraction, 0, 1));
            if (_updated || usual is not > 0) return new(LoadingBarShows.Line, Still: _still);
            double at = Filled(_counted);
            return new(LoadingBarShows.Time, at, _still ? at : Filled(_counted + Ahead), _still);
        }

        /// <summary>The time until now isn't the start's: the player was asked something before it began.</summary>
        public void Skip(TimeSpan sincePlay) => _last = sincePlay;

        private double Filled(TimeSpan time) => Waits * Math.Min(1, time.TotalSeconds / usual!.Value);
    }
}
