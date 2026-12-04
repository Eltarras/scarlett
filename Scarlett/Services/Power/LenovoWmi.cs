using System;
using System.Management;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// Lenovo's firmware interface for its gaming devices, reached through WMI (namespace root\WMI): the channel
    /// Legion Space, Handheld Companion and Lenovo Legion Toolkit use. Two classes matter for power:
    ///   LENOVO_GAMEZONE_DATA   GetSmartFanMode / SetSmartFanMode: Quiet, Balanced, Performance or Custom
    ///   LENOVO_OTHER_METHOD    GetFeatureValue / SetFeatureValue: one value per feature id, e.g. a power limit
    /// The firmware only honours written power limits while the mode is Custom; any other mode puts its own back.
    /// Class and method definitions: https://docs.kernel.org/wmi/devices/lenovo-wmi-gamezone.html and
    /// https://docs.kernel.org/wmi/devices/lenovo-wmi-other.html
    /// Windows normally refuses these calls from a process that isn't elevated (the tools above all run as
    /// administrator), which is what <see cref="Outcome.Denied"/> reports.
    /// </summary>
    internal static class LenovoWmi
    {
        /// <summary>Missing: this firmware has no such interface. Denied and Failed: it may still work for an elevated caller.</summary>
        internal enum Outcome { Ok, Denied, Missing, Failed }

        private const string Scope = @"root\WMI";
        private const string GameZone = "LENOVO_GAMEZONE_DATA", Other = "LENOVO_OTHER_METHOD", Capabilities = "LENOVO_CAPABILITY_DATA_01";

        internal static Outcome GetMode(out uint mode) => Call(GameZone, "GetSmartFanMode", null, "Data", out mode);

        internal static Outcome SetMode(uint mode) => Call(GameZone, "SetSmartFanMode", new[] { ("Data", mode) }, null, out _);

        internal static Outcome GetFeature(uint id, out uint value) => Call(Other, "GetFeatureValue", new[] { ("IDs", id) }, "value", out value);

        internal static Outcome SetFeature(uint id, uint value) => Call(Other, "SetFeatureValue", new[] { ("IDs", id), ("value", value) }, null, out _);

        /// <summary>The range the firmware itself gives for a feature (its capability table), or null when it can't be read.</summary>
        internal static (uint Min, uint Max, uint Step)? Range(uint id)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(Scope, $"SELECT * FROM {Capabilities} WHERE IDs = {id}");
                using var found = searcher.Get();
                foreach (ManagementBaseObject row in found)
                    using (row)
                        return (Convert.ToUInt32(row["MinValue"]), Convert.ToUInt32(row["MaxValue"]), Convert.ToUInt32(row["Step"]));
            }
            catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidCastException or FormatException)
            {
                DebugLogger.Log($"[Lenovo] capability 0x{id:X8} not readable: {ex.Message}");
            }
            return null;
        }

        private static Outcome Call(string className, string method, (string Name, uint Value)[]? input, string? output, out uint value)
        {
            value = 0;
            try
            {
                using var searcher = new ManagementObjectSearcher(Scope, $"SELECT * FROM {className}");
                using var found = searcher.Get();
                foreach (ManagementObject instance in found)
                {
                    using (instance)
                    {
                        using var arguments = input == null ? null : instance.GetMethodParameters(method);
                        if (arguments != null)
                            foreach (var (name, argument) in input!) arguments[name] = argument;
                        using var result = instance.InvokeMethod(method, arguments, null);
                        if (output != null) value = Convert.ToUInt32(result[output]);
                        return Outcome.Ok;
                    }
                }
                // The class exists but shows no instance: what a process without admin rights sees.
                DebugLogger.Log($"[Lenovo] {className} has no instance for this process");
                return Outcome.Denied;
            }
            catch (ManagementException ex)
            {
                var outcome = ex.ErrorCode switch
                {
                    ManagementStatus.AccessDenied or ManagementStatus.PrivilegeNotHeld => Outcome.Denied,
                    ManagementStatus.InvalidClass or ManagementStatus.InvalidNamespace => Outcome.Missing,
                    _ => Outcome.Failed,
                };
                DebugLogger.Log($"[Lenovo] {className}.{method} {outcome}: {ex.ErrorCode} {ex.Message}");
                return outcome;
            }
            catch (UnauthorizedAccessException ex)
            {
                DebugLogger.Log($"[Lenovo] {className}.{method} denied: {ex.Message}");
                return Outcome.Denied;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Lenovo] {className}.{method} failed: {ex.GetType().Name} {ex.Message}");
                return Outcome.Failed;
            }
        }
    }
}
