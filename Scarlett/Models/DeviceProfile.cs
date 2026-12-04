using Scarlett.Services;
using Scarlett.Services.Power;
using System;
using System.Linq;

namespace Scarlett.Models
{
    /// <summary>A device choice for presentation. Hardware capabilities always come from AllyModel.Current.</summary>
    internal sealed record DeviceProfile(string Id, string Name, string Detail, AllyModel? Ally = null)
    {
        internal const string DesktopId = "desktop";
        internal static bool IsLivingRoom => SettingsStore.Data.DeviceProfile == DesktopId;
        internal static readonly DeviceProfile OtherHandheld = new("handheld", "Another handheld", "Built-in screen and controls");

        internal static readonly DeviceProfile[] All = AllyModel.Models.Select(model => new DeviceProfile(
            model.BoardPrefix, model.Name,
            model.BoardPrefix switch
            {
                AllyModel.XboxAllyX20Board => "OLED · AMD Ryzen AI Z2 Extreme",
                "RC73X" => "Black · AMD Ryzen AI Z2 Extreme",
                "RC73Y" => "White · AMD Ryzen Z2 A",
                "RC72L" => "Black · AMD Ryzen Z1 Extreme",
                _ => "White · AMD Ryzen Z1 series",
            }, model)).Concat(new[]
            {
                OtherHandheld,
                new DeviceProfile(DesktopId, "Living-room PC", "Full-screen on a TV with a controller"),
            }).ToArray();

        internal static DeviceProfile? Detected => Array.Find(All, profile => profile.Ally != null && profile.Ally == AllyModel.Current);
        internal static DeviceProfile Get(string? id) => Array.Find(All, profile => profile.Id == id) ?? Detected ?? OtherHandheld;

        // Existing X20s could only select a different handheld profile before the X20 had its own.
        internal static bool UpgradeX20Selection(ScarlettSettingsData settings, AllyModel? detected)
        {
            // 0.1.7 saved the X20 as RC74XA; the profile id is now RC74X.
            if (settings.DeviceProfile == AllyModel.OldXboxAllyX20Board)
            {
                settings.DeviceProfile = AllyModel.XboxAllyX20Board;
                settings.X20DeviceProfileMigrated = true;
                return true;
            }
            if (settings.X20DeviceProfileMigrated || detected?.BoardPrefix != AllyModel.XboxAllyX20Board) return false;
            if (settings.DeviceProfile != DesktopId) settings.DeviceProfile = AllyModel.XboxAllyX20Board;
            settings.X20DeviceProfileMigrated = true;
            return true;
        }
    }
}
