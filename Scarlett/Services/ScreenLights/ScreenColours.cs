using System;

namespace Scarlett.Services.ScreenLights
{
    /// <summary>How strongly a light's red, green and blue LEDs are driven, 0 to 1 each, before the chosen brightness.</summary>
    internal readonly record struct LightColour(double R, double G, double B)
    {
        internal static readonly LightColour Black = new(0, 0, 0);

        /// <summary>On the straight line from one colour to another: 0 is <paramref name="from"/>, 1 is <paramref name="to"/>.</summary>
        internal static LightColour Between(LightColour from, LightColour to, double at) =>
            new(from.R + (to.R - from.R) * at, from.G + (to.G - from.G) * at, from.B + (to.B - from.B) * at);
    }

    /// <summary>A colour as sent to the lights.</summary>
    internal readonly record struct LightBytes(byte R, byte G, byte B);

    /// <summary>A colour for each stick.</summary>
    internal readonly record struct SideColours(LightColour Left, LightColour Right)
    {
        /// <summary>Both sticks in the colour between the two.</summary>
        internal SideColours Shared()
        {
            var middle = LightColour.Between(Left, Right, 0.5);
            return new(middle, middle);
        }
    }

    /// <summary>
    /// How Windows turns what the display's panel shows into what the player sees (DXGI_MODE_ROTATION's numbers). A picture
    /// read from the display comes as the panel has it: on a handheld with an upright panel it lies on its side.
    /// </summary>
    internal enum ScreenTurn { Unknown = 0, None = 1, Quarter = 2, Half = 3, ThreeQuarters = 4 }

    /// <summary>
    /// The colours of a small picture of the screen (Match the screen in games). Pure: the tests check it.
    /// <para>Which colour comes from the picture's vivid parts, which count for more than its greys: the plain average of
    /// most pictures is a brown nobody would call their colour. How bright comes from the plain average, so a dark scene
    /// with a small bright sign stays dark. The LEDs mix by their power, as light does, so the colours are averaged as light
    /// and not as the picture's numbers; the brightness is the picture's number, or a scene of average brightness would
    /// be next to nothing.</para>
    /// </summary>
    internal static class ScreenColours
    {
        /// <summary>What a grey pixel counts, where a fully vivid one counts 1 more.</summary>
        private const double GreyWeight = 0.1;
        /// <summary>A half darker than this is black: the lights go out instead of glowing at their lowest step.</summary>
        internal const double Dark = 0.04;
        private const double Gamma = 2.2;

        private static readonly double[] AsLight = MakeLight();

        private static double[] MakeLight()
        {
            var light = new double[256];
            for (int i = 0; i < light.Length; i++) light[i] = Math.Pow(i / 255.0, Gamma);
            return light;
        }

        /// <summary>
        /// The colours of the picture's left and right halves as the player sees them. <paramref name="rgba"/>: rows of
        /// <paramref name="pitch"/> bytes, four per pixel (red, green, blue, unused), <paramref name="size"/> pixels each way.
        /// </summary>
        internal static SideColours Of(ReadOnlySpan<byte> rgba, int pitch, int size, ScreenTurn turn)
        {
            Half left = default, right = default;
            for (int y = 0; y < size; y++)
            {
                var row = rgba.Slice(y * pitch, size * 4);
                for (int x = 0; x < size; x++)
                {
                    byte r = row[x * 4], g = row[x * 4 + 1], b = row[x * 4 + 2];
                    if (OnTheLeft(x, y, size, turn)) left.Add(r, g, b);
                    else right.Add(r, g, b);
                }
            }
            return new(left.Colour(), right.Colour());
        }

        /// <summary>Whether a pixel of the panel's picture is in the left half of what the player sees.</summary>
        internal static bool OnTheLeft(int x, int y, int size, ScreenTurn turn) => turn switch
        {
            ScreenTurn.Quarter => y >= size / 2,
            ScreenTurn.Half => x >= size / 2,
            ScreenTurn.ThreeQuarters => y < size / 2,
            _ => x < size / 2,
        };

        private struct Half
        {
            private double _r, _g, _b, _vividR, _vividG, _vividB;
            private int _count;

            internal void Add(byte r, byte g, byte b)
            {
                double weight = GreyWeight + (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b))) / 255.0;
                double lr = AsLight[r], lg = AsLight[g], lb = AsLight[b];
                _r += lr; _g += lg; _b += lb;
                _vividR += lr * weight; _vividG += lg * weight; _vividB += lb * weight;
                _count++;
            }

