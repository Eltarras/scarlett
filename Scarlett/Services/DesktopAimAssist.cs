using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>
    /// A clickable thing's rectangle in physical screen pixels, as DesktopTargets finds it. Right and bottom are
    /// exclusive: the last pixel inside is (Right - 1, Bottom - 1).
    /// </summary>
    internal readonly record struct AimTarget(int Left, int Top, int Right, int Bottom)
    {
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    /// <summary>
    /// Desktop controls' aim assist: the pointer movement the stick asks for, adjusted so small things are easier to hit.
    /// It assists and never aims by itself (the owner's words: more aim assist than auto aim). How much is one strength
    /// setting, 0 to 100 percent. Four effects, all stronger with the setting, weaker the harder the stick is pushed and
    /// gone at a firm push, so crossing the screen quickly is never slowed:
    /// 1. Friction: over a target the pointer moves slower, so it does not slip off a small link.
    /// 2. Pull: near a target, the player's own movement is bent toward it and sped up a little, but only while the
    ///    movement already heads that way, only in proportion to that movement (a still stick is never pulled), never
    ///    past the target, and up to a speed-up that grows with the strength.
    /// 3. Settle: when the stick comes to rest, the pointer may glide a short way into a target, so a click lands. Every
    ///    target has a capture zone, a band its capture radius wide around its border. Stopping in a zone, short of
    ///    the target or just past it, settles into that target whatever the direction, unless the movement says the
    ///    player meant to go elsewhere: zones of things packed close overlap, and among them (and against staying in
    ///    the target the pointer is in) the one heading for counts most, then the closest. Never back into an area the
    ///    pointer left (the one the movement started on, or the last one it came out of), except an overshoot: one it
    ///    went through quickly and stopped right after, which counts as much as one ahead. Beyond the zones, a target
    ///    ahead in the direction of travel within reach still counts. Any stick movement stops a settle at once.
    /// 4. Leaving: on the way out of an area, with no other one ahead, the pointer is a little slower while in its
    ///    capture zone, so a stop just past it is easy; it is never pulled back. Heading for another area instead, the
    ///    pull is toward that one.
    /// Things whose rectangles overlap (a list row and the button in it) are one area: the pointer is never pulled,
    /// settled or slowed from one of them toward another, only into and out of the area as a whole.
    /// The pull is only ever toward a target the pointer is approaching, never one it is leaving.
    /// Among things close together, the one the pointer is heading for counts for more than the one it is on: once a
    /// movement has gone on long enough to look deliberate, the target under the pointer no longer slows it when
    /// another lies ahead, and the pull is toward that one.
    /// Nothing happens while a mouse button is held by the controller: dragging needs the raw movement.
    /// Distances are for a 1080p screen and are multiplied by the caller's scale. Kept free of Windows calls so it can
    /// be tested, and allocation-free because the output thread calls it every tick (125 a second). Not thread-safe:
    /// the output thread owns it.
    /// </summary>
    internal sealed class DesktopAimAssist
    {
        /// <summary>The settings for one strength.</summary>
        private readonly record struct Tuning(double Friction, double Reach, double Pull, double MaxGain, double FadeFrom, double FadeTo,
            double Overshoot, double Depth, double Capture);

        /// <summary>The strongest setting, in percent.</summary>
        public const int MaxStrength = 100;

        /// <summary>
        /// The tuning for a strength in percent (1 to 100); null for 0 or less (off). Everything grows with the
        /// strength, s = strength / 100. The levels the setting once had sit at the low end: low 10, medium 20, high 30.
        /// Friction: what the movement is multiplied by over a target at a gentle push, 1 / (1 + 4s): 0.71 at 10, 0.45
        /// at 30, 0.2 at 100.
        /// Reach: how far from a target's nearest edge, in 1080p pixels, pull and settle notice it: 30 at 10, 120 at 100.
        /// Pull: how much of the movement's own length may be added toward the target: 0.3 at 10, 3 at 100.
        /// MaxGain: the most a pull may lengthen the movement, as a fraction of it: 0.2 at 10, 2 at 100.
        /// FadeFrom, FadeTo: the stick travel up to which friction and pull work in full, and from which they are gone
        /// (a firm push means the player is crossing the screen). Both later the stronger the setting.
        /// Overshoot: the seconds that still count as a quick pass through a target, and as stopping right after it
        /// (both windows are this long): 0.24 at 10, 0.32 at 30, 0.6 at 100, so stronger settings correct slower
        /// overshoots and later stops too.
        /// Depth: how far a settle goes from just inside the target's edge toward its middle, as a fraction of the way:
        /// 0 up to 30 (the old levels settle as before), 0.5 at 100, so a correction at the strong end lands well inside.
        /// Capture: the width of the capture zone around every target's border, in 1080p pixels, where stopping settles
        /// into it (by intent when zones overlap): 16 at 10, 19 at 20, 23 at 30, 48 at 100.
        /// </summary>
        private static Tuning? For(int strength)
        {
            if (strength <= 0) return null;
            double s = Math.Min(strength, MaxStrength) / (double)MaxStrength;
            return new Tuning(Friction: 1 / (1 + 4 * s), Reach: 20 + 100 * s, Pull: 3 * s, MaxGain: 2 * s,
                FadeFrom: 0.25 + 0.25 * s, FadeTo: 0.75 + 0.2 * s,
                Overshoot: 0.2 + 0.4 * s, Depth: Math.Max(0, s - 0.3) / 0.7 * 0.5,
                Capture: 12 + 36 * s);
        }

        /// <summary>The most a pull may lengthen the movement at this strength, as a fraction of it; 0 when off.</summary>
        public static double MaxGain(int strength) => For(strength)?.MaxGain ?? 0;

        /// <summary>How far from a target, in 1080p pixels, pull and settle notice it at this strength; 0 when off.</summary>
        public static double Reach(int strength) => For(strength)?.Reach ?? 0;

        /// <summary>Pixels a target's rectangle is grown by for friction, so the pointer slows just before the edge.</summary>
        public const double Grow = 3;
        /// <summary>Targets narrower or shorter than this many pixels are ignored (slivers and separators, not things to click).</summary>
        public const double MinSize = 4;
        /// <summary>
        /// Targets wider or taller than this many pixels are ignored: a third of a 1920 by 1080 screen. A whole pane or
        /// document reported as one element is not something to aim at.
        /// </summary>
        public const double MaxWidth = 640, MaxHeight = 360;
        /// <summary>Seconds a settle takes.</summary>
        public const double SettleTime = 0.12;
        /// <summary>Pixels the settle point lies inside the target's edge, at most (a quarter of its size for small ones).</summary>
        public const double SettleInset = 6;
        /// <summary>Inside a target but closer than this many pixels to its edge, the pointer still settles inward.</summary>
        public const double EdgeBand = 4;
        /// <summary>A settle shorter than this many pixels is not worth making.</summary>
        public const double MinSettle = 0.5;
        /// <summary>The longest time, in seconds, one tick of a settle may stand for (a held-up thread must not jump).</summary>
        public const double MaxStep = 0.05;
        /// <summary>
        /// Pixels the pointer must have travelled without stopping or turning back for the movement to count as
        /// deliberate: from then on a target ahead counts for more than the one the pointer is on. Shorter movements are
        /// adjustments within a target.
        /// </summary>
        public const double DeliberateTravel = 10;
        /// <summary>
        /// The cosine from which the pointer counts as heading for a target: within 60 degrees of the way to it.
        /// </summary>
        public const double HeadingCos = 0.5;
        /// <summary>
        /// The cosine from which the pointer counts as approaching a target when it comes to rest: the direction of
        /// travel within about 75 degrees of the way to it. Anything else was passed or is being left.
        /// </summary>
        public const double ApproachCos = 0.25;
        /// <summary>
        /// How much intent counts against closeness when choosing where to settle: heading straight for a target (or
        /// having just overshot it) adds this much, leaving it takes this much away. Closeness runs from 1 at the border
        /// to 0 at the edge of the capture zone, and staying in the target the pointer is in counts 1.
        /// </summary>
        public const double IntentWeight = 0.5;
        /// <summary>
        /// On the way out of an area, at its border, the movement is slowed by this share of the friction (fading to none
        /// at the edge of the capture zone): a little slower, never pulled back.
        /// </summary>
        public const double ExitShare = 0.5;
        /// <summary>How much of the direction of travel is kept each tick (the rest is the new movement): evens out whole-pixel steps.</summary>
        private const double DirectionKeep = 0.8;

        private double _lastStick;
        /// <summary>The recent direction of travel (not normalised) and the pixels travelled since the stick last rested or turned back.</summary>
        private double _dirX, _dirY, _travel;
        // What this movement passed through, for telling an overshoot and a target being left. Times are on _clock.
        // _current: the target the pointer is in, whether it came into it during the movement (rather than starting on
        // it) and when. _leftTarget: the last one it came out of, the same about it, and when it came out. _origin: the
        // one the movement started on.
        private AimTarget _current, _leftTarget, _origin;
        private bool _moving, _inside, _currentEntered, _hasLeft, _leftEntered, _hasOrigin;
        private double _clock, _currentEnteredAt, _leftEnteredAt, _leftAt;
        private bool _settling;
        private double _settleX, _settleY, _settleT;
        // Areas: targets whose rectangles overlap (a list row and the button in it) are one area, by union-find over the
        // targets list, worked out again only when the caller passes a different list (a new scan). _area[i] is the
        // area of targets[i] (an index into the list, the same for every target of one area), -1 for one not usable.
        private IReadOnlyList<AimTarget>? _areasFor;
        private double _areasScale;
        private int[] _area = new int[128];

        /// <summary>A settle is under way: keep calling <see cref="Apply"/> every tick, even with the stick at rest, until this is false.</summary>
        public bool Settling => _settling;

        /// <summary>Start a new stream: no settle under way, the stick counts as at rest.</summary>
        public void Reset()
        {
            _lastStick = 0;
            _settling = false;
            _settleX = _settleY = _settleT = 0;
            EndMovement();
        }

        /// <summary>
        /// Works out the areas for this targets list (see _area), unless it is the list they were worked out for. Allocates
        /// only when a list is longer than any before.
        /// </summary>
        private void Areas(IReadOnlyList<AimTarget> targets, double scale)
        {
            if (ReferenceEquals(targets, _areasFor) && scale == _areasScale) return;
            _areasFor = targets;
            _areasScale = scale;
            int n = targets.Count;
            if (_area.Length < n) _area = new int[Math.Max(n, _area.Length * 2)];
            for (int i = 0; i < n; i++) _area[i] = Usable(targets[i], scale) ? i : -1;
            for (int i = 0; i < n; i++)
            {
                if (_area[i] < 0) continue;
                for (int j = i + 1; j < n; j++)
                {
                    if (_area[j] < 0 || !Overlap(targets[i], targets[j])) continue;
                    int a = Root(i), b = Root(j);
                    if (a != b) _area[Math.Max(a, b)] = Math.Min(a, b);
                }
            }
            for (int i = 0; i < n; i++)
                if (_area[i] >= 0) _area[i] = Root(i);

            int Root(int i)
            {
                while (_area[i] != i) i = _area[i];
                return i;
            }

            static bool Overlap(AimTarget a, AimTarget b) =>
                a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;
        }

        /// <summary>The area of a target remembered from earlier in the movement, in the present list; -1 when it is gone.</summary>
        private int AreaOf(AimTarget t, IReadOnlyList<AimTarget> targets)
        {
            for (int i = 0; i < targets.Count; i++)
                if (targets[i] == t) return _area[i];
            return -1;
        }

        /// <summary>The movement is over (the stick rests, or a drag began): its direction, length and passed target are forgotten.</summary>
        private void EndMovement()
        {
            _dirX = _dirY = _travel = 0;
            _moving = _inside = _hasLeft = _hasOrigin = false;
        }

        /// <summary>
        /// The movement to make this tick instead of (dx, dy), the movement in pixels (fractional) the stick alone asks
        /// for. pointer: where the pointer is now, before this tick's movement. stick: how far the pointer stick is
        /// pushed, 0 to 1 after its dead zone. elapsedSeconds: the time this tick stands for. targets: what DesktopTargets
        /// found (empty when nothing recent). strength: the setting in percent; 0 or less returns the input unchanged.
        /// scale: the monitor's pixel height divided by 1080. dragging: a mouse button is held by the controller.
        /// </summary>
        public (double Dx, double Dy) Apply(double pointerX, double pointerY, double dx, double dy, double stick, double elapsedSeconds,
            IReadOnlyList<AimTarget> targets, int strength, double scale, bool dragging)
        {
            if (For(strength) is not { } tuning || targets == null
                || !double.IsFinite(pointerX) || !double.IsFinite(pointerY) || !double.IsFinite(dx) || !double.IsFinite(dy))
            {
                Reset();
                return (dx, dy);
            }
            if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
            bool resting = !(stick > 0);
            bool wasPushed = _lastStick > 0;
            _lastStick = resting ? 0 : stick;

            if (double.IsFinite(elapsedSeconds)) _clock += Math.Clamp(elapsedSeconds, 0, MaxStep);

            if (dragging)
            {
                _settling = false;
                EndMovement();
                return (dx, dy);
            }

            Areas(targets, scale);
            if (resting)
            {
                if (!_settling && wasPushed) StartSettle(pointerX, pointerY, targets, tuning, scale);
                EndMovement();
                if (_settling) return SettleStep(elapsedSeconds);
                return (dx, dy);
            }

            // The stick moves: whatever settle was under way stops at once.
            _settling = false;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length == 0) return (dx, dy);
            Travel(dx, dy, length);
            int index = Nearest(pointerX, pointerY, targets, scale, out double distance);
            Passing(index >= 0 && distance == 0, index >= 0 ? targets[index] : default, index >= 0 ? _area[index] : -1, targets);
            double fade = Fade(stick, tuning);
            if (fade == 0) return (dx, dy);
            if (index < 0) return (dx, dy);
            double reach = tuning.Reach * scale;
            double heading = Math.Sqrt(_dirX * _dirX + _dirY * _dirY);
            double hx = heading > 0 ? _dirX / heading : dx / length, hy = heading > 0 ? _dirY / heading : dy / length;

            // Over a target (grown a little): slower, unless the movement is deliberate and heads for another area.
            bool over = distance <= Grow * scale;
            int ahead = Ahead(pointerX, pointerY, hx, hy, targets, scale, reach, over ? _area[index] : -1, over ? HeadingCos : 0, out double aheadDistance);
            if (over && (ahead < 0 || _travel < DeliberateTravel * scale))
            {
                double factor = 1 - (1 - tuning.Friction) * fade;
                return (dx * factor, dy * factor);
            }

            // On the way out of an area, with no other area ahead: a little slower while still in its capture zone.
            if (ahead < 0) return Leaving(pointerX, pointerY, dx, dy, length, targets, tuning, scale, fade);

            // Pull: bend the movement toward the target ahead, in proportion to the movement itself.
            distance = aheadDistance;
            var (goalX, goalY) = SettlePoint(pointerX, pointerY, targets[ahead], scale);
            double tx = goalX - pointerX, ty = goalY - pointerY;
            double toward = Math.Sqrt(tx * tx + ty * ty);
            if (toward == 0) return (dx, dy);
            tx /= toward;
            ty /= toward;
            // The cosine of the angle between the movement and the way to the target: 1 straight at it, 0 or less across or away.
            double cos = (dx * tx + dy * ty) / length;
            if (cos <= 0) return (dx, dy);
            double proximity = 1 - distance / reach;
            // Added toward the target, but never more than takes the movement to the point inside it: the pull itself
            // does not carry the pointer past.
            double add = Math.Min(tuning.Pull * cos * proximity * fade * length, Math.Max(0, toward - cos * length));
            double ox = dx + add * tx, oy = dy + add * ty;
            double outLength = Math.Sqrt(ox * ox + oy * oy);
            double most = length * (1 + tuning.MaxGain * fade);
            if (outLength > most)
            {
                ox *= most / outLength;
                oy *= most / outLength;
            }
            return (ox, oy);
        }

        /// <summary>
        /// The target a click at (x, y) would land on: the smallest one that contains the point, among those aim assist
        /// considers (not too small, not too large), or null. For the outline.
        /// </summary>
        public static AimTarget? Under(double x, double y, IReadOnlyList<AimTarget> targets, double scale)
        {
            if (targets == null || !double.IsFinite(x) || !double.IsFinite(y)) return null;
            if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
            AimTarget? best = null;
            long bestArea = long.MaxValue;
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                if (!Usable(t, scale) || Distance(x, y, t) > 0) continue;
                long area = (long)t.Width * t.Height;
                if (area < bestArea)
                {
                    bestArea = area;
                    best = t;
                }
            }
            return best;
        }

        /// <summary>How strongly friction and pull work at this stick travel: 1 up to FadeFrom, falling to 0 at FadeTo.</summary>
        private static double Fade(double stick, Tuning tuning) =>
            stick <= tuning.FadeFrom ? 1 : stick >= tuning.FadeTo ? 0 : (tuning.FadeTo - stick) / (tuning.FadeTo - tuning.FadeFrom);

        /// <summary>Whether aim assist considers a target at all: neither a sliver nor a whole pane.</summary>
        private static bool Usable(AimTarget t, double scale) =>
            t.Width >= MinSize * scale && t.Height >= MinSize * scale && t.Width <= MaxWidth * scale && t.Height <= MaxHeight * scale;

        /// <summary>Pixels from (x, y) to the nearest pixel of the target; 0 inside.</summary>
        private static double Distance(double x, double y, AimTarget t)
        {
            double ox = x < t.Left ? t.Left - x : x > t.Right - 1 ? x - (t.Right - 1) : 0;
            double oy = y < t.Top ? t.Top - y : y > t.Bottom - 1 ? y - (t.Bottom - 1) : 0;
            return ox == 0 && oy == 0 ? 0 : Math.Sqrt(ox * ox + oy * oy);
        }

        /// <summary>
        /// The usable target nearest to (x, y) by its nearest pixel, and that distance; among targets that contain the
        /// point, the smallest (a button inside a list item). -1 when there is none.
        /// </summary>
        private static int Nearest(double x, double y, IReadOnlyList<AimTarget> targets, double scale, out double distance)
        {
            int best = -1;
            distance = double.PositiveInfinity;
            long bestArea = long.MaxValue;
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                if (!Usable(t, scale)) continue;
                double d = Distance(x, y, t);
                long area = (long)t.Width * t.Height;
                if (d < distance || (d == distance && area < bestArea))
                {
                    best = i;
                    distance = d;
                    bestArea = area;
                }
            }
            return best;
        }

        /// <summary>
        /// Keeps the direction of travel and how far the pointer has gone without stopping or turning back. A step
        /// against the direction so far starts the count again.
        /// </summary>
        private void Travel(double dx, double dy, double length)
        {
            if (_dirX * dx + _dirY * dy < 0)
            {
                _dirX = dx;
                _dirY = dy;
                _travel = length;
                return;
            }
            _dirX = _dirX * DirectionKeep + dx;
            _dirY = _dirY * DirectionKeep + dy;
            _travel += length;
        }

        /// <summary>
        /// The movement on its way out of an area it was in during this movement (the one it started on, or the last one
        /// it came out of), with no other area ahead: slower by up to ExitShare of the friction, most at the border and
        /// none at the edge of the capture zone. Never pulled back. Otherwise (dx, dy) unchanged.
        /// </summary>
        private (double Dx, double Dy) Leaving(double x, double y, double dx, double dy, double length, IReadOnlyList<AimTarget> targets,
            Tuning tuning, double scale, double fade)
        {
            int origin = _hasOrigin ? AreaOf(_origin, targets) : -1, left = _hasLeft ? AreaOf(_leftTarget, targets) : -1;
            if (origin < 0 && left < 0) return (dx, dy);
            double capture = tuning.Capture * scale, closest = double.PositiveInfinity;
            for (int i = 0; i < targets.Count; i++)
            {
                int area = _area[i];
                if (area < 0 || (area != origin && area != left)) continue;
                double d = Distance(x, y, targets[i]);
                if (d <= 0) return (dx, dy); // still in it
                if (d >= closest) continue;
                // Only on the way out: the movement heads away from the target.
                var (gx, gy) = SettlePoint(x, y, targets[i], scale);
                if ((gx - x) * dx + (gy - y) * dy >= 0) continue;
                closest = d;
            }
            if (closest >= capture) return (dx, dy);
            double factor = 1 - ExitShare * (1 - tuning.Friction) * (1 - closest / capture) * fade;
            return (dx * factor, dy * factor);
        }

        /// <summary>
        /// Keeps which area the pointer is passing through during this movement (inside: it is in target, the smallest
        /// that contains it, of the given area): whether it came into it while moving (a movement that starts on a target
        /// has not come into it; that one is the origin), when it went in, and the last one it came out of and when.
        /// Moving between targets of one area counts as staying in it.
        /// </summary>
        private void Passing(bool inside, AimTarget target, int area, IReadOnlyList<AimTarget> targets)
        {
            if (inside)
            {
                if (_inside && target != _current && area >= 0 && area == AreaOf(_current, targets))
                    _current = target; // within the same area
                else if (!_inside || target != _current)
                {
                    if (_inside) Leave(); // straight from one target into the next
                    _current = target;
                    _currentEntered = _moving;
                    _currentEnteredAt = _clock;
                    if (!_moving)
                    {
                        _origin = target;
                        _hasOrigin = true;
                    }
                }
                _inside = true;
            }
            else if (_inside)
            {
                Leave();
                _inside = false;
            }
            _moving = true;

            void Leave()
            {
                _hasLeft = true;
                _leftTarget = _current;
                _leftEntered = _currentEntered;
                _leftEnteredAt = _currentEnteredAt;
                _leftAt = _clock;
            }
        }

        /// <summary>
        /// Whether the pointer overshot the area it last came out of (leftArea): it came into it during this movement,
        /// went through it quickly and stopped right after (both within the tuning's overshoot time).
        /// </summary>
        private bool Overshot(int leftArea, Tuning tuning) =>
            leftArea >= 0 && _leftEntered && _leftAt - _leftEnteredAt <= tuning.Overshoot && _clock - _leftAt <= tuning.Overshoot;

        /// <summary>
        /// The usable target the pointer at (x, y) is heading for in the direction (hx, hy) (unit length): within reach
        /// of its nearest pixel, not containing the pointer, not the one to skip, and more than minCos in line with the
        /// way to it. Among several, the one most in line and closest (the cosine times the closeness). -1 for none.
        /// </summary>
        private int Ahead(double x, double y, double hx, double hy, IReadOnlyList<AimTarget> targets, double scale, double reach,
            int skipArea, double minCos, out double distance)
        {
            int best = -1;
            double bestScore = 0;
            distance = double.PositiveInfinity;
            for (int i = 0; i < targets.Count; i++)
            {
                if (_area[i] < 0 || (skipArea >= 0 && _area[i] == skipArea)) continue;
                var t = targets[i];
                double d = Distance(x, y, t);
                if (d <= 0 || d > reach) continue;
                var (goalX, goalY) = SettlePoint(x, y, t, scale);
                double tx = goalX - x, ty = goalY - y;
                double toward = Math.Sqrt(tx * tx + ty * ty);
                if (toward == 0) continue;
                double cos = (hx * tx + hy * ty) / toward;
                if (cos <= minCos) continue;
                double score = cos * (1 - d / reach) + 1e-9;
                if (score > bestScore)
                {
                    best = i;
                    bestScore = score;
                    distance = d;
                }
            }
            return best;
        }

        /// <summary>
        /// The point inside the target nearest to (x, y) that is comfortably inside it: inset from every edge by
        /// SettleInset, or a quarter of the target's smaller side when that is less, so tiny targets are not overshot.
        /// </summary>
        private static (double X, double Y) SettlePoint(double x, double y, AimTarget t, double scale)
        {
            double inset = Math.Min(SettleInset * scale, Math.Min(t.Width, t.Height) / 4.0);
            return (Clamp(x, t.Left + inset, t.Right - 1 - inset), Clamp(y, t.Top + inset, t.Bottom - 1 - inset));

            static double Clamp(double v, double low, double high) => low > high ? (low + high) / 2 : Math.Clamp(v, low, high);
        }

        /// <summary>
        /// On the stick coming to rest: choose where to settle, if anywhere (see the class summary). Staying in the
        /// target the pointer is in scores 1. A target whose capture zone the pointer is in scores its closeness (1 at the
        /// border, 0 at the zone's edge) plus IntentWeight times the intent: +1 for an overshoot, -1 for the target the
        /// movement started on and is leaving, otherwise how straight the direction of travel heads for it (the cosine;
        /// 0 with no direction). Further out, within reach, a target ahead scores its cosine times its closeness over
        /// the reach (with no direction, any target its closeness), which never beats staying. The best score above 0
        /// wins. Targets that contain the pointer but are larger than the one it is in (its containers) never count.
        /// When the pointer stays, it still glides further in if it stopped at the edge on its way in. The whole glide is
        /// decided now and capped at the reach.
        /// </summary>
        private void StartSettle(double x, double y, IReadOnlyList<AimTarget> targets, Tuning tuning, double scale)
        {
            double reach = tuning.Reach * scale, capture = tuning.Capture * scale;
            double heading = Math.Sqrt(_dirX * _dirX + _dirY * _dirY);
            double hx = heading > 0 ? _dirX / heading : 0, hy = heading > 0 ? _dirY / heading : 0;
            int inside = Nearest(x, y, targets, scale, out double nearest);
            if (inside >= 0 && nearest > 0) inside = -1;
            int insideArea = inside >= 0 ? _area[inside] : -1;
            int origin = _hasOrigin ? AreaOf(_origin, targets) : -1, left = _hasLeft ? AreaOf(_leftTarget, targets) : -1;
            bool overshot = Overshot(left, tuning);

            int index = inside;
            double best = inside >= 0 ? 1 : 0;
            for (int i = 0; i < targets.Count; i++)
            {
                int area = _area[i];
                // Not usable, or part of the area the pointer is in (one area, never somewhere to move to).
                if (area < 0 || area == insideArea) continue;
                // Never back into an area the pointer left, except one it overshot.
                bool back = area == left && overshot;
                if (!back && (area == origin || area == left)) continue;
                var c = targets[i];
                double d = Distance(x, y, c);
                if (d <= 0 || d > Math.Max(capture, reach)) continue;
                var (gx, gy) = SettlePoint(x, y, c, scale);
                double tx = gx - x, ty = gy - y;
                double toward = Math.Sqrt(tx * tx + ty * ty);
                double cos = heading > 0 && toward > 0 ? (hx * tx + hy * ty) / toward : 0;
                double intent = back ? 1 : cos;
                double score;
                if (d <= capture) score = 1 - d / capture + IntentWeight * intent;
                else if (heading == 0) score = 1 - d / reach;
                else if (intent > ApproachCos) score = intent * (1 - d / reach);
                else continue;
                if (score > best)
                {
                    best = score;
                    index = i;
                }
            }
            if (index < 0) return;
            var t = targets[index];
            if (index == inside)
            {
                // Staying: only a pointer at the edge glides further in, and only on its way in, not on its way out.
                double edge = Math.Min(Math.Min(x - t.Left, t.Right - 1 - x), Math.Min(y - t.Top, t.Bottom - 1 - y));
                if (edge >= EdgeBand * scale) return;
                if (heading > 0)
                {
                    var (inX, inY) = SettlePoint(x, y, t, scale);
                    if (hx * (inX - x) + hy * (inY - y) <= 0) return;
                }
            }
            var (goalX, goalY) = SettlePoint(x, y, t, scale);
            double mx = goalX - x, my = goalY - y;
            double length = Math.Sqrt(mx * mx + my * my);
            if (length > reach)
            {
                mx *= reach / length;
                my *= reach / length;
            }
            else
            {
                // Within reach of the point just inside: at the strong end, on toward the middle.
                double middleX = (t.Left + t.Right - 1) / 2.0, middleY = (t.Top + t.Bottom - 1) / 2.0;
                mx += (middleX - goalX) * tuning.Depth;
                my += (middleY - goalY) * tuning.Depth;
                length = Math.Sqrt(mx * mx + my * my);
            }
            if (length < MinSettle) return;
            _settleX = mx;
            _settleY = my;
            _settleT = 0;
            _settling = true;
        }

        /// <summary>This tick's share of the settle, on an ease-out over SettleTime, so the total is the same at any tick rate.</summary>
        private (double Dx, double Dy) SettleStep(double elapsedSeconds)
        {
            double step = double.IsFinite(elapsedSeconds) ? Math.Clamp(elapsedSeconds, 0, MaxStep) : 0;
            double before = _settleT;
            _settleT = Math.Min(SettleTime, before + step);
            double share = Ease(_settleT / SettleTime) - Ease(before / SettleTime);
            if (_settleT >= SettleTime) _settling = false;
            return (_settleX * share, _settleY * share);

            static double Ease(double t)
            {
                double rest = 1 - t;
                return 1 - rest * rest * rest;
            }
        }
    }
}
