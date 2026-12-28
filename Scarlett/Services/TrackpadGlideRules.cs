using System;

namespace Scarlett.Services
{
    /// <summary>How far the pointer glides on after a flick (Settings → Controller → Trackball, and per game).</summary>
    internal enum TrackpadGlideLength { Off, Short, Medium, Long }

    /// <summary>What a glide moves, which decides what stops it.</summary>
    internal enum GlideOver
    {
        /// <summary>The pointer, over Scarlett's own screens and desktop programs.</summary>
        Pointer,
        /// <summary>The pointer of a game that shows one (a city builder).</summary>
        GamePointer,
        /// <summary>A game's view: it hides the pointer.</summary>
        View,
    }

    /// <summary>What a report means for the glide.</summary>
    internal enum GlideDo
    {
        Nothing,
        /// <summary>A finger landed, or the piece of a broken flick turned out to be a touch of its own.</summary>
        Stop,
        /// <summary>A finger landed so soon that it may be the same flick, broken in two: the glide waits for it.</summary>
        Pause,
        /// <summary>That piece was too short to tell anything: on with the speed from before.</summary>
        Resume,
        /// <summary>The finger lifted from a flick: <see cref="TrackpadGlideRules.Speed"/> and the direction are set.</summary>
        Start,
    }

    /// <summary>
    /// Why a glide ended. Other hands on the pointer apart, so the log tells them: <see cref="Movement"/> of a mouse, the gyro
    /// or a stick, the <see cref="Pointer"/> not where the glide put it, and the pointer <see cref="Hidden"/> or shown again.
    /// </summary>
    internal enum GlideEnd { RanOut, TooLong, Touch, NextPiece, Click, Controller, Movement, Pointer, Hidden, Edge, Window, NotAllowed, Stall, Sleep, Refused }

    /// <summary>
    /// Trackball mode of Enhanced trackpad: whether a finger that lifts has flicked. It did when, all in millimetres on the
    /// pad, so that the pointer's speed doesn't matter:
    /// - it was fast at the lift (<see cref="SlowestMm"/> and more over the last <see cref="SpeedMs"/>), and hadn't braked;
    /// - the touch went <see cref="LeastMm"/>, which no tap does;
    /// - it was one finger from landing to lift, which the pad took for one, and no mouse button was down at any time: after a
    ///   tap and drag Windows lets its button go at just about the lift.
    /// The Go 2 breaks some flicks into pieces: a finger landing within <see cref="TrackpadStartRules.JoinMs"/> of the lift
    /// goes on with the same stroke, and the time between counts for nothing. Impossible places, which it sends at some lifts,
    /// are left out. All numbers are first guesses, to be set with what the log says of real flicks.
    /// No Windows calls; times are milliseconds on one clock. One thread.
    /// </summary>
    internal sealed class TrackpadGlideRules
    {
        /// <summary>The finger's speed at the lift is that over this long, and over the last <see cref="BrakeMs"/> at least half of it.</summary>
        internal const double SpeedMs = 32, BrakeMs = 12;
        /// <summary>Millimetres a second: nothing up to the first, the whole glide from the second, and fading in between.</summary>
        internal const double SlowestMm = 120, FullMm = 200;
        internal const double LeastMm = 6;
        /// <summary>No word from the finger for longer than this before the lift: it rested.</summary>
        internal const double RestMs = 20;
        // Reports come about every 4 ms, not exactly. Closer together than this they were held up on their way.
        private const double SlackMs = 2, LeastEveryMs = 3;

        private readonly (double At, double X, double Y)[] _seen = new (double, double, double)[64];
        private int _count;
        private bool _down, _spoiled, _placed, _glides, _waited;
        private int _id;
        private double _x, _y, _seenAt;         // where the finger was last, and when
        private double _strokeMs, _wayX, _wayY; // the stroke so far, without what was left out
        private double _farthest;
        private double _landedAt, _liftedAt = double.NegativeInfinity;

        /// <summary>The finger's speed at the lift, in millimetres a second. Of the last <see cref="GlideDo.Start"/>.</summary>
        internal double Speed { get; private set; }
        /// <summary>Which way it went, as one step.</summary>
        internal double X { get; private set; }
        internal double Y { get; private set; }

        /// <summary>The touch may still become a flick: the caller looks at the mouse buttons only then.</summary>
        internal bool AsksForButtons => !_down || !_spoiled;