            internal readonly LightColour Colour()
            {
                double vivid = Math.Max(_vividR, Math.Max(_vividG, _vividB));
                if (_count == 0 || vivid <= 0) return LightColour.Black;
                double bright = Math.Pow(Math.Max(_r, Math.Max(_g, _b)) / _count, 1 / Gamma);
                // From black at the threshold on, so the lights fade out rather than switch.
                bright = Math.Clamp((bright - Dark) / (1 - Dark), 0, 1);
                return new(_vividR / vivid * bright, _vividG / vivid * bright, _vividB / vivid * bright);
            }
        }

        /// <summary>A colour as sent, at the Brightness chosen in Settings: that level is the most the lights ever give.</summary>
        internal static LightBytes At(LightColour colour, int level)
        {
            double full = 255 * StickLightingReports.LevelPercent[Math.Clamp(level, 1, StickLightingReports.MaxLevel)] / 100.0;
            byte Channel(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * full);
            return new(Channel(colour.R), Channel(colour.G), Channel(colour.B));
        }
    }

    /// <summary>
    /// What the lights show between the looks at the screen: calm, about half a second behind it, and never flashing. Pure:
    /// the tests feed it the worst pictures there are.
    /// <para><b>The flashing limit is a safety limit</b> (photosensitive epilepsy; the guidelines' line is three flashes a
    /// second) and has no setting. It holds by how the lights move, whatever the picture does: only every
    /// <see cref="StepSeconds"/> do they get a new colour to go to, the average of what was seen meanwhile (the later looks
    /// count more, so a cut in the picture isn't followed by way of a mix of the two), and until the
    /// next one they go there in a straight line. On a straight line nothing goes up and down again: not one LED, not the
    /// brightness, not the red, not both sticks taken together (which is why both get their colours at the same moment). So
    /// up and down again takes two steps, a full second, at any strength: at most one flash a second. Don't make the step
    /// shorter, and don't let the sticks step apart.</para>
    /// </summary>
    internal sealed class CalmLights
    {
        internal const double StepSeconds = 0.5;
        /// <summary>The most one tick moves on, so a late one (a busy processor, a pause) goes on slowly instead of jumping.</summary>
        internal const double LongestTick = 0.15;
        /// <summary>A step smaller than this in every LED isn't taken: a still picture's noise would have the controller written to forever.</summary>
        private const double Noticeable = 0.012;

        private SideColours _from, _to, _sum;
        private int _seen, _weights;
        private double _at, _last = double.NaN;

        /// <summary>Something was seen: before that there is nothing to show.</summary>
        internal bool Started { get; private set; }

        /// <summary>The lights are on their way to another colour.</summary>
        internal bool Moving => Started && _from != _to;

        /// <summary>What the lights show now.</summary>
        internal SideColours Now => new(LightColour.Between(_from.Left, _to.Left, _at), LightColour.Between(_from.Right, _to.Right, _at));

        /// <summary>The screen was looked at. The first look is shown at once; the lights change from the player's own to it.</summary>
        internal void See(SideColours colours)
        {
            if (!Started)
            {
                Started = true;
                _from = _to = colours;
                return;
            }
            _weights += ++_seen;
            _sum = new(Plus(_sum.Left, colours.Left, _seen), Plus(_sum.Right, colours.Right, _seen));
        }

        /// <summary>Time went on: <paramref name="now"/> in seconds, on a clock that never goes back.</summary>
        internal void Tick(double now)
        {
            double passed = double.IsNaN(_last) ? 0 : Math.Clamp(now - _last, 0, LongestTick);
            _last = now;
            if (!Started) return;
            _at += passed / StepSeconds;
            if (_at < 1) return;
            // What is left of the tick isn't carried over: a step is never shorter than its time.
            _at = 0;
            _from = _to;
            if (_seen == 0) return;
            var next = new SideColours(Share(_sum.Left, _weights), Share(_sum.Right, _weights));
            _sum = default;
            _seen = _weights = 0;
            if (Differs(next.Left, _from.Left) || Differs(next.Right, _from.Right)) _to = next;
        }

        private static LightColour Plus(LightColour sum, LightColour c, int weight) => new(sum.R + c.R * weight, sum.G + c.G * weight, sum.B + c.B * weight);
        private static LightColour Share(LightColour sum, int weights) => new(sum.R / weights, sum.G / weights, sum.B / weights);
        private static bool Differs(LightColour a, LightColour b) =>
            Math.Abs(a.R - b.R) >= Noticeable || Math.Abs(a.G - b.G) >= Noticeable || Math.Abs(a.B - b.B) >= Noticeable;
    }
}
