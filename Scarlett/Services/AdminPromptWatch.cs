using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>
    /// Windows' "Do you want to allow this app to make changes to your device?" (UAC) while a game starts: whether it waits
    /// for the player, when to bring it to the front, and whether the start is over because permission wasn't given.
    /// Windows shows the prompt at once only for a program that is in front. For a launcher in the background it leaves a
    /// blinking taskbar button instead, and Windows' full screen experience has no taskbar, so nobody gets to see it.
    /// Scarlett never answers it and can't: it only brings Windows' own prompt forward, once per prompt and again when the
    /// player asks. No Windows calls here, so it can be tested; <see cref="LaunchMonitor"/> asks.
    /// </summary>
    internal sealed class AdminPromptWatch
    {
        /// <summary>
        /// How long after the prompt something must have started for it to count as allowed. Windows starts the program right
        /// after a Yes; a virus scan of a large one can hold that up for some seconds.
        /// </summary>
        internal static readonly TimeSpan StartsWithin = TimeSpan.FromSeconds(10);
        /// <summary>A prompt that opens by itself needs up to a second for it. One still parked after this is brought forward.</summary>
        internal static readonly TimeSpan OpensWithin = TimeSpan.FromSeconds(1);
        /// <summary>Windows can refuse to bring it forward the first time.</summary>
        internal const int Tries = 3;

        /// <summary>
        /// Programs Windows starts by itself all the time: one of them starting says nothing about the player's answer.
        /// </summary>
        private static readonly HashSet<string> WindowsOwn = new(StringComparer.OrdinalIgnoreCase)
        {
            "consent", "svchost", "smartscreen", "RuntimeBroker", "backgroundTaskHost", "dllhost", "conhost", "audiodg", "WmiPrvSE",
            "taskhostw", "SearchProtocolHost", "SearchFilterHost", "SearchHost", "MsMpEng", "MpCmdRun", "MoUsoCoreWorker", "TiWorker",
            "TrustedInstaller", "CompPkgSrv", "ApplicationFrameHost", "ShellExperienceHost", "SystemSettingsBroker", "LogonUI",
            "WerFault", "WerMgr", "TextInputHost", "GameBar", "GameBarFTServer", "XboxGameBarWidgets", "ctfmon", "sppsvc",
        };

        private DateTime? _since;
        private DateTime? _closedAt;
        private DateTime _triedAt;
        private int _tries;
        private bool _started;

        /// <summary>The prompt is there and has no answer yet.</summary>
        internal bool Waiting => _since != null;

        /// <summary>A program that started says something about the player's answer.</summary>
        internal static bool Counts(string process) => !WindowsOwn.Contains(process);

        /// <summary>One look, at every poll.</summary>
        /// <param name="open">Windows' prompt runs, and didn't before the launch.</param>
        /// <param name="started">A program that counts (<see cref="Counts"/>) has started since the last look.</param>
        internal void Look(DateTime now, bool open, bool started)
        {
            if (open)
            {
                if (_since == null) _tries = 0;
                _since ??= now;
                _closedAt = null;
                _started = started; // the program allowed may be there a moment before the prompt's own has ended
                return;
            }
            if (_since != null) (_since, _closedAt) = (null, now);
            if (_closedAt != null) _started |= started;
        }

        /// <summary>
        /// Whether to bring the prompt forward now. A few tries, a second apart, and none after one that worked: a player who
        /// went elsewhere since isn't pulled back.
        /// </summary>
        /// <param name="parked">Its window waits in the background, on the player's own desktop.</param>
        internal bool BringForward(DateTime now, bool parked)
        {
            if (!parked || _since is not { } since || now - since < OpensWithin || _tries >= Tries || now - _triedAt < TimeSpan.FromSeconds(1)) return false;
            _tries++;
            _triedAt = now;
            return true;
        }

        /// <summary>It is in front, or was: no more tries for this prompt.</summary>
        internal void Shown() => _tries = Tries;

        /// <summary>The prompt went, and nothing started after it: the player said No, or it ran out unanswered.</summary>
        internal bool NotAllowed(DateTime now) => _closedAt is { } closed && !_started && now - closed >= StartsWithin;
    }
}
