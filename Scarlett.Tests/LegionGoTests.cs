using Scarlett.Services;
using Scarlett.Services.Power;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Legion Go detection and button reports. Product ids, BIOS family and report layouts are the ones Handheld
    /// Companion and Handheld Daemon use for real devices.
    /// </summary>
    public sealed class LegionGoTests
    {
        [Theory]
        [InlineData("83E1", "Lenovo Legion Go", 30)]
        [InlineData("83N0", "Lenovo Legion Go 2", 35)]
        [InlineData("83N1", "Lenovo Legion Go 2", 35)]
        [InlineData("83L3", "Lenovo Legion Go S", 30)]
        [InlineData("83N6", "Lenovo Legion Go S", 30)]
        [InlineData("83Q2", "Lenovo Legion Go S", 30)]
        [InlineData(" 83q3 ", "Lenovo Legion Go S", 30)]
        public void RecognizesEachLegionGo(string product, string name, int maxWatts)
        {
            var model = LegionModel.Match("LENOVO", "LENOVO", product);
            Assert.Equal(name, model?.Name);
            Assert.Equal(maxWatts, model?.MaxWatts);
        }

        [Theory]
        [InlineData("", "N3CN29WW")]             // product name missing
        [InlineData("INVALID", "n3cn29ww_tdp02")]
        public void RecognizesTheOriginalGoFromItsBiosFamily(string product, string bios) =>
            Assert.Equal("legion-go", LegionModel.Match("LENOVO", "LENOVO", product, bios)?.Id);

        [Theory]
        [InlineData("LENOVO", "LENOVO", "82WQ", "M3CN41WW")]              // a Legion laptop: same interface, other limits
        [InlineData("LENOVO", "LENOVO", "83E10", "")]
        [InlineData("ASUSTeK COMPUTER INC.", "", "83E1", "N3CN29WW")]
        [InlineData("", "", "", "")]
        public void LeavesEverythingElseAlone(string maker, string boardMaker, string product, string bios) =>
            Assert.Null(LegionModel.Match(maker, boardMaker, product, bios));

        [Fact]
        public void ExperimentalProfilesUseTheSameModels()
        {
            Assert.Equal("legion-go-2", ExperimentalHandheld.Match("LENOVO", "LENOVO", "83N0")?.Id);
            Assert.Equal("legion-go", ExperimentalHandheld.Match("LENOVO", "LENOVO", "", "N3CN40WW")?.Id);
        }

        [Fact]
        public void EveryLimitScarlettOffersIsInsideEachModelsRange()
        {
            foreach (var model in LegionModel.Models)
                foreach (var (_, watts) in LegionModel.Presets)
                    Assert.InRange(watts, LegionModel.MinWatts, model.MaxWatts);
        }

        [Theory]
        [InlineData(@"\\?\HID#VID_17EF&PID_6182&MI_02&Col01#8&1a2b3c&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", "Detachable")]
        [InlineData(@"\\?\hid#vid_17ef&pid_61eb&mi_02#8&1a2b3c&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", "Detachable")]
        [InlineData(@"\\?\HID#VID_1A86&PID_E310&MI_06#8&1a2b3c&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", "BuiltIn")]
        public void FindsTheControllersButtonDevice(string path, string kind) =>
            Assert.Equal(kind, LegionButtons.Match(path)?.ToString());

        [Theory]
        [InlineData(@"\\?\HID#VID_1A86&PID_E310&MI_03#8&1a2b3c&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}")] // the Go S's settings interface
        [InlineData(@"\\?\HID#VID_17EF&PID_60EE&MI_00#8&1a2b3c&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}")] // some other Lenovo device
        [InlineData(@"\\?\HID#VID_0B05&PID_1B4C&MI_02&Col01#8&1a2b3c&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}")]
        public void IgnoresOtherDevices(string path) => Assert.Null(LegionButtons.Match(path));

        [Theory]
        [InlineData(0x17EF, 0x6182, true)]   // Legion Go, Xbox mode
        [InlineData(0x17EF, 0x61EB, true)]   // Legion Go 2
        [InlineData(0x1A86, 0xE310, true)]   // Legion Go S
        [InlineData(0x17EF, 0x60EE, false)]  // some other Lenovo device
        [InlineData(0x045E, 0x0B13, false)]  // an Xbox controller plugged in
        [InlineData(0x0B05, 0x1B4C, false)]  // the Ally's own, handled by AllyController
        public void OwnControlsAreNotAnExternalController(int vendor, int product, bool builtIn) =>
            Assert.Equal(builtIn, LegionButtons.IsBuiltInGamepad((ushort)vendor, (ushort)product));

        [Theory]
        [InlineData(0x00, "None")]
        [InlineData(0x80, "LegionL")]
        [InlineData(0x40, "LegionR")]
        [InlineData(0xC0, "LegionL, LegionR")]
        [InlineData(0x3F, "None")] // sticks and D-pad share the byte
        public void ReadsTheDetachableControllersReport(byte front, string expected)
        {
            var report = new byte[64];
            report[0] = 0x74;
            report[18] = front;
            Assert.Equal(expected, LegionButtons.Decode(LegionControllerKind.Detachable, report)?.ToString());
        }

        [Fact]
        public void SkipsDetachableReportsOfAnotherKind()
        {
            var report = new byte[64];
            report[0] = 0x04; // an answer to a settings command
            report[18] = 0xC0;
            Assert.Null(LegionButtons.Decode(LegionControllerKind.Detachable, report));
            Assert.Null(LegionButtons.Decode(LegionControllerKind.Detachable, new byte[] { 0x74, 0, 0 }));
        }

        [Theory]
        [InlineData(0x00, "None")]
        [InlineData(0x01, "LegionL")]
        [InlineData(0x02, "LegionR")]
        [InlineData(0xFC, "None")] // sticks and D-pad share the byte
        public void ReadsTheGoSReportBehindWindowsReportId(byte front, string expected)
        {
            var report = new byte[65];
            report[1] = front;
            Assert.Equal(expected, LegionButtons.Decode(LegionControllerKind.BuiltIn, report)?.ToString());
        }
    }
}