        /// <summary>A report: the fingers on the pad now. <paramref name="held"/>: a mouse button is down.</summary>
        internal GlideDo Report(ReadOnlySpan<PadFinger> fingers, double now, bool held)
        {
            if (fingers.Length == 0) return _down ? Lift(now) : GlideDo.Nothing;
            var result = _down ? GlideDo.Nothing : Land(now);
            var finger = fingers[0];
            // Another finger alone, without an empty report between: the same stroke, broken into pieces.
            if (finger.Id != _id) _placed = false;
            _id = finger.Id;
            if (fingers.Length > 1 || !finger.Meant || held) _spoiled = true;
            if (_waited && (_spoiled || now - _landedAt >= BrakeMs))
            {
                _waited = false;
                result = GlideDo.Stop;
            }
            if (!_spoiled && finger.Placed) Went(finger, now);
            return result;
        }

        /// <summary>A mouse button went down: between two reports it wouldn't be seen.</summary>
        internal void Pressed() => _spoiled = true;

        /// <summary>Forget the touch under way. A finger already down counts as just landed.</summary>
        internal void Reset()
        {
            _down = _glides = _waited = false;
            _liftedAt = double.NegativeInfinity;
        }

        private GlideDo Land(double now)
        {
            _down = true;
            _landedAt = now;
            _placed = false;
            if (now - _liftedAt <= TrackpadStartRules.JoinMs)
            {
                _waited = _glides;
                return _glides ? GlideDo.Pause : GlideDo.Nothing;
            }
            _spoiled = _glides = _waited = false;
            _count = 0;
            _strokeMs = _wayX = _wayY = _farthest = 0;
            return GlideDo.Stop;
        }

        private void Went(PadFinger finger, double now)
        {
            if (_placed)
            {
                double dx = finger.X - _x, dy = finger.Y - _y, took = now - _seenAt;
                bool jumped = Math.Sqrt(dx * dx + dy * dy) > Math.Max(TrackpadStartRules.JumpMm, TrackpadStartRules.JumpMmPerMs * took);
                (_x, _y, _seenAt) = (finger.X, finger.Y, now);
                if (jumped) return; // a wrong place, not a movement: neither its way nor its time counts
                _strokeMs += took;
                _wayX += dx;
                _wayY += dy;
                _farthest = Math.Max(_farthest, Math.Sqrt(_wayX * _wayX + _wayY * _wayY));
            }
            else (_x, _y, _seenAt, _placed) = (finger.X, finger.Y, now, true);
            _seen[_count++ % _seen.Length] = (_strokeMs, _wayX, _wayY);
        }

        private GlideDo Lift(double now)
        {
            _down = false;
            _liftedAt = now;
            if (_waited)
            {
                _waited = false;
                return GlideDo.Resume;
            }
            _glides = !_spoiled && Flicked(now);
            return _glides ? GlideDo.Start : GlideDo.Nothing;
        }

        private bool Flicked(double now)
        {
            if (_farthest < LeastMm || now - _seenAt > RestMs) return false;
            var (x, y, ms) = Last(SpeedMs);
            if (ms < BrakeMs - SlackMs) return false;
            double way = Math.Sqrt(x * x + y * y), speed = way / ms * 1000;
            if (speed <= SlowestMm) return false;
            (x, y) = (x / way, y / way);
            var (endX, endY, endMs) = Last(BrakeMs);
            // Along the stroke: turning back is braking too.
            if ((endX * x + endY * y) / endMs * 1000 < speed / 2) return false;
            (Speed, X, Y) = (speed, x, y);
            return true;
        }

        /// <summary>How far the finger went in the last so many milliseconds of the stroke, or in all of it when that is shorter.</summary>
        private (double X, double Y, double Ms) Last(double ms)
        {
            if (_count == 0) return default;
            var end = _seen[(_count - 1) % _seen.Length];
            var start = end;
            double took = 0;
            for (int back = 1; back < Math.Min(_count, _seen.Length) && took < ms - SlackMs; back++)
            {
                start = _seen[(_count - 1 - back) % _seen.Length];
                took = Math.Max(end.At - start.At, back * LeastEveryMs);
            }
            return (end.X - start.X, end.Y - start.Y, took);
        }

        /// <summary>How much of the finger's speed a glide starts with: a stroke that was only just fast enough starts a small one.</summary>
        internal static double Fade(double mmPerSecond) => Math.Clamp((mmPerSecond - SlowestMm) / (FullMm - SlowestMm), 0, 1);

        /// <summary>The setting's value; anything unknown is off.</summary>
        internal static TrackpadGlideLength LengthOf(string? saved) => saved switch
        {
            "short" => TrackpadGlideLength.Short,
            "medium" => TrackpadGlideLength.Medium,
            "long" => TrackpadGlideLength.Long,
            _ => TrackpadGlideLength.Off,
        };

