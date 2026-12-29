using System.Collections.Generic;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// What the log says when ASUS's driver fails a call (<see cref="AsusAcpi"/>): which setting it was, and a failed read
    /// only once. The sensors are read every second while a menu shows them, and one a model doesn't have used to fill the
    /// log with the same nameless line. Pure, linked into the tests.
    /// </summary>
    internal sealed class AcpiFailures
    {
        private readonly HashSet<(uint Setting, int Error)> _readsSaid = new();

        /// <summary>
        /// The line for a failed call, or null when this read has failed with this error before. A write is something
        /// Scarlett or the player did, so each one that fails is said. Any thread.
        /// </summary>
        internal string? Line(bool write, uint setting, int error)
        {
            if (write) return $"[ACPI] writing {Name(setting)} failed: error {error}";
            lock (_readsSaid)
                if (!_readsSaid.Add((setting, error))) return null;
            return $"[ACPI] reading {Name(setting)} failed: error {error} (said once)";
        }

        /// <summary>"GPU temperature (0x00120097)"; the number alone for a setting without a name here.</summary>
        internal static string Name(uint setting)
        {
            string? name = setting switch
            {
                AsusAcpi.CpuTemperature => "CPU temperature",
                AsusAcpi.GpuTemperature => "GPU temperature",
                AsusAcpi.FanSpeed => "fan speed",
                AsusAcpi.SustainedLimit => "steady power limit",
                AsusAcpi.SlowBoostLimit => "slow power limit",
                AsusAcpi.FastBoostLimit => "fast power limit",
                AsusAcpi.PerformanceMode => "performance mode",
                FanCurve.CpuFan => "CPU fan curve",
                FanCurve.GpuFan => "GPU fan curve",
                AsusVideoMemory.ListedSetting or AsusVideoMemory.FixedSetting => "video memory",
                _ => null,
            };
            return name == null ? $"0x{setting:X8}" : $"{name} (0x{setting:X8})";
        }
    }
}
