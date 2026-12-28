using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Scarlett.Services.ScreenLights
{
    /// <summary>
    /// One part of the buttons test (StickLightsTest): what the controller did while the tester held the right trigger and
    /// turned the right stick in circles. Pure: the tests check it.
    /// </summary>
    internal sealed class PadWatch
    {
        /// <summary>A trigger counts as held from here on (Windows' own threshold is 30 of 255).</summary>
        private const byte Held = 60;

        private bool _held;
        private uint? _packet;
        private long _changedAt;

        /// <summary>Times the controller was gone when asked.</summary>
        internal int Gone { get; private set; }
        /// <summary>Times the held trigger was let go, by the tester or by itself.</summary>
        internal int LetGo { get; private set; }
        /// <summary>The longest the turning stick said nothing new, ms.</summary>
        internal long LongestGap { get; private set; }
        internal bool EverHeld { get; private set; }

        /// <summary>One look at the controller: null when it isn't there. Times in ms.</summary>
        internal void See(uint? packet, byte trigger, long now)
        {
            if (packet is not { } number)
            {
                Gone++;
                _packet = null;
                return;
            }
            if (_packet == null) _changedAt = now;
            else if (_packet != number)
            {
                LongestGap = Math.Max(LongestGap, now - _changedAt);
                _changedAt = now;
            }
            _packet = number;
            bool held = trigger >= Held;
            if (_held && !held) LetGo++;
            _held = held;
            EverHeld |= held;
        }
    }

    /// <summary>A part of the buttons test, done.</summary>
    internal readonly record struct ButtonsPart(string Name, PadWatch Pad, int Changes, int Refused, int Busy, double SlowestMs)
    {
        internal string Line() => FormattableString.Invariant(
            $"{Name}: {Changes} changes, {Refused} refused, {Busy} left out, slowest {SlowestMs:0.0} ms; controller gone {Pad.Gone}, trigger let go {Pad.LetGo}, longest pause {Pad.LongestGap} ms");
    }

    /// <summary>One moment of the cost test.</summary>
    internal readonly record struct CostSample(double? FrameMs, double? Watts);

    /// <summary>What the tests' numbers mean, in words. Pure: the tests check it.</summary>
    internal static class StickLightsTestRules
    {
        /// <summary>A pause this long is felt; a shorter one is only a stick turned slowly.</summary>
        internal const long FeltMs = 100;
        /// <summary>What Match the screen in games may cost: more is too much for a decoration.</summary>
        internal const double MostFramesLost = 1, MostWatts = 0.3;

        /// <summary>The buttons test: the first part is without light changes, which the others are held against.</summary>
        internal static string Buttons(IReadOnlyList<ButtonsPart> parts)
        {
            if (parts.Count < 2) return "Not finished. Try again.";
            if (parts[0].Pad.Gone > 0) return "The controller wasn't there. Try again.";
            if (!parts[0].Pad.EverHeld) return "The right trigger wasn't held. Try again.";
            if (parts.Skip(1).All(part => part.Changes == 0)) return "The lights couldn't be changed, so nothing was tested.";
            var before = parts[0].Pad;
            foreach (var part in parts.Skip(1))
            {
                string? wrong = part.Pad.Gone > 0 ? "the controller was gone for a moment"
                    : part.Refused > 0 ? "the controller refused a colour"
                    : part.Pad.LetGo > before.LetGo ? "the trigger was let go"
                    : part.Pad.LongestGap >= FeltMs && part.Pad.LongestGap > before.LongestGap * 2 ? $"the stick stood still for {part.Pad.LongestGap} ms"
                    : null;
                if (wrong != null) return $"Trouble with {part.Name}: {wrong}. Run it once more to be sure.";
            }
            return "Fine: the buttons were as good with the lights changing as without.";
        }

        /// <summary>
        /// The cost test: minutes with and without, in turns. Frames are compared by their average time, which a few very
        /// fast ones don't distort.
        /// </summary>
        internal static string Cost(IReadOnlyList<CostSample> with, IReadOnlyList<CostSample> without)
        {
            double? frameWith = Mean(with.Select(s => s.FrameMs)), frameWithout = Mean(without.Select(s => s.FrameMs));
            double? wattsWith = Mean(with.Select(s => s.Watts)), wattsWithout = Mean(without.Select(s => s.Watts));
            var lines = new List<string>();
            bool tooMuch = false;
            if (frameWith is { } a && frameWithout is { } b)
            {
                double lost = (1 - b / a) * 100;
                tooMuch |= lost >= MostFramesLost;
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"frames a second {1000 / b:0.0} without, {1000 / a:0.0} with ({-lost:+0.0;-0.0;0.0}%)"));
            }
            else lines.Add("frames a second couldn't be read (does the overlay show them?)");
            if (wattsWith is { } c && wattsWithout is { } d)
            {
                tooMuch |= c - d >= MostWatts;
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"battery {d:0.00} W without, {c:0.00} W with ({c - d:+0.00;-0.00;0.00} W)"));
            }
            else lines.Add("the battery's watts couldn't be read (was it plugged in?)");
            bool known = frameWith != null && frameWithout != null || wattsWith != null && wattsWithout != null;
            return (!known ? "Nothing measured: " : tooMuch ? "Costs too much: " : "Fine: ") + string.Join("; ", lines) + ".";
        }

        private static double? Mean(IEnumerable<double?> values)
        {
            var known = values.OfType<double>().Where(v => v > 0).ToList();
            return known.Count == 0 ? null : known.Average();
        }
    }
}
