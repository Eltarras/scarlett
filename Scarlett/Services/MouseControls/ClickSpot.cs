using Scarlett.Models;
using System;

namespace Scarlett.Services.MouseControls
{
    /// <summary>
    /// "Click a spot", a mouse function of games' Mouse controls: the button clicks one place in the game's window, such as
    /// a visual novel's Skip, and the pointer goes back to where it was. The place is saved with the button's function as a
    /// share of the window, so it stays right at another resolution. A button without a place yet takes the pointer's the
    /// next time it is pressed in the game. Free of Windows calls so it can be tested.
    /// </summary>
    internal static class ClickSpot
    {
        /// <summary>The mouse function ids: a left and a right click.</summary>
        public const string Left = "spotleft", Right = "spotright";

        public static bool Is(string? function) => function is Left or Right;

        /// <summary>The place saved with the function, 0 to 1 across and down the window; null when there is none (or not a usable one).</summary>
        public static (double X, double Y)? Of(DesktopFunction function) =>
            function.SpotX is >= 0 and <= 1 && function.SpotY is >= 0 and <= 1 ? (function.SpotX.Value, function.SpotY.Value) : null;

        /// <summary>The function with this place.</summary>
        public static DesktopFunction With(string function, (double X, double Y) spot) => new() { Mouse = function, SpotX = spot.X, SpotY = spot.Y };

        /// <summary>Where a pointer at this pixel is in the window; null outside it. The middle of the pixel, so <see cref="Pixel"/> gives the same one back.</summary>
        public static (double X, double Y)? At(AimArea area, int x, int y) =>
            area.Width <= 0 || area.Height <= 0 || x < area.Left || y < area.Top || x >= area.Left + area.Width || y >= area.Top + area.Height ? null
            : ((x - area.Left + 0.5) / area.Width, (y - area.Top + 0.5) / area.Height);

        /// <summary>The pixel to click for a place, always inside the window.</summary>
        public static (int X, int Y) Pixel(AimArea area, (double X, double Y) spot) =>
            (area.Left + Math.Clamp((int)(spot.X * area.Width), 0, Math.Max(0, area.Width - 1)),
             area.Top + Math.Clamp((int)(spot.Y * area.Height), 0, Math.Max(0, area.Height - 1)));
    }

    /// <summary>What a tick of <see cref="SpotSetup"/> found: nothing, a button to set or remove, a switch between the two, or the end without one.</summary>
    internal enum SpotSetupStep { None, Button, Switched, Cancelled }

    /// <summary>
    /// Setting a spot without leaving the game, after "Set a click spot" was chosen on the layout card: the player points
    /// at the spot and presses the button that is to click there. One spot each time, so a button pressed later does what it
    /// did. View switches to removing, where the button pressed loses its spot, and back. Menu cancels, and so does waiting
    /// <see cref="Seconds"/>. Times are seconds on one clock. Not thread-safe: one thread owns it.
    /// </summary>
    internal sealed class SpotSetup
    {
        /// <summary>How long it waits for a button.</summary>
        public const double Seconds = 30;

        private double _until;

        public bool Active { get; private set; }

        /// <summary>The next button loses its spot instead of getting one.</summary>
        public bool Removing { get; private set; }

        public void Start(double now)
        {
            Active = true;
            Removing = false;
            _until = now + Seconds;
        }

        /// <summary>The button pressed was refused: the whole wait again.</summary>
        public void Again(double now) => _until = now + Seconds;

        /// <summary>There is nothing to remove: back to setting.</summary>
        public void OnlySet() => Removing = false;

        public void End() => Active = false;

        /// <summary>What the buttons that went down now (<paramref name="edges"/>) mean. A button leaves it on until <see cref="End"/>: it may be refused.</summary>
        public SpotSetupStep Update(uint edges, uint menu, uint view, double now, out uint button)
        {
            button = 0;
            if (!Active) return SpotSetupStep.None;
            if ((edges & menu) != 0 || now >= _until)
            {
                End();
                return SpotSetupStep.Cancelled;
            }
            if ((edges & view) != 0)
            {
                Removing = !Removing;
                Again(now);
                return SpotSetupStep.Switched;
            }
            button = edges;
            return button != 0 ? SpotSetupStep.Button : SpotSetupStep.None;
        }