        /// <summary>
        /// The same for what is in front outside games. None while Steam asks something (DesktopFacts.SteamQuestion): the
        /// pointer could glide from Cancel onto Accept just before a press.
        /// </summary>
        internal static TrackpadGlideLength OverPrograms(string? saved, bool steamAsks) => steamAsks ? TrackpadGlideLength.Off : LengthOf(saved);

        /// <summary>The values as they are saved, in the order of <see cref="TrackpadGlideLength"/>.</summary>
        internal static readonly string[] Saved = { "off", "short", "medium", "long" };

        /// <summary>
        /// Whether something ends a glide. A game's view turns on while the player shoots and walks: neither a click nor
        /// another button stops that. Over a game's pointer a click does.
        /// </summary>
        internal static bool Ends(GlideEnd why, GlideOver over) => why switch
        {
            GlideEnd.Click => over != GlideOver.View,
            GlideEnd.Controller => over == GlideOver.Pointer,
            _ => true,
        };

        /// <summary>
        /// Where the pointer goes, kept on the screen the glide began on, and whether that held it back. One that the finger's
        /// last movement took to the next screen stays there.
        /// </summary>
        internal static ((int X, int Y) To, bool Edge) Target((int X, int Y) from, (int X, int Y) by, int left, int top, int right, int bottom)
        {
            if (from.X < left || from.X >= right || from.Y < top || from.Y >= bottom) return (from, true);
            var to = TrackpadPlaceRules.Target(from, by, left, top, right, bottom);
            return (to, to != (from.X + by.X, from.Y + by.Y));
        }

        /// <summary>The pointer has reached an edge the glide goes towards.</summary>
        internal static bool AtEdge((int X, int Y) at, double x, double y, int left, int top, int right, int bottom) =>
            (x < 0 && at.X <= left) || (x > 0 && at.X >= right - 1) || (y < 0 && at.Y <= top) || (y > 0 && at.Y >= bottom - 1);
    }

    /// <summary>
    /// One glide: how far it is at a moment. Two brakes, one in proportion to the speed, which feels natural, and a small steady
    /// one, so that it really stops. The place comes from the clock and the closed formula, not from adding steps up, so a
    /// late step changes nothing. In pixels for the pointer, in raw mouse steps for a game. No Windows calls. One thread.
    /// </summary>
    internal sealed class TrackpadGlide
    {
        /// <summary>A step later than this ends it: the device slept, or something held everything up.</summary>
        internal const double StallMs = 100;
        internal const double LongestMs = 1500;

        private readonly double _speed, _x, _y, _slows, _slowsUpDown, _brake, _runsMs;
        private double _startedAt, _steppedAt, _waitsSince = double.NaN;
        private int _goneX, _goneY;

        /// <param name="speed">At the start, a second.</param>
        /// <param name="x">Which way, as one step.</param>
        /// <param name="slows">Seconds in which the brake in proportion takes the speed to about a third.</param>
        /// <param name="slowsUpDown">The same for up and down.</param>
        /// <param name="brake">The steady brake, a second per second.</param>
        internal TrackpadGlide(double speed, double x, double y, double slows, double slowsUpDown, double brake, double now)
        {
            (_speed, _x, _y, _slows, _slowsUpDown, _brake) = (speed, x, y, slows, slowsUpDown, brake);
            _runsMs = 1000 * Math.Max(x == 0 ? 0 : Stops(speed, slows, brake), y == 0 ? 0 : Stops(speed, slowsUpDown, brake));
            _startedAt = _steppedAt = now;
        }

        /// <summary>For the pointer: it goes on as fast as it went (<paramref name="speed"/>, pixels a second).</summary>
        internal static TrackpadGlide OfPointer(TrackpadGlideLength length, double fingerMm, double speed, double x, double y, double screenHeight, double now) =>
            new(Math.Min(speed * TrackpadGlideRules.Fade(fingerMm), 5 * screenHeight), x, y, Slows(length), Slows(length), screenHeight * 2 / 3, now);

        /// <summary>
        /// For a game, which takes the raw steps Windows would report for the finger. Its view glides on half as long up and
        /// down, so that a flick mainly turns; its pointer keeps its direction.
        /// </summary>
        internal static TrackpadGlide OfGame(TrackpadGlideLength length, double fingerMm, bool view, double x, double y, double now) =>
            new(Math.Min(fingerMm * TrackpadStartRules.StepsPerMm * TrackpadGlideRules.Fade(fingerMm), 6000), x, y,
                Slows(length), view ? Slows(length) / 2 : Slows(length), 500, now);

        private static double Slows(TrackpadGlideLength length) => length switch
        {
            TrackpadGlideLength.Short => 0.12,
            TrackpadGlideLength.Medium => 0.20,
            _ => 0.35,
        };

