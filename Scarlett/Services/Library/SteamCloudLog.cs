using System;
using System.Text.RegularExpressions;

namespace Scarlett.Services.Library
{
    /// <summary>What is known about a game's cloud saves while Steam starts it.</summary>
    internal enum CloudSaves
    {
        /// <summary>Nothing, or nothing to be sure of.</summary>
        Unknown,
        /// <summary>Steam has been comparing them with the cloud for a while.</summary>
        Checking,
        /// <summary>Steam compared them at this start, had no question and went on.</summary>
        UpToDate,
        /// <summary>Steam went on without having reached the cloud.</summary>
        NotChecked,
        /// <summary>Steam said it doesn't sync this game.</summary>
        NotSynced,
    }

    /// <summary>What became of the upload after a game closed.</summary>
    internal enum CloudUpload
    {
        /// <summary>Not clear yet: look again.</summary>
        Watching,
        /// <summary>Done, not needed, or not to be told. There is nothing to say.</summary>
        Over,
        /// <summary>It failed, or began and never came to an end.</summary>
        Failed,
    }

    /// <summary>
    /// What Steam writes about one game's cloud saves (logs\cloud_log.txt), at its start and after it closed:
    /// <code>
    /// [2026-12-24 00:47:38] [AppID 504230] Starting sync (down,)
    /// [2026-12-24 00:47:38] [AppID 504230] Successfully synced to ChangeNumber 0
    /// </code>
    /// The log isn't documented, so only what is known counts: a line not known here never makes saves "up to date" and never
    /// makes an upload "failed". It is only read: nothing here syncs, tries again or touches a save.
    /// </summary>
    internal sealed class SteamCloudLog
    {
        /// <summary>How long Steam must have been checking before that is said: most checks are over by then.</summary>
        internal static readonly TimeSpan SaidAfter = TimeSpan.FromSeconds(2);

        /// <summary>The time between two looks after a game closed.</summary>
        internal static readonly TimeSpan Pace = TimeSpan.FromSeconds(2);

        /// <summary>
        /// Looks in a row without a new line about the game: after a result, for it to be the last word (Steam may have
        /// synced during the game too, and starts once more as it closes), without one, to stop waiting for it, and in all.
        /// Looks and not time, so a sleep in between doesn't count.
        /// </summary>
        internal const int Settled = 5, GivenUp = 30, AtMost = 300;

        private const RegexOptions Plain = RegexOptions.CultureInvariant;
        private static readonly Regex Tagged = new(@"\[AppID (\d+)\] (.*)", Plain);
        private static readonly Regex Starting = new(@"^Starting sync \(([^)]*)\)", Plain);
        private static readonly Regex FailedFor = new(@"^(?:Failed sync for|BYieldingBuildFileListToSync Failed for) '([^']*)'(.*)", Plain);
        private static readonly Regex Synced = new(@"^Successfully synced to ChangeNumber \d+", Plain);
        private static readonly Regex Uploaded = new(@"^Upload complete(?: in build list|, result (\w+))", Plain);
        private static readonly Regex OtherDevices = new(@"^BYieldingAppLaunchIntent returned [1-9]\d* pending remote operations", Plain);

        private enum Down { None, Checking, Ended, Synced, Offline, Disabled, Unclear }
        private enum Up { None, Uploading, Done, Failed, Unclear }

        private readonly string _appId;
        private readonly Func<string> _readNew;
        private readonly Func<bool> _startedAnew;
        private readonly Func<bool> _hasCloud;
        private readonly object _gate = new();
        private bool? _applies;
        private Down _down;
        private DateTime _checkingSince;
        private bool _otherDevices;
        private Up _up;
        private int _looks, _quiet;
        private bool _lost;

        /// <param name="readNew">What Steam wrote into its log since the last call (<see cref="LogTail"/>).</param>
        /// <param name="startedAnew">Whether the log was started anew before that: lines may be missing.</param>
        /// <param name="hasCloud">The game has Steam Cloud and Steam shows its state. Asked at the first look, off the UI thread.</param>
        public SteamCloudLog(string appId, Func<string> readNew, Func<bool> startedAnew, Func<bool> hasCloud)
        {
            _appId = appId;
            _readNew = readNew;
            _startedAnew = startedAnew;
            _hasCloud = hasCloud;
        }

