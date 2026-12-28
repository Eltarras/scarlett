using System;
using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    /// <summary>
    /// Trackball mode: after a quick flick (<see cref="TrackpadGlideRules"/>) the pointer glides on and slows down
    /// (<see cref="TrackpadGlide"/>). The listener's thread moves it between two messages, every <see cref="StepMs"/>, with
    /// reports of the trackpad first, so a finger that lands stops it at once. While nothing glides there is no timer and
    /// nothing to do; with the setting off the reports aren't even looked at for it.
    /// Only while Enhanced trackpad may send (Way.Send), and not at all next to a suspended game with anti-cheat. Over
    /// Scarlett's screens and desktop programs the pointer is put in its place, which is exact whatever the mouse's speed, and
    /// no program hears it as mouse movement; a game gets raw steps with Scarlett's mark, the only thing that turns its view.
    /// </summary>
    internal static partial class TrackpadStartInput
    {
        private const double StepMs = 4;
        /// <summary>Windows' last movement for the finger can come this long after the lift: the glide goes on from there.</summary>
        private const double LateMoveMs = 30;
        /// <summary>A flick that waited longer than this for the look (<see cref="Landed"/>) starts no glide: the pointer has stood still.</summary>
        private const double GlideWaitMs = 100;

        /// <summary>The right stick is pushed. While something glides, on this thread.</summary>
        internal static Func<bool>? RightStick;

        private static volatile TrackpadGlideLength _length;

        /// <summary>How far the pointer glides on, for what is in front: set by whoever switches this on. Any thread.</summary>
        internal static TrackpadGlideLength Trackball
        {
            get => _length;
            set
            {
                _length = value;
                if (value == TrackpadGlideLength.Off) EndGlide(GlideEnd.NotAllowed);
            }
        }

        // Held for each step, so that once EndGlide has returned no other comes. Nothing else is locked while it is held.
        private static readonly object GlideGate = new();
        private static volatile bool _gliding;
        private static bool _paused;
        private static TrackpadGlide? _glide;
        private static GlideOver _over;
        private static (double Mm, double RanMs, GlideEnd End)? _ended; // for the log, written on this thread

        // This thread's only.
        private static readonly TrackpadGlideRules Flicks = new();
        private static readonly TrackpadGlideLog Log = new();
        private static readonly TrackpadGlideTrail Trail = new();
        private static bool _followed, _touchpadOn;
        private static IntPtr _landedOver, _timer;
        private static (double Mm, double X, double Y, double At)? _flickWaits;
        private static double _flickMm, _glideX, _glideY, _glideSince, _nextStep;
        private static RECT _screen;

        /// <summary>
        /// Something ends the glide, if there is one: when this returns, it makes no further step. For a click Scarlett sends,
        /// before it goes out, or it could land a step further on. Any thread; costs nothing while nothing glides.
        /// </summary>
        internal static void EndGlide(GlideEnd why)
        {
            if (!_gliding) return;
            lock (GlideGate)
                if (_gliding && TrackpadGlideRules.Ends(why, _over)) Ended(why);
        }

        /// <summary>With <see cref="GlideGate"/> held.</summary>
        private static void Ended(GlideEnd why)
        {
            _gliding = false;
            _ended = (_flickMm, _glide!.RanMs, why);
        }

        /// <summary>
        /// The pointer's own speed for a finger's (millimetres a second), in pixels a second: what a glide over Scarlett and the
        /// desktop starts with. The one place that knows. By TrackpadPlaceCurve's curve, whose pixels are those of a screen at
        /// 100 %: at 200 % Windows takes the pointer twice as far, measured in a virtual machine.
        /// </summary>
        private static double PointerSpeed(double mmPerSecond, IntPtr monitor)
        {
            double scale = GetDpiForMonitor(monitor, 0 /* MDT_EFFECTIVE_DPI */, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;
            return mmPerSecond * TrackpadStartRules.StepsPerMm * TrackpadPlaceCurve.PerStep(mmPerSecond / 1000) * Curve.TouchpadSpeed / 10 * scale;
        }

        /// <summary>A report, before anything else is done with it: what it means for the glide, already stopped or paused.</summary>
        private static GlideDo GlideTouched(ReadOnlySpan<PadFinger> fingers)
        {
            if (_length == TrackpadGlideLength.Off || _way != Way.Send)
            {
                if (_followed) Flicks.Reset();
                _followed = false;
                return GlideDo.Nothing;
            }
            _followed = true;
            double now = Now;
            var what = Flicks.Report(fingers, now, fingers.Length > 0 && Flicks.AsksForButtons && ButtonDown());
            if (what is GlideDo.Stop or GlideDo.Pause)
            {
                _flickWaits = null;
                _landedOver = GetForegroundWindow();
            }
            if (what == GlideDo.Stop) EndGlide(_paused ? GlideEnd.NextPiece : GlideEnd.Touch);
            else if (what == GlideDo.Pause)
                lock (GlideGate)
                    if (_gliding)
                    {
                        _paused = true;
                        _glide!.Pause(now);
                    }
            return what;
        }

        /// <summary>The same report, once the pointer has moved by it: a flick's glide starts from there.</summary>
        private static void GlideLifted(GlideDo what)
        {
            if (what == GlideDo.Start)
            {
                var flick = (Flicks.Speed, Flicks.X, Flicks.Y, Now);
                if (_asking) _flickWaits = flick; // nothing glides either before it is known what is in front
                else StartGlide(flick);
            }
            else if (what == GlideDo.Resume)
                lock (GlideGate)
                {
                    if (!_gliding || !GetCursorPos(out var at)) return;
                    double now = Now;
                    _paused = false;
                    _glide!.Resume(now);
                    Trail.Start((at.X, at.Y));
                    (_glideSince, _nextStep) = (now, now + StepMs);
                }
        }

        /// <summary>The look has answered, and movement may still be sent: now the flick that waited for that.</summary>
        private static void GlideWaited()
        {
            if (_asking || _flickWaits is not { } flick) return;
            _flickWaits = null;
            if (Now - flick.At <= GlideWaitMs) StartGlide(flick);
        }

        private static void StartGlide((double Mm, double X, double Y, double At) flick)
        {
            var length = _length;
            if (length == TrackpadGlideLength.Off || !_touchpadOn || ButtonDown()) return;
            var front = GetForegroundWindow();
            if (front == IntPtr.Zero || front != _landedOver || !GetCursorPos(out var at)) return;
            bool game = _inGame;
            var over = !game ? GlideOver.Pointer : PointerDrawn() ? GlideOver.GamePointer : GlideOver.View;
            if (over == GlideOver.Pointer && (!_padOn || Parked())) return;
            var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
            var monitor = MonitorFromPoint(at, 2 /* MONITOR_DEFAULTTONEAREST */);
            if (!GetMonitorInfo(monitor, ref info)) return;
            double now = Now;
            var glide = game ? TrackpadGlide.OfGame(length, flick.Mm, over == GlideOver.View, flick.X, flick.Y, now)
                : TrackpadGlide.OfPointer(length, flick.Mm, PointerSpeed(flick.Mm, monitor), flick.X, flick.Y, info.rcMonitor.Bottom - info.rcMonitor.Top, now);
            lock (GlideGate)
            {
                if (_gliding) Ended(GlideEnd.NextPiece);
                WriteEnded();
                if (_wanted != Way.Send) return; // set before the glide is ended, so one of the two sees it
                (_glide, _over, _screen, _paused) = (glide, over, info.rcMonitor, false);
                Trail.Start((at.X, at.Y));
                (_flickMm, _glideX, _glideY, _glideSince, _nextStep) = (flick.Mm, flick.X, flick.Y, now, now + StepMs);
                _gliding = true;
            }
        }

        /// <summary>After each message: while something glides, its steps and the messages that come meanwhile.</summary>
        /// <returns>False when this thread is to end.</returns>
        private static bool Glides()
        {
            while (_gliding && !_paused)
            {
                if (PeekMessage(out var msg, IntPtr.Zero, 0, 0, 1 /* PM_REMOVE */))
                {
                    if (msg.message == WmQuit) return false;
                    DispatchMessage(ref msg);
                    continue;
                }
                double left = _nextStep - Now;
                if (left <= 0)
                {
                    StepGlide();
                    _nextStep = Now + StepMs;
                    continue;
                }
                const uint AllInput = 0x04FF, InputAvailable = 0x0004;
                if (_timer == IntPtr.Zero) _timer = CreateWaitableTimerExW(IntPtr.Zero, null, 0x00000002 /* CREATE_WAITABLE_TIMER_HIGH_RESOLUTION */, 0x001F0003 /* TIMER_ALL_ACCESS */);
                long due = -Math.Max(1, (long)(left * 10_000)); // negative: from now on, in 100 ns
                bool timed = _timer != IntPtr.Zero && SetWaitableTimer(_timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false);
                // Without a timer a coarser wait does: the glide goes by the clock.
                MsgWaitForMultipleObjectsEx(timed ? 1u : 0u, ref _timer, timed ? 50u : (uint)Math.Ceiling(left), AllInput, InputAvailable);
            }
            if (_ended != null) lock (GlideGate) WriteEnded();
            return true;
        }

        private static void StepGlide()
        {
            bool stick = RightStick?.Invoke() == true;
            lock (GlideGate)
            {
                if (!_gliding) return;
                GlideEnd? end;
                try { end = stick ? GlideEnd.Movement : Next(); }
                catch (Exception ex)
                {
                    end = GlideEnd.Refused;
                    if (_errors++ < 3) DebugLogger.Log($"[Trackpad] gliding failed: {ex.Message}");
                }
                if (end is { } why) Ended(why);
            }

            // Everything that can have changed without a word is looked at before each step.
            static GlideEnd? Next()
            {
                if (_wanted != Way.Send || _asking) return GlideEnd.NotAllowed;
                if (GetForegroundWindow() != _landedOver) return GlideEnd.Window;
                if (_over == GlideOver.Pointer ? Parked() : PointerDrawn() == (_over == GlideOver.View)) return GlideEnd.Hidden;
                double now = Now;
                var (x, y, end) = _glide!.Step(now);
                if (_over == GlideOver.View) return Sent(x, y) ? end : GlideEnd.Refused;
                if (!GetCursorPos(out var at)) return GlideEnd.Refused;
                if (_over == GlideOver.GamePointer)
                    return TrackpadGlideRules.AtEdge((at.X, at.Y), _glideX, _glideY, _screen.Left, _screen.Top, _screen.Right, _screen.Bottom) ? GlideEnd.Edge
                        : Sent(x, y) ? end : GlideEnd.Refused;
                if (Trail.From((at.X, at.Y), late: now - _glideSince <= LateMoveMs) is not { } from) return GlideEnd.Pointer;
                var (to, edge) = TrackpadGlideRules.Target(from, (x, y), _screen.Left, _screen.Top, _screen.Right, _screen.Bottom);
                if (to != from && !SetCursorPos(to.X, to.Y)) return GlideEnd.Refused;
                Trail.Put(to);
                return edge ? GlideEnd.Edge : end;
            }

            static bool Sent(int x, int y) => (x == 0 && y == 0) || GameSession.MoveMouse(x, y, Mark);
        }

        /// <summary>The mouse, or what a program sends as one: a click, the wheel or movement that isn't the glide's own ends it.</summary>
        private static void GlideHeard(IntPtr device, IntPtr mouse)
        {
            const int AnyButtonDown = 0x0155;
            if (!_followed) return;
            int buttons = (ushort)Marshal.ReadInt16(mouse, 4); // pressed, let go, or the wheel
            if ((buttons & AnyButtonDown) != 0) Flicks.Pressed();
            if (!_gliding) return;
            if (buttons != 0) EndGlide(GlideEnd.Click);
            bool place = (Marshal.ReadInt16(mouse) & 0x0001 /* MOUSE_MOVE_ABSOLUTE */) != 0;
            uint extra = (uint)Marshal.ReadInt32(mouse, 20);
            if (!place && Marshal.ReadInt32(mouse, 12) == 0 && Marshal.ReadInt32(mouse, 16) == 0) return;
            if (device == IntPtr.Zero && !place && (extra == Mark || (Now - _glideSince <= LateMoveMs && !RawMouse.FromTouch(extra)))) return;
            // Between two pieces of a flick it is still the finger that moves the pointer.
            if (!_paused) EndGlide(GlideEnd.Movement);
        }

        /// <summary>What may be sent has changed: nothing goes on from before.</summary>
        private static void ForgetGlide()
        {
            EndGlide(GlideEnd.NotAllowed);
            _flickWaits = null;
            Flicks.Reset();
        }

        private static void CloseGlide()
        {
            EndGlide(GlideEnd.NotAllowed);
            lock (GlideGate) WriteEnded();
            if (_timer != IntPtr.Zero) CloseHandle(_timer);
            _timer = IntPtr.Zero;
        }

        /// <summary>With <see cref="GlideGate"/> held.</summary>
        private static void WriteEnded()
        {
            if (_ended is not { } ended) return;
            _ended = null;
            if (Log.Line(ended.Mm, ended.RanMs, ended.End, Now) is { } line) DebugLogger.Log("[Trackpad] " + line);
        }

        private static bool Parked() => ScarlettInFront && PointerHidden?.Invoke() == true;

        /// <summary>The program in front shows a pointer. One Windows leaves out only because a touch screen was used counts as shown.</summary>
        private static bool PointerDrawn()
        {
            var info = new CURSORINFO { cbSize = (uint)Marshal.SizeOf<CURSORINFO>() };
            return !GetCursorInfo(ref info) || info.flags != 0;
        }

        [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
        [StructLayout(LayoutKind.Sequential)] private struct CURSORINFO { public uint cbSize, flags; public IntPtr hCursor; public POINT ptScreenPos; }

        [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
        [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjectsEx(uint count, ref IntPtr handles, uint milliseconds, uint wakeMask, uint flags);
        [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT point, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("kernel32.dll")] private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string? name, uint flags, uint access);
        [DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int period, IntPtr completion, IntPtr argument, bool resume);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }
}
