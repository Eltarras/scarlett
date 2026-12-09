using Scarlett.Services.Power;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// The Ally's fan profiles: <see cref="FanProfiles"/>, set through <see cref="AllyPower"/>, which checks once
    /// whether the firmware has them and writes the choice with the power limits.
    /// </summary>
    internal sealed class AllyThermal : IThermalControl
    {
        public bool Available => AllyPower.FanProfilesAvailable;
        public (string Id, string Mode, string Key)[] Choices => FanProfiles.Choices;
        public string? Set(string? id) => AllyPower.SetFanMode(id);
        public string Normalize(string? id) => FanProfiles.Normalize(id);
        public string KeyFor(string? id) => FanProfiles.KeyFor(id);
        public string? UnsupportedReasonKey => null;
    }
}
