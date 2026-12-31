using System;
using System.Collections.Generic;
using System.Linq;
using Scarlett.Services.Power;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>When an Ally's controls count as stuck as a mouse, and what Scarlett does then (Scarlett.Services.Power.MouseMode).</summary>
    public sealed class MouseModeTests
    {
        private const string Controller = @"\\?\HID#VID_0B05&PID_1B4C&MI_04#8&1a2b3c&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}";
        private const string FirstAlly = @"\\?\HID#VID_0B05&PID_1ABE&MI_01#7&2f&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}";
        private const string Mouse = @"\\?\HID#VID_046D&PID_C52B&MI_01#7&2f&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}";

        private readonly List<string> _log = new();
        private readonly MouseMode _mode;
        private string? _leftAlone;
        private int _sent;

        public MouseModeTests() => _mode = new MouseMode(() => _leftAlone, () => _sent++, _log.Add);

        /// <summary>A stick held for <paramref name="seconds"/> from <paramref name="at"/>: a movement every 20 ms.</summary>
        private void Move(double at, double seconds = 1, string device = Controller, int presses = 0, double every = 0.02)
        {
            for (int i = 0; i * every <= seconds; i++) _mode.Moved(device, TimeSpan.FromSeconds(at + i * every), presses);
        }

        [Theory]
        [InlineData(Controller)]
        [InlineData(FirstAlly)]
        public void TheControllerMovingThePointerIsMouseMode(string device)
        {
            Move(10, device: device);
            Assert.Equal(1, _sent); // the mode, once, however long the stick is held
            Assert.Contains("setting gamepad mode", Assert.Single(_log));
        }

        [Theory]
        [InlineData(Mouse)]
        [InlineData("")]        // a program: Scarlett's desktop controls, gyro aiming
        [InlineData("unknown")]
        public void AnythingElseMovingItSaysNothing(string device)
        {
            Move(10, seconds: 20, device: device);
            Assert.Equal(0, _sent);
            Assert.Empty(_log);
            Assert.True(_mode.FromOthers > 0);
            Assert.Equal(0, _mode.FromController);
        }

        [Fact]
        public void ALittleMovementIsNotEnough()
        {
            Move(10, seconds: 0.1);           // a nudge
            Move(20, seconds: 0.2);           // too short, whatever came before the pause
            Move(30, seconds: 30, every: 2);  // single movements far apart
            Assert.Equal(0, _sent);
        }

        [Fact]
        public void AGamepadPressMeansItIsAGamepad()
        {
            Move(10, seconds: 0.2);
            Move(10.3, seconds: 2, presses: 1); // a press arrived in between: not stuck
            Assert.Equal(0, _sent);
            Move(20, presses: 1);               // long after it: stuck now
            Assert.Equal(1, _sent);
        }

        [Fact]
        public void ItIsTriedAFewTimesAndThenLeftUntilAPress()
        {
            Move(10, seconds: 60);
            Assert.Equal(MouseMode.MostTries, _sent);
            Assert.Contains("left alone until a press arrives", _log.Last());
            Assert.Equal(MouseMode.MostTries + 1, _log.Count);
            Move(80, seconds: 0, presses: 1);
            Move(90, presses: 1);
            Assert.Equal(MouseMode.MostTries + 1, _sent);
        }

        [Fact]
        public void TriesAreSomeSecondsApart()
        {
            Move(10, seconds: 4);
            Assert.Equal(1, _sent);
            Move(14.1, seconds: 3);
            Assert.Equal(2, _sent);
        }

        [Fact]
        public void LeftAloneNothingIsSentAndTheReasonIsSaidOnce()
        {
            _leftAlone = "another app has the buttons";
            Move(10, seconds: 30);
            Assert.Equal(0, _sent);
            Assert.EndsWith("left as it is, another app has the buttons", Assert.Single(_log));
            _leftAlone = null; // that changed while the stick was still held
            Move(40.1);
            Assert.Equal(1, _sent);
        }

        [Fact]
        public void TheLogNamesTheDeviceWithoutItsSerial()
        {
            Assert.Equal("0B05:1B4C MI_04", MouseMode.Describe(Controller));
            Assert.Equal("046D:C52B MI_01", MouseMode.Describe(Mouse));
            Assert.Equal("a device without USB ids", MouseMode.Describe(@"\\?\ACPI#ELAN0001#4&1"));
            Move(10, seconds: 0);
            Move(11, seconds: 0, device: "");
            Assert.Equal(new[] { "0B05:1B4C MI_04", "a program" }, _mode.Devices);
        }
    }
}
