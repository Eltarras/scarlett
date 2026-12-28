using System;
using System.Text.RegularExpressions;

namespace Scarlett.Services.Library
{
    /// <summary>What Steam asks the player before it starts a game.</summary>
    internal enum SteamQuestion
    {
        None,
        /// <summary>To accept the game's license.</summary>
        License,
        /// <summary>Which version to play.</summary>
        Version,
        /// <summary>What to do about cloud saves: they differ, couldn't be synced, or another PC hasn't sent its own yet.</summary>
        CloudSaves,
        /// <summary>Anything else: a key to copy, the game running on another PC, a controller or VR headset it needs.</summary>
        Other,
    }

    /// <summary>
    /// What Steam waits for while it starts a game, from its own log (logs\console_log.txt). Its window can't tell: a
    /// license or a cloud save conflict is drawn inside Steam's main window when that is open, so no window opens
    /// (client of 22 December 2026). The log says it for each step of a start:
    /// <code>
    /// [2026-12-24 00:47:39] GameAction [AppID 322170, ActionID 1] : LaunchApp waiting for user response to ShowInterstitials ""
    /// [2026-12-24 00:47:39] GameAction [AppID 322170, ActionID 1] : LaunchApp continues with user response "ShowInterstitials"
    /// </code>
    /// Steam's own window answers some of these by itself at once, so a step counts as a question only once it has gone
    /// unanswered for a while. Steam's names for its steps aren't documented: one not known here still counts, later.
    /// </summary>
    internal sealed class SteamLaunchLog
    {
        /// <summary>How long a step must wait: one known to be a question, and any other.</summary>
        internal static readonly TimeSpan Known = TimeSpan.FromSeconds(2), Unknown = TimeSpan.FromSeconds(5);

        private static readonly Regex Step = new(@"GameAction \[AppID (\d+), ActionID \d+\] : LaunchApp (?:waiting for user response to (\w+))?",
            RegexOptions.CultureInvariant);

        private readonly string _appId;
        private readonly Func<string> _readNew;
        private string? _waitsFor;
        private DateTime _since;
        private string? _said;

        /// <param name="readNew">What Steam wrote into its log since the last call (<see cref="LogTail"/>).</param>
        public SteamLaunchLog(string appId, Func<string> readNew) { _appId = appId; _readNew = readNew; }

        /// <summary>One look at the log: what Steam is asking the player now.</summary>
        public SteamQuestion Look(DateTime now)
        {
            foreach (var line in _readNew().Split('\n'))
            {
                if (Step.Match(line) is not { Success: true } step || step.Groups[1].Value != _appId) continue;
                _waitsFor = step.Groups[2].Success ? step.Groups[2].Value : null;
                _since = now;
            }
            var question = _waitsFor == null ? SteamQuestion.None : Meaning(_waitsFor);
            if (question == SteamQuestion.None || now - _since < (question == SteamQuestion.Other ? Unknown : Known)) return SteamQuestion.None;
            // Only the step's name: what follows it in Steam's log can be the game's key.
            if (_said != _waitsFor) DebugLogger.Log($"[Launch] Steam waits for the player: {_said = _waitsFor}");
            return question;
        }

        private static SteamQuestion Meaning(string step) => step switch
        {
            "ShowEula" => SteamQuestion.License,
            "ShowLaunchOption" => SteamQuestion.Version,
            "SynchronizingCloud" => SteamQuestion.CloudSaves,
            // Steam at work, however long it takes.
            "CreatingProcess" or "ProcessingShaderCache" or "SynchronizingControllerConfig" => SteamQuestion.None,
            _ => SteamQuestion.Other,
        };
    }
}