        /// <summary>
        /// The function a button gets: a right click for one that right-clicks a spot already, otherwise a left click. Null
        /// for the button that is the mouse's left click, which the player needs to point and click with.
        /// </summary>
        public static string? FunctionFor(DesktopFunction now) =>
            now.Mouse == DesktopMap.LeftClick ? null : now.Mouse == ClickSpot.Right ? ClickSpot.Right : ClickSpot.Left;
    }

    /// <summary>
    /// The moment after a spot was set or removed in the game, while the message about it is up: View takes it back. Then
    /// View does what it always does. Times are seconds on one clock. Not thread-safe: one thread owns it.
    /// </summary>
    internal sealed class SpotUndo
    {
        /// <summary>As long as the message shows.</summary>
        public const double Seconds = 3.5;

        private double _until = double.NegativeInfinity;

        public void Start(double now) => _until = now + Seconds;

        public void End() => _until = double.NegativeInfinity;

        public bool Open(double now) => now < _until;

        /// <summary>View went down in time. Only once: what was undone is over.</summary>
        public bool Take(uint edges, uint view, double now)
        {
            if ((edges & view) == 0 || !Open(now)) return false;
            End();
            return true;
        }
    }

    /// <summary>What is due in a click on a spot.</summary>
    internal enum SpotStep { None, Down, Up, Back }

    /// <summary>
    /// One click on a spot, after the pointer was put there: the button down, up, and the pointer back, each a moment after
    /// the one before. Games look at the mouse once a frame: one that sees the pointer arrive and the click at the same time
    /// may click what was under it before. Every wait counts from when the step before really ran. Times are seconds on one
    /// clock. Not thread-safe: one thread owns it.
    /// </summary>
    internal sealed class SpotClick
    {
        /// <summary>Seconds from the pointer's arrival to the click, how long the click is held, and until the pointer goes back.</summary>
        public const double Settle = 0.04, Hold = 0.06, Rest = 0.04;

        private SpotStep _next;
        private double _due;
        private bool _waitedAgain;

        public bool Running => _next != SpotStep.None;
        /// <summary>0 left, 1 right.</summary>
        public int Button { get; private set; }
        public (int X, int Y) Target { get; private set; }
        public (int X, int Y) From { get; private set; }

        /// <summary>The pointer was put on the target now.</summary>
        public void Start(int button, (int X, int Y) target, (int X, int Y) from, double now)
        {
            Button = button;
            Target = target;
            From = from;
            _next = SpotStep.Down;
            _due = now + Settle;
            _waitedAgain = false;
        }

        /// <summary>
        /// The click was due, but gyro or the trackpad had moved the pointer, and it was put back on the target now: true when
        /// the click waits for that as for the first arrival. Only once, so a pointer that keeps moving can't hold it off:
        /// then it clicks right after it was put back.
        /// </summary>
        public bool WaitAgain(double now)
        {
            if (_waitedAgain) return false;
            _waitedAgain = true;
            _next = SpotStep.Down;
            _due = now + Settle;
            return true;
        }

        /// <summary>The step due now, once; None while waiting.</summary>
        public SpotStep Step(double now)
        {
            if (!Running || now < _due) return SpotStep.None;
            var step = _next;
            _next = step switch { SpotStep.Down => SpotStep.Up, SpotStep.Up => SpotStep.Back, _ => SpotStep.None };
            _due = now + (step == SpotStep.Down ? Hold : Rest);
            return step;
        }

        /// <summary>Stops here. True when the mouse button is down and has to go up.</summary>
        public bool Cancel()
        {
            bool down = _next == SpotStep.Up;
            _next = SpotStep.None;
            return down;
        }

        /// <summary>The pointer is still on the target. If not, a mouse or the trackpad moved it, and it stays where that put it.</summary>
        public bool StillThere(int x, int y) => Math.Abs(x - Target.X) <= StickAim.Slack && Math.Abs(y - Target.Y) <= StickAim.Slack;
    }
}
