using Scarlett.Services.ScreenLights;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// A controller whose stick lights take a new colour many times a second, for Match the screen in games
    /// (ScreenLights.ScreenLightsService), beside <see cref="IControllerLights"/>, which sets what the player chose. From
    /// one thread at a time; nothing throws.
    /// <para>Only the ROG Allys have one (AllyScreenLights). A Legion Go 2's lights are a Windows Dynamic Lighting device, and
    /// its own would go through that (AllyLampArray). Not made yet, because three things are only known by measuring them
    /// on the device: how often it takes a colour (MinUpdateInterval), whether its left and right lamps can differ (the
    /// lamps' number and places), and whether Windows leaves the lamps to Scarlett behind a game (Background light
    /// control). The first Legion Go and the Go S are left out: the command known for them stores what it is given.</para>
    /// </summary>
    internal interface IScreenLights
    {
        /// <summary>The left and right stick can have a colour each (Settings offers Sides).</summary>
        bool SidesApart { get; }
        /// <summary>The first colours, over whatever the lights show now. Also after anything but <see cref="LightWrite.Taken"/> or Busy.</summary>
        LightWrite Start(LightBytes left, LightBytes right);
        /// <summary>From the colours shown to others. Returns within a few milliseconds and never waits for the controller to be free.</summary>
        LightWrite Change((LightBytes Left, LightBytes Right) shown, LightBytes left, LightBytes right);
        /// <summary>Nothing to change for a while, or the end: lets go of the controller until the next change.</summary>
        void Rest();
    }
}
