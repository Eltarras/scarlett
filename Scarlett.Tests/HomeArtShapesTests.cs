using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class HomeArtShapesTests
    {
        [Theory]
        [InlineData(1920, 1200, ArtShape.Wide)]    // Scarlett Default on 16:10 (Go 2, Ally X): a 1.98:1 banner
        [InlineData(1920, 1080, ArtShape.Hero)]    // Scarlett Default on 16:9: 2.26:1, 16:9 keeps 79 %, not 10 more than the hero's 73 %
        [InlineData(3440, 1440, ArtShape.Hero)]    // Scarlett Default on 21:9: 2.78:1, the hero keeps 90 %
        [InlineData(1536, 1200, ArtShape.Wide)]    // between Blades' blades on 16:10: 1.58:1
        [InlineData(1536, 1080, ArtShape.Wide)]    // between Blades' blades on 16:9: 1.81:1
        public void TheBannersShapePicksTheArt(double width, double height, ArtShape first) =>
            Assert.Equal(first, HomeArtShapes.Rank(width / BannerFit.Height(width, height))[0]);

        [Fact]
        public void AWideBannerKeepsTheHeroFirst() =>
            Assert.Equal(new[] { ArtShape.Hero, ArtShape.Wide, ArtShape.Square }, HomeArtShapes.Rank(HomeArtShapes.HeroAspect));

        [Fact]
        public void ASquareBannerPutsSquareArtFirst() =>
            Assert.Equal(ArtShape.Square, HomeArtShapes.Rank(1)[0]);

        [Fact]
        public void TheHeroOnlyGivesWayWhenAnotherShapeKeepsClearlyMore()
        {
            // Halfway between 16:9 and the hero's shape (by what each keeps), the hero still comes first.
            double box = System.Math.Sqrt(HomeArtShapes.HeroAspect * HomeArtShapes.WideAspect);
            Assert.Equal(ArtShape.Hero, HomeArtShapes.Rank(box)[0]);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        public void ABannerNotLaidOutYetUsesTheHero(double box) =>
            Assert.Equal(ArtShape.Hero, HomeArtShapes.Rank(box)[0]);

        [Theory]
        [InlineData(16.0 / 9, 16.0 / 9, 1)]
        [InlineData(1, 2, 0.5)]
        [InlineData(2, 1, 0.5)]
        public void KeptIsTheShareLeftInView(double art, double box, double kept) =>
            Assert.Equal(kept, HomeArtShapes.Kept(art, box), 6);
    }
}
