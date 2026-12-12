using System;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// Which of a game's art fits Home's banner best. The banner's shape depends on the display and the layout (wide across
    /// a 21:9 screen, nearer 16:10 between Blades' blades), and art cut to fill it loses what doesn't fit, so the art whose
    /// shape is closest to the banner's is looked for first.
    /// </summary>
    public enum ArtShape { Hero, Wide, Square }

    internal static class HomeArtShapes
    {
        /// <summary>A hero's shape, width over height: Steam's library hero is 3840×1240, and SteamGridDB's are near it.</summary>
        internal const double HeroAspect = 3840.0 / 1240;
        /// <summary>Textless 16:9 art (the art service's Wide kind).</summary>
        internal const double WideAspect = 16.0 / 9;

        /// <summary>
        /// The hero stays first unless another shape keeps this much more of itself: it is the art every game has, and a
        /// banner near the middle of two shapes shouldn't swap its art back and forth.
        /// </summary>
        internal const double HeroMargin = 0.10;

        /// <summary>The share of a picture shaped <paramref name="art"/> that stays in view cut to fill a banner shaped <paramref name="box"/>.</summary>
        internal static double Kept(double art, double box) => Math.Min(art, box) / Math.Max(art, box);

        internal static double Aspect(ArtShape shape) => shape switch
        {
            ArtShape.Hero => HeroAspect,
            ArtShape.Wide => WideAspect,
            _ => 1,
        };

        /// <summary>The hero, 16:9 and square shapes, the one that fits a banner shaped <paramref name="box"/> best first.</summary>
        internal static ArtShape[] Rank(double box)
        {
            if (!(box > 0) || double.IsInfinity(box)) box = HeroAspect;
            return Enum.GetValues<ArtShape>()
                .OrderByDescending(shape => Kept(Aspect(shape), box) + (shape == ArtShape.Hero ? HeroMargin : 0))
                .ToArray();
        }
    }
}
