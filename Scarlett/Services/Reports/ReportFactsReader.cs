using Microsoft.Win32;
using Scarlett.Models;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.IO;

namespace Scarlett.Services.Reports
{
    /// <summary>
    /// Reads what a problem report says about this install (<see cref="ReportFacts"/>) and the player's own words its
    /// scrubber takes out (<see cref="ReportScrubber.Personal"/>). Windows-only; the report itself is built and tested
    /// without it.
    /// </summary>
    internal static class ReportFactsReader
    {
        internal static ReportFacts Read()
        {
            var d = SettingsStore.Data;
            return new ReportFacts(
                Version: AppVersion(),
                Channel: ExperimentalFeatures.Channel == UpdateChannel.Experimental ? "Experimental" : "Stable",
                Device: Device(),
                Profile: DeviceProfile.Get(d.DeviceProfile).Name,
                Windows: WindowsVersion(),
                Control: DeviceProfile.IsLivingRoom ? "Not used on a living-room PC"
                    : d.ScarlettPowerControl ? "Scarlett"
                    : d.DeviceControlApp is { Length: > 0 } app ? app
                    : "The device's own app",
                Power: $"{WayName(d.DefaultPowerWayBattery)} on battery, {WayName(d.DefaultPowerWayPlugged)} plugged in",
                Language: AppLanguage.Tag is { Length: > 0 } tag ? tag : "Windows' language");
        }

        /// <summary>The Windows user name and profile folder, the PC's name, the name on Home and the Xbox gamertag.</summary>
        internal static IEnumerable<ReportScrubber.Personal> PersonalWords()
        {
            yield return new(Safe(() => Environment.UserName), "<user>");
            yield return new(Safe(() => Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\'))), "<user>");
            yield return new(Safe(() => Environment.MachineName), "<pc>");
            yield return new(SettingsStore.Data.ProfileName, "<name>");
            foreach (var profile in ProfileRules.All(SettingsStore.Data)) yield return new(profile.Name, "<name>");
            yield return new(Safe(() => Library.XboxFriends.Gamertag), "<name>");
        }

        private static string WayName(string? id) => PowerWays.Parse(id) switch
        {
            PowerWay.Dynamic => "Dynamic",
            PowerWay.BatteryLife => "Battery life",
            _ => "Manual",
        };

        private static string AppVersion()
        {
            try
            {
                var v = Windows.ApplicationModel.Package.Current.Id.Version;
                return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
            }
            catch (Exception) { return "unknown"; }
        }

        /// <summary>"ROG Xbox Ally X (ASUSTeK COMPUTER INC. RC73XA_RC73XA)": the model Scarlett recognised, and Windows' own names.</summary>
        private static string Device()
        {
            string maker = "", product = "";
            try
            {
                using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
                maker = (bios?.GetValue("SystemManufacturer") as string ?? "").Trim();
                product = (bios?.GetValue("SystemProductName") as string ?? "").Trim();
            }
            catch (Exception) { }
            string hardware = $"{maker} {product}".Trim();
            string? known = DeviceProfile.Detected?.Name ?? AllyModel.Unrecognized?.Name;
            if (known == null) return hardware.Length > 0 ? hardware : "Unknown PC";
            return hardware.Length > 0 ? $"{known} ({hardware})" : known;
        }

        /// <summary>"10.0.26100.4652 (24H2)".</summary>
        private static string WindowsVersion()
        {
            var os = Environment.OSVersion.Version;
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                string build = key?.GetValue("CurrentBuild") as string ?? os.Build.ToString();
                string ubr = key?.GetValue("UBR") is int u ? $".{u}" : "";
                string release = key?.GetValue("DisplayVersion") as string is { Length: > 0 } r ? $" ({r})" : "";
                return $"{os.Major}.{os.Minor}.{build}{ubr}{release}";
            }
            catch (Exception) { return os.ToString(); }
        }

        private static string? Safe(Func<string?> read)
        {
            try { return read(); }
            catch (Exception) { return null; }
        }
    }
}
