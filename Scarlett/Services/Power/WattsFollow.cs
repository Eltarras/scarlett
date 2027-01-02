using System;
using System.Collections.Generic;

// Pure: no settings, no firmware and no clock, so the tests can check every rule (Scarlett.Tests/WattsFollowTests.cs).
namespace Scarlett.Services.Power
{
    /// <summary>How a limit is made to reach the chip, in the order Scarlett tries them.</summary>
    internal enum WattsRoute
    {
        /// <summary>The three limits after the mode, as on every other Ally.</summary>
        Plain,
        /// <summary>The same with the mode's own fan curve sent along, as Armoury Crate's Manual mode always does.</summary>
        WithCurve,
        /// <summary>Neither is followed: the mode closest to the limit decides.</summary>
        ModesOnly,
    }

    /// <summary>What <see cref="WattsFollow.Add"/> asks for: nothing, the limit written again by the new route, or the mode's fan curve sent again.</summary>
    internal enum FollowDo { Nothing, WriteAgain, SendCurveAgain }

    /// <summary>One step of the check: the line for the log, and what to do.</summary>
    internal readonly record struct FollowStep(string Say, FollowDo Do);

    /// <summary>
    /// Whether the chip follows the watts Scarlett writes, on the one model where they seem to be ignored: the ROG Xbox
    /// Ally (RC73Y), whose firmware answers that it took a limit and keeps the mode's own watts. The firmware can't be asked,
    /// so the chip's measured power tells, in normal play. A limit found not followed moves one <see cref="WattsRoute"/> on,
    /// never back; what was found is kept until the next BIOS or Scarlett version (<see cref="Key"/>). Every other device has
    /// no <see cref="WattsFollow"/> at all: the static rules below take null for it, and then change nothing.
    /// </summary>
    internal sealed class WattsFollow
    {
        /// <summary>The only model this is for (<see cref="AllyModel.BoardPrefix"/>).</summary>
        internal const string Board = "RC73Y";

        /// <summary>
        /// Over the limit by more than this (W) counts. <see cref="LimitHold.ApuMargin"/> would miss it here: 10 W runs in
        /// Performance, which is 15 W by itself.
        /// </summary>
        internal const double Margin = 2;

        /// <summary>This many windows of <see cref="LimitHold"/> in a row: a loading screen or a wrong reading is over by then.</summary>
        internal const int InARow = 2;

        private const string Curve = "curve", Modes = "modes";

        /// <summary>
        /// The curve counts as impossible to send only after this many failed tries over at least <see cref="CurveTryingFor"/>:
        /// the firmware can be busy for a moment, after a sleep above all. The limits are written every five seconds, and the
        /// curve is tried with them.
        /// </summary>
        internal const int CurveTries = 5;
        internal static readonly TimeSpan CurveTryingFor = TimeSpan.FromSeconds(20);

        /// <summary>
        /// With the mode's curve sent, the limit has to be found not followed this many times before that is given up: the
        /// curve is sent again in between, should the firmware have dropped it.
        /// </summary>
        internal const int CurveRounds = 2;

        private readonly object _tries = new();
        private int _failed, _rounds;
        private DateTime _failedSince;
        private int _over;
        private (int Limit, WattsRoute Route) _judged, _said;
        private volatile WattsRoute _route;

        /// <summary>The route in use. Any thread; changed on the UI thread.</summary>
        internal WattsRoute Route => _route;

        internal WattsFollow(WattsRoute route = WattsRoute.Plain) => _route = route;

        /// <summary>The check for a model, starting where it was left (<paramref name="saved"/>, found for <paramref name="savedFor"/>), or null where there is none.</summary>
        /// <param name="key">What a finding stands for now (<see cref="Key"/>), read only on the model this is for.</param>
        internal static WattsFollow? For(string board, string? saved, string? savedFor, Func<string> key) =>
            board != Board ? null : new(savedFor == null || savedFor != key() ? WattsRoute.Plain : saved switch
            {
                Curve => WattsRoute.WithCurve,
                Modes => WattsRoute.ModesOnly,
                _ => WattsRoute.Plain,
            });

        /// <summary>The route as it is saved; null for <see cref="WattsRoute.Plain"/>.</summary>
        internal string? Saved => _route switch { WattsRoute.WithCurve => Curve, WattsRoute.ModesOnly => Modes, _ => null };

        /// <summary>What a finding stands for: another BIOS may follow the watts, another Scarlett may know a better way.</summary>
        internal static string Key(string bios, string scarlett) => $"{bios}|{scarlett}";

        /// <summary>
        /// Whether a limit can tell at all: the mode it runs in must use clearly more by itself. At 13 to 15 W Performance
        /// looks the same whether the limit is followed or not.
        /// </summary>
        internal static bool Tells(int limit, int modeWatts) => limit > 0 && modeWatts > limit + Margin;

