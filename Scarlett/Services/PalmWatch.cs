using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>
    /// Scarlett's own palm rejection, counting only: every touch on the trackpad is put to <see cref="PalmRules"/> with what
    /// the right hand was doing, and the log says which it would have ignored and why. Nothing is held back.
    /// Called on the trackpad listener's thread (<see cref="TrackpadStartInput"/>).
    /// </summary>
    internal static class PalmWatch
    {
        private static readonly PalmLog Log = new();
        private static readonly List<PalmTouch> Ended = new();
        private static PalmRules? _rules;
        private static (double Width, double Height) _size;

        internal static void Report(ReadOnlySpan<PadFinger> fingers, double width, double height, double now)
        {
            if (_rules == null || _size != (width, height)) (_rules, _size) = (new PalmRules(width, height), (width, height));
            _rules.Report(fingers, now, BackgroundGamepad.RightHand, Ended);
            foreach (var touch in Ended) Say(Log.Add(touch, now));
            Ended.Clear();
        }

        /// <summary>Not listening for now: a touch under way is given up.</summary>
        internal static void Pause() => _rules?.Reset();

        /// <summary>Scarlett is closing.</summary>
        internal static void Close()
        {
            Say(Log.Rest());
            Say(Log.Total());
        }

        private static void Say(string? line)
        {
            if (line != null) DebugLogger.Log("[Palm] " + line);
        }
    }
}
