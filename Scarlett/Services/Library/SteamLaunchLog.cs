using System;
using System.Text.RegularExpressions;

namespace Scarlett.Services.Library
{
    /// <summary>What Steam asks the player before it starts a game. What the card says about each is <see cref="SteamQuestionText"/>.</summary>
    internal enum SteamQuestion
    {
        None,
        /// <summary>To accept the game's license.</summary>
        License,
        /// <summary>Which version to play.</summary>
        Version,
        /// <summary>The saves here and in the Steam Cloud differ: which to keep.</summary>
        SavesDiffer,
        /// <summary>The saves couldn't be synced: play anyway or not.</summary>
        SavesNotSynced,
        /// <summary>Another device hasn't sent its save yet: play anyway or not.</summary>
        SavesNotUploaded,
        /// <summary>Something else about the cloud saves.</summary>
        CloudSaves,
        /// <summary>The controller layouts here and in the Steam Cloud differ: which to keep.</summary>
        LayoutsDiffer,
        /// <summary>The account is playing on another PC: going on ends that.</summary>
        OtherSession,
        /// <summary>The game's first-time setup failed: go on anyway or not.</summary>
        SetupFailed,
        /// <summary>The game and the VR headset don't go together: go on anyway or not.</summary>
        VrHeadset,
        /// <summary>The game's product key, to write down.</summary>
        ProductKey,
        /// <summary>Whether the game may start with the launch parameters something gave it.</summary>
        Parameters,
        /// <summary>A notice of the game's own.</summary>
        Notice,
        /// <summary>Anything else: a step not known here.</summary>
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
        /// Steam's window, which answers the steps that are no question, isn't there at once when the client has just
        /// started: others' logs show such a step waiting for up to 58 seconds then. So one that isn't known to be a
        /// question must wait this long while the client is younger than <see cref="Fresh"/>.
        /// </summary>
        internal static readonly TimeSpan UnknownWhenFresh = TimeSpan.FromSeconds(75), Fresh = TimeSpan.FromMinutes(2);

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
        /// <summary>The kind of question Steam names after the step ("syncfailed").</summary>
        private string _kind = "";
        private DateTime _since;
        private string? _said;
        private bool _progressSeen;
        private DateTime? _progressGone;

        /// <param name="readNew">What Steam wrote into its log since the last call (<see cref="LogTail"/>).</param>
        public SteamLaunchLog(string appId, Func<string> readNew) { _appId = appId; _readNew = readNew; }

        /// <summary>When the Steam client that runs now started (UTC), where that is known.</summary>
        public DateTime? ClientSince { get; set; }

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

        /// <summary>Counts the steps Steam waited at in this start: a question that comes after another is a new one, also when it is the same.</summary>
        public int Turn { get; private set; }

        /// <summary>One look at the log: what Steam is asking the player now.</summary>
        /// <param name="progress">Steam's "Launching..." window is open.</param>
        public SteamQuestion Look(DateTime now, bool progress)
        {
            foreach (var line in _readNew().Split('\n'))
            {
                if (Step.Match(line) is not { Success: true } step || step.Groups[1].Value != _appId) continue;
                Note(line, now);
                _waitsFor = step.Groups[2].Success ? step.Groups[2].Value : null;
                _kind = _waitsFor != null && Detail.Match(line) is { Success: true } named ? named.Groups[3].Value : "";
                _since = now;
                if (_waitsFor != null) Turn++;
            }
            _progressSeen |= progress;
            if (progress || !_progressSeen) _progressGone = null;
            else _progressGone ??= now;
            var gone = now - _progressGone ?? TimeSpan.Zero;
            var (question, certain) = _waitsFor == null ? (SteamQuestion.None, true) : Meaning(_waitsFor, _kind);
            GivenUpAt = gone >= Ended ? question : SteamQuestion.None;
            if (question == SteamQuestion.None || gone >= Over || now - _since < Patience(certain)) return SteamQuestion.None;
            AskedAboutCloud |= _waitsFor == CloudStep;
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

        /// <summary>How long the step must have waited since it began to count as a question.</summary>
        private TimeSpan Patience(bool certain) => certain ? Known
            : ClientSince is { } since && _since - since < Fresh ? UnknownWhenFresh : Unknown;

        /// <summary>
        /// What a step asks, by Steam's own names (from its interface's code), and whether it is certain that it does: Steam's
        /// window goes on by itself at the cloud steps when no kind is named, and at a game's notices when there are none.
        /// </summary>
        private static (SteamQuestion Question, bool Certain) Meaning(string step, string kind) => (step, kind) switch
        {
            ("ShowEula", _) => (SteamQuestion.License, true),
            ("ShowLaunchOption", _) => (SteamQuestion.Version, true),
            (CloudStep, "cloudconflict") => (SteamQuestion.SavesDiffer, true),
            (CloudStep, "syncfailed") => (SteamQuestion.SavesNotSynced, true),
            (CloudStep, "pendingcloudsessions") => (SteamQuestion.SavesNotUploaded, true),
            (CloudStep, _) => (SteamQuestion.CloudSaves, false),
            ("SynchronizingControllerConfig", "cloudconflict") => (SteamQuestion.LayoutsDiffer, true),
            ("KickingOtherSession", _) => (SteamQuestion.OtherSession, true),
            ("RunningInstallScript", _) => (SteamQuestion.SetupFailed, true),
            ("ShowVROculusOnly", _) => (SteamQuestion.VrHeadset, true),
            ("ShowCDKey", _) => (SteamQuestion.ProductKey, true),
            ("ShowGameArgs", _) => (SteamQuestion.Parameters, true),
            ("ShowInterstitials", _) => (SteamQuestion.Notice, false),
            // Steam at work, however long it takes.
            ("CreatingProcess" or "ProcessingShaderCache", _) => (SteamQuestion.None, true),
            _ => (SteamQuestion.Other, false),
        };
    }
}
