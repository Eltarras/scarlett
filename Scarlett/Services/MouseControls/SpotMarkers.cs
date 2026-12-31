using System;
using System.Collections.Generic;

namespace Scarlett.Services.MouseControls
{
    /// <summary>A saved spot to show over the game: the button's short name, the place in pixels from the game's top left, and whether it is a right click.</summary>
    internal readonly record struct SpotMark(string Label, float X, float Y, bool RightClick);

    /// <summary>Where a badge goes, in the same pixels.</summary>
    internal readonly record struct SpotBadge(float Left, float Top, float Width, float Height)
    {
        public float Right => Left + Width;
        public float Bottom => Top + Height;
        public float CenterX => Left + Width / 2;
        public float CenterY => Top + Height / 2;

        /// <summary>Closer to the other than this many pixels.</summary>
        public bool Near(SpotBadge other, float space) =>
            Left < other.Right + space && other.Left < Right + space && Top < other.Bottom + space && other.Top < Bottom + space;

        public bool Covers(float x, float y, float space) => x > Left - space && x < Right + space && y > Top - space && y < Bottom + space;
    }

    /// <summary>
    /// Where the badges of saved spots go: beside their spot, never on it, so what the button clicks stays in view. Inside
    /// the game's window, and apart from each other. Free of Windows calls so it can be tested.
    /// </summary>
    internal static class SpotMarkers
    {
        /// <summary>Above to the left first: what is clicked is mostly read from its start to the right.</summary>
        private static readonly (int X, int Y)[] Sides = { (-1, -1), (1, -1), (-1, 1), (1, 1), (0, -1), (0, 1), (-1, 0), (1, 0) };
        private const int Rings = 6;

        /// <param name="marks">Each spot, and how wide its badge is.</param>
        /// <param name="distance">From a spot to its badge; further out where there is no room.</param>
        /// <param name="space">Kept free around badges and spots.</param>
        public static List<SpotBadge> Place(IReadOnlyList<(float X, float Y, float Width)> marks, float areaWidth, float areaHeight, float height, float distance, float space)
        {
            var placed = new List<SpotBadge>(marks.Count);
            foreach (var mark in marks) placed.Add(Find(mark));
            return placed;

            SpotBadge Find((float X, float Y, float Width) mark)
            {
                for (int ring = 1; ring <= Rings; ring++)
                    foreach (var side in Sides)
                    {
                        var badge = At(mark, side, distance * ring);
                        if (Inside(badge) && !placed.Exists(p => p.Near(badge, space)) && !CoversASpot(badge)) return badge;
                    }
                // No room anywhere: beside the spot and in the window, over something else.
                var last = At(mark, Sides[0], distance);
                return last with
                {
                    Left = Math.Clamp(last.Left, 0, Math.Max(0, areaWidth - last.Width)),
                    Top = Math.Clamp(last.Top, 0, Math.Max(0, areaHeight - last.Height)),
                };
            }

            SpotBadge At((float X, float Y, float Width) mark, (int X, int Y) side, float away) =>
                new(mark.X + side.X * (away + mark.Width / 2) - mark.Width / 2, mark.Y + side.Y * (away + height / 2) - height / 2, mark.Width, height);

            bool Inside(SpotBadge b) => b.Left >= space && b.Top >= space && b.Right <= areaWidth - space && b.Bottom <= areaHeight - space;

            bool CoversASpot(SpotBadge b)
            {
                foreach (var mark in marks) if (b.Covers(mark.X, mark.Y, space)) return true;
                return false;
            }
        }
    }
}
