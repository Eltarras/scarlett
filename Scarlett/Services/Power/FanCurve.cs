using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// The player's own fan curve on the ROG Ally: how fast the fans run, in percent, at eight temperatures. The firmware
    /// follows it by itself, so it holds in every game and needs nothing from Scarlett once it is written.
    /// <para>The format is the Linux asus-wmi driver's (fan_curve_write, fan_curve_copy_from_buf and the
    /// ASUS_WMI_DEVID_*_FAN_CURVE ids): sixteen bytes, the eight temperatures in °C and then the eight speeds from 0 to 100.
    /// Writing the operating mode (<see cref="FanProfiles"/>) puts the mode's own curves back, which is also how a curve
    /// is taken off again. Nobody has tried it on an Ally from Scarlett yet.</para>
    /// <para>Every curve is <see cref="Fit"/>: it never falls as it gets warmer, and it never goes below
    /// <see cref="Lowest"/>, so no setting leaves a hot chip with its fans standing still. Pure: the tests check it.</para>
    /// </summary>
    internal static class FanCurve
    {
        /// <summary>The fan by the processor.</summary>
        public const uint CpuFan = 0x00110024;
        /// <summary>The fan by the graphics. An Ally's chip is both, and the player's curve goes to both fans.</summary>
        public const uint GpuFan = 0x00110025;

        /// <summary>The bytes of a curve: the temperatures, then the speeds.</summary>
        public const int Length = 16;
        /// <summary>One step of a speed in Settings.</summary>
        public const int Step = 5;

        /// <summary>The temperatures a speed is set for, in °C.</summary>
        public static readonly IReadOnlyList<int> Temperatures = new[] { 30, 40, 50, 60, 70, 80, 90, 100 };

        /// <summary>
        /// The lowest speed allowed at each temperature. Scarlett's own, chosen to be on the safe side, not read from ASUS:
        /// silent while cool, never stopped from 60 °C, everything the fans have at 100 °C.
        /// </summary>
        public static readonly IReadOnlyList<int> Lowest = new[] { 0, 0, 0, 15, 30, 45, 70, 100 };

        /// <summary>Where a curve starts when the device's own can't be used.</summary>
        internal static readonly IReadOnlyList<int> Fallback = new[] { 0, 10, 20, 30, 45, 60, 80, 100 };

        /// <summary>The speeds as they may be written: from the lowest allowed up to 100, never lower than at a cooler temperature.</summary>
        public static int[] Fit(IReadOnlyList<int> speeds)
        {
            if (speeds.Count != Temperatures.Count) throw new ArgumentException($"A fan curve has {Temperatures.Count} speeds, not {speeds.Count}", nameof(speeds));
            var fitted = new int[speeds.Count];
            for (int i = 0; i < fitted.Length; i++)
                fitted[i] = Math.Max(i > 0 ? fitted[i - 1] : 0, Math.Clamp(speeds[i], Lowest[i], 100));
            return fitted;
        }

        /// <summary>The curve in use: the one <paramref name="saved"/>, or without a usable one the device's own (<paramref name="start"/>).</summary>
        public static int[] Of(IReadOnlyList<int>? saved, IReadOnlyList<int> start) => Fit(saved?.Count == Temperatures.Count ? saved : start);

        /// <summary>One speed a step up or down, as <see cref="With"/> sets it.</summary>
        public static int[] Stepped(IReadOnlyList<int> speeds, int index, int dir)
        {
            var now = Fit(speeds);
            return With(now, index, now[index] + Math.Sign(dir) * Step);
        }

        /// <summary>
        /// One speed set, no lower than allowed. The others make way: warmer ones go up with it, cooler ones down, so the
        /// curve still never falls.
        /// </summary>
        public static int[] With(IReadOnlyList<int> speeds, int index, int speed)
        {
            var next = Fit(speeds);
            speed = Math.Clamp(speed, Lowest[index], 100);
            for (int i = 0; i < next.Length; i++)
                next[i] = i < index ? Math.Min(next[i], speed) : i > index ? Math.Max(next[i], speed) : speed;
            return Fit(next);
        }

        /// <summary>The curve as the firmware takes it.</summary>
        public static byte[] Bytes(IReadOnlyList<int> speeds) => Temperatures.Concat(Fit(speeds)).Select(value => (byte)value).ToArray();

        /// <summary>The last look before the firmware (AsusAcpi.WriteFanCurve): only one of the two fans, and only a curve that <see cref="Bytes"/> makes.</summary>
        public static bool MayWrite(uint fan, byte[] curve) =>
            fan is CpuFan or GpuFan && curve.Length == Length
            && curve.AsSpan().SequenceEqual(Bytes(curve.Skip(Temperatures.Count).Select(speed => (int)speed).ToArray()));

        /// <summary>
        /// The number the firmware keeps a mode's own curves under, for the value that sets the mode (<see cref="FanProfiles.PolicyForMode"/>):
        /// Silent and Turbo are the other way round there, as the Linux asus-wmi driver notes (fan_curve_get_factory_default).
        /// </summary>
        public static int CurvesOf(int policy) => policy switch { 1 => 2, 2 => 1, _ => 0 };

        /// <summary>
        /// A mode's own curve to write back exactly as the firmware gave it (<paramref name="answer"/>), or null when that isn't a
        /// curve, or one that leaves the fans standing at its hottest point.
        /// </summary>
        public static byte[]? OwnBytes(byte[]? answer) =>
            Read(answer) is { } own && own.Speeds[^1] > 0 ? answer!.Take(Length).ToArray() : null;

        /// <summary>
        /// The curve the firmware answered with, or null when it isn't one: a firmware without curves answers with a
        /// number or with zeros.
        /// </summary>
        public static (int[] Temperatures, int[] Speeds)? Read(byte[]? answer)
        {
            if (answer == null || answer.Length < Length) return null;
            var temperatures = answer.Take(8).Select(b => (int)b).ToArray();
            var speeds = answer.Skip(8).Take(8).Select(b => (int)b).ToArray();
            for (int i = 1; i < temperatures.Length; i++)
                if (temperatures[i] < temperatures[i - 1]) return null;
            if (temperatures[0] <= 0 || temperatures[^1] > 120 || speeds.Any(s => s > 100) || speeds.All(s => s == 0)) return null;
            return (temperatures, speeds);
        }

        /// <summary>
        /// Where the player's curve starts: the device's own curves at <see cref="Temperatures"/>, the faster of the two
        /// fans at each, rounded up to a <see cref="Step"/>.
        /// </summary>
        public static int[] Start(params (int[] Temperatures, int[] Speeds)?[] own)
        {
            var known = own.Where(curve => curve != null).Select(curve => curve!.Value).ToList();
            if (known.Count == 0) return Fit(Fallback);
            return Fit(Temperatures.Select(t => (int)Math.Ceiling(known.Max(curve => At(curve, t)) / Step) * Step).ToArray());
        }

        /// <summary>A curve's speed at a temperature, on the straight line between its points.</summary>
        private static double At((int[] Temperatures, int[] Speeds) curve, int temperature)
        {
            var (t, s) = curve;
            if (temperature <= t[0]) return s[0];
            for (int i = 1; i < t.Length; i++)
                if (temperature <= t[i])
                    return t[i] == t[i - 1] ? s[i] : s[i - 1] + (double)(s[i] - s[i - 1]) * (temperature - t[i - 1]) / (t[i] - t[i - 1]);
            return s[^1];
        }

        /// <summary>
        /// Whether something has to be written for the curve <paramref name="wanted"/> (null: the mode's own):
        /// <paramref name="written"/> is the one in the firmware, null for the mode's own, and one it
        /// <paramref name="refused"/> isn't tried again until it changes.
        /// </summary>
        public static bool Due(IReadOnlyList<int>? wanted, IReadOnlyList<int>? written, IReadOnlyList<int>? refused) =>
            wanted == null ? written != null : !Same(wanted, written) && !Same(wanted, refused);

        public static bool Same(IReadOnlyList<int>? a, IReadOnlyList<int>? b) => a == null || b == null ? a == b : a.SequenceEqual(b);
    }
}
