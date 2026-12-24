using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>Why a touch on the trackpad would be ignored. Several can hold at once.</summary>
    [Flags]
    internal enum PalmReason
    {
        None = 0,
        /// <summary>The right stick was out of its middle as the finger landed, or a moment before.</summary>
        Stick = 1,
        /// <summary>The same for A, B, X or Y.</summary>
        Buttons = 2,
        /// <summary>The pad itself takes it for a palm (HID confidence).</summary>
        NotMeant = 4,
        /// <summary>Landed at the pad's edge and hardly moved.</summary>
        Edge = 8,
        /// <summary>A tap around a use of the right stick or A, B, X, Y: a brush, not a click.</summary>
        Tap = 16,
    }

    /// <summary>What the right hand does on the controller: now, and when it last did (ms, the reports' clock).</summary>
    internal readonly record struct RightHand(bool Stick, bool Buttons, double StickAt, double ButtonsAt)
    {
        internal static readonly RightHand Free = new(false, false, double.NegativeInfinity, double.NegativeInfinity);
    }

    /// <summary>A touch that ended. How long and how far, never where.</summary>
    /// <param name="Held">What would have held it as it landed (or, <see cref="PalmReason.Tap"/>, dropped its click).</param>
    /// <param name="FreedMs">When it would have been let go again because it moved; null: it wasn't.</param>
    /// <param name="Others">Another finger was on the pad at some time.</param>
    /// <param name="Lost">The pad stopped taking it for a finger after it landed.</param>
    /// <param name="Misplaced">Reports with an impossible place (a Go 2 fault at some lifts).</param>
    internal readonly record struct PalmTouch(double Ms, double Mm, PalmReason Held, double? FreedMs, bool Others, bool Lost, int Misplaced)
    {
        internal bool Ignored => Held != PalmReason.None && FreedMs == null;
    }

    /// <summary>
    /// Scarlett's own palm rejection for a trackpad under the right stick (Legion Go 2). This version only says what it would
    /// have done with each touch; nothing is held back (PalmWatch logs it). The right thumb either steers or strokes, so
    /// what counts is what the right hand was doing as the finger landed. A touch let through stays let through.
    /// No Windows calls; millimetres on the pad, milliseconds on one clock. One thread.
    /// </summary>
    internal sealed class PalmRules(double width, double height)
    {
        /// <summary>The right hand still counts as busy this long after it let go.</summary>
        internal const double BusyMs = 100;
        /// <summary>A resting finger that goes this far this soon was a flick after all.</summary>
        internal const double FreeMm = 3, FreeMs = 100;
        internal const double EdgeMm = 2, EdgeFreeMm = 1;
        /// <summary>A tap: short, and hardly moved (Windows still clicks at 2.5 mm).</summary>
        internal const double TapMs = 350, TapMm = 2.5;
        internal const double TapBusyMs = 150;

        private sealed class Finger
        {
            internal int Id;
            internal double LandedAt, X, Y, Far, BusyAt;
            internal double? FreedMs;
            internal bool Placed, Others, Lost, Seen;
            internal int Misplaced;
            internal PalmReason Held;
        }

        private readonly List<Finger> _down = new();

        /// <summary>A report: every finger on the pad now. Touches that ended with it are added to <paramref name="ended"/>.</summary>
        internal void Report(ReadOnlySpan<PadFinger> fingers, double now, RightHand hand, List<PalmTouch> ended)
        {
            foreach (var finger in _down) finger.Seen = false;
            foreach (var at in fingers)
            {
                var finger = _down.Find(f => f.Id == at.Id);
                if (finger == null) _down.Add(finger = Land(at, now, hand));
                finger.Seen = true;
                Move(finger, at, now, hand);
            }
            if (_down.Count > 1)
                foreach (var finger in _down) finger.Others = true;
            for (int i = _down.Count - 1; i >= 0; i--)
                if (!_down[i].Seen)
                {
                    ended.Add(End(_down[i], now));
                    _down.RemoveAt(i);
                }
        }

        /// <summary>Forget the touches under way (reading stops): what became of them isn't known.</summary>
        internal void Reset() => _down.Clear();

        private static Finger Land(PadFinger at, double now, RightHand hand)
        {
            var held = PalmReason.None;
            if (hand.Stick || now - hand.StickAt <= BusyMs) held |= PalmReason.Stick;
            if (hand.Buttons || now - hand.ButtonsAt <= BusyMs) held |= PalmReason.Buttons;
            if (!at.Meant) held |= PalmReason.NotMeant;
            return new Finger { Id = at.Id, LandedAt = now, Held = held, BusyAt = double.NegativeInfinity };
        }

        private void Move(Finger finger, PadFinger at, double now, RightHand hand)
        {
            if (hand.Stick || hand.Buttons) finger.BusyAt = now;
            else finger.BusyAt = Math.Max(finger.BusyAt, Math.Max(hand.StickAt, hand.ButtonsAt));
            if (!at.Meant) finger.Lost = true;
            if (!at.Placed) { finger.Misplaced++; return; }
            if (!finger.Placed)
            {
                (finger.X, finger.Y, finger.Placed) = (at.X, at.Y, true);
                if (at.X < EdgeMm || at.Y < EdgeMm || at.X > width - EdgeMm || at.Y > height - EdgeMm) finger.Held |= PalmReason.Edge;
                return;
            }
            double dx = at.X - finger.X, dy = at.Y - finger.Y;
            finger.Far = Math.Max(finger.Far, Math.Sqrt(dx * dx + dy * dy));
            if (finger.Held == PalmReason.None || finger.FreedMs != null) return;
            double ms = now - finger.LandedAt;
            // The edge alone lets go at the first millimetre, whenever it comes. Anything else wants a flick, at once.
            if (finger.Held == PalmReason.Edge ? finger.Far >= EdgeFreeMm : finger.Far >= FreeMm && ms <= FreeMs) finger.FreedMs = ms;
        }

        private static PalmTouch End(Finger finger, double now)
        {
            double ms = now - finger.LandedAt;
            var held = finger.Held;
            if (held == PalmReason.None && ms <= TapMs && finger.Far <= TapMm && finger.LandedAt - finger.BusyAt <= TapBusyMs) held = PalmReason.Tap;
            return new PalmTouch(ms, finger.Far, held, finger.FreedMs, finger.Others, finger.Lost && (finger.Held & PalmReason.NotMeant) == 0, finger.Misplaced);
        }
    }
}
