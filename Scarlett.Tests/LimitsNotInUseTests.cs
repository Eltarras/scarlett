using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// While another app (Armoury Crate, Legion Space) controls performance Scarlett writes no limit and switches none of
    /// that app's modes. No place may look as if it did: J 0 X on Discord set watts that were never held.
    /// </summary>
    public sealed class LimitsNotInUseTests
    {
        private static string Source(params string[] path) =>
            File.ReadAllText(Path.Combine(new[] { LayoutCatalogTests.RepoRoot() }.Concat(path).ToArray())).Replace("\r\n", "\n");

        private static string Between(string source, string from, string to)
        {
            int start = source.IndexOf(from, StringComparison.Ordinal);
            Assert.True(start >= 0, from);
            int end = source.IndexOf(to, start, StringComparison.Ordinal);
            Assert.True(end > start, to);
            return source[start..end];
        }

        [Fact]
        public void SettingsShowsWhoSetsThePowerAndChangesNothing()
        {
            string rows = Source("Scarlett", "Surfaces", "Settings", "Rows", "PerformanceSettingsRows.cs");
            Assert.Contains("ways ? NormalPowerRow(PowerSource.Battery) : OtherAppPowerRow(PowerSource.Battery),", rows);
            Assert.Contains("ways ? NormalPowerRow(PowerSource.Plugged) : OtherAppPowerRow(PowerSource.Plugged),", rows);
            string row = Between(rows, "private static PadRow OtherAppPowerRow(", "        };");
            Assert.Contains("Value = () => PowerService.OemSoftwareShown,", row);
            Assert.Contains("Blocked = () => L10n.Format(PowerService.NothingInControl ? \"NothingInControlInSettings0\" : \"PowerSetByOtherApp0\", PowerService.OemSoftware),", row);
            // Stepping here did nothing on the device, and replaced the watts saved for Scarlett.
            Assert.DoesNotContain("Adjust", row);
            Assert.DoesNotContain("SetDefaultWatts", rows);
        }

        [Fact]
        public void ACommandForALimitIsRefusedNotSaved()
        {
            string bridge = Source("Scarlett", "Services", "CommandCenterBridge.cs");
            int refused = bridge.IndexOf("case \"watts\" or \"dynFps\" or \"batteryLeft\" when PowerService.Supported && PowerService.LimitsNotInUse() is { } notInUse:", StringComparison.Ordinal);
            Assert.True(refused >= 0);
            foreach (string saved in new[] { "case \"watts\":", "case \"dynFps\":", "case \"batteryLeft\":" })
                Assert.True(bridge.IndexOf(saved, StringComparison.Ordinal) > refused, saved); // the refusal is looked at first
        }

        [Fact]
        public void NoLimitIsWrittenWhileAnotherAppHasControl()
        {
            string tick = Between(Source("Scarlett", "Services", "Power", "PowerService.cs"), "private static void Tick()", "int target = EffectiveWatts(ProfileGame, source);");
            string other = tick[tick.IndexOf("if (!ScarlettControl)", StringComparison.Ordinal)..];
            Assert.Contains("return;", other);
            Assert.DoesNotContain("backend.Apply", other);
        }

        [Theory]
        [InlineData("en-US")]
        [InlineData("es-ES")]
        [InlineData("it-IT")]
        [InlineData("pt-BR")]
        [InlineData("id-ID")]
        [InlineData("ru-RU")]
        [InlineData("zh-CN")]
        [InlineData("ar")]
        public void TheReasonNamesTheAppAndTheSettingToChange(string language)
        {
            var texts = XDocument.Parse(Source("Scarlett", "Strings", language, "Resources.resw")).Root!.Elements("data")
                .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);
            string reason = texts["PowerSetByOtherApp0"];
            Assert.Contains("{0}", reason);
            // By its first word: a language may bend the rest (Russian's case endings).
            string setting = texts["PerformanceControl"].Split(' ')[0];
            Assert.Contains(setting[..Math.Min(setting.Length, 8)], reason, StringComparison.OrdinalIgnoreCase);
            // PowerService.Oem puts another app's name in place of this one.
            Assert.Contains("Armoury Crate", texts["LetArmouryCrateControlPerformanceDescription"]);
        }
    }
}
