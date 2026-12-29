using Scarlett.Services.Power;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>What the log says when ASUS's driver fails a call (AcpiFailures): the setting by name, a failed read once.</summary>
    public sealed class AcpiFailuresTests
    {
        [Fact]
        public void ASensorThatKeepsFailingIsSaidOnceByName()
        {
            var failures = new AcpiFailures();
            Assert.Equal("[ACPI] reading GPU temperature (0x00120097) failed: error 1 (said once)", failures.Line(write: false, AsusAcpi.GpuTemperature, 1));
            for (int second = 0; second < 90; second++) Assert.Null(failures.Line(write: false, AsusAcpi.GpuTemperature, 1));
        }

        [Fact]
        public void AnotherSensorOrAnotherErrorIsSaidToo()
        {
            var failures = new AcpiFailures();
            Assert.NotNull(failures.Line(write: false, AsusAcpi.GpuTemperature, 1));
            Assert.Contains("fan speed", failures.Line(write: false, AsusAcpi.FanSpeed, 1));
            Assert.Contains("error 31", failures.Line(write: false, AsusAcpi.GpuTemperature, 31));
            Assert.Null(failures.Line(write: false, AsusAcpi.GpuTemperature, 1));
        }

        [Fact]
        public void EveryFailedWriteIsSaid()
        {
            var failures = new AcpiFailures();
            Assert.NotNull(failures.Line(write: false, AsusAcpi.SustainedLimit, 1));
            for (int i = 0; i < 2; i++)
                Assert.Equal("[ACPI] writing steady power limit (0x001200A3) failed: error 1", failures.Line(write: true, AsusAcpi.SustainedLimit, 1));
        }

        [Fact]
        public void ASettingWithoutANameKeepsItsNumber() => Assert.Equal("0x00120057", AcpiFailures.Name(0x00120057));
    }
}
