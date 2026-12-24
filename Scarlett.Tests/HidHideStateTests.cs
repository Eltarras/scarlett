using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    public class HidHideStateTests
    {
        private const string Pad = @"HID\VID_0B05&PID_1B4C&MI_05&IG_00\8&2BE06C40&0&0000";
        private const string PadParent = @"USB\VID_0B05&PID_1B4C&MI_05\7&1A2B3C4D&0&0005";
        private const string Explorer = @"C:\Windows\explorer.exe", ShellHost = @"C:\Windows\System32\ShellHost.exe";
        private static readonly string[] Shell = { Explorer, ShellHost };

        private static string Output(string cloak = "--cloak-on", string inverse = "--inv-on", string devices = "", string apps = "") =>
            string.Join("\r\n", cloak, inverse, devices, apps);

        [Theory]
        [InlineData(@"C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe")]
        [InlineData(@"C:\Program Files\Nefarius Software Solutions\HidHide\HidHideClient.exe")]
        [InlineData(@"d:\tools\hidhidecli.EXE")]
        public void HidHidesOwnToolsAreLeftOut(string tool)
        {
            // Each of them lists itself as it runs in normal mode: reading the list puts HidHideCLI.exe in it.
            var state = HidHideState.Parse(Output("--cloak-off", "--inv-off", apps: Listed(tool)));
            Assert.Empty(state.Apps);
            Assert.Equal(false, state.Inverse);
        }

        [Fact]
        public void AnotherProgramBesideHidHidesOwnToolsStays()
        {
            const string OtherApp = @"C:\Program Files\Handheld Companion\HandheldCompanion.exe", Lookalike = @"C:\Tools\MyHidHideCLI.exe";
            var state = HidHideState.Parse(Output(apps: Listed(@"C:\HidHide\HidHideCLI.exe", OtherApp, Lookalike)));
            Assert.Equal(new[] { OtherApp, Lookalike }, state.Apps);
        }

        private static string Hidden(params string[] paths) => string.Join("\r\n", Array.ConvertAll(paths, p => $"--dev-hide \"{p}\""));
        private static string Listed(params string[] paths) => string.Join("\r\n", Array.ConvertAll(paths, p => $"--app-reg \"{p}\""));

        [Fact]
        public void TheToolsLinesAreRead()
        {
            var state = HidHideState.Parse(Output(devices: Hidden(Pad, PadParent), apps: Listed(Explorer, ShellHost)));

            Assert.True(state.Cloak);
            Assert.True(state.Inverse);
            Assert.Equal(new[] { Pad, PadParent }, state.Devices);
            Assert.Equal(new[] { Explorer, ShellHost }, state.Apps);
        }

        [Fact]
        public void OffAndMissingAreToldApart()
        {
            var off = HidHideState.Parse("--cloak-off\n--inv-off\n");
            Assert.False(off.Cloak);
            Assert.False(off.Inverse);

            var nothing = HidHideState.Parse("");
            Assert.Null(nothing.Cloak);
            Assert.Null(nothing.Inverse);
            Assert.Empty(nothing.Devices);
            Assert.Empty(HidHideState.Parse(null).Apps);
        }

        [Fact]
        public void UnknownLinesAndEmptyValuesAreSkipped()
        {
            var state = HidHideState.Parse("HidHide CLI 1.5\n--dev-hide \"\"\n--dev-hidden \"x\"\n--app-reg\n  --app-reg \"C:\\Games\\game.exe\"  \n");
            Assert.Empty(state.Devices);
            Assert.Equal(new[] { @"C:\Games\game.exe" }, state.Apps);
            Assert.Null(state.Cloak);
        }

        [Fact]
        public void HiddenFromTheShellIsFree()
        {
            var state = HidHideState.Parse(Output(devices: Hidden(Pad, PadParent), apps: Listed(Explorer, ShellHost)));
            Assert.Equal(SystemButtonBlock.None, state.HidesFrom(new[] { Pad }, Shell));
            // Paths compare without case.
            Assert.Equal(SystemButtonBlock.None, state.HidesFrom(new[] { Pad.ToLowerInvariant() }, new[] { Explorer.ToUpperInvariant(), ShellHost }));
        }

        [Fact]
        public void EveryPartMustBeSetUp()
        {
            string devices = Hidden(Pad), apps = Listed(Explorer, ShellHost);
            Assert.Equal(SystemButtonBlock.NotSetUp, HidHideState.Parse(Output(cloak: "--cloak-off", devices: devices, apps: apps)).HidesFrom(new[] { Pad }, Shell));
            // Without inverse mode the app list is the programs that may still see the controller.
            Assert.Equal(SystemButtonBlock.NotSetUp, HidHideState.Parse(Output(inverse: "--inv-off", devices: devices, apps: apps)).HidesFrom(new[] { Pad }, Shell));
            Assert.Equal(SystemButtonBlock.NotSetUp, HidHideState.Parse(Output(inverse: "", devices: devices, apps: apps)).HidesFrom(new[] { Pad }, Shell));
            // Only the USB parent hidden, not the gamepad's HID collection.
            Assert.Equal(SystemButtonBlock.NotSetUp, HidHideState.Parse(Output(devices: Hidden(PadParent), apps: apps)).HidesFrom(new[] { Pad }, Shell));
            // Hidden from Explorer only: ShellHost still opens Game Bar.
            Assert.Equal(SystemButtonBlock.NotSetUp, HidHideState.Parse(Output(devices: devices, apps: Listed(Explorer))).HidesFrom(new[] { Pad }, Shell));
        }

        [Fact]
        public void NoControllerFoundIsItsOwnReason()
        {
            var state = HidHideState.Parse(Output(devices: Hidden(Pad), apps: Listed(Explorer, ShellHost)));
            Assert.Equal(SystemButtonBlock.NoController, state.HidesFrom(Array.Empty<string>(), Shell));
        }

        [Fact]
        public void AnotherControllerHiddenDoesNotCount()
        {
            var state = HidHideState.Parse(Output(devices: Hidden(@"HID\VID_045E&PID_0B12&IG_00\9&1&0&0000"), apps: Listed(Explorer, ShellHost)));
            Assert.Equal(SystemButtonBlock.NotSetUp, state.HidesFrom(new[] { Pad }, Shell));
        }
    }
}
