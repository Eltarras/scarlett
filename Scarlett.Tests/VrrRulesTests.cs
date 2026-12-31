using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Power;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>VRR among the refresh rates (VrrRules), and in game presets.</summary>
    public class VrrRulesTests
    {
        private static readonly List<(int W, int H, int Hz)> Modes = new()
        {
            (1920, 1200, 30), (1920, 1200, 60), (1920, 1200, 144), (1280, 800, 60), (1280, 800, 120),
        };

        private static readonly PresetChoices WithVrr = new(Modes, false, false, false, false, null, Vrr: true);

        private static PresetValues Screen(int? hz, Vrr? vrr) => new() { Width = 1920, Height = 1200, RefreshRate = hz, Vrr = vrr };

        // ── What the screen has ─────────────────────────────────────

        [Theory]
        [InlineData(true, true, 144, Vrr.On)]
        [InlineData(true, true, 60, Vrr.Kept)]
        [InlineData(true, true, 0, Vrr.Kept)]
        [InlineData(true, false, 144, Vrr.Off)]
        [InlineData(true, false, 60, Vrr.Off)]
        [InlineData(true, null, 144, null)] // the driver doesn't say: never shown as on
        [InlineData(false, true, 144, null)]
        public void VrrIsFreeSyncAtTheHighestRate(bool supported, bool? on, int hz, Vrr? expected) =>
            Assert.Equal(expected, VrrRules.Live(supported, on, hz, 144));

        // ── The list ────────────────────────────────────────────────

        [Fact]
        public void VrrIsTheLastEntryOfTheList()
        {
            Assert.Equal(new[] { "30 Hz", "60 Hz", "144 Hz", "VRR" }, VrrRules.Choices(new[] { 144, 30, 60, 60 }, true).Select(c => c.ToString()));
            Assert.Equal(new[] { "30 Hz", "60 Hz", "144 Hz" }, VrrRules.Choices(new[] { 144, 30, 60 }, false).Select(c => c.ToString()));
            Assert.Empty(VrrRules.Choices(System.Array.Empty<int>(), true));
        }

        [Fact]
        public void LeftAndRightStepThroughIt()
        {
            var list = VrrRules.Choices(new[] { 30, 60, 144 }, true);
            var vrr = new ScreenRate(144, true);
            Assert.Equal(vrr, GamePresetEdits.Stepped(list, new ScreenRate(144), 1));
            Assert.Equal(vrr, GamePresetEdits.Stepped(list, vrr, 1));
            Assert.Equal(new ScreenRate(144), GamePresetEdits.Stepped(list, vrr, -1));
            // VRR chosen on another screen, with another highest rate.
            Assert.Equal(new ScreenRate(144), GamePresetEdits.Stepped(list, new ScreenRate(240, true), -1));
            // On a screen without it.
            Assert.Equal(new ScreenRate(144), GamePresetEdits.Stepped(VrrRules.Choices(new[] { 30, 60, 144 }, false), vrr, -1));
        }

        [Fact]
        public void AChoiceIsKeptAsWhatItIs()
        {
            Assert.Equal(Vrr.On, VrrRules.Of(new ScreenRate(144, true), true));
            Assert.Equal(Vrr.Off, VrrRules.Of(new ScreenRate(144), true));
            Assert.Null(VrrRules.Of(new ScreenRate(144), false));
            Assert.Equal(new ScreenRate(144, true), VrrRules.Entry(144, Vrr.On));
            Assert.Equal(new ScreenRate(60), VrrRules.Entry(60, Vrr.Kept));
            Assert.Equal(new ScreenRate(60), VrrRules.Entry(60, null));
        }

        // ── Putting a choice in force ───────────────────────────────

        /// <summary>A screen and driver that do as told unless said otherwise, and note what was asked in order.</summary>
        private sealed class Fake
        {
            public bool? On = false;
            public int Hz = 60;
            public FreeSyncAnswer Answer = FreeSyncAnswer.Taken;
            public bool TakesRate = true;
            public readonly List<string> Asked = new();

            public VrrOutcome Choose(ScreenRate choice) => VrrRules.Choose(choice, On,
                on =>
                {
                    Asked.Add(on ? "on" : "off");
                    if (Answer == FreeSyncAnswer.Taken) On = on;
                    return Answer;
                },
                hz =>
                {
                    Asked.Add($"{hz} Hz");
                    if (TakesRate) Hz = hz;
                    return TakesRate;
                });
        }

        [Fact]
        public void VrrTurnsFreeSyncOnBeforeTheRate()
        {
            var screen = new Fake();
            Assert.Equal(VrrOutcome.Done, screen.Choose(new ScreenRate(144, true)));
            Assert.Equal(new[] { "on", "144 Hz" }, screen.Asked);
        }

        [Fact]
        public void AFixedRateTurnsFreeSyncOff()
        {
            var screen = new Fake { On = true, Hz = 144 };
            Assert.Equal(VrrOutcome.Done, screen.Choose(new ScreenRate(30)));
            Assert.Equal(new[] { "off", "30 Hz" }, screen.Asked);
        }

        [Fact]
        public void FreeSyncIsNotWrittenWhenItIsAsWanted()
        {
            var screen = new Fake();
            screen.Choose(new ScreenRate(144));
            Assert.Equal(new[] { "144 Hz" }, screen.Asked);
            // A screen without VRR, or whose driver doesn't say.
            screen = new Fake { On = null };
            Assert.Equal(VrrOutcome.Done, screen.Choose(new ScreenRate(144)));
            Assert.Equal(new[] { "144 Hz" }, screen.Asked);
        }

        [Fact]
        public void ADriverThatRefusesVrrLeavesTheScreenAsItWas()
        {
            var screen = new Fake { Answer = FreeSyncAnswer.Refused };
            Assert.Equal(VrrOutcome.NotOn, screen.Choose(new ScreenRate(144, true)));
            Assert.Equal((false, 60), (screen.On, screen.Hz));
            Assert.Equal(new[] { "on" }, screen.Asked);
            screen = new Fake { On = null };
            Assert.Equal(VrrOutcome.NotOn, screen.Choose(new ScreenRate(144, true)));
            Assert.Empty(screen.Asked);
        }

        [Fact]
        public void TheRateWaitsWhileVrrIsTriedAgain()
        {
            var screen = new Fake { Answer = FreeSyncAnswer.Later };
            Assert.Equal(VrrOutcome.Later, screen.Choose(new ScreenRate(144, true)));
            Assert.Equal(60, screen.Hz);
        }

        [Fact]
        public void AFixedRateIsSetEvenWhenFreeSyncStaysOn()
        {
            var screen = new Fake { On = true, Hz = 144, Answer = FreeSyncAnswer.Refused };
            Assert.Equal(VrrOutcome.NotOff, screen.Choose(new ScreenRate(60)));
            Assert.Equal((true, 60), (screen.On, screen.Hz));
            screen = new Fake { On = true, Hz = 144, Answer = FreeSyncAnswer.Later };
            Assert.Equal(VrrOutcome.Later, screen.Choose(new ScreenRate(60)));
            Assert.Equal(60, screen.Hz);
        }

        [Fact]
        public void ARateTheScreenRefusesPutsFreeSyncBack()
        {
            var screen = new Fake { TakesRate = false };
            Assert.Equal(VrrOutcome.RateRefused, screen.Choose(new ScreenRate(144, true)));
            Assert.Equal(false, screen.On);
            Assert.Equal(new[] { "on", "144 Hz", "off" }, screen.Asked);
            // Nothing had changed: nothing to put back.
            screen = new Fake { TakesRate = false };
            Assert.Equal(VrrOutcome.RateRefused, screen.Choose(new ScreenRate(144)));
            Assert.Equal(new[] { "144 Hz" }, screen.Asked);
        }

        [Fact]
        public void TheDriversStateDecidesNotItsAnswer()
        {
            int waits = 0;
            var late = new Queue<bool?>(new bool?[] { false, null, true });
            Assert.True(VrrRules.ReadBack(true, () => late.Dequeue(), () => waits++));
            Assert.Equal(2, waits);
            Assert.False(VrrRules.ReadBack(true, () => false, () => { }));
            Assert.False(VrrRules.ReadBack(false, () => null, () => { }));
        }

        // ── Game presets ────────────────────────────────────────────

        [Fact]
        public void APresetFromBeforeVrrLeavesFreeSyncAsItIs()
        {
            foreach (var normal in new[] { Screen(144, Vrr.On), Screen(60, Vrr.Kept), Screen(144, Vrr.Off) })
            {
                var target = GamePresetRules.Target(Screen(30, null), normal);
                Assert.Equal(VrrRules.FreeSync(normal.Vrr), VrrRules.FreeSync(target.Vrr));
                Assert.NotEqual(Vrr.On, target.Vrr); // a fixed rate isn't shown as VRR
                Assert.Null(GamePresetRules.Changes(target, normal).Vrr);
                Assert.Equal(30, GamePresetRules.Changes(target, normal).RefreshRate);
            }
        }

        [Fact]
        public void APresetsVrrComesAndGoesWithTheGame()
        {
            var normal = Screen(60, Vrr.Off);
            var target = GamePresetRules.Target(Screen(144, Vrr.On), normal);
            var on = GamePresetRules.Changes(target, normal);
            Assert.Equal((144, Vrr.On), (on.RefreshRate, on.Vrr));
            var back = GamePresetRules.Changes(normal, target);
            Assert.Equal((60, Vrr.Off), (back.RefreshRate, back.Vrr));
            // The other way round: 144 Hz without VRR, over VRR.
            var off = GamePresetRules.Changes(GamePresetRules.Target(Screen(144, Vrr.Off), Screen(144, Vrr.On)), Screen(144, Vrr.On));
            Assert.Equal((null, Vrr.Off), (off.RefreshRate, off.Vrr));
            Assert.False(GamePresetRules.IsEmpty(off));
            // The same in both: nothing written. A preset without a rate takes both from the normal settings.
            Assert.True(GamePresetRules.IsEmpty(GamePresetRules.Changes(target, target)));
            Assert.Equal(Vrr.On, GamePresetRules.Target(Screen(null, Vrr.Off), Screen(144, Vrr.On)).Vrr);
        }

        [Fact]
        public void NothingIsWrittenWhereTheScreenHasNoVrr()
        {
            var live = Screen(144, null);
            Assert.Null(GamePresetRules.Changes(Screen(144, Vrr.On), live).Vrr);
            var usable = GamePresetEdits.Usable(Screen(144, Vrr.On), WithVrr with { Vrr = false });
            Assert.Equal((144, (Vrr?)null), (usable.RefreshRate, usable.Vrr));
        }

        [Fact]
        public void VrrTakesTheHighestRateOfTheScreenInUse()
        {
            // Chosen on a 240 Hz monitor, then at another resolution.
            Assert.Equal((144, Vrr.On), Pair(GamePresetEdits.Usable(Screen(240, Vrr.On), WithVrr)));
            Assert.Equal((120, Vrr.On), Pair(GamePresetEdits.Usable(new PresetValues { Width = 1280, Height = 800, RefreshRate = 144, Vrr = Vrr.On }, WithVrr)));
            // A fixed rate the screen doesn't have: the normal rate, with its VRR.
            Assert.Equal(((int?)null, (Vrr?)null), Pair(GamePresetEdits.Usable(Screen(240, Vrr.Off), WithVrr)));
            // Modes that couldn't be read: kept as it is.
            Assert.Equal((240, Vrr.On), Pair(GamePresetEdits.Usable(Screen(240, Vrr.On), WithVrr with { Modes = null })));

            static (int?, Vrr?) Pair(PresetValues v) => (v.RefreshRate, v.Vrr);
        }

        [Fact]
        public void AChangeInAGameIsKeptWithItsVrr()
        {
            var kept = GamePresetRules.With(Screen(60, Vrr.Off), PresetPart.RefreshRate, Screen(144, Vrr.On));
            Assert.Equal((144, Vrr.On), (kept.RefreshRate, kept.Vrr));
            // A fixed rate chosen on a screen without VRR replaces a VRR saved before.
            kept = GamePresetRules.With(Screen(144, Vrr.On), PresetPart.RefreshRate, Screen(60, null));
            Assert.Equal((60, (Vrr?)null), (kept.RefreshRate, kept.Vrr));
            Assert.Equal(60, GamePresetEdits.Usable(kept, WithVrr).RefreshRate);
            // Another setting changed: left alone.
            kept = GamePresetRules.With(Screen(144, Vrr.On), PresetPart.Rsr, Screen(60, Vrr.Off));
            Assert.Equal((144, Vrr.On), (kept.RefreshRate, kept.Vrr));
        }

        [Fact]
        public void UseNormalDropsBoth()
        {
            var preset = new GamePreset { On = true, Values = Screen(144, Vrr.On) };
            GamePresetEdits.UseNormal(preset, PresetRow.RefreshRate);
            Assert.Equal(((int?)null, (Vrr?)null), (preset.Values.RefreshRate, preset.Values.Vrr));
            Assert.True(GamePresetEdits.Follows(preset, PresetRow.RefreshRate));
        }

        [Fact]
        public void TheSummaryNamesVrrWhereItDiffers()
        {
            Assert.Equal((144, true), Rate(Screen(144, Vrr.On), Screen(60, Vrr.Off)));
            Assert.Equal((144, true), Rate(Screen(144, Vrr.On), Screen(144, Vrr.Off)));
            Assert.Equal((144, false), Rate(Screen(144, Vrr.Off), Screen(144, Vrr.On)));
            Assert.Null(Rate(Screen(144, Vrr.On), Screen(144, Vrr.On)));
            Assert.Null(Rate(Screen(60, Vrr.Kept), Screen(60, Vrr.Off))); // the same rate to the player
            Assert.Null(Rate(Screen(60, null), Screen(60, Vrr.Off)));

            static (int, bool)? Rate(PresetValues usable, PresetValues normal)
            {
                var power = new PowerView(PowerWay.Manual, 15, 0, 0, false);
                var parts = GamePresetEdits.Summary(new GamePreset { On = true, Values = usable }, usable, normal, null, power, power, false);
                return parts.Count == 0 ? null : (parts.Single().Number, parts.Single().On);
            }
        }

        [Fact]
        public void TheLogSaysWhatIsHeld()
        {
            Assert.Equal("1920×1200 144 Hz VRR", GamePresetRules.Describe(Screen(144, Vrr.On)));
            Assert.Equal("1920×1200 60 Hz FreeSync off", GamePresetRules.Describe(Screen(60, Vrr.Off)));
        }

        [Fact]
        public void APresetIsSavedWithItsVrrAndReadWithoutIt()
        {
            var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
            var read = JsonSerializer.Deserialize<PresetValues>(JsonSerializer.Serialize(Screen(144, Vrr.On), options), options)!;
            Assert.Equal(Vrr.On, read.Vrr);
            Assert.Null(JsonSerializer.Deserialize<PresetValues>("{\"RefreshRate\":60}", options)!.Vrr);
        }

        [Theory]
        // Experimental: read and written.
        [InlineData(true, null, null, true)]
        [InlineData(true, null, true, true)]
        [InlineData(true, true, false, true)]
        // Stable with nothing to put back: never.
        [InlineData(false, null, null, false)]
        [InlineData(false, null, true, false)]
        [InlineData(false, null, false, false)]
        // Stable after a switch of channel during a preset: read, and written only back to what it was.
        [InlineData(false, true, null, true)]
        [InlineData(false, true, true, true)]
        [InlineData(false, true, false, false)]
        [InlineData(false, false, false, true)]
        [InlineData(false, false, true, false)]
        public void On_Stable_FreeSync_is_only_put_back(bool offered, bool? before, bool? on, bool may) =>
            Assert.Equal(may, VrrRules.MayAsk(offered, before, on));

        [Fact]
        public void The_entry_shown_is_the_presets_or_the_normal_one()
        {
            var normal = new PresetValues { RefreshRate = 144, Vrr = Vrr.On };
            Assert.Equal(new ScreenRate(144, true), VrrRules.Shown(new PresetValues(), normal));
            Assert.Equal(new ScreenRate(60), VrrRules.Shown(new PresetValues { RefreshRate = 60, Vrr = Vrr.Off }, normal));
            Assert.Equal(new ScreenRate(60), VrrRules.Shown(new PresetValues { RefreshRate = 60 }, normal)); // saved before VRR
            Assert.Equal(new ScreenRate(144, true), VrrRules.Shown(new PresetValues { RefreshRate = 144, Vrr = Vrr.On }, new PresetValues { RefreshRate = 60, Vrr = Vrr.Off }));
        }
    }
}
