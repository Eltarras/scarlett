using Scarlett.Services.Power;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// Temperatures and fan speed read through ASUS's ACPI interface (every second while the Command Center widget is
    /// open). The Ally's, and also offered on a generic PC: other ASUS machines (ROG laptops) answer the same reads,
    /// and the widget has always shown theirs. Elsewhere the interface isn't there and every reading is null.
    /// </summary>
    internal sealed class AsusAcpiSensors : ISensorReadings
    {
        internal static readonly AsusAcpiSensors Instance = new();

        public int? CpuTemperature => Sensor(AsusAcpi.CpuTemperature);
        public int? GpuTemperature => Sensor(AsusAcpi.GpuTemperature);
        /// <summary>The firmware gives hundreds of revolutions per minute.</summary>
        public int? FanRpm => Sensor(AsusAcpi.FanSpeed) is int f ? f * 100 : null;

        // The firmware marks a reading it has with bit 16; the value is in the low 16 bits, and 0 means none.
        private static int? Sensor(uint dev) =>
            AsusAcpi.Get(dev) is int v && (v & 0x00010000) != 0 && (v & 0xFFFF) > 0 ? v & 0xFFFF : null;
    }
}