        /// <summary>One look while Steam starts the game. Steam's launch log must have been looked at just before.</summary>
        /// <param name="asked">Steam asked the player about the saves at this start, whatever the answer (<see cref="SteamLaunchLog.AskedAboutCloud"/>).</param>
        /// <param name="wentOn">Steam is past them and starts the game's program (<see cref="SteamLaunchLog.StartsProgram"/>).</param>
        public CloudSaves LookAtStart(DateTime now, bool asked, bool wentOn)
        {
            lock (_gate)
            {
                if (!Applies) return CloudSaves.Unknown;
                string text = _readNew();
                // A new log has every line since it began: what was said before it is left out, and a check in it counts.
                if (_startedAnew()) { _down = Down.None; _otherDevices = false; }
                foreach (var line in text.Split('\n'))
                    if (About(line) is { } said) AtStart(said, now);
                // It has a card of its own, and what the player chose may leave the saves as they were.
                if (asked) return CloudSaves.Unknown;
                return _down switch
                {
                    Down.Disabled => CloudSaves.NotSynced,
                    Down.Checking when !wentOn && now - _checkingSince >= SaidAfter => CloudSaves.Checking,
                    // The success alone isn't enough: another device that hasn't sent its saves yet can come up after it.
                    Down.Synced when wentOn && !_otherDevices => CloudSaves.UpToDate,
                    Down.Offline when wentOn => CloudSaves.NotChecked,
                    _ => CloudSaves.Unknown,
                };
            }
        }

        private void AtStart(string said, DateTime now)
        {
            if (Starting.Match(said) is { Success: true } start)
            {
                if (Has(start, "Sync Disabled")) _down = Down.Disabled;
                else if (Has(start, "down")) { _down = Down.Checking; _checkingSince = now; }
                else if (Has(start, "up") && _down is (Down.Checking or Down.Ended)) _down = Down.Unclear; // a success is this one's from here on
            }
            else if (OtherDevices.IsMatch(said)) _otherDevices = true;
            else if (_down is Down.None or Down.Disabled) return; // Steam says "Failed" after "Sync Disabled" too
            else if (Synced.IsMatch(said)) { if (_down is Down.Checking or Down.Ended) _down = Down.Synced; }
            else if (FailedFor.Match(said) is { Success: true } failed)
            {
                if (!Has(failed, "down"))
                {
                    // Newer saves here that couldn't be sent.
                    if (Has(failed, "up") && _down == Down.Synced) _down = Down.Unclear;
                    return;
                }
                string why = failed.Groups[2].Value;
                if (why.Contains("[login=false]") || why.Contains("[offlineMode=true]")) _down = Down.Offline;
                else if (_down != Down.Offline) _down = Down.Unclear;
            }
            else if (Ended(said) && _down == Down.Checking) _down = Down.Ended;
        }

        /// <summary>One look after the game closed (<see cref="Pace"/> apart). The first takes in all since its start.</summary>
        public CloudUpload LookAfterwards()
        {
            lock (_gate)
            {
                if (!Applies) return CloudUpload.Over;
                bool news = false;
                string text = _readNew();
                _lost |= _startedAnew();
                foreach (var line in text.Split('\n'))
                {
                    if (About(line) is not { } said) continue;
                    news = true;
                    Afterwards(said);
                }
                if (_lost) return CloudUpload.Over;
                _looks++;
                _quiet = news ? 0 : _quiet + 1;
                if (_quiet < (_up is Up.None or Up.Uploading ? GivenUp : Settled) && _looks < AtMost) return CloudUpload.Watching;
                return _up is Up.Failed or Up.Uploading ? CloudUpload.Failed : CloudUpload.Over;
            }
        }

        private void Afterwards(string said)
        {
            if (Starting.Match(said) is { Success: true } start)
            {
                if (Has(start, "Sync Disabled")) _up = Up.Unclear;
                else if (Has(start, "up")) _up = Up.Uploading;
            }
            else if (_up is Up.None or Up.Unclear) return;
            else if (Uploaded.Match(said) is { Success: true } uploaded)
                _up = !uploaded.Groups[1].Success || uploaded.Groups[1].Value == "OK" ? Up.Done : Up.Failed;
            else if (FailedFor.Match(said) is { Success: true } failed) { if (Has(failed, "up")) _up = Up.Failed; }
            else if (_up != Up.Uploading) return;
            else if (Synced.IsMatch(said)) _up = Up.Done;
            else if (Ended(said)) _up = Up.Unclear;
        }

        /// <summary>Steam keeps its list of the game's files at the end of every sync, however it went.</summary>
        private static bool Ended(string said) => said.StartsWith("YldWriteCacheDirectoryToFile", StringComparison.Ordinal);

        /// <summary>Whether a sync is of this kind: "AC Exit,Sync Disabled," or "up,AC Exit," are lists.</summary>
        private static bool Has(Match sync, string kind) => Array.IndexOf(sync.Groups[1].Value.Split(','), kind) >= 0;

        private string? About(string line) =>
            Tagged.Match(line) is { Success: true } m && m.Groups[1].Value == _appId ? m.Groups[2].Value.TrimEnd('\r') : null;

        private bool Applies => _applies ??= _hasCloud();
    }
}
