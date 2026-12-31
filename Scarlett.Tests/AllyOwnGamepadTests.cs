using Scarlett.Services;
using Scarlett.Services.Devices;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// An Ally's own gamepad in Windows, and when a missing one is to be brought back. The original Ally's chip has no
    /// gamepad of its own in Windows (the paths are from an RC71L's problem report): there it is a separate USB device.
    /// </summary>
    public sealed class AllyOwnGamepadTests
    {
        private static readonly string[] Original =
        {
            @"\\?\HID#VID_0B05&PID_1ABE&MI_02&COL04#8&D1252F4&0&0003#{4D1E55B2-F16F-11CF-88CB-001111000030}",
            @"\\?\HID#VID_0B05&PID_1ABE&MI_02&COL01#8&D1252F4&0&0000#{4D1E55B2-F16F-11CF-88CB-001111000030}",
        };
        private static readonly string[] Newer = { @"\\?\hid#vid_0b05&pid_1b4c&mi_02&col01#8&29d5f6f3&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}" };
        private static readonly string[] NewerWithGamepad = { Newer[0], @"\\?\hid#vid_0b05&pid_1b4c&mi_05&ig_00#8&2be06c40&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}" };
        private static readonly string[] NoChip = System.Array.Empty<string>();

        private bool? _separate;
        private readonly AllyOwnGamepad _ally;

        public AllyOwnGamepadTests() => _ally = new AllyOwnGamepad(() => _separate);

        [Fact]
        public void TheOriginalAllysGamepadIsTheSeparateOne()
        {
            _separate = true;
            Assert.True(_ally.Present(Original));
            _separate = false;
            Assert.False(_ally.Present(Original));
        }

        [Fact]
        public void TheNewerAllysGoByTheirOwnChipOnly()
        {
            _separate = true; // a virtual or a second pad says nothing about them
            Assert.False(_ally.Present(Newer));
            Assert.True(_ally.Missing(Newer), "a missing gamepad is judged at once there, as before");
            Assert.True(_ally.Present(NewerWithGamepad));
            Assert.False(_ally.Missing(NewerWithGamepad));
        }

        [Fact]
        public void OnTheOriginalAllyAGamepadThatDoesNotComeBackAfterASwitchOffIsMissing()
        {
            _separate = true;
            _ally.SwitchingOff(Original);
            _separate = false;
            Assert.True(_ally.Missing(Original));
            _ally.SwitchingOff(Original); // the recovery's own off and on
            Assert.True(_ally.Missing(Original));
            _separate = true;
            Assert.False(_ally.Missing(Original));
            _separate = false; // gone later for a reason of its own
            Assert.False(_ally.Missing(Original));
        }

        [Fact]
        public void OnTheOriginalAllyAGamepadGoneAfterAWakeIsMissing()
        {
            _separate = true;
            Assert.True(_ally.Present(Original));
            _separate = false;
            Assert.False(_ally.Missing(Original));
            _ally.Woke();
            Assert.True(_ally.Missing(Original));
        }

        [Fact]
        public void OnTheOriginalAllyAGamepadNeverSeenIsLeftAlone()
        {
            _separate = false;
            _ally.SwitchingOff(Original);
            _ally.Woke();
            Assert.False(_ally.Missing(Original));
        }

        [Fact]
        public void WithoutTheChipOrAnAnswerFromWindowsNothingIsMissing()
        {
            _separate = true;
            _ally.SwitchingOff(Original);
            _separate = null;
            Assert.False(_ally.Missing(Original));
            Assert.False(_ally.Present(Original));
            _separate = false;
            Assert.False(_ally.Missing(NoChip));
        }

        [Fact]
        public void OnlyAPadOnThePcsOwnUsbIsBuiltIn()
        {
            const string rootHub = @"USB\ROOT_HUB30\4&1A2B3C4D&0&0";
            Assert.True(ExternalControllerRules.IsBuiltInXbox360(true, new[] { rootHub, @"PCI\VEN_1022&DEV_15B9\4&2E" }));
            Assert.False(ExternalControllerRules.IsBuiltInXbox360(false, new[] { rootHub })); // plugged in
            Assert.False(ExternalControllerRules.IsBuiltInXbox360(true, new[] { @"ROOT\SYSTEM\0002" })); // virtual
            Assert.False(ExternalControllerRules.IsBuiltInXbox360(true, NoChip));
        }
    }
}
