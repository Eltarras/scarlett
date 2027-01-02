using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public class LosslessScalingRulesTests
    {
        // The shape of Lossless Scaling 3.x's Settings.xml as its users have shared it (trimmed), written by .NET's XmlSerializer.
        private const string Settings = """
            <?xml version="1.0" encoding="utf-8"?>
            <Settings xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <WindowMaximized>true</WindowMaximized>
              <Hotkey>S</Hotkey>
              <HotkeyModifierKeys>Alt Control</HotkeyModifierKeys>
              <StartAsAdmin>false</StartAsAdmin>
              <GameProfiles>
                <Profile>
                  <Title>Default</Title>
                  <AutoScale>false</AutoScale>
                  <FrameGeneration>LSFG3</FrameGeneration>
                </Profile>
              </GameProfiles>
            </Settings>
            """;

        private static string With(string key, string modifiers) =>
            Settings.Replace("<Hotkey>S</Hotkey>", $"<Hotkey>{key}</Hotkey>")
                    .Replace("<HotkeyModifierKeys>Alt Control</HotkeyModifierKeys>", $"<HotkeyModifierKeys>{modifiers}</HotkeyModifierKeys>");

        [Fact]
        public void ReadsTheShortcutFromTheSettings()
        {
            var shortcut = LosslessScalingRules.ShortcutFrom(Settings);
            Assert.Equal(LosslessShortcutSource.Settings, shortcut.Source);
            Assert.Equal(KeyCombo.Pack(0x53, ctrl: true, alt: true), shortcut.Combo);
            Assert.Equal(LosslessScalingRules.DefaultCombo, shortcut.Combo);
            Assert.Equal("Alt Control + S", shortcut.Raw);
            Assert.Equal(new ushort[] { 0xA2, 0xA4, 0x53 }, KeyCombo.Keys(shortcut.Combo));
        }

        [Fact]
        public void ReadsOtherKeysAndModifiers()
        {
            Assert.Equal(KeyCombo.Pack(0x31, shift: true), LosslessScalingRules.ShortcutFrom(With("D1", "Shift")).Combo);
            Assert.Equal(KeyCombo.Pack(0x7A, ctrl: true, win: true), LosslessScalingRules.ShortcutFrom(With("F11", "Control Windows")).Combo);
            Assert.Equal(KeyCombo.Pack(0x87), LosslessScalingRules.ShortcutFrom(With("F24", "None")).Combo);
            Assert.Equal(KeyCombo.Pack(0x62, alt: true), LosslessScalingRules.ShortcutFrom(With("NumPad2", "Alt")).Combo);
            Assert.Equal(KeyCombo.Pack(0x24, ctrl: true, shift: true), LosslessScalingRules.ShortcutFrom(With("Home", "Control, Shift")).Combo);
            Assert.Equal(KeyCombo.Pack(0x4C), LosslessScalingRules.ShortcutFrom(With("L", "")).Combo);
        }

        [Fact]
        public void KeysItCantPressAreUnsupported()
        {
            foreach (var (key, modifiers) in new[] { ("LeftCtrl", "Alt"), ("VolumeUp", ""), ("S", "Alt Hyper"), ("F25", ""), ("None", "Control") })
            {
                var shortcut = LosslessScalingRules.ShortcutFrom(With(key, modifiers));
                Assert.Equal(LosslessShortcutSource.Unsupported, shortcut.Source);
                Assert.Equal(0, shortcut.Combo);
                Assert.Contains(key, shortcut.Raw ?? "");
            }
        }

        [Fact]
        public void FallsBackToTheDefaultWhenTheSettingsCantTell()
        {
            foreach (var text in new[] { null, "", "   ", "\0\0\0", "<Settings><Hotkey>", "<Settings><WindowMaximized>true</WindowMaximized></Settings>", With(" ", "Alt") })
            {
                var shortcut = LosslessScalingRules.ShortcutFrom(text);
                Assert.Equal(LosslessShortcutSource.Default, shortcut.Source);
                Assert.Equal(LosslessScalingRules.DefaultCombo, shortcut.Combo);
            }
        }

        [Fact]
        public void ReadsWhetherItStartsAsAdmin()
        {
            Assert.False(LosslessScalingRules.StartsAsAdmin(Settings));
            Assert.True(LosslessScalingRules.StartsAsAdmin(Settings.Replace("<StartAsAdmin>false", "<StartAsAdmin>true")));
            Assert.False(LosslessScalingRules.StartsAsAdmin(null));
            Assert.False(LosslessScalingRules.StartsAsAdmin("<Settings>"));
        }

        [Fact]
        public void LooksInTheManifestFolderFirstThenTheUsualOne()
        {
            var main = Path.Combine("C:", "Steam", "steamapps");
            var other = Path.Combine("D:", "SteamLibrary", "steamapps");
            var paths = LosslessScalingRules.ExeCandidates(new (string, string?)[] { (main, null), (other, "Lossless Scaling Beta") });
            Assert.Equal(new[]
            {
                Path.Combine(other, "common", "Lossless Scaling Beta", "LosslessScaling.exe"),
                Path.Combine(main, "common", "Lossless Scaling", "LosslessScaling.exe"),
                Path.Combine(other, "common", "Lossless Scaling", "LosslessScaling.exe"),
            }, paths);
        }

        [Fact]
        public void ListsEachPlaceOnce()
        {
            var apps = Path.Combine("C:", "Steam", "steamapps");
            var paths = LosslessScalingRules.ExeCandidates(new (string, string?)[] { (apps, "Lossless Scaling"), (apps.ToUpperInvariant(), "  ") });
            Assert.Single(paths);
            Assert.Empty(LosslessScalingRules.ExeCandidates(Array.Empty<(string, string?)>()));
        }

        [Fact]
        public void NeverScalesALauncherByItself()
        {
            Assert.True(LosslessScalingRules.LooksLikeLauncher(@"C:\Games\Witcher\REDprelauncher.exe"));
            Assert.True(LosslessScalingRules.LooksLikeLauncher(@"C:\Games\Game\Game_Launcher.exe"));
            Assert.True(LosslessScalingRules.LooksLikeLauncher(@"C:\Games\Game\UnityCrashHandler64.exe"));
            Assert.True(LosslessScalingRules.LooksLikeLauncher(@"C:\Games\Game\Bootstrapper.exe"));
            Assert.False(LosslessScalingRules.LooksLikeLauncher(@"C:\Games\Hades\Hades.exe"));
            Assert.False(LosslessScalingRules.LooksLikeLauncher(null));
        }

        [Fact]
        public void ScalesWindowsAtLeastHalfTheDisplay()
        {
            var display = new ScreenBox(0, 0, 1920, 1080);
            Assert.True(LosslessScalingRules.BigEnough(display, display));
            Assert.True(LosslessScalingRules.BigEnough(new ScreenBox(320, 180, 1280, 720), display));
            Assert.True(LosslessScalingRules.BigEnough(new ScreenBox(0, 0, 960, 540), display));
            Assert.False(LosslessScalingRules.BigEnough(new ScreenBox(0, 0, 800, 600), display));
            Assert.False(LosslessScalingRules.BigEnough(display, new ScreenBox(0, 0, 0, 0)));
        }

        [Fact]
        public void PressesByItselfOnceTheGameHasSettled()
        {
            var settled = LosslessScalingRules.SettleTime;
            Assert.True(LosslessScalingRules.AutoScaleDue(wanted: true, handledThisSession: false, settled, minimized: false, bigEnough: true, launcher: false));
            Assert.False(LosslessScalingRules.AutoScaleDue(wanted: false, handledThisSession: false, settled, minimized: false, bigEnough: true, launcher: false));
            Assert.False(LosslessScalingRules.AutoScaleDue(wanted: true, handledThisSession: true, settled, minimized: false, bigEnough: true, launcher: false));
            Assert.False(LosslessScalingRules.AutoScaleDue(wanted: true, handledThisSession: false, settled - TimeSpan.FromSeconds(1), minimized: false, bigEnough: true, launcher: false));
            Assert.False(LosslessScalingRules.AutoScaleDue(wanted: true, handledThisSession: false, settled, minimized: true, bigEnough: true, launcher: false));
            Assert.False(LosslessScalingRules.AutoScaleDue(wanted: true, handledThisSession: false, settled, minimized: false, bigEnough: false, launcher: false));
            Assert.False(LosslessScalingRules.AutoScaleDue(wanted: true, handledThisSession: false, settled, minimized: false, bigEnough: true, launcher: true));
        }

        [Fact]
        public void SessionsAreTheGameAndItsProcess()
        {
            Assert.Equal(LosslessScalingRules.SessionKey("steam:1145360", 4242), LosslessScalingRules.SessionKey("steam:1145360", 4242));
            Assert.NotEqual(LosslessScalingRules.SessionKey("steam:1145360", 4242), LosslessScalingRules.SessionKey("steam:1145360", 4243));
        }

        [Fact]
        public void AnOutputWindowCoversTheDisplayOnTop()
        {
            var display = new ScreenBox(0, 0, 1920, 1080);
            Assert.True(LosslessScalingRules.LooksLikeScalingOutput(true, false, true, display, display));
            Assert.True(LosslessScalingRules.LooksLikeScalingOutput(true, false, true, new ScreenBox(-8, -8, 1936, 1096), display));
            Assert.False(LosslessScalingRules.LooksLikeScalingOutput(true, false, false, display, display));
            Assert.False(LosslessScalingRules.LooksLikeScalingOutput(false, false, true, display, display));
            Assert.False(LosslessScalingRules.LooksLikeScalingOutput(true, true, true, display, display));
            Assert.False(LosslessScalingRules.LooksLikeScalingOutput(true, false, true, new ScreenBox(0, 0, 1280, 720), display));
            Assert.False(LosslessScalingRules.LooksLikeScalingOutput(true, false, true, new ScreenBox(1920, 0, 1920, 1080), display));
        }

        [Fact]
        public void OddPressesAskToScale()
        {
            Assert.False(LosslessScalingRules.AskedToScale(0));
            Assert.True(LosslessScalingRules.AskedToScale(1));
            Assert.False(LosslessScalingRules.AskedToScale(2));
            Assert.True(LosslessScalingRules.AskedToScale(3));
        }

        // ── Frame generation in its settings file ───────────────────────

        // A complete Settings.xml from Lossless Scaling 3.2.2 on a ROG Xbox Ally X: frame generation and scaling both off.
        private static readonly string Real = RealText.Replace("\r\n", "\n"); // whatever line endings this file was checked out with

        private const string RealText = """
            <?xml version="1.0" encoding="utf-8"?>
            <Settings xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <WindowMaximized>false</WindowMaximized>
              <WindowHeight>650</WindowHeight>
              <WindowWidth>1150</WindowWidth>
              <ProfileListWidth>250</ProfileListWidth>
              <Hotkey>S</Hotkey>
              <HotkeyModifierKeys>Alt Control</HotkeyModifierKeys>
              <GpuPreference>0</GpuPreference>
              <GpuPreferenceChangeCount>0</GpuPreferenceChangeCount>
              <SetupPhase>0</SetupPhase>
              <StartAsAdmin>false</StartAsAdmin>
              <StartAtWindowsStartup>false</StartAtWindowsStartup>
              <MinimizeToTray>false</MinimizeToTray>
              <CloseToTray>false</CloseToTray>
              <Language>System</Language>
              <Theme>System</Theme>
              <FrameGenerationCollapsed>false</FrameGenerationCollapsed>
              <CursorOptionsCollapsed>false</CursorOptionsCollapsed>
              <RenderingOptionsCollapsed>false</RenderingOptionsCollapsed>
              <CaptureOptionsCollapsed>false</CaptureOptionsCollapsed>
              <GpuDisplayOptionsCollapsed>false</GpuDisplayOptionsCollapsed>
              <CropInputOptionsCollapsed>false</CropInputOptionsCollapsed>
              <BehaviorCollapsed>false</BehaviorCollapsed>
              <LegacyOptionsCollapsed>false</LegacyOptionsCollapsed>
              <GameProfiles>
                <Profile>
                  <Title>Default</Title>
                  <AutoScale>false</AutoScale>
                  <AutoScaleDelay>0</AutoScaleDelay>
                  <ScalingMode>Auto</ScalingMode>
                  <ScalingFitMode>AspectRatio</ScalingFitMode>
                  <ScaleFactor>1.5</ScaleFactor>
                  <ResizeBeforeScaling>false</ResizeBeforeScaling>
                  <WindowedMode>false</WindowedMode>
                  <ScalingType>Off</ScalingType>
                  <FSRType>ORIGINAL</FSRType>
                  <LS1Type>BALANCED</LS1Type>
                  <LSFG2Mode>X2</LSFG2Mode>
                  <LSFG3Mode1>FIXED</LSFG3Mode1>
                  <LSFG3Multiplier>2</LSFG3Multiplier>
                  <LSFG3Target>120</LSFG3Target>
                  <LSFGFlowScale>100</LSFGFlowScale>
                  <LSFGSize>BALANCED</LSFGSize>
                  <Anime4kType>S</Anime4kType>
                  <Sharpness>5</Sharpness>
                  <LS1Sharpness>1</LS1Sharpness>
                  <VRS>false</VRS>
                  <FrameGeneration>Off</FrameGeneration>
                  <ClipCursor>true</ClipCursor>
                  <AdjustCursorSpeed>false</AdjustCursorSpeed>
                  <HideCursor>false</HideCursor>
                  <ScaleCursor>false</ScaleCursor>
                  <SyncMode>DEFAULT</SyncMode>
                  <MaxFrameLatency>3</MaxFrameLatency>
                  <GsyncSupport>true</GsyncSupport>
                  <HdrSupport>false</HdrSupport>
                  <DrawFps>true</DrawFps>
                  <CaptureApi>DXGI</CaptureApi>
                  <QueueTarget>1</QueueTarget>
                  <PreferredGpuId>0</PreferredGpuId>
                  <OutputDisplayId>0</OutputDisplayId>
                  <CropInput>false</CropInput>
                  <CropInputLeft>0</CropInputLeft>
                  <CropInputTop>0</CropInputTop>
                  <CropInputRight>0</CropInputRight>
                  <CropInputBottom>0</CropInputBottom>
                  <MultiDisplayMode>false</MultiDisplayMode>
                </Profile>
              </GameProfiles>
            </Settings>
            """;

        private const string HadesExe = @"C:\Games\Hades\x64\Hades.exe";

        // The real file with a second profile for one game, as Lossless Scaling's profile list adds it.
        private static string WithGameProfile(string filter, string element = "Path") => Real.Replace("    </Profile>\n  </GameProfiles>", $"""
                </Profile>
                <Profile>
                  <Title>Hades</Title>
                  <{element}>{filter}</{element}>
                  <ScalingType>LS1</ScalingType>
                  <LSFG3Mode1>FIXED</LSFG3Mode1>
                  <LSFG3Multiplier>2</LSFG3Multiplier>
                  <FrameGeneration>Off</FrameGeneration>
                  <DrawFps>true</DrawFps>
                </Profile>
              </GameProfiles>
            """.Replace("\r\n", "\n"));

        private static void Same((int? Multiplier, bool? DrawFps, string? Profile) expected, (int? Multiplier, bool? DrawFps, string? Profile) actual)
        {
            Assert.Equal(expected.Multiplier, actual.Multiplier);
            Assert.Equal(expected.DrawFps, actual.DrawFps);
            Assert.Equal(expected.Profile, actual.Profile);
        }

        /// <summary>The lines of two texts that differ, as (before, after) pairs; both must have as many lines.</summary>
        private static (string, string)[] Differences(string before, string after)
        {
            var a = before.Split('\n');
            var b = after.Split('\n');
            Assert.Equal(a.Length, b.Length);
            return a.Zip(b).Where(p => p.First != p.Second).ToArray();
        }

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void SetsEachMultiplierInTheDefaultProfile(int multiplier)
        {
            var edit = LosslessScalingRules.WithFrameGeneration(Real, HadesExe, "Hades", multiplier, 3);
            Assert.Null(edit.Problem);
            Assert.True(edit.Changed);
            Assert.Equal("Default", edit.Profile);
            Assert.False(edit.Upscales);
            Same((multiplier, false, "Default"), LosslessScalingRules.FrameGenerationIn(edit.Xml, HadesExe, "Hades"));
            // Only the lines Scarlett sets changed: everything else (the declaration, indentation, other options) is as it was.
            var expected = new List<(string, string)>
            {
                ("      <FrameGeneration>Off</FrameGeneration>", "      <FrameGeneration>LSFG3</FrameGeneration>"),
                ("      <DrawFps>true</DrawFps>", "      <DrawFps>false</DrawFps>"),
            };
            if (multiplier != 2) expected.Insert(0, ("      <LSFG3Multiplier>2</LSFG3Multiplier>", $"      <LSFG3Multiplier>{multiplier}</LSFG3Multiplier>"));
            Assert.Equal(expected, Differences(Real, edit.Xml!));
            Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Settings xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\">", edit.Xml);
            Assert.Equal(LosslessScalingRules.ShortcutFrom(Real), LosslessScalingRules.ShortcutFrom(edit.Xml));
        }

        [Fact]
        public void OffTurnsFrameGenerationOffAndLeavesTheRest()
        {
            var on = LosslessScalingRules.WithFrameGeneration(Real, null, null, 3, 3).Xml!;
            var off = LosslessScalingRules.WithFrameGeneration(on, null, null, 0, 3);
            Assert.True(off.Changed);
            Assert.Equal(new[] { ("      <FrameGeneration>LSFG3</FrameGeneration>", "      <FrameGeneration>Off</FrameGeneration>") }, Differences(on, off.Xml!));
            // The multiplier and the frame counter stay as they were (Scarlett doesn't turn the counter back on).
            Same((0, false, "Default"), LosslessScalingRules.FrameGenerationIn(off.Xml, null, null));
            Assert.Contains("<LSFG3Multiplier>3</LSFG3Multiplier>", off.Xml);
        }

        [Fact]
        public void ChangingToWhatItAlreadyHoldsChangesNothing()
        {
            var off = LosslessScalingRules.WithFrameGeneration(Real, null, null, 0, 3);
            Assert.False(off.Changed);
            Assert.Equal(Real, off.Xml);
            var once = LosslessScalingRules.WithFrameGeneration(Real, null, null, 4, 3);
            var twice = LosslessScalingRules.WithFrameGeneration(once.Xml, null, null, 4, 3);
            Assert.True(once.Changed);
            Assert.False(twice.Changed);
            Assert.Equal(once.Xml, twice.Xml);
        }

        [Fact]
        public void KeepsWindowsLineEndings()
        {
            var crlf = Real.Replace("\n", "\r\n");
            var edit = LosslessScalingRules.WithFrameGeneration(crlf, null, null, 2, 3);
            Assert.True(edit.Changed);
            Assert.DoesNotContain("\n", edit.Xml!.Replace("\r\n", ""));
            Assert.Equal(Real.Split('\n').Length, edit.Xml.Split("\r\n").Length);
            Assert.Equal(LosslessScalingRules.WithFrameGeneration(Real, null, null, 2, 3).Xml, edit.Xml.Replace("\r\n", "\n"));
        }

        [Fact]
        public void LeavesUpscalingAsItIs()
        {
            var upscaling = Real.Replace("<ScalingType>Off</ScalingType>", "<ScalingType>LS1</ScalingType>");
            var edit = LosslessScalingRules.WithFrameGeneration(upscaling, null, null, 3, 3);
            Assert.True(edit.Upscales);
            Assert.Contains("<ScalingType>LS1</ScalingType>", edit.Xml);
            Assert.True(LosslessScalingRules.WithFrameGeneration(upscaling, null, null, 0, 3).Upscales);
        }

        [Fact]
        public void ChangesTheGamesOwnProfileWhenItHasOne()
        {
            foreach (var (filter, exe, title) in new[]
            {
                ("Hades.exe", HadesExe, "Something else"),
                ("hades.EXE", HadesExe, null),
                (HadesExe, HadesExe, null),
                ("Other.exe; Hades.exe ;Third.exe", HadesExe, null),
                ("Hades", null, "Hades"),
            })
            foreach (var element in new[] { "Path", "Filter" })
            {
                var settings = WithGameProfile(filter, element);
                var edit = LosslessScalingRules.WithFrameGeneration(settings, exe, title, 3, 3);
                Assert.Equal("Hades", edit.Profile);
                Assert.True(edit.Upscales);
                Same((3, false, "Hades"), LosslessScalingRules.FrameGenerationIn(edit.Xml, exe, title));
                // Default is untouched.
                Same((0, true, "Default"), LosslessScalingRules.FrameGenerationIn(edit.Xml, @"C:\Games\Other\Game.exe", "Game"));
                Assert.Contains("<LSFG3Multiplier>2</LSFG3Multiplier>", edit.Xml);
            }
            // Another game, or none named: Default.
            Assert.Equal("Default", LosslessScalingRules.WithFrameGeneration(WithGameProfile("Hades.exe"), @"C:\Games\Celeste\Celeste.exe", "Celeste", 2, 3).Profile);
            Assert.Equal("Default", LosslessScalingRules.WithFrameGeneration(WithGameProfile("Hades.exe"), null, null, 2, 3).Profile);
            Assert.Equal("Default", LosslessScalingRules.WithFrameGeneration(WithGameProfile(""), HadesExe, "Hades", 2, 3).Profile);
        }

        [Fact]
        public void AddsMissingElementsBesideTheirNeighbours()
        {
            var missing = Real.Replace("      <LSFG3Mode1>FIXED</LSFG3Mode1>\n", "")
                              .Replace("      <LSFG3Multiplier>2</LSFG3Multiplier>\n", "")
                              .Replace("      <DrawFps>true</DrawFps>\n", "");
            var edit = LosslessScalingRules.WithFrameGeneration(missing, null, null, 3, 3);
            Assert.True(edit.Changed);
            Same((3, false, "Default"), LosslessScalingRules.FrameGenerationIn(edit.Xml, null, null));
            var lines = edit.Xml!.Split('\n');
            int i = Array.IndexOf(lines, "      <LSFG2Mode>X2</LSFG2Mode>");
            Assert.Equal("      <LSFG3Mode1>FIXED</LSFG3Mode1>", lines[i + 1]);
            Assert.Equal("      <LSFG3Multiplier>3</LSFG3Multiplier>", lines[i + 2]);
            Assert.Equal("      <LSFG3Target>120</LSFG3Target>", lines[i + 3]);
            int h = Array.IndexOf(lines, "      <HdrSupport>false</HdrSupport>");
            Assert.Equal("      <DrawFps>false</DrawFps>", lines[h + 1]);
            Assert.Equal("      <CaptureApi>DXGI</CaptureApi>", lines[h + 2]);
            Assert.Equal(Real.Split('\n').Length, lines.Length);
        }

        [Fact]
        public void AddsToAProfileWithNothingAroundThem()
        {
            const string bare = "<?xml version=\"1.0\"?>\n<Settings>\n  <GameProfiles>\n    <Profile>\n      <Title>Default</Title>\n    </Profile>\n  </GameProfiles>\n</Settings>";
            var edit = LosslessScalingRules.WithFrameGeneration(bare, null, null, 2, 3);
            Same((2, false, "Default"), LosslessScalingRules.FrameGenerationIn(edit.Xml, null, null));
            Assert.Contains("      <Title>Default</Title>\n      <LSFG3Mode1>FIXED</LSFG3Mode1>\n      <LSFG3Multiplier>2</LSFG3Multiplier>\n      <FrameGeneration>LSFG3</FrameGeneration>\n      <DrawFps>false</DrawFps>\n    </Profile>", edit.Xml);
        }

        [Fact]
        public void NeverChangesWhatIsntItsSettings()
        {
            foreach (var text in new[]
            {
                null, "", "  ", "\0\0", "<Settings><GameProfiles>", "<Other><GameProfiles><Profile><Title>Default</Title></Profile></GameProfiles></Other>",
                "<Settings><Hotkey>S</Hotkey></Settings>", "<Settings><GameProfiles /></Settings>",
                Real.Replace("<FrameGeneration>Off</FrameGeneration>", "<FrameGeneration><Mode>Off</Mode></FrameGeneration>"),
            })
            {
                var edit = LosslessScalingRules.WithFrameGeneration(text, null, null, 2, 3);
                Assert.Null(edit.Xml);
                Assert.False(edit.Changed);
                Assert.NotNull(edit.Problem);
            }
            Assert.False(LosslessScalingRules.CanEditFrameGeneration(null));
            Assert.False(LosslessScalingRules.CanEditFrameGeneration("<Settings><Hotkey>S</Hotkey></Settings>"));
            Assert.True(LosslessScalingRules.CanEditFrameGeneration(Real));
        }

        [Fact]
        public void ReadsOnlyTheFrameGenerationItOffers()
        {
            Same((0, true, "Default"), LosslessScalingRules.FrameGenerationIn(Real, null, null));
            Assert.Null(LosslessScalingRules.FrameGenerationIn(Real.Replace("<FrameGeneration>Off", "<FrameGeneration>LSFG2"), null, null).Multiplier);
            var adaptive = Real.Replace("<FrameGeneration>Off", "<FrameGeneration>LSFG3").Replace("<LSFG3Mode1>FIXED", "<LSFG3Mode1>ADAPTIVE");
            Assert.Null(LosslessScalingRules.FrameGenerationIn(adaptive, null, null).Multiplier);
            Same((null, null, null), LosslessScalingRules.FrameGenerationIn("<Settings>", null, null));
        }

        [Fact]
        public void TheTileTogglesAndTheMenuSteps()
        {
            Assert.Equal(2, LosslessScalingRules.ToggledFrameGen(0));
            Assert.Equal(0, LosslessScalingRules.ToggledFrameGen(2));
            Assert.Equal(0, LosslessScalingRules.ToggledFrameGen(3));
            Assert.Equal(0, LosslessScalingRules.ToggledFrameGen(4));
            Assert.Equal(2, LosslessScalingRules.SteppedFrameGen(0, +1));
            Assert.Equal(4, LosslessScalingRules.SteppedFrameGen(4, +1));
            Assert.Equal(0, LosslessScalingRules.SteppedFrameGen(0, -1));
            Assert.Equal(2, LosslessScalingRules.SteppedFrameGen(3, -1));
            Assert.Equal(0, LosslessScalingRules.FrameGenChoice(1));
            Assert.Equal(4, LosslessScalingRules.FrameGenChoice(20));
        }

        // ── LSFG 4 ──────────────────────────────────────────────────────

        // Lossless Scaling 3.3 writes the same elements as 3.2; only FrameGeneration's value is new. LSFG 4's mode, multiplier
        // and target stay in the elements named for LSFG 3.
        private static string Generating(string value, string mode = "FIXED", int multiplier = 2) =>
            Real.Replace("<FrameGeneration>Off<", $"<FrameGeneration>{value}<").Replace("<LSFG3Mode1>FIXED<", $"<LSFG3Mode1>{mode}<")
                .Replace("<LSFG3Multiplier>2<", $"<LSFG3Multiplier>{multiplier}<");

        [Fact]
        public void ReadsTheLsfgVersionInFixedAndAdaptiveMode()
        {
            foreach (var (value, version) in new[] { ("LSFG3", 3), ("LSFG4", 4) })
            {
                var isFixed = Generating(value, "FIXED", 3);
                Assert.Equal(new LosslessLsfgSeen(version, "Default", false), LosslessScalingRules.LsfgIn(isFixed, null, null));
                Same((3, true, "Default"), LosslessScalingRules.FrameGenerationIn(isFixed, null, null));
                // Adaptive has no multiplier to show, but the version is known.
                var adaptive = Generating(value, "ADAPTIVE", 3);
                Assert.Equal(new LosslessLsfgSeen(version, "Default", false), LosslessScalingRules.LsfgIn(adaptive, null, null));
                Same((null, true, "Default"), LosslessScalingRules.FrameGenerationIn(adaptive, null, null));
            }
            Assert.Equal(new LosslessLsfgSeen(0, "Default", false), LosslessScalingRules.LsfgIn(Real, null, null));
            Assert.Equal(new LosslessLsfgSeen(0, "Default", false), LosslessScalingRules.LsfgIn(Generating("LSFG2"), null, null));
            Assert.Equal(new LosslessLsfgSeen(0, null, false), LosslessScalingRules.LsfgIn("<Settings>", null, null));
        }

        [Fact]
        public void ChangingTheMultiplierWithLsfg4TouchesOnlyTheMultiplier()
        {
            var on = Generating("LSFG4");
            var edit = LosslessScalingRules.WithFrameGeneration(on, null, null, 4, 4);
            Assert.Null(edit.Problem);
            Assert.Equal(new[]
            {
                ("      <LSFG3Multiplier>2</LSFG3Multiplier>", "      <LSFG3Multiplier>4</LSFG3Multiplier>"),
                ("      <DrawFps>true</DrawFps>", "      <DrawFps>false</DrawFps>"),
            }, Differences(on, edit.Xml!));
            Same((4, false, "Default"), LosslessScalingRules.FrameGenerationIn(edit.Xml, null, null));
        }

        [Theory]
        [InlineData("LSFG3", 4, "LSFG4")]
        [InlineData("LSFG4", 3, "LSFG3")]
        public void ChangingTheVersionTouchesOnlyTheVersion(string from, int to, string value)
        {
            var on = Generating(from, "FIXED", 3).Replace("<DrawFps>true<", "<DrawFps>false<");
            var edit = LosslessScalingRules.WithFrameGeneration(on, null, null, 3, to);
            Assert.Equal(new[] { ($"      <FrameGeneration>{from}</FrameGeneration>", $"      <FrameGeneration>{value}</FrameGeneration>") }, Differences(on, edit.Xml!));
        }

        [Fact]
        public void AMultiplierPutsAnAdaptiveProfileInFixedModeWithItsVersion()
        {
            var edit = LosslessScalingRules.WithFrameGeneration(Generating("LSFG4", "ADAPTIVE"), null, null, 2, 4);
            Assert.Contains("<LSFG3Mode1>FIXED</LSFG3Mode1>", edit.Xml);
            Assert.Contains("<FrameGeneration>LSFG4</FrameGeneration>", edit.Xml);
            Assert.Contains("<LSFG3Target>120</LSFG3Target>", edit.Xml);
        }

        [Fact]
        public void AddsLsfg4WhereElementsAreMissing()
        {
            const string bare = "<?xml version=\"1.0\"?>\n<Settings>\n  <GameProfiles>\n    <Profile>\n      <Title>Default</Title>\n    </Profile>\n  </GameProfiles>\n</Settings>";
            Assert.Equal(new LosslessLsfgSeen(0, "Default", false), LosslessScalingRules.LsfgIn(bare, null, null));
            var edit = LosslessScalingRules.WithFrameGeneration(bare, null, null, 2, 4);
            Assert.Contains("      <LSFG3Mode1>FIXED</LSFG3Mode1>\n      <LSFG3Multiplier>2</LSFG3Multiplier>\n      <FrameGeneration>LSFG4</FrameGeneration>\n      <DrawFps>false</DrawFps>\n    </Profile>", edit.Xml);
        }

        [Theory]
        [InlineData("LSFG5")]
        [InlineData("LSFG41")]
        [InlineData("Something")]
        public void LeavesFrameGenerationItDoesntKnowAlone(string value)
        {
            var later = Generating(value);
            Assert.Equal(new LosslessLsfgSeen(0, "Default", true), LosslessScalingRules.LsfgIn(later, null, null));
            Assert.Null(LosslessScalingRules.FrameGenerationIn(later, null, null).Multiplier);
            foreach (int multiplier in LosslessScalingRules.FrameGenChoices)
                foreach (int lsfg in new[] { 3, 4 })
                {
                    var edit = LosslessScalingRules.WithFrameGeneration(later, null, null, multiplier, lsfg);
                    Assert.Null(edit.Xml);
                    Assert.False(edit.Changed);
                    Assert.Contains(value, edit.Problem);
                }
        }

        [Fact]
        public void OlderFrameGenerationIsReplacedAsBefore()
        {
            var edit = LosslessScalingRules.WithFrameGeneration(Generating("LSFG2"), null, null, 2, 3);
            Assert.Contains("<FrameGeneration>LSFG3</FrameGeneration>", edit.Xml);
        }

        [Fact]
        public void Lsfg4NeedsAVersionThatHasIt()
        {
            Assert.False(LosslessScalingRules.SupportsLsfg4(null, null));
            Assert.False(LosslessScalingRules.SupportsLsfg4(null, Generating("LSFG3")));
            Assert.False(LosslessScalingRules.SupportsLsfg4(new Version(3, 2, 2, 0), Real));
            Assert.False(LosslessScalingRules.SupportsLsfg4(new Version(2, 13, 0, 0), Real));
            Assert.True(LosslessScalingRules.SupportsLsfg4(new Version(3, 3, 0, 0), Real));
            Assert.True(LosslessScalingRules.SupportsLsfg4(new Version(4, 0), null));
            // An older version stays without it, even over settings a newer one left behind.
            Assert.False(LosslessScalingRules.SupportsLsfg4(new Version(3, 2, 2, 0), Generating("LSFG4")));
            // Where the version can't be read, its own settings holding LSFG 4 in any profile say so.
            Assert.True(LosslessScalingRules.SupportsLsfg4(null, Generating("LSFG4")));
            Assert.True(LosslessScalingRules.SupportsLsfg4(null, WithGameProfile("Hades.exe").Replace("<LSFG3Multiplier>2</LSFG3Multiplier>\n      <FrameGeneration>Off<", "<LSFG3Multiplier>2</LSFG3Multiplier>\n      <FrameGeneration>LSFG4<")));
        }

        private static LosslessLsfgSeen Holds(int version) => new(version, "Default", false);

        [Fact]
        public void TheVersionChosenInLosslessScalingIsKept()
        {
            Assert.Equal(4, LosslessScalingRules.LsfgFor(Holds(4), null, true));
            Assert.Equal(3, LosslessScalingRules.LsfgFor(Holds(3), null, true));
            Assert.Equal(3, LosslessScalingRules.LsfgFor(Holds(0), null, true)); // never chosen: 3 is the default
            // Changed in Lossless Scaling after Scarlett last wrote it: what the file holds counts, either way.
            Assert.Equal(4, LosslessScalingRules.LsfgFor(Holds(4), new LosslessLsfgChoice(3, 3), true));
            Assert.Equal(3, LosslessScalingRules.LsfgFor(Holds(3), new LosslessLsfgChoice(4, 4), true));
            // Turned on in Lossless Scaling after Scarlett turned it off.
            Assert.Equal(4, LosslessScalingRules.LsfgFor(Holds(4), new LosslessLsfgChoice(3, 0), true));
        }

        [Fact]
        public void TheVersionChosenInScarlettCountsUntilTheFileChanges()
        {
            // LSFG 4 picked while the file holds 3, or holds none.
            Assert.Equal(4, LosslessScalingRules.LsfgFor(Holds(3), new LosslessLsfgChoice(4, 3), true));
            Assert.Equal(4, LosslessScalingRules.LsfgFor(Holds(0), new LosslessLsfgChoice(4, 0), true));
            // A version without LSFG 4 always uses 3.
            Assert.Equal(3, LosslessScalingRules.LsfgFor(Holds(0), new LosslessLsfgChoice(4, 0), false));
            // Only 3 and 4 are ever used, whatever the settings file of Scarlett says.
            Assert.Equal(3, LosslessScalingRules.LsfgFor(Holds(0), new LosslessLsfgChoice(9, 0), true));
        }

        [Theory]
        [InlineData("LSFG3")]
        [InlineData("LSFG4")]
        public void OffAndOnAgainReturnsToTheVersion(string value)
        {
            // As LosslessScaling does it: resolve, write, keep.
            string settings = Generating(value);
            LosslessLsfgChoice? kept = null;
            foreach (int multiplier in new[] { 0, 3, 0, 2 })
            {
                int lsfg = LosslessScalingRules.LsfgFor(LosslessScalingRules.LsfgIn(settings, null, null), kept, true);
                settings = LosslessScalingRules.WithFrameGeneration(settings, null, null, multiplier, lsfg).Xml!;
                kept = LosslessScalingRules.LsfgWritten(lsfg, multiplier);
                Assert.Contains($"<FrameGeneration>{(multiplier > 0 ? value : "Off")}</FrameGeneration>", settings);
            }
        }

        [Fact]
        public void AVersionChosenInLosslessScalingOutlivesTurningItOffThere()
        {
            // Scarlett wrote LSFG 3; the player chose 4 in Lossless Scaling, and later turned frame generation off there.
            var kept = new Dictionary<string, LosslessLsfgChoice> { ["Default"] = new(3, 3) };
            Assert.Empty(LosslessScalingRules.LsfgNews(Generating("LSFG3"), kept));
            var news = LosslessScalingRules.LsfgNews(Generating("LSFG4"), kept);
            Assert.Equal(new LosslessLsfgChoice(4, 4), Assert.Single(news).Value);
            kept["Default"] = news["Default"];
            var off = Assert.Single(LosslessScalingRules.LsfgNews(Real, kept)).Value;
            Assert.Equal(new LosslessLsfgChoice(4, 0), off); // the version stays, and Off is noted once
            kept["Default"] = off;
            Assert.Empty(LosslessScalingRules.LsfgNews(Real, kept));
            Assert.Equal(4, LosslessScalingRules.LsfgFor(LosslessScalingRules.LsfgIn(Real, null, null), kept["Default"], true));
            // A choice waiting in Scarlett (4 over a file with 3) isn't news until the file changes.
            kept["Default"] = new(4, 3);
            Assert.Empty(LosslessScalingRules.LsfgNews(Generating("LSFG3"), kept));
        }

        [Fact]
        public void TheSameVersionTurnedOnAgainInLosslessScalingCountsAsChosen()
        {
            // The file has LSFG 3 and 4 waits in Scarlett; the player turns 3 off and on again in Lossless Scaling.
            var kept = new Dictionary<string, LosslessLsfgChoice> { ["Default"] = new(4, 3) };
            kept["Default"] = LosslessScalingRules.LsfgNews(Real, kept)["Default"];
            Assert.Equal(new LosslessLsfgChoice(4, 0), kept["Default"]);
            Assert.Equal(new LosslessLsfgChoice(3, 3), LosslessScalingRules.LsfgNews(Generating("LSFG3"), kept)["Default"]);
            // A value Scarlett doesn't know says nothing about either.
            Assert.Empty(LosslessScalingRules.LsfgNews(Generating("LSFG5"), new Dictionary<string, LosslessLsfgChoice> { ["Default"] = new(4, 4) }));
        }

        [Fact]
        public void KeepsOnlyWhatDiffersFromTheDefaultWhenNothingIsKept()
        {
            var none = new Dictionary<string, LosslessLsfgChoice>();
            Assert.Empty(LosslessScalingRules.LsfgNews(Generating("LSFG3"), none));
            Assert.Empty(LosslessScalingRules.LsfgNews(Generating("LSFG5"), none));
            Assert.Empty(LosslessScalingRules.LsfgNews(null, none));
            Assert.Empty(LosslessScalingRules.LsfgNews("<Settings>", none));
            Assert.Equal("Default", Assert.Single(LosslessScalingRules.LsfgNews(Generating("LSFG4"), none)).Key);
        }

        [Fact]
        public void ProfilesWithTheSameTitleAreToldApartByTheirPath()
        {
            string Profile(string path, string value) => $"<Profile><Title>Game</Title><Path>{path}</Path><FrameGeneration>{value}</FrameGeneration></Profile>";
            string settings = $"<Settings><GameProfiles>{Profile("a.exe", "LSFG4")}{Profile("b.exe", "LSFG3")}{Profile("a.exe", "LSFG3")}</GameProfiles></Settings>";
            var news = LosslessScalingRules.LsfgNews(settings, new Dictionary<string, LosslessLsfgChoice>());
            Assert.Equal("Game|a.exe", Assert.Single(news).Key);
            Assert.Equal(new LosslessLsfgSeen(4, "Game|a.exe", false), LosslessScalingRules.LsfgIn(settings, @"C:\G\a.exe", null));
            Assert.Equal(new LosslessLsfgSeen(3, "Game|b.exe", false), LosslessScalingRules.LsfgIn(settings, @"C:\G\b.exe", null));
            // Read again with that kept, nothing is new: the settings aren't saved over and over.
            Assert.Empty(LosslessScalingRules.LsfgNews(settings, news));
        }

        [Fact]
        public void TheTileStepsThroughThePlayersVersionFirst()
        {
            Assert.Equal(new[] { (3, 0), (3, 2), (3, 3), (3, 4) }, LosslessScalingRules.TileChoices(3, false));
            Assert.Equal(new[] { (3, 0), (3, 2), (3, 3), (3, 4), (4, 2), (4, 3), (4, 4) }, LosslessScalingRules.TileChoices(3, true));
            var four = LosslessScalingRules.TileChoices(4, true);
            Assert.Equal(new[] { (4, 0), (4, 2), (4, 3), (4, 4), (3, 2), (3, 3), (3, 4) }, four);
            Assert.Equal(0, LosslessScalingRules.TileChoiceAt(four, 3, 0));
            Assert.Equal(2, LosslessScalingRules.TileChoiceAt(four, 4, 3));
            Assert.Equal(6, LosslessScalingRules.TileChoiceAt(four, 3, 4));
            Assert.Equal(0, LosslessScalingRules.TileChoiceAt(LosslessScalingRules.TileChoices(3, false), 4, 2)); // not among them: Off
        }

        // ── Adaptive ────────────────────────────────────────────────────

        private const int Adaptive = LosslessScalingRules.Adaptive;

        [Fact]
        public void AdaptiveComesAfterFourTimesWhereItCanBeChosen()
        {
            Assert.Equal(Adaptive, LosslessScalingRules.SteppedFrameGen(4, +1, adaptive: true));
            Assert.Equal(Adaptive, LosslessScalingRules.SteppedFrameGen(Adaptive, +1, adaptive: true));
            Assert.Equal(4, LosslessScalingRules.SteppedFrameGen(Adaptive, -1, adaptive: true));
            Assert.Equal(2, LosslessScalingRules.SteppedFrameGen(0, +1, adaptive: true));
            // Elsewhere a saved Adaptive is off, as on Stable.
            Assert.Equal(0, LosslessScalingRules.FrameGenChoice(Adaptive));
            Assert.Equal(Adaptive, LosslessScalingRules.FrameGenChoice(Adaptive, adaptive: true));
            Assert.Equal(2, LosslessScalingRules.SteppedFrameGen(Adaptive, +1));
        }

        [Fact]
        public void TheTileHasAdaptiveAfterTheFourTimesOfLsfg3()
        {
            Assert.Equal(new[] { (3, 0), (3, 2), (3, 3), (3, 4), (3, Adaptive) }, LosslessScalingRules.TileChoices(3, false, adaptive: true));
            Assert.Equal(new[] { (3, 0), (3, 2), (3, 3), (3, 4), (3, Adaptive), (4, 2), (4, 3), (4, 4) }, LosslessScalingRules.TileChoices(3, true, adaptive: true));
            var four = LosslessScalingRules.TileChoices(4, true, adaptive: true);
            Assert.Equal(new[] { (4, 0), (4, 2), (4, 3), (4, 4), (3, 2), (3, 3), (3, 4), (3, Adaptive) }, four);
            Assert.Equal(7, LosslessScalingRules.TileChoiceAt(four, 3, Adaptive));
            Assert.Equal(0, LosslessScalingRules.TileChoiceAt(LosslessScalingRules.TileChoices(3, true), 3, Adaptive)); // not among them: Off
        }

        [Fact]
        public void SwitchingOnAgainBringsAdaptiveBackWhereTheGameHadIt()
        {
            Assert.Equal(Adaptive, LosslessScalingRules.ToggledFrameGen(0, adaptiveLast: true));
            Assert.Equal(0, LosslessScalingRules.ToggledFrameGen(Adaptive, adaptiveLast: true));
            Assert.Equal(0, LosslessScalingRules.ToggledFrameGen(3, adaptiveLast: true));
        }

        [Fact]
        public void AVersionWithoutAdaptiveTurnsItIntoTwoTimes()
        {
            Assert.True(LosslessScalingRules.AdaptiveWith(3));
            Assert.False(LosslessScalingRules.AdaptiveWith(4));
            Assert.Equal(2, LosslessScalingRules.Fitting(Adaptive, adaptive: false));
            Assert.Equal(Adaptive, LosslessScalingRules.Fitting(Adaptive, adaptive: true));
            Assert.Equal(4, LosslessScalingRules.Fitting(4, adaptive: false));
            Assert.Equal(0, LosslessScalingRules.Fitting(0, adaptive: false));
        }

        [Fact]
        public void TargetsAreTheScreensRateOrHalfWithoutVrr()
        {
            Assert.Equal(new[] { 144, 72 }, LosslessScalingRules.AdaptiveTargets(144, 0));
            Assert.Equal(new[] { 120, 60 }, LosslessScalingRules.AdaptiveTargets(120, 0));
            Assert.Equal(new[] { 60, 30 }, LosslessScalingRules.AdaptiveTargets(60, 0));
            Assert.Empty(LosslessScalingRules.AdaptiveTargets(0, 0));
        }

        [Fact]
        public void TargetsStayInsideWhatVrrCovers()
        {
            Assert.Equal(new[] { 141, 120, 90, 60 }, LosslessScalingRules.AdaptiveTargets(144, VrrRules.Ceiling(144, 144)));
            Assert.Equal(new[] { 117, 90, 60 }, LosslessScalingRules.AdaptiveTargets(120, VrrRules.Ceiling(120, 120)));
            Assert.Equal(new[] { 57 }, LosslessScalingRules.AdaptiveTargets(60, VrrRules.Ceiling(60, 60)));
        }

        [Fact]
        public void ATargetFollowsTheScreen()
        {
            int[] handheld = { 144, 72 }, tv = { 60, 30 };
            Assert.Equal(144, LosslessScalingRules.AdaptiveTarget(0, handheld)); // none chosen: the highest, on each screen
            Assert.Equal(60, LosslessScalingRules.AdaptiveTarget(0, tv));
            Assert.Equal(0, LosslessScalingRules.KeptTarget(144, handheld));
            Assert.Equal(72, LosslessScalingRules.KeptTarget(72, handheld));
            Assert.Equal(72, LosslessScalingRules.AdaptiveTarget(72, handheld));
            Assert.Equal(60, LosslessScalingRules.AdaptiveTarget(72, tv)); // the nearest there
            Assert.Equal(60, LosslessScalingRules.AdaptiveTarget(72, new[] { 141, 120, 90, 60 }));
            Assert.Equal(0, LosslessScalingRules.AdaptiveTarget(72, Array.Empty<int>()));
        }

        [Fact]
        public void TargetsStepUpToTheRight()
        {
            int[] vrr = { 141, 120, 90, 60 };
            Assert.Equal(120, LosslessScalingRules.SteppedTarget(141, vrr, -1));
            Assert.Equal(141, LosslessScalingRules.SteppedTarget(120, vrr, +1));
            Assert.Equal(141, LosslessScalingRules.SteppedTarget(141, vrr, +1));
            Assert.Equal(60, LosslessScalingRules.SteppedTarget(60, vrr, -1));
        }

        [Fact]
        public void ALimitFitsAMultiplierWhenItFillsTheScreen()
        {
            Assert.Equal(72, LosslessScalingRules.FittingLimit(2, 144));
            Assert.Equal(48, LosslessScalingRules.FittingLimit(3, 144));
            Assert.Equal(70, LosslessScalingRules.FittingLimit(2, 141)); // VRR
            Assert.Equal(0, LosslessScalingRules.FittingLimit(0, 144));
            Assert.Equal(0, LosslessScalingRules.FittingLimit(Adaptive, 144));
        }

        [Fact]
        public void AdaptiveWritesOnlyTheModeAndTheTarget()
        {
            var on = Generating("LSFG3", "FIXED", 3);
            var edit = LosslessScalingRules.WithFrameGeneration(on, null, null, Adaptive, 3, 144);
            Assert.Null(edit.Problem);
            Assert.Equal(new[]
            {
                ("      <LSFG3Mode1>FIXED</LSFG3Mode1>", "      <LSFG3Mode1>ADAPTIVE</LSFG3Mode1>"),
                ("      <LSFG3Target>120</LSFG3Target>", "      <LSFG3Target>144</LSFG3Target>"),
                ("      <DrawFps>true</DrawFps>", "      <DrawFps>false</DrawFps>"),
            }, Differences(on, edit.Xml!));
            Assert.Equal(144, LosslessScalingRules.AdaptiveIn(edit.Xml, null, null));
            // And a multiplier again: fixed, the target left where it is.
            var back = LosslessScalingRules.WithFrameGeneration(edit.Xml, null, null, 3, 3);
            Assert.Equal(new[] { ("      <LSFG3Mode1>ADAPTIVE</LSFG3Mode1>", "      <LSFG3Mode1>FIXED</LSFG3Mode1>") }, Differences(edit.Xml!, back.Xml!));
            Assert.Null(LosslessScalingRules.AdaptiveIn(back.Xml, null, null));
        }

        [Fact]
        public void AdaptiveIsNeverWrittenWithLsfg4()
        {
            var edit = LosslessScalingRules.WithFrameGeneration(Generating("LSFG4"), null, null, Adaptive, 4, 144);
            Assert.Null(edit.Xml);
            Assert.NotNull(edit.Problem);
            // Where Lossless Scaling has it that way itself, it isn't taken for a choice of Scarlett's.
            Assert.Null(LosslessScalingRules.AdaptiveIn(Generating("LSFG4", "ADAPTIVE"), null, null));
        }

        [Theory]
        [InlineData("<LSFG3Mode1>FIXED</LSFG3Mode1>", "")] // before 3.1: another element, or none
        [InlineData("<LSFG3Mode1>FIXED</LSFG3Mode1>", "<LSFG3Mode1>X2</LSFG3Mode1>")]
        [InlineData("<LSFG3Target>120</LSFG3Target>", "")]
        [InlineData("<LSFG3Target>120</LSFG3Target>", "<LSFG3Target>auto</LSFG3Target>")]
        public void AdaptiveNeedsItsElementsInTheFile(string element, string instead)
        {
            string settings = Generating("LSFG3").Replace(element, instead);
            Assert.False(LosslessScalingRules.CanAdapt(new Version(3, 2, 2, 0), settings, null, null));
            Assert.NotNull(LosslessScalingRules.WithFrameGeneration(settings, null, null, Adaptive, 3, 144).Problem);
            Assert.Null(LosslessScalingRules.WithFrameGeneration(settings, null, null, 2, 3).Problem); // a multiplier as before
        }

        [Fact]
        public void AdaptiveNeedsAVersionThatHasIt()
        {
            Assert.True(LosslessScalingRules.CanAdapt(new Version(3, 3, 0, 0), Real, null, null));
            Assert.True(LosslessScalingRules.CanAdapt(new Version(3, 1), Real, null, null));
            Assert.False(LosslessScalingRules.CanAdapt(new Version(3, 0, 0, 0), Real, null, null));
            Assert.True(LosslessScalingRules.CanAdapt(null, Real, null, null)); // not read: the file says it
            Assert.False(LosslessScalingRules.CanAdapt(new Version(3, 3), null, null, null));
            // By the profile the game uses: this one of its own has no target.
            Assert.False(LosslessScalingRules.CanAdapt(new Version(3, 3), WithGameProfile("hades.exe"), HadesExe, "Hades"));
            Assert.Equal("Adaptive can't be set there (LSFG 3, target 144)", LosslessFrameGenEditProblem(WithGameProfile("hades.exe")));
        }

        private static string? LosslessFrameGenEditProblem(string settings) =>
            LosslessScalingRules.WithFrameGeneration(settings, HadesExe, "Hades", Adaptive, 3, 144).Problem;

        [Fact]
        public void AdaptiveAtAStartGoesToTheSharedProfileOnly()
        {
            Assert.Equal(LosslessAtStart.Write, LosslessScalingRules.AtStart(Generating("LSFG4"), HadesExe, "Hades", Adaptive, 3));
            Assert.Equal(LosslessAtStart.LeaveAlone, LosslessScalingRules.AtStart(WithOwn("LSFG3", "FIXED", 2), HadesExe, "Hades", Adaptive, 3));
            // Its own profile is adaptive, with any target: the target goes by the screen it was set on.
            string own = WithOwn("LSFG3", "ADAPTIVE", 1).Replace("<LSFG3Mode1>ADAPTIVE</LSFG3Mode1>", "<LSFG3Mode1>ADAPTIVE</LSFG3Mode1><LSFG3Target>120</LSFG3Target>");
            Assert.Equal(LosslessAtStart.HasIt, LosslessScalingRules.AtStart(own, HadesExe, "Hades", Adaptive, 3));
            Assert.True(LosslessScalingRules.HeldAtStart(own, HadesExe, "Hades", Adaptive, 3, 144));
            // The shared one has to have this target.
            string shared = LosslessScalingRules.WithFrameGeneration(Real, null, null, Adaptive, 3, 144).Xml!;
            Assert.True(LosslessScalingRules.HeldAtStart(shared, HadesExe, "Hades", Adaptive, 3, 144));
            Assert.False(LosslessScalingRules.HeldAtStart(shared, HadesExe, "Hades", Adaptive, 3, 72));
        }

        [Fact]
        public void AProfilesLsfg4OutlivesAGameWithAdaptive()
        {
            // Default is LSFG 4; a game with Adaptive needs LSFG 3 there; the next game with a multiplier gets LSFG 4 again.
            var kept = LosslessScalingRules.LsfgWritten(3, Adaptive, chosen: 4);
            Assert.Equal(new LosslessLsfgChoice(4, 3), kept);
            string settings = LosslessScalingRules.WithFrameGeneration(Generating("LSFG4"), null, null, Adaptive, 3, 144).Xml!;
            Assert.Empty(LosslessScalingRules.LsfgNews(settings, new Dictionary<string, LosslessLsfgChoice> { ["Default"] = kept }));
            Assert.Equal(4, LosslessScalingRules.LsfgFor(LosslessScalingRules.LsfgIn(settings, null, null), kept, true));
        }

        [Fact]
        public void ShowsWhatWasSetInLosslessScaling()
        {
            Assert.Null(LosslessScalingRules.SetIn(Real, null, null)); // off
            Assert.Equal((true, null), LosslessScalingRules.SetIn(Generating("LSFG4", "ADAPTIVE"), null, null));
            Assert.Equal((false, "2.5"), LosslessScalingRules.SetIn(Generating("LSFG3").Replace("<LSFG3Multiplier>2<", "<LSFG3Multiplier>2.5<"), null, null));
            Assert.Null(LosslessScalingRules.SetIn(Generating("LSFG5"), null, null));
            Assert.Null(LosslessScalingRules.SetIn(null, null, null));
        }

        // ── The shared profile, between games ───────────────────────────

        private static readonly int[] NoneChosen = Array.Empty<int>();

        /// <summary>Scarlett writes a choice to the shared profile, and keeps what it has to.</summary>
        private static (string Settings, LosslessShared Kept) Written(string settings, LosslessShared? kept, int multiplier, int target = 0)
        {
            string after = LosslessScalingRules.WithFrameGeneration(settings, null, null, multiplier, 3, target).Xml!;
            return (after, LosslessScalingRules.SharedBefore(kept, LosslessScalingRules.SharedValues(settings)!, NoneChosen) with { Written = LosslessScalingRules.SharedValues(after) });
        }

        [Fact]
        public void AGameWithoutAChoiceGetsWhatThePlayerHadNotTheLastGames()
        {
            string players = Generating("LSFG4", "ADAPTIVE", 3); // as Lossless Scaling wrote it itself
            var (first, kept) = Written(players, null, 2);
            var (second, keptThen) = Written(first, kept, Adaptive, 144); // a second game's choice: still the player's own
            Assert.Equal(kept.Own, keptThen.Own);
            var own = LosslessScalingRules.SharedToPutBack(keptThen, second, HadesExe, "Hades");
            Assert.NotNull(own);
            Assert.Equal(players, LosslessScalingRules.WithSharedValues(second, own!));
            // Put back once, there is nothing more to do.
            Assert.Null(LosslessScalingRules.SharedToPutBack(new(own, own), players, HadesExe, "Hades"));
        }

        [Fact]
        public void WhatThePlayerChangesInLosslessScalingAfterwardsIsTheirs()
        {
            var (ours, kept) = Written(Real, null, 2);
            string changed = ours.Replace("<LSFG3Multiplier>2<", "<LSFG3Multiplier>5<");
            Assert.Null(LosslessScalingRules.SharedToPutBack(kept, changed, HadesExe, "Hades"));
            var (_, next) = Written(changed, kept, 3);
            Assert.Equal("5", next.Own!.Multiplier);
        }

        [Fact]
        public void AGamesOwnProfileIsNeverPutBack()
        {
            string settings = WithGameProfile("hades.exe");
            var (ours, kept) = Written(settings, null, 2);
            Assert.Null(LosslessScalingRules.SharedToPutBack(kept, ours, HadesExe, "Hades"));
            Assert.NotNull(LosslessScalingRules.SharedToPutBack(kept, ours, @"C:\G\other.exe", "Other"));
        }

        [Fact]
        public void AChoiceOfScarlettsFromBeforeIsNotTakenForThePlayers()
        {
            var leftover = LosslessScalingRules.SharedValues(LosslessScalingRules.WithFrameGeneration(Real, null, null, 3, 3).Xml)!;
            Assert.Null(LosslessScalingRules.SharedBefore(null, leftover, new[] { 0, 3 }).Own);
            Assert.Equal(leftover, LosslessScalingRules.SharedBefore(null, leftover, new[] { 2 }).Own); // no game has 3×
            Assert.Null(LosslessScalingRules.SharedToPutBack(new(null, leftover), Real, HadesExe, "Hades"));
            Assert.Null(LosslessScalingRules.SharedToPutBack(null, Real, HadesExe, "Hades"));
        }

        [Fact]
        public void PuttingBackAddsNothingToTheFile()
        {
            const string bare = "<Settings><GameProfiles><Profile><Title>Default</Title><FrameGeneration>LSFG3</FrameGeneration></Profile></GameProfiles></Settings>";
            Assert.Equal(bare.Replace("LSFG3", "Off"), LosslessScalingRules.WithSharedValues(bare, new("Off", "FIXED", "2", "120", "true")));
            Assert.Null(LosslessScalingRules.WithSharedValues("<Settings>", new("Off", null, null, null, null)));
        }

        // ── A game's own profile at its start ───────────────────────────

        /// <summary>Default at LSFG 4 2×, and a profile that names Hades.</summary>
        private static string WithOwn(string fg, string mode, int x, string drawFps = "false") => $"""
            <Settings><GameProfiles>
              <Profile><Title>Default</Title><FrameGeneration>LSFG4</FrameGeneration><LSFG3Mode1>FIXED</LSFG3Mode1><LSFG3Multiplier>2</LSFG3Multiplier><DrawFps>false</DrawFps></Profile>
              <Profile><Title>Hades</Title><Path>hades.exe</Path><FrameGeneration>{fg}</FrameGeneration><LSFG3Mode1>{mode}</LSFG3Mode1><LSFG3Multiplier>{x}</LSFG3Multiplier><DrawFps>{drawFps}</DrawFps></Profile>
            </GameProfiles></Settings>
            """;

        [Theory]
        [InlineData("LSFG4", "ADAPTIVE", 2)] // adaptive stays adaptive, also with the same number beside it
        [InlineData("LSFG3", "ADAPTIVE", 2)]
        [InlineData("LSFG4", "FIXED", 3)]
        [InlineData("LSFG3", "FIXED", 2)]
        [InlineData("Off", "FIXED", 2)]
        [InlineData("LSFG2", "FIXED", 2)]
        [InlineData("LSFG5", "FIXED", 2)]
        public void AStartLeavesAGamesOwnProfileAsItIs(string fg, string mode, int x) =>
            Assert.Equal(LosslessAtStart.LeaveAlone, LosslessScalingRules.AtStart(WithOwn(fg, mode, x), HadesExe, "Hades", 2, 4));

        [Fact]
        public void AStartWithNothingChosenChangesNoProfile()
        {
            Assert.Equal(LosslessAtStart.LeaveAlone, LosslessScalingRules.AtStart(WithOwn("LSFG4", "ADAPTIVE", 2), HadesExe, "Hades", 0, 4));
            Assert.Equal(LosslessAtStart.LeaveAlone, LosslessScalingRules.AtStart(WithOwn("LSFG4", "FIXED", 2), HadesExe, "Hades", 0, 4));
            Assert.Equal(LosslessAtStart.LeaveAlone, LosslessScalingRules.AtStart(WithOwn("LSFG4", "FIXED", 2), @"C:\G\other.exe", "Other", 0, 4));
        }

        [Fact]
        public void AChoiceForTheGameChangesItsOwnProfileAndTheNextStartFindsItThere()
        {
            string adaptive = WithOwn("LSFG4", "ADAPTIVE", 3);
            var edit = LosslessScalingRules.WithFrameGeneration(adaptive, HadesExe, "Hades", 2, 4);
            Assert.True(edit.Changed);
            Assert.Equal("Hades", edit.Profile);
            Assert.Equal(WithOwn("LSFG4", "FIXED", 2), edit.Xml); // Default untouched
            Assert.Equal(LosslessAtStart.HasIt, LosslessScalingRules.AtStart(edit.Xml, HadesExe, "Hades", 2, 4));
            // Set back to adaptive in Lossless Scaling afterwards: that is the player's, and stays.
            Assert.Equal(LosslessAtStart.LeaveAlone, LosslessScalingRules.AtStart(adaptive, HadesExe, "Hades", 2, 4));
        }

        [Fact]
        public void ItsOwnFrameCounterTurnedOnAgainStillCountsAsTheChoice() =>
            Assert.Equal(LosslessAtStart.HasIt, LosslessScalingRules.AtStart(WithOwn("LSFG4", "FIXED", 2, drawFps: "true"), HadesExe, "Hades", 2, 4));

        [Theory]
        [InlineData("Off")]
        [InlineData("LSFG4")]
        public void AGameWithoutItsOwnProfileGetsItsChoiceAtTheStart(string fg)
        {
            Assert.Equal(LosslessAtStart.Write, LosslessScalingRules.AtStart(Generating(fg), HadesExe, "Hades", 3, 4));
            Assert.Equal(LosslessAtStart.Write, LosslessScalingRules.AtStart(WithOwn("LSFG4", "ADAPTIVE", 2), @"C:\G\other.exe", "Other", 3, 4));
        }

        [Fact]
        public void AStartNeverWritesOverAValueItDoesNotKnow() =>
            Assert.Equal(LosslessAtStart.LeaveAlone, LosslessScalingRules.AtStart(Generating("LSFG5"), HadesExe, "Hades", 3, 4));

        [Fact]
        public void LosslessScalingStaysOpenAtTheStartWhenItsSettingsHoldTheChoice()
        {
            Assert.True(LosslessScalingRules.HeldAtStart(WithOwn("LSFG4", "FIXED", 2), HadesExe, "Hades", 2, 4));
            Assert.True(LosslessScalingRules.HeldAtStart(WithOwn("LSFG3", "FIXED", 3, drawFps: "true"), HadesExe, "Hades", 3, 3));
            Assert.True(LosslessScalingRules.HeldAtStart(WithOwn("Off", "FIXED", 2), @"C:\G\other.exe", "Other", 2, 4)); // Default has it
        }

        [Theory]
        [InlineData(3, 4)] // another multiplier or version than Default's LSFG 4 2x: only a restart brings it
        [InlineData(2, 3)]
        public void LosslessScalingIsStillRestartedAtTheStartForSettingsItDoesNotHave(int multiplier, int lsfg) =>
            Assert.False(LosslessScalingRules.HeldAtStart(WithOwn("Off", "FIXED", 2), @"C:\G\other.exe", "Other", multiplier, lsfg));

        [Fact]
        public void SettingsThatAreNotTheChoiceDoNotCountAsHeld()
        {
            Assert.False(LosslessScalingRules.HeldAtStart(WithOwn("LSFG4", "ADAPTIVE", 2), HadesExe, "Hades", 2, 4)); // the player's own, left alone elsewhere
            Assert.False(LosslessScalingRules.HeldAtStart(WithOwn("LSFG4", "FIXED", 2), HadesExe, "Hades", 0, 4)); // nothing chosen
            Assert.False(LosslessScalingRules.HeldAtStart(null, HadesExe, "Hades", 2, 4));
            Assert.False(LosslessScalingRules.HeldAtStart("<Settings>", HadesExe, "Hades", 2, 4));
        }

        [Fact]
        public void AProfileNamedByWindowTitleIsTheGamesOwnToo()
        {
            string byTitle = WithOwn("LSFG4", "ADAPTIVE", 2).Replace("<Path>hades.exe</Path>", "<Filter>Hades II;Hades</Filter>");
            Assert.Equal(LosslessAtStart.LeaveAlone, LosslessScalingRules.AtStart(byTitle, @"C:\G\game.exe", "Hades", 2, 4));
        }

        // ── Scaling that goes off again right after the start ───────────

        [Fact]
        public void APressMeantToScaleIsNotMadeWhereItWouldStopIt()
        {
            Assert.Equal(LosslessPress.Press, LosslessScalingRules.BeforePress(toScale: true, looksScaled: false, autoScales: false));
            Assert.Equal(LosslessPress.AlreadyOn, LosslessScalingRules.BeforePress(toScale: true, looksScaled: true, autoScales: false));
            Assert.Equal(LosslessPress.AlreadyOn, LosslessScalingRules.BeforePress(toScale: true, looksScaled: true, autoScales: true));
            // Not up yet, but Auto Scale brings it in a moment: the press would cross with it.
            Assert.Equal(LosslessPress.LeaveToAutoScale, LosslessScalingRules.BeforePress(toScale: true, looksScaled: false, autoScales: true));
            // "Scale this game" chosen while it runs is the player's own on and off.
            Assert.Equal(LosslessPress.Press, LosslessScalingRules.BeforePress(toScale: false, looksScaled: true, autoScales: false));
        }

        private static string Auto(string defaultAuto, string ownAuto, string delay = "5") => $"""
            <Settings><GameProfiles>
              <Profile><Title>Default</Title><AutoScale>{defaultAuto}</AutoScale><AutoScaleDelay>0</AutoScaleDelay></Profile>
              <Profile><Title>Hades</Title><Path>hades.exe</Path><AutoScale>{ownAuto}</AutoScale><AutoScaleDelay>{delay}</AutoScaleDelay></Profile>
            </GameProfiles></Settings>
            """;

        [Fact]
        public void ReadsAutoScaleFromTheProfileUsedForTheGame()
        {
            Assert.Equal(new LosslessAutoScale(true, true, TimeSpan.FromSeconds(5)), LosslessScalingRules.AutoScaleFor(Auto("false", "true"), HadesExe, "Hades"));
            Assert.False(LosslessScalingRules.AutoScaleFor(Auto("true", "false"), HadesExe, "Hades").On);
            Assert.Equal(new LosslessAutoScale(true, false, TimeSpan.Zero), LosslessScalingRules.AutoScaleFor(Auto("true", "true"), @"C:\G\other.exe", "Other"));
            Assert.Equal(TimeSpan.FromSeconds(10), LosslessScalingRules.AutoScaleFor(Auto("false", "true", "600"), HadesExe, "Hades").Delay);
            Assert.Equal(TimeSpan.Zero, LosslessScalingRules.AutoScaleFor(Auto("false", "true", "?"), HadesExe, "Hades").Delay);
            Assert.False(LosslessScalingRules.AutoScaleFor(null, HadesExe, "Hades").On);
            Assert.False(LosslessScalingRules.AutoScaleFor("<Settings>", HadesExe, "Hades").On);
            Assert.False(LosslessScalingRules.AutoScaleFor(RealText, HadesExe, "Hades").On);
        }

        private static readonly ScreenBox Full = new(0, 0, 1920, 1200), Small = new(100, 100, 1280, 800);

        /// <summary>
        /// A start played through, a look every 0.2 s: scaling is on from 0.4 s, a press switches it, and <paramref name="stops"/>
        /// says when Lossless Scaling stops by itself. Returns when Scarlett pressed again, and whether scaling is on at the end.
        /// </summary>
        private static (List<double> Again, bool Scaling) Play(Func<double, bool> stops, Func<double, (bool InFront, long Window, ScreenBox Box)>? game = null,
            Func<double, bool>? player = null, bool visible = true, double until = 70)
        {
            var rule = new LosslessKeepOn();
            var again = new List<double>();
            bool on = false;
            double onAt = 0.4;
            for (int i = 1; i <= until * 5; i++)
            {
                double t = i / 5.0;
                if (onAt > 0 && t >= onAt) { on = true; onAt = 0; }
                bool acted = player?.Invoke(t) == true;
                if (acted) on = !on;
                if (stops(t)) on = false;
                var (inFront, window, box) = game?.Invoke(t) ?? (true, 1, Full);
                if (rule.Next(new LosslessLook(TimeSpan.FromSeconds(t), on && visible, inFront, window, box, acted)) != LosslessNext.PressAgain) continue;
                again.Add(t);
                if (on) on = false; else onAt = t + 0.4; // the shortcut switches it
            }
            return (again, on);
        }

        private static bool At(double t, double when) => Math.Abs(t - when) < 0.05;

        [Fact]
        public void ScalingThatStaysOnIsLeftAlone()
        {
            var (again, scaling) = Play(_ => false);
            Assert.Empty(again);
            Assert.True(scaling);
        }

        [Fact]
        public void PressesAgainOnceTheGameIsBackInFront()
        {
            var (again, scaling) = Play(t => At(t, 6), t => t is >= 6 and < 9 ? (false, 77, Small) : (true, 1, Full));
            Assert.InRange(Assert.Single(again), 12, 12.3); // back at 9 s, steady for 3 s
            Assert.True(scaling);
        }

        [Theory] // chosen by the maintainer: a trip to the desktop counts, while the first minute lasts
        [InlineData(6.0, 26.0)]
        [InlineData(6.0, 50.0)]
        [InlineData(30.0, 56.0)]
        public void PressesAgainAfterATripToTheDesktop(double left, double back)
        {
            var (again, scaling) = Play(t => At(t, left), t => t >= left && t < back ? (false, 77, Small) : (true, 1, Full));
            Assert.InRange(Assert.Single(again), back + 3, back + 3.3);
            Assert.True(scaling);
        }

        [Theory]
        [InlineData(58.0)] // back in time, but not for long enough
        [InlineData(65.0)]
        public void ATripToTheDesktopThatOutlastsTheMinuteIsLeftAlone(double back)
        {
            var (again, scaling) = Play(t => At(t, 6), t => t >= 6 && t < back ? (false, 77, Small) : (true, 1, Full), until: 80);
            Assert.Empty(again);
            Assert.False(scaling);
        }

        [Fact]
        public void AGameWithAutoScaleInItsOwnProfileIsLeftToLosslessScaling()
        {
            LosslessPress Before(string settings, bool looksScaled) =>
                LosslessScalingRules.BeforePress(toScale: true, looksScaled, LosslessScalingRules.AutoScaleFor(settings, HadesExe, "Hades") is { On: true, Own: true });
            Assert.Equal(LosslessPress.LeaveToAutoScale, Before(Auto("false", "true"), looksScaled: false));
            Assert.Equal(LosslessPress.AlreadyOn, Before(Auto("false", "true"), looksScaled: true));
            Assert.Equal(LosslessPress.Press, Before(Auto("true", "false"), looksScaled: false)); // its own profile says no
        }

        [Theory]
        [InlineData(6.0)]
        [InlineData(6.4)] // the change is seen a little before scaling ends
        [InlineData(5.6)] // or a little after
        public void PressesAgainWhenTheGamesWindowChanged(double stopsAt)
        {
            var (again, scaling) = Play(t => At(t, stopsAt), t => t < 6 ? (true, 1, Small) : (true, 1, Full));
            Assert.Single(again);
            Assert.True(scaling);
        }

        [Fact]
        public void PressesAgainOnceWhenItStoppedAtOnce()
        {
            var (again, scaling) = Play(t => At(t, 1.2));
            Assert.Single(again);
            Assert.True(scaling);
        }

        [Fact]
        public void DoesNotFightAGameItCannotScale()
        {
            // Goes off at once after every press (exclusive full screen, say): one more try, then no more.
            Assert.Single(Play(t => t * 5 % 4 < 0.5).Again);
            // Loses the front every few seconds: never more than the limit.
            Assert.Equal(LosslessKeepOn.MostAgain, Play(t => t >= 8 && t % 8 < 1, t => t >= 8 && t % 8 < 1 ? (false, 77, Small) : (true, 1, Full)).Again.Count);
        }

        [Fact]
        public void ScalingThatComesBackByItselfIsNotStopped()
        {
            var rule = new LosslessKeepOn();
            for (int i = 1; i < 350; i++)
            {
                double t = i / 5.0;
                bool away = t is >= 6 and < 9, scaling = t >= 0.4 && !(t is >= 6 and < 11);
                Assert.NotEqual(LosslessNext.PressAgain, rule.Next(new LosslessLook(TimeSpan.FromSeconds(t), scaling, !away, away ? 77 : 1, Full, false)));
            }
        }

        [Theory]
        [InlineData(1.0)] // even when it goes off at once
        [InlineData(6.0)]
        [InlineData(30.0)]
        public void NeverPressesAfterThePlayerSwitchedItOff(double when)
        {
            // With the front lost and a changed window afterwards too.
            var (again, scaling) = Play(_ => false, t => t > when + 2 && t < when + 4 ? (false, 77, Small) : (true, 1, t > when + 4 ? Small : Full), t => At(t, when));
            Assert.Empty(again);
            Assert.False(scaling);
        }

        [Fact]
        public void ScalingThatStoppedForNoReasonSeenIsLeftOff() // the player's press may have been missed
        {
            var (again, scaling) = Play(t => At(t, 6), t => t > 9 ? (true, 1, Small) : (true, 1, Full));
            Assert.Empty(again);
            Assert.False(scaling);
        }

        [Fact]
        public void NeverPressesAgainWhereTheOutputWasNotSeen() // it may be scaling unseen, and the press would stop it
        {
            var (again, scaling) = Play(_ => false, t => t is >= 6 and < 9 ? (false, 77, Small) : (true, 1, Full), visible: false);
            Assert.Empty(again);
            Assert.True(scaling);
        }

        [Fact]
        public void StopsLookingAfterAMinute()
        {
            var (again, scaling) = Play(t => At(t, 61), t => t is >= 61 and < 63 ? (false, 77, Small) : (true, 1, Full), until: 80);
            Assert.Empty(again);
            Assert.False(scaling);
        }

        // ── The game stays in view while Lossless Scaling starts ────────

        [Fact]
        public void OnlyAWindowOverTheGameIsMinimized()
        {
            Assert.True(LosslessScalingRules.InTheWay(visible: true, minimized: false, topmost: false));
            Assert.False(LosslessScalingRules.InTheWay(visible: true, minimized: false, topmost: true)); // the scaled output
            Assert.False(LosslessScalingRules.InTheWay(visible: true, minimized: true, topmost: false));
            Assert.False(LosslessScalingRules.InTheWay(visible: false, minimized: false, topmost: false));
        }

        [Fact]
        public void KnowsLosslessScalingIsUpWithoutItsWindowInView()
        {
            var main = new ScreenBox(100, 100, 1150, 650);
            Assert.True(LosslessScalingRules.IsUp(visible: true, hasTitle: true, main, toTray: false)); // minimized counts as visible
            Assert.False(LosslessScalingRules.IsUp(visible: false, hasTitle: true, main, toTray: false)); // made, but not shown yet
            Assert.True(LosslessScalingRules.IsUp(visible: false, hasTitle: true, main, toTray: true));
            Assert.False(LosslessScalingRules.IsUp(visible: false, hasTitle: false, main, toTray: true));
            Assert.False(LosslessScalingRules.IsUp(visible: false, hasTitle: true, new ScreenBox(0, 0, 0, 0), toTray: true)); // a helper window
        }

        [Fact]
        public void ReadsMinimizeToTray()
        {
            Assert.False(LosslessScalingRules.MinimizesToTray(RealText));
            Assert.True(LosslessScalingRules.MinimizesToTray(RealText.Replace("<MinimizeToTray>false<", "<MinimizeToTray>true<")));
            Assert.False(LosslessScalingRules.MinimizesToTray(null));
            Assert.False(LosslessScalingRules.MinimizesToTray("<Settings>"));
        }
    }
}
