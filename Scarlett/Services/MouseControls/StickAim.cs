using System;

namespace Scarlett.Services.MouseControls
{
    /// <summary>The part of the screen the game draws in (its window without borders), in screen pixels.</summary>
    internal readonly record struct AimArea(int Left, int Top, int Width, int Height);

    /// <summary>
    /// A stick that aims around the character: the pointer sits on a ring around the middle of the game's window, on the
    /// side the stick points to. Only the direction counts, so a light push aims as well as a full one. It gives way to a
    /// real mouse or the trackpad for a moment after either moves, so menus can be used without changing anything.
    /// Stick values are XInput's direction (up and right positive), -1 to 1. Not thread-safe: one thread owns it.
    /// </summary>
    internal sealed class StickAim
    {
        /// <summary>The stick aims once pushed this far, until it falls back under <see cref="Release"/>: near its rest the direction is noise.</summary>
        public const double Press = 0.35, Release = 0.25;

        /// <summary>Seconds the stick gives way after the mouse or the trackpad moved.</summary>
        public const double GiveWay = 0.6;

        /// <summary>The smallest and largest reach, in percent.</summary>
        public const int MinReach = 10, MaxReach = 100;

        private bool _aiming;
        private (int X, int Y)? _sent;
        private double _otherMovedAt = double.NegativeInfinity;

        /// <summary>The stick is pushed far enough to aim.</summary>
        public bool Aiming => _aiming;

        public void Reset()
        {
            _aiming = false;
            _sent = null;
            _otherMovedAt = double.NegativeInfinity;
        }

        /// <summary>The pointer was moved by something other than this stick (seconds, on <see cref="Step"/>'s clock).</summary>
        public void OtherMoved(double now) => _otherMovedAt = now;

        /// <summary>The ring's centre: the window's middle, moved by the settings (percent of its width and height), always inside the window.</summary>
        public static (double X, double Y) Center(AimArea area, int offsetXPercent, int offsetYPercent) =>
            (area.Left + area.Width * Math.Clamp(50 + offsetXPercent, 0, 100) / 100.0,
             area.Top + area.Height * Math.Clamp(50 + offsetYPercent, 0, 100) / 100.0);

        /// <summary>The ring's radius in pixels: a share of half the window's shorter side.</summary>
        public static double Radius(AimArea area, int reachPercent) =>
            Math.Min(area.Width, area.Height) / 2.0 * Math.Clamp(reachPercent, MinReach, MaxReach) / 100.0;

        /// <summary>
        /// Where to put the pointer now, or null to leave it alone (the stick at rest, giving way, or already there).
        /// Letting go gives the centre once when <paramref name="returns"/> is set.
        /// </summary>
        public (int X, int Y)? Step(double x, double y, double now, AimArea area, int reachPercent, int offsetX, int offsetY, bool returns)
        {
            if (area.Width <= 0 || area.Height <= 0) return null;
            double push = Math.Sqrt(x * x + y * y);
            if (double.IsNaN(push)) push = 0;
            bool was = _aiming;
            _aiming = push >= Press || (was && push >= Release);

            if (now - _otherMovedAt < GiveWay)
            {
                // Forgotten, so the stick still held afterwards takes the pointer back.
                _sent = null;
                return null;
            }

            var center = Center(area, offsetX, offsetY);
            if (!_aiming)
            {
                bool back = was && returns && _sent != null;
                _sent = null;
                return back ? Inside(area, center.X, center.Y) : null;
            }
            double radius = Radius(area, reachPercent);
            // The screen's y grows downward.
            var target = Inside(area, center.X + x / push * radius, center.Y - y / push * radius);
            if (_sent == target) return null;
            _sent = target;
            return target;
        }

        /// <summary>A whole pixel inside the window, so the pointer never leaves it for another monitor or the edge of a border.</summary>
        private static (int X, int Y) Inside(AimArea area, double x, double y) =>
            (Math.Clamp((int)Math.Round(x), area.Left, area.Left + area.Width - 1),
             Math.Clamp((int)Math.Round(y), area.Top, area.Top + area.Height - 1));
    }
}
