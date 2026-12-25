using Scarlett.Models;
using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The lights on battery and plugged in (LightsBySource).</summary>
    public sealed class LightsBySourceTests
    {
        private static StickLighting Look(string colour, bool on = true) => new() { Colour = colour, On = on };

        [Fact]
        public void WithoutTheSwitchBothSourcesHaveTheSameLights()
        {
            var d = new ScarlettSettingsData();
            Assert.Null(LightsBySource.Rings(d, battery: true));
            Assert.True(LightsBySource.XboxButton(d, battery: true));
            LightsBySource.SetRings(d, battery: true, Look("red"));
            LightsBySource.SetXboxButton(d, battery: true, on: false);
            Assert.Equal("red", LightsBySource.Rings(d, battery: false)!.Colour);
            Assert.False(LightsBySource.XboxButton(d, battery: false));
            Assert.Null(d.StickLightingBattery);
            Assert.Null(d.XboxButtonLightBattery);
        }

        [Fact]
        public void BatteryStartsWithTheLightsAsTheyAreThenHasItsOwn()
        {
            var d = new ScarlettSettingsData { StickLighting = Look("red") };
            LightsBySource.Separate(d, true);
            Assert.Equal("red", LightsBySource.Rings(d, battery: true)!.Colour);
            // The request: sticks dark and the Xbox button lit on battery, everything lit plugged in.
            LightsBySource.SetRings(d, battery: true, Look("red", on: false));
            Assert.False(LightsBySource.Rings(d, battery: true)!.On);
            Assert.True(LightsBySource.Rings(d, battery: false)!.On);
            Assert.True(LightsBySource.XboxButton(d, battery: true));
            // A change for plugged in leaves battery's alone.
            LightsBySource.SetRings(d, battery: false, Look("blue"));
            LightsBySource.SetXboxButton(d, battery: false, on: false);
            Assert.Equal(("red", false), (LightsBySource.Rings(d, battery: true)!.Colour, LightsBySource.Rings(d, battery: true)!.On));
            Assert.True(LightsBySource.XboxButton(d, battery: true));
            Assert.False(LightsBySource.XboxButton(d, battery: false));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheRingsAreSetForBothSourcesOrNeither(bool battery)
        {
            // Set for one alone, its look would stay on the sticks after the charger went in or out.
            var d = new ScarlettSettingsData();
            LightsBySource.Separate(d, true);
            Assert.Null(LightsBySource.Rings(d, battery: true));
            Assert.Null(LightsBySource.Rings(d, battery: false));
            LightsBySource.SetRings(d, battery, Look("red"));
            Assert.Equal("red", LightsBySource.Rings(d, battery)!.Colour);
            Assert.Equal(new StickLighting().Colour, LightsBySource.Rings(d, !battery)!.Colour);
        }

        [Fact]
        public void SwitchedOffThePluggedInLightsCountAndBatterysAreKept()
        {
            var d = new ScarlettSettingsData { StickLighting = Look("red") };
            LightsBySource.Separate(d, true);
            LightsBySource.SetRings(d, battery: true, Look("blue"));
            LightsBySource.SetXboxButton(d, battery: true, on: false);
            LightsBySource.Separate(d, false);
            Assert.Equal("red", LightsBySource.Rings(d, battery: true)!.Colour);
            Assert.True(LightsBySource.XboxButton(d, battery: true));
            LightsBySource.Separate(d, true);
            Assert.Equal("blue", LightsBySource.Rings(d, battery: true)!.Colour);
            Assert.False(LightsBySource.XboxButton(d, battery: true));
        }
    }
}
