using System;
using System.Collections.Generic;

namespace Scarlett.Controls
{
    /// <summary>
    /// Where things are on the fan curve's graph (<see cref="FanCurveGraph"/>): temperatures from left to right, speeds
    /// from 0 % at the bottom to 100 % at the top. Pure: the tests check it.
    /// </summary>
    internal readonly record struct FanCurvePlot(double Left, double Top, double Width, double Height, int Coolest, int Hottest)
    {
        /// <summary>Room round the plot: the speeds' labels on the left, the picked speed's bubble above 100 %, the temperatures below.</summary>
        public const double LabelLeft = 74, RoomTop = 58, RoomRight = 34, RoomBottom = 50;

        /// <summary>The plot in a graph of this size; never smaller than nothing.</summary>
        public static FanCurvePlot In(double width, double height, IReadOnlyList<int> temperatures) => new(
            LabelLeft, RoomTop, Math.Max(0, width - LabelLeft - RoomRight), Math.Max(0, height - RoomTop - RoomBottom),
            temperatures[0], temperatures[^1]);

        public bool Empty => Width <= 0 || Height <= 0;
        public double Right => Left + Width;
        public double Bottom => Top + Height;

        /// <summary>A temperature's place from the left; one off the scale stands at its end.</summary>
        public double X(double temperature) => Left + Width * (Math.Clamp(temperature, Coolest, Hottest) - Coolest) / (Hottest - Coolest);

        /// <summary>A speed's place from the top.</summary>
        public double Y(double speed) => Bottom - Height * Math.Clamp(speed, 0, 100) / 100;

        /// <summary>The temperature whose point is closest to a place from the left.</summary>
        public int Nearest(double x, IReadOnlyList<int> temperatures)
        {
            int best = 0;
            for (int i = 1; i < temperatures.Count; i++)
                if (Math.Abs(X(temperatures[i]) - x) < Math.Abs(X(temperatures[best]) - x)) best = i;
            return best;
        }

        /// <summary>The speed a drag stands for: from where it began, by how far the pointer moved (down is slower), in steps.</summary>
        public int Dragged(int from, double down, int step) =>
            Empty ? from : Math.Clamp((int)Math.Round((from - down / Height * 100) / step) * step, 0, 100);
    }
}
