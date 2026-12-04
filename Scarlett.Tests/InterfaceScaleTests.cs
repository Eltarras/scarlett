using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class InterfaceScaleTests
    {
        [Theory]
        [InlineData(1280, 720, 1.0)]     // a handheld's own layout
        [InlineData(1920, 1080, 1.5)]    // a 1080p TV at 100%
        [InlineData(3840, 2160, 3.0)]    // a 4K TV at 100%
        [InlineData(3440, 1440, 2.0)]    // 21:9 at 100%: height decides
        [InlineData(1463, 617, 0.86)]    // 21:9 scaled up in Windows: shrunk back so Home still fits
        [InlineData(5120, 1440, 2.0)]    // 32:9
        [InlineData(1280, 800, 1.0)]     // 16:10: width decides
        [InlineData(1024, 768, 0.8)]     // 4:3
        public void ALivingRoomPcFitsTheDesignToItsDisplay(double width, double height, double expected) =>
            Assert.Equal(expected, InterfaceScale.For(width, height, fit: true, InterfaceScale.DefaultSize));

        [Theory]
        [InlineData(1280, 720)]
        [InlineData(1920, 1080)]
        [InlineData(3440, 1440)]
        public void AHandheldFollowsWindows(double width, double height) =>
            Assert.Equal(1.0, InterfaceScale.For(width, height, fit: false, InterfaceScale.DefaultSize));

        [Fact]
        public void TheSizeSettingAppliesOnTop()
        {
            Assert.Equal(1.25, InterfaceScale.For(1280, 720, fit: false, 125));
            Assert.Equal(1.6, InterfaceScale.For(3440, 1440, fit: true, 80));
            // Settings saved before the option existed have no size.
            Assert.Equal(1.0, InterfaceScale.For(1280, 720, fit: true, 0));
        }

        [Fact]
        public void AWindowNotMeasuredYetIsLeftAlone()
        {
            Assert.Equal(1.0, InterfaceScale.For(0, 0, fit: true, 100));
            Assert.Equal(1.0, InterfaceScale.For(double.PositiveInfinity, 720, fit: true, 100));
        }

        [Fact]
        public void SteppingStopsAtEitherEnd()
        {
            Assert.Equal(110, InterfaceScale.Step(100, 1));
            Assert.Equal(90, InterfaceScale.Step(100, -1));
            Assert.Equal(125, InterfaceScale.Step(125, 1));
            Assert.Equal(70, InterfaceScale.Step(70, -1));
            Assert.Equal(110, InterfaceScale.Step(95, 1)); // an unknown value starts from the default
        }
    }
}