        /// <summary>After how many seconds it stands still.</summary>
        internal static double Stops(double speed, double slows, double brake) => slows * Math.Log(1 + speed / (brake * slows));

        /// <summary>How far it is after so many seconds.</summary>
        internal static double Way(double speed, double slows, double brake, double seconds)
        {
            double t = Math.Clamp(seconds, 0, Stops(speed, slows, brake));
            return slows * (speed + brake * slows) * (1 - Math.Exp(-t / slows)) - brake * slows * t;
        }

        /// <summary>How far to move now, in whole steps; less than one is kept for later. With why it ended, when it did.</summary>
        internal (int X, int Y, GlideEnd? End) Step(double now)
        {
            if (now - _steppedAt > StallMs) return (0, 0, GlideEnd.Stall);
            _steppedAt = now;
            double ran = now - _startedAt, seconds = Math.Min(ran, LongestMs) / 1000;
            int x = (int)(_x * Way(_speed, _slows, _brake, seconds)), y = (int)(_y * Way(_speed, _slowsUpDown, _brake, seconds));
            var by = (x - _goneX, y - _goneY);
            (_goneX, _goneY) = (x, y);
            return (by.Item1, by.Item2, ran >= _runsMs ? GlideEnd.RanOut : ran >= LongestMs ? GlideEnd.TooLong : null);
        }

        /// <summary>A finger landed that may be the next piece of the same flick: it stands still until <see cref="Resume"/>.</summary>
        internal void Pause(double now) => _waitsSince = now;

        internal void Resume(double now)
        {
            if (!double.IsNaN(_waitsSince)) _startedAt += now - _waitsSince;
            _waitsSince = double.NaN;
            _steppedAt = now;
        }

        /// <summary>How long it has glided, up to its last step.</summary>
        internal double RanMs => _steppedAt - _startedAt;
    }

    /// <summary>
    /// Whether the pointer is where the glide put it, or something else has moved it. Windows sometimes carries a new place out
    /// only after the next step is due (seen in a virtual machine, up to 5 ms later): the pointer is then still in one of the
    /// places before, and that is no other hand. No Windows calls. One thread.
    /// </summary>
    internal sealed class TrackpadGlideTrail
    {
        private readonly (int X, int Y)[] _places = new (int, int)[6];
        private int _last;

        /// <summary>The glide starts, or goes on, from here.</summary>
        internal void Start((int X, int Y) at) => Array.Fill(_places, at);

        /// <summary>It has put the pointer here.</summary>
        internal void Put((int X, int Y) to) => _places[_last = (_last + 1) % _places.Length] = to;

        /// <summary>From where the next step goes, with the pointer seen at a place; null when something else has moved it.</summary>
        /// <param name="late">Right after the lift: what else moves it is the finger's last movement, and the glide goes on from there.</param>
        internal (int X, int Y)? From((int X, int Y) at, bool late)
        {
            if (Array.IndexOf(_places, at) >= 0) return _places[_last];
            if (!late) return null;
            Start(at);
            return at;
        }
    }

    /// <summary>
    /// A line for the log on each flick, to set the numbers above with: the finger's speed, how long it glided and what stopped
    /// it. Never where on the trackpad. No Windows calls.
    /// </summary>
    internal sealed class TrackpadGlideLog
    {
        internal const int AnHour = 30;
        private const double HourMs = 3_600_000;
        private double _since = double.NegativeInfinity;
        private int _lines;

        /// <summary>The line, or null when there were enough this hour.</summary>
        internal string? Line(double mmPerSecond, double ranMs, GlideEnd end, double now)
        {
            if (now - _since >= HourMs) (_since, _lines) = (now, 0);
            if (_lines >= AnHour) return null;
            _lines++;
            return FormattableString.Invariant($"flick: {mmPerSecond:0} mm/s at the lift, glided {ranMs:0} ms, ended by {Name(end)}");
        }

        private static string Name(GlideEnd end) => end switch
        {
            GlideEnd.RanOut => "itself",
            GlideEnd.TooLong => "its longest time",
            GlideEnd.Touch => "a touch",
            GlideEnd.NextPiece => "the flick going on",
            GlideEnd.Click => "a click or the wheel",
            GlideEnd.Controller => "the controller",
            GlideEnd.Movement => "a mouse, the gyro or a stick",
            GlideEnd.Pointer => "the pointer being somewhere else",
            GlideEnd.Hidden => "the pointer going or coming back",
            GlideEnd.Edge => "the edge of the screen",
            GlideEnd.Window => "another window",
            GlideEnd.NotAllowed => "Enhanced trackpad stopping here",
            GlideEnd.Stall => "a step that came too late",
            GlideEnd.Sleep => "sleep",
            _ => "Windows refusing it",
        };
    }
}
