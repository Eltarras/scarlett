using Scarlett.Models;

namespace Scarlett.Services
{
    /// <summary>
    /// Which lights are wanted on battery and plugged in: the stick lighting and the X20's Xbox button light. With
    /// Different lights on battery off (the default) there is one set for both, as ever
    /// (<see cref="ScarlettSettingsData.StickLighting"/>, <see cref="ScarlettSettingsData.XboxButtonLight"/>); on, those are
    /// the ones for plugged in, and battery has its own. The rings' two looks are always both set or both null (null:
    /// Scarlett leaves the rings alone), so a look written on one source never stays on the other for want of one. Pure:
    /// the tests check it.
    /// </summary>
    internal static class LightsBySource
    {
        /// <summary>The rings' look, or null while Scarlett leaves them alone.</summary>
        public static StickLighting? Rings(ScarlettSettingsData d, bool battery) =>
            battery && d.SeparateBatteryLights ? d.StickLightingBattery ?? d.StickLighting : d.StickLighting;

        /// <summary>The Xbox button's light: on until it is switched off.</summary>
        public static bool XboxButton(ScarlettSettingsData d, bool battery) =>
            (battery && d.SeparateBatteryLights ? d.XboxButtonLightBattery ?? d.XboxButtonLight : d.XboxButtonLight) ?? true;

        /// <summary>
        /// The rings' look for a source changed. The other source's, when nothing was set yet, becomes what Settings
        /// showed for it: the defaults.
        /// </summary>
        public static void SetRings(ScarlettSettingsData d, bool battery, StickLighting look)
        {
            if (!d.SeparateBatteryLights)
            {
                d.StickLighting = look;
                return;
            }
            var other = Rings(d, !battery)?.Copy() ?? new StickLighting();
            d.StickLighting = battery ? other : look;
            d.StickLightingBattery = battery ? look : other;
        }

        /// <summary>The Xbox button's light for a source was switched.</summary>
        public static void SetXboxButton(ScarlettSettingsData d, bool battery, bool on)
        {
            if (battery && d.SeparateBatteryLights) d.XboxButtonLightBattery = on;
            else d.XboxButtonLight = on;
        }

        /// <summary>
        /// Different lights on battery switched on or off. The first time on, battery starts with the lights as they are;
        /// off, the plugged-in ones count everywhere and battery's are kept for the next time.
        /// </summary>
        public static void Separate(ScarlettSettingsData d, bool on)
        {
            d.SeparateBatteryLights = on;
            if (!on) return;
            d.StickLightingBattery ??= d.StickLighting?.Copy();
            d.XboxButtonLightBattery ??= d.XboxButtonLight ?? true;
        }
    }
}
