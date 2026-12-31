using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using System;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Whose motion gyro aiming follows on a Legion Go: the choice (GyroSourcePicker), the motion in the controllers'
    /// reports (LegionMotionReader) and the commands for it. The axes here are made up: the real ones are still to be
    /// measured (LegionMotionFacts).
    /// </summary>
    public sealed class GyroSourceTests
    {
        private static ControllerMotion At(ControllerPlace place, double? sampled = 0) =>
            new(place, sampled is double at ? new GyroSample(1, 2, 3, at) : null);

        private const ControllerPlace On = ControllerPlace.Attached, Off = ControllerPlace.Detached, Connecting = ControllerPlace.Unknown;

        [Theory]
        [InlineData(On, On, GyroSensor.Tablet)]
        [InlineData(On, Off, GyroSensor.RightController)]
        [InlineData(Off, On, GyroSensor.Tablet)] // the right one is still held with the tablet
        [InlineData(Off, Off, GyroSensor.RightController)]
        [InlineData(On, Connecting, GyroSensor.Tablet)]
        [InlineData(Off, Connecting, GyroSensor.Tablet)]
        internal void AutomaticFollowsTheRightControllerOnceItIsOff(ControllerPlace left, ControllerPlace right, GyroSensor expected) =>
            Assert.Equal(expected, GyroSourcePicker.Wanted(GyroSource.Automatic, At(left), At(right), 0.1, attachedToo: false));

        [Fact]
        public void AutomaticFallsBackWhenTheRightControllerIsSilent()
        {
            Assert.Equal(GyroSensor.LeftController, GyroSourcePicker.Wanted(GyroSource.Automatic, At(Off, 1), At(Off, 0.5), 1.05, false));
            Assert.Equal(GyroSensor.Tablet, GyroSourcePicker.Wanted(GyroSource.Automatic, At(On, 1), At(Off, 0.5), 1.05, false));
            Assert.Equal(GyroSensor.Tablet, GyroSourcePicker.Wanted(GyroSource.Automatic, At(Off, null), At(Off, null), 1.05, false));
        }

        [Fact]
        public void AttachedTooTakesTheRightControllersMotionOnTheTablet()
        {
            Assert.Equal(GyroSensor.RightController, GyroSourcePicker.Wanted(GyroSource.Automatic, At(On), At(On), 0.1, attachedToo: true));
            Assert.Equal(GyroSensor.RightController, GyroSourcePicker.Wanted(GyroSource.Automatic, At(Off), At(On), 0.1, attachedToo: true));
            Assert.Equal(GyroSensor.Tablet, GyroSourcePicker.Wanted(GyroSource.Automatic, At(On), At(On, null), 0.1, attachedToo: true));
        }

        [Fact]
        public void AChosenSensorStaysAttachedOrNot()
        {
            foreach (var place in new[] { On, Off })
            {
                Assert.Equal(GyroSensor.LeftController, GyroSourcePicker.Wanted(GyroSource.LeftController, At(place), At(Off), 0.1, false));
                Assert.Equal(GyroSensor.RightController, GyroSourcePicker.Wanted(GyroSource.RightController, At(Off), At(place), 0.1, false));
                Assert.Equal(GyroSensor.Tablet, GyroSourcePicker.Wanted(GyroSource.Tablet, At(place), At(place), 0.1, true));
            }
            Assert.Equal(GyroSensor.Tablet, GyroSourcePicker.Wanted(GyroSource.LeftController, At(Off, null), At(Off), 0.1, false));
        }

        [Fact]
        public void AChangeWaitsUntilItHasSettled()
        {
            var picker = new GyroSourcePicker();
            GyroSensor Pick(ControllerPlace right, double now) => picker.Pick(GyroSource.Automatic, At(On, now), At(right, now), now, false);
            Assert.Equal(GyroSensor.Tablet, Pick(On, 0));
            Assert.Equal(GyroSensor.Tablet, Pick(Off, 1.0));
            Assert.Equal(GyroSensor.Tablet, Pick(On, 1.1));   // sliding off: the contact comes back once
            Assert.Equal(GyroSensor.Tablet, Pick(Off, 1.2));
            Assert.Equal(GyroSensor.Tablet, Pick(Off, 1.45));
            Assert.Equal(GyroSensor.RightController, Pick(Off, 1.51));
        }

        [Fact]
        public void ASilentControllerIsLeftAtOnce()
        {
            var picker = new GyroSourcePicker();
            Assert.Equal(GyroSensor.RightController, picker.Pick(GyroSource.Automatic, At(On, 0), At(Off, 0), 0, false));
            Assert.Equal(GyroSensor.RightController, picker.Pick(GyroSource.Automatic, At(On, 0), At(Off, 0), 0.14, false));
            Assert.Equal(GyroSensor.Tablet, picker.Pick(GyroSource.Automatic, At(On, 0), At(Off, 0), 0.16, false));
        }

        [Fact]
        public void ANewStreamStartsWithTheRightAnswer()
        {
            var picker = new GyroSourcePicker();
            picker.Pick(GyroSource.Automatic, At(On, 0), At(On, 0), 0, false);
            picker.Reset();
            Assert.Equal(GyroSensor.RightController, picker.Pick(GyroSource.Automatic, At(On, 5), At(Off, 5), 5, false));
        }

        // ── Settings ────────────────────────────────────────────────────

        [Fact]
        public void OlderSettingsAreAutomaticAndTheRightController()
        {
            var old = JsonSerializer.Deserialize("{\"Enabled\":true}", ScarlettJsonContext.Default.GyroSettings)!;
            Assert.Equal((GyroSource.Automatic, GyroStickController.Right), (old.Source, old.StickController));
            var odd = GyroAim.Normalized(new GyroSettings { Source = (GyroSource)9, StickController = (GyroStickController)9 });
            Assert.Equal((GyroSource.Automatic, GyroStickController.Right), (odd.Source, odd.StickController));
        }

        [Fact]
        public void WithoutTheChoiceItWorksAsBefore()
        {
            var settings = new GyroSettings { Enabled = true, Source = GyroSource.LeftController, StickController = GyroStickController.Left };
            Assert.Equal(GyroSource.Tablet, GyroAim.SourceFor(settings, sourceChoice: false));
            Assert.False(GyroAim.StickWanted(settings, sourceChoice: false).LeftController);
            Assert.Equal(GyroSource.LeftController, GyroAim.SourceFor(settings, sourceChoice: true));
            Assert.True(GyroAim.StickWanted(settings, sourceChoice: true).LeftController);
        }

        // ── Commands ────────────────────────────────────────────────────

        private static string Hex(LegionCommand command, int count) => Convert.ToHexString(command.Bytes, 0, count);

        [Fact]
        public void TheCommandsGoToOneController()
        {
            Assert.Equal("0500030303", Hex(LegionMotionReports.Read(LegionMotionReports.LeftController), 5));
            Assert.Equal("050004030401", Hex(LegionMotionReports.Set(LegionMotionReports.RightController, on: true), 6));
            Assert.Equal("050004030302", Hex(LegionMotionReports.Set(LegionMotionReports.LeftController, on: false), 6));
            Assert.Equal((byte?)3, LegionMotionReports.Read(LegionMotionReports.LeftController).ReplyDevice);
            Assert.True(LegionMotionReports.IsOn(new byte[] { 1, 0 }));
            Assert.False(LegionMotionReports.IsOn(new byte[] { 2, 0 }));
            Assert.Null(LegionMotionReports.IsOn(new byte[] { 0 }));
            Assert.Null(LegionMotionReports.IsOn(null));
        }

        [Fact]
        public void TheLeftGyroMovesTheStickWithItsOwnDeviceByte()
        {
            Assert.Equal("05000E020303", Hex(LegionGyroReports.SetOutput(LegionGyroReports.OutputRightStick, LegionGyroReports.LeftController), 6));
            Assert.Equal("05000D0303", Hex(LegionGyroReports.ReadSettings(LegionGyroReports.LeftController), 5));
            Assert.Equal((byte?)3, LegionGyroReports.ReadOutput(LegionGyroReports.LeftController).ReplyDevice);
        }

        // ── Reports ─────────────────────────────────────────────────────

        private static readonly LegionMotionAxes MadeUpLeft = new(0, 1, 2, 1, 1, -1), MadeUpRight = new(1, 1, 2, 1, 0, 1);

        /// <summary>A report in the Go 2's layout (front byte 16) or the Go's (18), with each controller's three gyroscope values.</summary>
        private static byte[] Report(bool go2, byte leftPlace, byte rightPlace, short[]? left, short[]? right, byte stamp = 1)
        {
            var r = new byte[64];
            r[0] = 0x04;
            if (go2) r[2] = 0xA1; else { r[1] = 0x3C; r[2] = 0x74; }
            int front = go2 ? 16 : 18;
            r[front - 6] = leftPlace;
            r[front - 5] = rightPlace;
            Put(front + 16, left);
            Put(front + 29, right);
            return r;

            void Put(int at, short[]? gyro)
            {
                if (gyro == null) return;
                r[at] = stamp;
                for (int i = 0; i < 3; i++) { r[at + 7 + 2 * i] = (byte)(gyro[i] >> 8); r[at + 8 + 2 * i] = (byte)gyro[i]; }
            }
        }

        private static void Read(LegionMotionReader reader, byte[] report, double now) =>
            reader.Report(LegionControllerKind.Detachable, report, now, MadeUpLeft, MadeUpRight);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void BothLayoutsGiveEachControllersMotion(bool go2)
        {
            var reader = new LegionMotionReader { Active = true };
            int arrived = 0;
            reader.Arrived += () => arrived++;
            // 16384 counts are 1000 degrees a second.
            Read(reader, Report(go2, 2, 3, new short[] { 16384, -8192, 4096 }, new short[] { -16384, 8192, 0 }), 5);
            Assert.Equal(new ControllerMotion(On, new GyroSample(1000, 250, 500, 5)), reader.Left);
            Assert.Equal(new ControllerMotion(Off, new GyroSample(500, 0, -1000, 5)), reader.Right);
            Assert.Equal(1, arrived);
            Assert.Equal((1, 1), reader.TakeCounts());
            Assert.Equal((0, 0), reader.TakeCounts());
        }

        [Fact]
        public void ARepeatedReportIsNothingNew()
        {
            var reader = new LegionMotionReader { Active = true };
            var values = new short[] { 100, 100, 100 };
            Read(reader, Report(true, 2, 2, values, values, stamp: 1), 1);
            Read(reader, Report(true, 2, 2, values, values, stamp: 1), 2);
            Assert.Equal(1, reader.Right.Sample!.Value.At);
            Read(reader, Report(true, 2, 2, values, values, stamp: 2), 3); // the same speed, read anew
            Assert.Equal(3, reader.Right.Sample!.Value.At);
        }

        [Fact]
        public void MotionSwitchedOffIsNoReading()
        {
            var reader = new LegionMotionReader { Active = true };
            Read(reader, Report(true, 2, 3, null, null), 1);
            Assert.Equal(new ControllerMotion(On, null), reader.Left);
            Assert.Equal(new ControllerMotion(Off, null), reader.Right);
        }

        [Fact]
        public void NothingIsReadUnlessAskedForAndNothingIsKeptAfterwards()
        {
            var reader = new LegionMotionReader();
            var report = Report(true, 3, 3, new short[] { 1, 2, 3 }, new short[] { 1, 2, 3 });
            Read(reader, report, 1);
            Assert.Equal(default, reader.Left);
            reader.Active = true;
            Read(reader, report, 2);
            Assert.NotNull(reader.Left.Sample);
            reader.Active = false;
            Assert.Equal(default, reader.Left);
            // Short reports and other kinds are left alone.
            reader.Active = true;
            Read(reader, report[..40], 3);
            reader.Report(LegionControllerKind.BuiltIn, report, 3, MadeUpLeft, MadeUpRight);
            Assert.Equal(default, reader.Left);
        }

        [Fact]
        public void OnlyTheNewFirmwareIsOffered()
        {
            var reader = new LegionMotionReader();
            Assert.False(reader.NewFirmware);
            reader.ControllerFound(0x17EF, 0x61EB);
            Assert.True(reader.NewFirmware);
            reader.ControllerFound(0x17EF, 0x6182);
            Assert.False(reader.NewFirmware);
        }

        [Fact]
        public void TheControllersStayOutUntilTheCheckHasTheirAxes()
        {
            // Filled in from the Go 2 check. Until then nothing is offered and no motion command is sent.
            Assert.False(LegionMotionFacts.Known);
            Assert.False(LegionMotionFacts.AttachedToo);
        }
    }
}
