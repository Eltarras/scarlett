using Scarlett.Services.Library;
using Xunit;

namespace Scarlett.Tests
{
    public class AppIconCorrectionsTests
    {
        // Four bytes a pixel: blue, green, red, alpha.
        private static byte[] Pixel(byte blue, byte green, byte red, byte alpha) => new[] { blue, green, red, alpha };

        [Fact]
        public void The_plate_turns_xbox_green()
        {
            var px = Pixel(0, 0, 0, 255);
            AppIconCorrections.WhiteOnXboxGreen(px);
            Assert.Equal(new byte[] { 0x10, 0x7C, 0x10, 255 }, px);
        }

        [Fact]
        public void The_sphere_turns_white()
        {
            var px = Pixel(0, 255, 0, 255);
            AppIconCorrections.WhiteOnXboxGreen(px);
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, px);
        }

        [Fact]
        public void A_half_green_edge_is_half_way_between()
        {
            // t = 128 / 255: red and blue 0x10 + (255 - 0x10) * t, green 0x7C + (255 - 0x7C) * t, rounded.
            var px = Pixel(0, 128, 0, 255);
            AppIconCorrections.WhiteOnXboxGreen(px);
            Assert.Equal(new byte[] { 136, 190, 136, 255 }, px);
        }

        [Fact]
        public void Alpha_is_kept()
        {
            var px = new byte[] { 0, 255, 0, 90, 0, 0, 0, 0, 0, 128, 0, 200 };
            AppIconCorrections.WhiteOnXboxGreen(px);
            Assert.Equal(90, px[3]);
            Assert.Equal(0, px[7]);
            Assert.Equal(200, px[11]);
        }

        [Fact]
        public void Only_the_xbox_app_is_corrected()
        {
            Assert.True(AppIconCorrections.AppliesTo("Microsoft.GamingApp_8wekyb3d8bbwe"));
            Assert.True(AppIconCorrections.AppliesTo("microsoft.gamingapp_8wekyb3d8bbwe"));
            Assert.False(AppIconCorrections.AppliesTo("Microsoft.WindowsCalculator_8wekyb3d8bbwe"));
            Assert.False(AppIconCorrections.AppliesTo(null));

            var other = Pixel(0, 255, 0, 255);
            AppIconCorrections.Apply("Microsoft.WindowsCalculator_8wekyb3d8bbwe", other);
            Assert.Equal(new byte[] { 0, 255, 0, 255 }, other);
        }
    }
}
