using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Scarlett.Services
{
    /// <summary>
    /// Scarlett's own palm rejection, counting only: every touch on the trackpad is put to <see cref="PalmRules"/> with what
    /// the right hand was doing, and the log says which it would have ignored, why, and what the touch did. Nothing is held
    /// back. Called on the trackpad listener's thread (<see cref="TrackpadStartInput"/>); a timer, set only while there are
    /// touches to tell, writes the last ones when no more come.
    /// </summary>
    internal static class PalmWatch
    {
        private static readonly object Gate = new();
        private static readonly PalmLog Log = new(at => DateTime.Now.AddMilliseconds(at - Now));
        private static readonly List<PalmTouch> Ended = new();
        private static PalmRules? _rules;
        private static (double Width, double Height) _size;
        private static int? _uses; // the right stick's uses counted so far; null while not listening
        private static Timer? _timer;
        private static bool _timed, _closed;

        private static double Now => Ms(Stopwatch.GetTimestamp());
        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        /// <param name="heard">The mouse is listened to as well (<see cref="Mouse"/>).</param>
        internal static void Report(ReadOnlySpan<PadFinger> fingers, double width, double height, double now, bool heard)
        {
            lock (Gate)
            {
                if (_rules == null || _size != (width, height)) (_rules, _size) = (new PalmRules(width, height), (width, height));
                var hand = BackgroundGamepad.RightHand;
                Used(hand);
                _rules.Report(fingers, now, hand, heard, Ended);
                Tell();
            }
        }

        /// <summary>A message from the mouse: the pointer's movement or a button, perhaps a touch's doing.</summary>
        internal static void Mouse(IntPtr device, bool place, int dx, int dy, int buttons, uint extra, double now)
        {
            const int Down = 0x0001 | 0x0004 | 0x0010; // left, right, middle
            var did = PalmRules.Heard(device != IntPtr.Zero, RawMouse.FromTouch(extra), place, dx != 0 || dy != 0, (buttons & Down) != 0, now - Ms(GameSession.PressSentAt));
            if (did != PalmDid.Nothing) lock (Gate) _rules?.Did(did, now);
        }

        /// <summary>Enhanced trackpad put the pointer further on for the finger.</summary>
        internal static void Placed(double now)
        {
            lock (Gate) _rules?.Did(PalmDid.Moved, now);
        }

        /// <summary>Listening from now on, or not for now: then a touch under way is given up.</summary>
        internal static void Listen(bool on)
        {
            lock (Gate)
            {
                if (on == (_uses != null)) return;
                var hand = BackgroundGamepad.RightHand;
                if (on)
                {
                    _uses = hand.StickUses;
                    return;
                }
                Used(hand);
                _uses = null;
                _rules?.Settle(double.PositiveInfinity, Ended); // nothing more is heard of them
                _rules?.Reset();
                Tell();
                Say(Log.Due(Now));
            }
        }

        private static void Used(RightHand hand)
        {
            if (_uses is { } known && hand.StickUses != known) Log.StickUsed(hand.StickUses - known);
            _uses = hand.StickUses;
        }

        /// <summary>The touches that are over go to the log, and the timer is set if some aren't written yet.</summary>
        private static void Tell()
        {
            foreach (var touch in Ended) Say(Log.Add(touch, touch.At + touch.Ms));
            Ended.Clear();
            if (_timed || _closed || (_rules?.Waiting != true && Log.DueAt == null)) return;
            _timer ??= new Timer(_ => Look());
            _timed = _timer.Change((long)Math.Max(0, (Log.DueAt ?? Now + PalmLog.EveryMs) - Now) + 1, Timeout.Infinite);
        }

        /// <summary>The timer: the line is due, though no touch came to bring it.</summary>
        private static void Look()
        {
            lock (Gate)
            {
                _timed = false;
                if (_closed) return;
                double now = Now;
                _rules?.Settle(now, Ended);
                foreach (var touch in Ended) Say(Log.Add(touch, touch.At + touch.Ms));
                Ended.Clear();
                Say(Log.Due(now));
                Tell();
            }
        }

        /// <summary>Scarlett is closing.</summary>
        internal static void Close()
        {
            Listen(false);
            lock (Gate)
            {
                _closed = true;
                _timer?.Dispose();
                Say(Log.Rest());
                Say(Log.Total());
            }
        }

        private static void Say(string? line)
        {
            if (line != null) DebugLogger.Log("[Palm] " + line);
        }
    }
}
