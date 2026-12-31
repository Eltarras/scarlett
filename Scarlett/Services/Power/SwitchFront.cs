using System;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// Whether Scarlett takes the front back after a control switch the player started on one of its screens. Scarlett's
    /// screens read the controller only while its window is in front, and nothing brought it back when a switch cost it
    /// that: on a Legion Go 2 another window came up 3.5 seconds after the handoff to Legion Space had ended, and no
    /// button reached Scarlett for the next 7. The admin prompt, the maker's software starting, and Game Bar, which the
    /// handoff ends, can each do it.
    /// <para>
    /// The player's own way out stays theirs: what comes up right after an input was asked for, and once the player has
    /// done anything since the switch only the switch's own programs are put behind Scarlett again.
    /// </para>
    /// One per switch, fed with looks a few times a second (<see cref="AfterSwitch"/>). Pure: the tests check it.
    /// </summary>
    internal sealed class SwitchFront
    {
        /// <summary>How long after the switch the front is watched.</summary>
        internal static readonly TimeSpan Watched = TimeSpan.FromSeconds(15);
        /// <summary>Input this shortly before the front was lost is what opened the other window.</summary>
        internal static readonly TimeSpan Asked = TimeSpan.FromSeconds(1);
        /// <summary>A window that keeps coming back is not fought over.</summary>
        internal const int MostTimes = 2;

        private bool _over, _seenInFront;

        /// <summary>How often Scarlett was found out of front after being in it, and how often it was taken back.</summary>
        internal int Lost { get; private set; }
        internal int TakenBack { get; private set; }

        /// <param name="wasInFront">Scarlett was in front as the switch began: it wasn't started from Quick access over a game.</param>
        internal SwitchFront(bool wasInFront) => _over = !wasInFront;

        /// <summary>One look. True: take the front back now.</summary>
        /// <param name="program">The program in front, null when no window is.</param>
        /// <param name="sinceEnd">Since the switch ended.</param>
        /// <param name="sinceInput">Since the player's last input, whatever it was.</param>
        internal bool Look(bool inFront, string? program, TimeSpan sinceEnd, TimeSpan sinceInput)
        {
            bool lostNow = _seenInFront && !inFront;
            _seenInFront = inFront;
            if (lostNow) Lost++;
            if (_over || inFront) return false;
            if (sinceEnd > Watched || TakenBack >= MostTimes) return End();
            // Lost before the switch ended: a window that isn't the switch's was opened meanwhile, by the player or a game.
            if (!lostNow && !IsSwitchs(program)) return End();
            if (lostNow && (sinceInput < Asked || (!IsSwitchs(program) && sinceInput < sinceEnd))) return End();
            TakenBack++;
            return true;
        }

        private bool End()
        {
            _over = true;
            return false;
        }

        /// <summary>
        /// What a switch itself brings up or leaves behind: no window at all, the script's console, Game Bar, and the
        /// software that was switched on or off.
        /// </summary>
        internal static bool IsSwitchs(string? program)
        {
            if (string.IsNullOrEmpty(program)) return true;
            foreach (var name in new[] { "powershell", "conhost", "OpenConsole", "WindowsTerminal", "GameBar" })
                if (program.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (var start in new[] { "ArmouryCrate", "LegionSpace", "LegionGo", "GHelper" })
                if (program.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