        /// <summary>
        /// A verdict of <see cref="LimitHold"/> with <see cref="Margin"/>, for a limit that <see cref="Tells"/>.
        /// </summary>
        /// <param name="playersCurve">The player's own fan curve is in the firmware: sending the mode's would change nothing.</param>
        /// <returns>What to log and what to do; null when nothing is new.</returns>
        internal FollowStep? Add(LimitVerdict verdict, bool playersCurve)
        {
            if (_route == WattsRoute.ModesOnly) return null;
            if (_judged != (verdict.Limit, _route)) _over = 0;
            _judged = (verdict.Limit, _route);
            string seen = $"{verdict.Limit} W: the chip averaged {verdict.Average.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} W over {LimitHold.Window.TotalSeconds:0} s, {How(_route, playersCurve)}";
            if (verdict.Holding)
            {
                _over = 0;
                _rounds = 0;
                // A chip with little to do stays under any limit: only one at the limit shows that it is followed.
                if (verdict.Average < verdict.Limit - 1 || _said == _judged) return null;
                _said = _judged;
                return new($"{seen}: followed", FollowDo.Nothing);
            }
            if (++_over < InARow) return new($"{seen}: over it, looked at once more", FollowDo.Nothing);
            _over = 0;
            if (_route == WattsRoute.WithCurve && !playersCurve && ++_rounds < CurveRounds)
                return new($"{seen}: not followed. The mode's own fan curve is sent once more", FollowDo.SendCurveAgain);
            _rounds = 0;
            _route = _route == WattsRoute.Plain && !playersCurve ? WattsRoute.WithCurve : WattsRoute.ModesOnly;
            return new($"{seen}: not followed. {Next}", FollowDo.WriteAgain);
        }

        /// <summary>
        /// The mode's fan curve was sent, or couldn't be read or wasn't taken (<paramref name="taken"/> false). True when that
        /// has failed often and long enough to leave the route out (<see cref="CurveFailed"/>). Any thread.
        /// </summary>
        internal bool CurveTried(bool taken, DateTime now)
        {
            lock (_tries)
            {
                if (taken) { _failed = 0; return false; }
                if (_failed++ == 0) _failedSince = now;
                if (_failed < CurveTries || now - _failedSince < CurveTryingFor) return false;
                _failed = 0;
                return true;
            }
        }

        /// <summary>The device slept: tries from before it say nothing about the firmware now. Any thread.</summary>
        internal void Woke()
        {
            lock (_tries) _failed = 0;
        }

        /// <summary>The mode's fan curve couldn't be sent: that route is left out. Null when it isn't in use any more.</summary>
        internal string? CurveFailed()
        {
            if (_route != WattsRoute.WithCurve) return null;
            _route = WattsRoute.ModesOnly;
            return $"the mode's own fan curve couldn't be sent. {Next}";
        }

        private string Next => _route == WattsRoute.WithCurve
            ? "Next: the mode's own fan curve is sent along"
            : "From now on: the mode closest to the limit";

        private static string How(WattsRoute route, bool playersCurve) =>
            playersCurve ? "with the player's fan curve" : route == WattsRoute.WithCurve ? "with the mode's fan curve" : "with the watts alone";

        // ── What it changes, null being every other device ──────────────

        /// <summary>
        /// The watts whose mode a limit runs in: its own, or the closest mode's while only the modes count. The limit itself is
        /// written as asked either way.
        /// </summary>
        internal static int PlanWatts(WattsFollow? follow, int watts, IReadOnlyList<(string Name, int Watts)> modes) =>
            follow?.Route == WattsRoute.ModesOnly ? Nearest(watts, modes).Watts : watts;

        /// <summary>The mode's own fan curve goes along with the watts. The player's curve in its place does the same.</summary>
        internal static bool SendsCurve(WattsFollow? follow, bool playersCurve) => follow?.Route == WattsRoute.WithCurve && !playersCurve;

        /// <summary>
        /// Whether the limit can be judged now: with the route that needs a curve, only once one is in the firmware.
        /// </summary>
        internal static bool Judges(WattsRoute route, bool curveInForce) => route == WattsRoute.Plain || (route == WattsRoute.WithCurve && curveInForce);

        /// <summary>One of the maker's modes' watts, or 0 for a name that isn't one.</summary>
        internal static int WattsOf(string mode, IReadOnlyList<(string Name, int Watts)> modes)
        {
            foreach (var (name, watts) in modes)
                if (name == mode) return watts;
            return 0;
        }

        /// <summary>The route for the end of the log line of every limit, so that any report has it. Empty for <see cref="WattsRoute.Plain"/>.</summary>
        internal static string Suffix(WattsRoute route, (string Name, int Watts)? runs) => route switch
        {
            WattsRoute.WithCurve => ", with the mode's fan curve (the watts alone weren't followed)",
            WattsRoute.ModesOnly when runs is { } mode => $", runs as {mode.Name}, about {mode.Watts} W (the watts aren't followed)",
            _ => "",
        };

        /// <summary>The mode whose watts are closest to <paramref name="watts"/>; the lower of two as close.</summary>
        internal static (string Name, int Watts) Nearest(int watts, IReadOnlyList<(string Name, int Watts)> modes)
        {
            var nearest = modes[0];
            foreach (var mode in modes)
                if (Math.Abs(mode.Watts - watts) < Math.Abs(nearest.Watts - watts)) nearest = mode;
            return nearest;
        }

        /// <summary>
        /// The mode a limit runs as while only the modes count: the one of a fan mode the player chose
        /// (<paramref name="fanMode"/>, a mode's name), as the firmware has one switch for both, else the closest.
        /// </summary>
        internal static (string Name, int Watts) RunsAs(int watts, string? fanMode, IReadOnlyList<(string Name, int Watts)> modes)
        {
            foreach (var mode in modes)
                if (mode.Name == fanMode) return mode;
            return Nearest(watts, modes);
        }
    }
}
