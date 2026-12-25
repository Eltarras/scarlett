using Scarlett.Services;
using System;
using Windows.Gaming.Input;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// A Switch Pro Controller's full reports (SwitchPro). All but the stick clicks were recorded over Bluetooth on a ROG
    /// Ally, from a Nyko Core, which identifies itself as a Switch Pro Controller (057E:2009): Windows listed it as a
    /// gamepad, and no press reached Scarlett. Not tried with Nintendo's own controller.
    /// </summary>
    public sealed class SwitchProTests
    {
        private static PadReading Read(string hex) => SwitchPro.Read(Convert.FromHexString(hex.Replace("-", "")));

        [Theory]
        [InlineData("30-95-40-00-00-00-00-F8-7F-00-F8-7F-00", "None")]
        [InlineData("30-73-40-08-00-00-00-F8-7F-00-F8-7F-00", "A")]
        [InlineData("30-E2-40-04-00-00-00-F8-7F-00-F8-7F-00", "B")]
        [InlineData("30-39-40-02-00-00-00-F8-7F-00-F8-7F-00", "X")]
        [InlineData("30-0B-40-01-00-00-00-F8-7F-00-F8-7F-00", "Y")]
        [InlineData("30-2A-40-00-00-01-00-F8-7F-00-F8-7F-00", "DPadDown")]
        [InlineData("30-E3-40-00-00-02-00-F8-7F-00-F8-7F-00", "DPadUp")]
        [InlineData("30-B1-40-00-00-04-00-F8-7F-00-F8-7F-00", "DPadRight")]
        [InlineData("30-73-40-00-00-08-00-F8-7F-00-F8-7F-00", "DPadLeft")]
        [InlineData("30-38-40-00-00-40-00-F8-7F-00-F8-7F-00", "LeftShoulder")]
        [InlineData("30-74-40-40-00-00-00-F8-7F-00-F8-7F-00", "RightShoulder")]
        [InlineData("30-80-40-00-01-00-00-F8-7F-00-F8-7F-00", "View")]
        [InlineData("30-E6-40-00-02-00-00-F8-7F-00-F8-7F-00", "Menu")]
        [InlineData("30-00-40-00-04-00-00-F8-7F-00-F8-7F-00", "RightThumbstick")] // not recorded
        [InlineData("30-00-40-00-08-00-00-F8-7F-00-F8-7F-00", "LeftThumbstick")]  // not recorded
        [InlineData("30-5F-40-00-10-00-00-F8-7F-00-F8-7F-00", "None")] // Home
        [InlineData("30-22-40-00-20-00-00-F8-7F-00-F8-7F-00", "None")] // Capture
        public void EachButtonIsTheOneWithItsLetter(string report, string button) =>
            Assert.Equal(button, Read(report).Buttons.ToString());

        [Fact]
        public void ZlAndZrAreTheTriggers()
        {
            var zl = Read("30-6E-40-00-00-80-00-F8-7F-00-F8-7F-00");
            var zr = Read("30-AB-40-80-00-00-00-F8-7F-00-F8-7F-00");
            Assert.Equal((1.0, 0.0), (zl.LeftTrigger, zl.RightTrigger));
            Assert.Equal((0.0, 1.0), (zr.LeftTrigger, zr.RightTrigger));
        }

        [Theory]
        [InlineData("30-8A-40-00-00-00-00-E8-FF-00-F8-7F-00", 0, 1, 0, 0)]
        [InlineData("30-D0-40-00-00-00-00-08-00-00-F8-7F-00", 0, -1, 0, 0)]
        [InlineData("30-7B-40-00-00-00-FF-FF-7F-00-F8-7F-00", 1, 0, 0, 0)]
        [InlineData("30-F4-40-00-00-00-00-F8-7F-00-E8-FF-00", 0, 0, 0, 1)]
        [InlineData("30-48-40-00-00-00-00-F8-7F-00-08-00-00", 0, 0, 0, -1)]
        [InlineData("30-A3-40-00-00-00-00-F8-7F-00-F0-7F-00", 0, 0, -1, 0)]
        [InlineData("30-FD-40-00-00-00-00-F8-7F-FF-FF-7F-00", 0, 0, 1, 0)]
        public void TheSticksReadUpAndRightAsPositive(string report, double x, double y, double rightX, double rightY)
        {
            var r = Read(report);
            Assert.Equal(x, r.X, 0.01);
            Assert.Equal(y, r.Y, 0.01);
            Assert.Equal(rightX, r.RightX, 0.01);
            Assert.Equal(rightY, r.RightY, 0.01);
        }

        [Fact]
        public void AtRestItIsNotInUse() => Assert.False(Read("30-95-40-00-00-00-00-F8-7F-00-F8-7F-00").InUse);

        [Theory]
        [InlineData("3F-FF-FF-0F-FF-FF-FF-FF-FF-FF-FF-FF")] // the simple report: Windows reads it
        [InlineData("30-95-40-08")]                         // cut short
        [InlineData("")]
        public void AnythingElseReadsAsNothing(string report) => Assert.Equal(default, Read(report));

        [Theory]
        [InlineData(@"\\?\HID#{00001124-0000-1000-8000-00805F9B34FB}_VID&0002057E_PID&2009#a&298b46df&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", true)]
        [InlineData(@"\\?\HID#VID_057E&PID_2009#9&35c399e5&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", true)]
        [InlineData(@"\\?\HID#VID_045E&PID_028E&IG_00#8&859f50c&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", false)]
        [InlineData("", false)]
        public void ItIsKnownByItsPath(string path, bool expected) => Assert.Equal(expected, SwitchPro.IsPath(path));
    }
}
