using Scarlett.Services.Power;
using System;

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

        private readonly SilentSensor _cpu = new(), _gpu = new(), _fan = new();

        public int? CpuTemperature => Sensor(0x00120094, _cpu);
        public int? GpuTemperature => Sensor(0x00120097, _gpu);
        /// <summary>The firmware gives hundreds of revolutions per minute.</summary>
        public int? FanRpm => Sensor(0x00110013, _fan) is int f ? f * 100 : null;

        // The firmware marks a reading it has with bit 16; the value is in the low 16 bits, and 0 means none.
        // One that never answers on this device is asked less often (SilentSensor).
        private static int? Sensor(uint dev, SilentSensor silent)
        {
            if (!silent.MayAsk(Environment.TickCount64)) return null;
            int? answer = AsusAcpi.Get(dev);
            silent.Asked(answer != null, Environment.TickCount64);
            return answer is int v && (v & 0x00010000) != 0 && (v & 0xFFFF) > 0 ? v & 0xFFFF : null;
        }
    }
}
