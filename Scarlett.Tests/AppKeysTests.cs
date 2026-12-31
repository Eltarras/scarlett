using Scarlett.Models;
using Scarlett.Services;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public class AppKeysTests
    {
        private const string App = "recomplauncher.exe";

        /// <summary>RecompLauncher in front, its desktop view, with Armoury Crate in control of the device.</summary>
        private static readonly DesktopFacts Launcher = new()
        {
            ProcessId = 1234, ProgramPath = @"C:\Users\P\AppData\Local\RecompLauncher\RecompLauncher.exe", WindowClass = "Tauri Window",
            WindowTitle = "RecompLauncher", AppKeysOffered = true,
        };

        private static DesktopControlsSettings Chosen() => AppKeys.With(new DesktopControlsSettings(), App, on: true);

        [Fact]
        public void NothingUntilThePlayerChoosesIt()
        {
            var d = DesktopControls.Decide(new DesktopControlsSettings(), Launcher);
            Assert.False(d.On);
            Assert.Equal(AppKeysView.None, d.Keys);
            Assert.Equal("not chosen", AppKeys.Decide(new DesktopControlsSettings(), Launcher).Off);
        }

        [Theory]
        [InlineData(false, "Desktop")]
        [InlineData(true, "BigPicture")]
        public void ItsKeysInBothViews(bool fullScreen, string view)
        {
            var d = DesktopControls.Decide(Chosen(), Launcher with { FullScreen = fullScreen });
            Assert.False(d.On); // desktop controls stay off, as they do without the choice
            Assert.Equal(view, d.Keys.ToString());
        }

        [Fact]
        public void AlsoWithArmouryCrateInControlAndDesktopControlsSwitchedOff()
        {
            var settings = Chosen();
            settings.Enabled = false;
            settings.SwitchAutomatically = false;
            Assert.Equal(AppKeysView.Desktop, DesktopControls.Decide(settings, Launcher with { ControllerHolder = "Armoury Crate" }).Keys);
        }

        [Fact]
        public void AlsoAddedToTheLibraryByHand() =>
            Assert.Equal(AppKeysView.Desktop, DesktopControls.Decide(Chosen(), Launcher with { KnownGame = "RecompLauncher", KnownGameKey = "manual:1" }).Keys);

        [Fact]
        public void NeverWhileSomethingElseHasTheController()
        {
            DesktopFacts[] others =
            {
                Launcher with { Sleeping = true }, Launcher with { OnboardingDone = false }, Launcher with { ChosenGameHolder = "Handheld Companion" },
                Launcher with { ScarlettInFront = true }, Launcher with { MenuOpen = true }, Launcher with { GameBarOnScreen = true },
                Launcher with { LoadingScreen = true }, Launcher with { AppKeysOffered = false },
                Launcher with { WindowTitle = AppKeys.QuickMenuTitle, FullScreen = true }, // over a running game
                Launcher with { ProgramPath = null }, Launcher with { ProcessId = 0 },
            };
            foreach (var facts in others)
            {
                Assert.Equal(AppKeysView.None, DesktopControls.Decide(Chosen(), facts).Keys);
                Assert.NotNull(AppKeys.Decide(Chosen(), facts).Off);
            }
        }

        [Theory]
        [InlineData(@"D:\Games\Example\example.exe")] // a game it started
        [InlineData(@"C:\Program Files\Example\msedgewebview2.exe")]
        public void NotInAnotherProgram(string path)
        {
            var settings = Chosen();
            settings.KeysIn.Add("example.exe"); // a settings file edited by hand: its keys aren't known
            Assert.Equal(AppKeysView.None, DesktopControls.Decide(settings, Launcher with { ProgramPath = path, FullScreen = true }).Keys);
        }

        [Fact]
        public void DesktopControlsTurnedOnThereGoFirst()
        {
            var settings = Chosen();
            settings.OnApps.Add(App);
            var d = DesktopControls.Decide(settings, Launcher);
            Assert.True(d.On);
            Assert.Equal(AppKeysView.None, d.Keys);

            // Choosing the keys is the later word.
            var again = AppKeys.With(settings, App, on: true);
            Assert.Empty(again.OnApps);
            Assert.Equal(new[] { App }, again.KeysIn);
            Assert.Equal(new[] { App }, settings.OnApps); // the settings in use stay as they are
            Assert.Empty(AppKeys.With(again, App, on: false).KeysIn);
        }

        [Fact]
        public void BigPictureHasAKeyForEachOfItsButtons()
        {
            var s = AppKeys.Layout(new DesktopControlsSettings(), AppKeysView.BigPicture);
            Assert.Equal(DesktopMap.StickArrows, s.LeftStick);
            Assert.Equal(DesktopMap.StickNothing, s.RightStick);
            (GamepadInputId Button, int Key)[] keys =
            {
                (GamepadInputId.DPadUp, 0x26), (GamepadInputId.DPadDown, 0x28), (GamepadInputId.DPadLeft, 0x25), (GamepadInputId.DPadRight, 0x27),
                (GamepadInputId.A, 0x0D), (GamepadInputId.B, 0x1B), (GamepadInputId.X, 0x58), (GamepadInputId.Y, 0x59),
                (GamepadInputId.LB, 0x21), (GamepadInputId.RB, 0x22), (GamepadInputId.Menu, 0x79),
            };
            foreach (var (button, key) in keys) Assert.Equal(key, DesktopMap.Get(s, button).Key);
            foreach (var button in DesktopMap.Buttons.Except(keys.Select(k => k.Button)))
                Assert.Equal(DesktopFunctionKind.Nothing, DesktopMap.KindOf(DesktopMap.Get(s, button)));
        }

        [Fact]
        public void TheDesktopViewStepsPointsAndClicks()
        {
            var own = new DesktopControlsSettings { LeftStick = DesktopMap.StickPointer, RightStick = DesktopMap.StickScroll, PointerSpeed = 70 };
            own.Map[GamepadInputId.A] = DesktopMap.Mouse(DesktopMap.RightClick);
            var s = AppKeys.Layout(own, AppKeysView.Desktop);
            Assert.Equal((DesktopMap.StickPointer, DesktopMap.StickScroll, 70), (s.LeftStick, s.RightStick, s.PointerSpeed));
            Assert.Equal(0x09, DesktopMap.Get(s, GamepadInputId.DPadDown).Key);
            Assert.Equal(KeyCombo.Pack(0x09, shift: true), DesktopMap.Get(s, GamepadInputId.DPadUp).Key);
            Assert.Equal(0x0D, DesktopMap.Get(s, GamepadInputId.A).Key);
            Assert.Equal(0x7A, DesktopMap.Get(s, GamepadInputId.Menu).Key);
            Assert.Equal(DesktopMap.LeftClick, DesktopMap.Get(s, GamepadInputId.RT).Mouse);
            Assert.Equal(DesktopFunctionKind.Nothing, DesktopMap.KindOf(DesktopMap.Get(s, GamepadInputId.BackLeft)));
            Assert.Equal(DesktopFunctionKind.Nothing, DesktopMap.KindOf(DesktopMap.Get(s, GamepadInputId.View)));
            Assert.Equal(DesktopMap.RightClick, DesktopMap.Get(own, GamepadInputId.A).Mouse); // the Desktop map stays as it is
        }

        [Fact]
        public void OnlyMovingRepeats()
        {
            Assert.All(new[] { 0x25, 0x26, 0x27, 0x28, 0x09, 0x21, 0x22, KeyCombo.Pack(0x09, shift: true) }, key => Assert.True(AppKeys.Repeats(key)));
            Assert.All(new[] { 0x0D, 0x1B, 0x58, 0x59, 0x79, 0x7A, KeyCombo.Pack(0x79, shift: true) }, key => Assert.False(AppKeys.Repeats(key)));
        }

        [Fact]
        public void TheLogSaysWhoHasTheControllerAndTheFocus()
        {
            Assert.Equal("recomplauncher.exe in front (Big Picture): the controller presses its keys; focus: msedgewebview2.exe",
                AppKeys.Describe(App, AppKeysView.BigPicture, null, desktopControls: false, fullScreen: true, "msedgewebview2.exe"));
            Assert.Equal("recomplauncher.exe in front (desktop view): Scarlett leaves the controller to it (not chosen); focus: nothing",
                AppKeys.Describe(App, AppKeysView.None, "not chosen", desktopControls: false, fullScreen: false, null));
        }
    }
}
