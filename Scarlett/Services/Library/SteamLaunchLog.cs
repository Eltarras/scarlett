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
    /// A start that ends while Steam still waits (the player cancels) can leave no line at all: seen on a Legion Go 2 on
    /// 28 December 2026, where a start waited at ShowEula and the next line was the next start's, two minutes later. Steam
    /// closes its "Launching..." window when a start ends, whichever way, so that window going is the other sign.
    /// </summary>
    internal sealed class SteamLaunchLog
    {
        /// <summary>How long a step must wait: one known to be a question, and any other.</summary>
        internal static readonly TimeSpan Known = TimeSpan.FromSeconds(2), Unknown = TimeSpan.FromSeconds(5);

        /// <summary>
        /// How long "Launching..." must be gone while the log still waits: for the question to be over, and for the start to
        /// count as ended. The second is later, so a window shown for the question is put away first.
        /// </summary>
        internal static readonly TimeSpan Over = TimeSpan.FromSeconds(3), Ended = TimeSpan.FromSeconds(8);

        private static readonly Regex Step = new(@"GameAction \[AppID (\d+), ActionID \d+\] : LaunchApp (?:waiting for user response to (\w+))?",
            RegexOptions.CultureInvariant);

        /// <summary>The same steps with what follows them: what Steam does or waits for, or what it was answered.</summary>
        private static readonly Regex Detail = new(@"LaunchApp (changed task to|waiting for user response to|continues with user response) ""?(\w*)""?(?: (?:with )?""([^""]*)"")?",
            RegexOptions.CultureInvariant);

        private const string CloudStep = "SynchronizingCloud";

        private readonly string _appId;
        private readonly Func<string> _readNew;
        private string? _waitsFor;
        private DateTime _since;
        private string? _said;
        private bool _progressSeen;
        private DateTime? _progressGone;

        /// <param name="readNew">What Steam wrote into its log since the last call (<see cref="LogTail"/>).</param>
        public SteamLaunchLog(string appId, Func<string> readNew) { _appId = appId; _readNew = readNew; }

        /// <summary>Steam gave the start up while it waited for the player.</summary>
        public bool GivenUp => GivenUpAt != SteamQuestion.None;

        /// <summary>The question the start ended at, without an answer; None while it hasn't.</summary>
        public SteamQuestion GivenUpAt { get; private set; }

        /// <summary>
        /// Steam had a question about the cloud saves at this start, answered or not. The step itself is in every start of
        /// a game with Steam Cloud and isn't one: Steam's window answers it at once when nothing is named after it.
        /// </summary>
        public bool AskedAboutCloud { get; private set; }

        /// <summary>Steam starts the game's program: everything before that, cloud saves included, is behind it.</summary>
        public bool StartsProgram { get; private set; }

        /// <summary>One look at the log: what Steam is asking the player now.</summary>
        /// <param name="progress">Steam's "Launching..." window is open.</param>
        public SteamQuestion Look(DateTime now, bool progress)
        {
            foreach (var line in _readNew().Split('\n'))
            {
                if (Step.Match(line) is not { Success: true } step || step.Groups[1].Value != _appId) continue;
                Note(line, now);
                _waitsFor = step.Groups[2].Success ? step.Groups[2].Value : null;
                _since = now;
            }
            _progressSeen |= progress;
            if (progress || !_progressSeen) _progressGone = null;
            else _progressGone ??= now;
            var gone = now - _progressGone ?? TimeSpan.Zero;
            var question = _waitsFor == null ? SteamQuestion.None : Meaning(_waitsFor);
            GivenUpAt = gone >= Ended ? question : SteamQuestion.None;
            if (question == SteamQuestion.None || gone >= Over || now - _since < (question == SteamQuestion.Other ? Unknown : Known)) return SteamQuestion.None;
            AskedAboutCloud |= question == SteamQuestion.CloudSaves;
            // Only the step's name: what follows it in Steam's log can be the game's key.
            if (_said != _waitsFor) DebugLogger.Log($"[Launch] Steam waits for the player: {_said = _waitsFor}");
            return question;
        }

        /// <summary>One line of this game's start, before the step it waits for changes with it.</summary>
        private void Note(string line, DateTime now)
        {
            if (Detail.Match(line) is not { Success: true } m) return;
            string name = m.Groups[2].Value;
            switch (m.Groups[1].Value)
            {
                case "changed task to":
                    StartsProgram |= name == "CreatingProcess";
                    break;
                case "waiting for user response to":
                    AskedAboutCloud |= name == CloudStep && m.Groups[3].Length > 0;
                    break;
                default:
                    AskedAboutCloud |= _waitsFor == CloudStep && (name.Length > 0 && name != CloudStep || now - _since >= Known);
                    break;
            }
        }

        private static SteamQuestion Meaning(string step) => step switch
        {
            "ShowEula" => SteamQuestion.License,
            "ShowLaunchOption" => SteamQuestion.Version,
            CloudStep => SteamQuestion.CloudSaves,
            // Steam at work, however long it takes.
            "CreatingProcess" or "ProcessingShaderCache" => SteamQuestion.None,
            _ => SteamQuestion.Other,
        };
    }
}
