using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.ScreenLights;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Match the screen in games: the colours of a picture, the flashing limit, when it runs and when it stops itself.</summary>
    public sealed class ScreenLightsTests
    {
        private const int Size = 32;

        /// <summary>A picture, its rows padded as a graphics driver may pad them.</summary>
        private static SideColours Colours(Func<int, int, (int R, int G, int B)> pixel, ScreenTurn turn = ScreenTurn.None)
        {
            const int Pitch = Size * 4 + 64;
            var bytes = new byte[Pitch * Size];
            Array.Fill(bytes, (byte)255); // the padding must not count
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    var (r, g, b) = pixel(x, y);
                    (bytes[y * Pitch + x * 4], bytes[y * Pitch + x * 4 + 1], bytes[y * Pitch + x * 4 + 2]) = ((byte)r, (byte)g, (byte)b);
                }
            return ScreenColours.Of(bytes, Pitch, Size, turn);
        }

        private static LightColour Grey(double v) => new(v, v, v);
        private static SideColours Both(LightColour colour) => new(colour, colour);

        // ── The colours of a picture ──────────────────────────────

        [Fact]
        public void EachStickHasTheColourOfItsHalf()
        {
            var colours = Colours((x, _) => x < Size / 2 ? (255, 0, 0) : (0, 0, 255));
            Assert.Equal(new LightBytes(255, 0, 0), ScreenColours.At(colours.Left, 3));
            Assert.Equal(new LightBytes(0, 0, 255), ScreenColours.At(colours.Right, 3));
        }

        [Fact]
        public void OneColourIsTheOneBetweenTheTwo()
        {
            var colours = Colours((x, _) => x < Size / 2 ? (255, 0, 0) : (0, 0, 255)).Shared();
            Assert.Equal(colours.Left, colours.Right);
            Assert.Equal(new LightBytes(128, 0, 128), ScreenColours.At(colours.Left, 3));
        }

        [Theory]
        [InlineData((int)ScreenTurn.Unknown)]
        [InlineData((int)ScreenTurn.None)]
        [InlineData((int)ScreenTurn.Quarter)]
        [InlineData((int)ScreenTurn.Half)]
        [InlineData((int)ScreenTurn.ThreeQuarters)]
        public void ATurnedPanelStillHasItsLeftOnTheLeft(int turn)
        {
            // Where Windows' own sample puts a panel's pixel on the desktop.
            double AcrossTheDesktop(int x, int y) => (ScreenTurn)turn switch
            {
                ScreenTurn.Quarter => 1 - (y + 0.5) / Size,
                ScreenTurn.Half => 1 - (x + 0.5) / Size,
                ScreenTurn.ThreeQuarters => (y + 0.5) / Size,
                _ => (x + 0.5) / Size,
            };
            var colours = Colours((x, y) => AcrossTheDesktop(x, y) < 0.5 ? (0, 255, 0) : (255, 0, 0), (ScreenTurn)turn);
            Assert.Equal(new LightBytes(0, 255, 0), ScreenColours.At(colours.Left, 3));
            Assert.Equal(new LightBytes(255, 0, 0), ScreenColours.At(colours.Right, 3));
        }

        [Fact]
        public void ABlackPictureIsDarkAndAWhiteOneFull()
        {
            Assert.Equal(LightColour.Black, Colours((_, _) => (0, 0, 0)).Left);
            Assert.Equal(new LightBytes(255, 255, 255), ScreenColours.At(Colours((_, _) => (255, 255, 255)).Left, 3));
        }

        [Fact]
        public void ADarkSceneDims()
        {
            double Brightness(int v) => Colours((_, _) => (v, v, v)).Left.R;
            Assert.Equal(0, Brightness(8)); // black in all but name
            Assert.InRange(Brightness(40), 0.05, 0.2);
            Assert.True(Brightness(40) < Brightness(80) && Brightness(80) < Brightness(160) && Brightness(160) < Brightness(255));
        }

        [Fact]
        public void AVividPartGivesTheColourButNotTheBrightness()
        {
            // Grey with an eighth of it red: the light is clearly red, where the plain average is a pale grey.
            var left = Colours((_, y) => y < Size / 8 ? (255, 0, 0) : (60, 60, 60)).Left;
            Assert.True(left.R > left.G * 4, left.ToString());
            // A small bright sign in the dark doesn't light the sticks up.
            var sign = Colours((_, y) => y == 0 ? (255, 0, 0) : (0, 0, 0)).Left;
            Assert.InRange(sign.R, 0.05, 0.3);
        }

        [Theory]
        [InlineData(1, 38)]
        [InlineData(2, 115)]
        [InlineData(3, 255)]
        [InlineData(0, 38)] // an unknown level is the nearest known one
        [InlineData(9, 255)]
        public void TheChosenBrightnessIsTheMost(int level, int most)
        {
            var bytes = ScreenColours.At(new(1, 5, -1), level); // out of range never gets through
            Assert.Equal(new LightBytes((byte)most, (byte)most, 0), bytes);
        }

        // ── The flashing limit ────────────────────────────────────

        /// <summary>Red, green and blue as the eye weighs them (WCAG's relative luminance), and saturated red by itself.</summary>
        private static double Luminance(LightBytes c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;

        /// <summary>
        /// What the lights show for a picture that is <paramref name="screen"/>(t), looked at and stepped as the service
        /// does, though not evenly: every tick comes at its own time.
        /// </summary>
        private static List<(double At, LightBytes Left, LightBytes Right)> Shown(Func<double, SideColours> screen, double seconds, int seed, double lookEvery = 0.09)
        {
            var random = new Random(seed);
            var calm = new CalmLights();
            var shown = new List<(double, LightBytes, LightBytes)>();
            double looked = double.MinValue;
            for (double now = 0; now < seconds; now += 0.045 + random.NextDouble() * 0.03)
            {
                if (now - looked >= lookEvery) { calm.See(screen(now)); looked = now; }
                calm.Tick(now);
                var colours = calm.Now;
                shown.Add((now, ScreenColours.At(colours.Left, 3), ScreenColours.At(colours.Right, 3)));
            }
            return shown;
        }

        /// <summary>
        /// The most flashes in any one second: a flash is up and down again (or down and up) by a tenth of full or more, as
        /// the guidelines count (WCAG 2.3.1, ITU-R BT.1702). Counted in changes of direction: two make a flash.
        /// </summary>
        private static int MostChangesInASecond(IReadOnlyList<(double At, double Value)> light, double atLeast = 0.1)
        {
            var changes = new List<double>();
            double low = light[0].Value, high = low;
            int direction = 0;
            foreach (var (at, value) in light)
            {
                low = Math.Min(low, value);
                high = Math.Max(high, value);
                bool up = direction <= 0 && value - low >= atLeast, down = direction >= 0 && high - value >= atLeast;
                if (!up && !down) continue;
                changes.Add(at);
                direction = up ? 1 : -1;
                low = high = value; // from here on, the turn back counts from the furthest it gets
            }
            return changes.Count == 0 ? 0 : changes.Max(start => changes.Count(at => at >= start && at < start + 1));
        }

        private static void AssertNeverFlashes(Func<double, SideColours> screen, string what)
        {
            for (int seed = 0; seed < 3; seed++)
            {
                var shown = Shown(screen, 12, seed);
                (string Name, Func<(double At, LightBytes Left, LightBytes Right), double> Of)[] lights =
                [
                    ("left", s => Luminance(s.Left)), ("right", s => Luminance(s.Right)),
                    ("both", s => (Luminance(s.Left) + Luminance(s.Right)) / 2),
                    ("red on the left", s => s.Left.R / 255.0), ("red on the right", s => s.Right.R / 255.0),
                    ("green", s => s.Left.G / 255.0), ("blue", s => s.Left.B / 255.0),
                ];
                foreach (var (name, of) in lights)
                {
                    var light = shown.Select(s => (s.At, of(s))).ToList();
                    int changes = MostChangesInASecond(light);
                    // The guidelines allow three flashes, which is six changes; the limit here is one flash and the next one's start.
                    Assert.True(changes <= 3, $"{what}, {name}: {changes} changes of direction within a second");
                    AssertSlow(light, $"{what}, {name}");
                }
            }
        }

        /// <summary>From dark to full (or back) takes the whole of a step: half a second, give or take a tick.</summary>
        private static void AssertSlow(List<(double At, double Value)> light, string what)
        {
            for (int i = 0; i < light.Count; i++)
                for (int j = i + 1; j < light.Count && light[j].At - light[i].At < 0.35; j++)
                    Assert.True(Math.Abs(light[j].Value - light[i].Value) < 0.9, $"{what}: {light[i]} to {light[j]}");
        }

        [Fact]
        public void TheCountOfFlashesItselfSeesThem()
        {
            // Four flashes a second in a light that isn't limited: eight changes.
            var strobe = Enumerable.Range(0, 200).Select(i => (i * 0.02, (int)(i * 0.02 * 8) % 2 == 0 ? 0.0 : 1.0)).ToList();
            Assert.InRange(MostChangesInASecond(strobe), 7, 9);
            Assert.Equal(0, MostChangesInASecond(strobe.Select(s => (s.Item1, s.Item2 * 0.05)).ToList()));
        }

        [Theory]
        [InlineData(0.5)]
        [InlineData(1)]
        [InlineData(1.5)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(5.5)]
        [InlineData(7)]
        [InlineData(10)]
        [InlineData(11)]
        [InlineData(15)]
        [InlineData(25)]
        [InlineData(30)]
        public void AStrobeNeverFlashesTheLights(double hz)
        {
            bool On(double t) => (int)(t * hz * 2) % 2 == 0;
            AssertNeverFlashes(t => Both(On(t) ? Grey(1) : Grey(0)), $"black and white at {hz} Hz");
            AssertNeverFlashes(t => Both(On(t) ? new(1, 0, 0) : Grey(0)), $"red at {hz} Hz");
            AssertNeverFlashes(t => Both(On(t) ? new(1, 0, 0) : new(0, 0, 1)), $"red and blue at {hz} Hz");
            AssertNeverFlashes(t => On(t) ? new(Grey(1), Grey(0)) : new(Grey(0), Grey(1)), $"from side to side at {hz} Hz");
            AssertNeverFlashes(t => On(t) ? new(new(1, 0, 0), new(0, 1, 0)) : new(new(0, 1, 0), new(1, 0, 0)), $"colours changing sides at {hz} Hz");
        }

        [Fact]
        public void PicturesThatFollowNoBeatNeverFlashTheLights()
        {
            for (int seed = 0; seed < 25; seed++)
            {
                var random = new Random(seed);
                LightColour Any() => new(random.Next(2), random.Next(2), random.Next(2));
                AssertNeverFlashes(_ => new(Any(), Any()), $"any colours {seed}");
            }
        }

        [Fact]
        public void ThreeColoursOutOfStepNeverFlashTheLights()
        {
            // Each LED within the limit by itself, but one after another: together they could flash three times as often.
            AssertNeverFlashes(t => Both(new((int)(t * 2) % 2, (int)(t * 2 + 0.33) % 2, (int)(t * 2 + 0.67) % 2)), "three colours out of step");
        }

        [Fact]
        public void TheWorstTimedPictureTakesASecondThereAndBack()
        {
            // The picture turns over just as the lights get there: the fastest they can ever be made to go.
            var calm = new CalmLights();
            var light = new List<(double At, double Value)>();
            calm.See(Both(Grey(0)));
            for (int i = 0; i < 1000; i++)
            {
                double now = i * 0.01;
                calm.See(Both(calm.Now.Left.R > 0.5 ? Grey(0) : Grey(1)));
                calm.Tick(now);
                light.Add((now, calm.Now.Left.R));
            }
            Assert.True(MostChangesInASecond(light, 0.02) <= 3);
            Assert.True(light.Zip(light.Skip(1)).All(p => Math.Abs(p.First.Value - p.Second.Value) <= 0.0201), "no faster than half a second from end to end");
        }

        [Fact]
        public void ALongPauseDoesntMakeTheLightsJump()
        {
            var calm = new CalmLights();
            calm.See(Both(Grey(0)));
            calm.Tick(0);
            calm.See(Both(Grey(1)));
            for (double now = 0; now < 0.56; now += 0.05) calm.Tick(now);
            double before = calm.Now.Left.R;
            calm.Tick(60); // a minute later
            Assert.InRange(calm.Now.Left.R - before, 0, CalmLights.LongestTick / CalmLights.StepSeconds + 0.001);
            before = calm.Now.Left.R;
            calm.Tick(30); // a clock that went back
            Assert.Equal(before, calm.Now.Left.R);
        }

        // ── Following the screen ──────────────────────────────────

        [Fact]
        public void TheLightsShowTheFirstPictureAtOnceAndFollowACut()
        {
            var shown = Shown(t => Both(t < 2 ? new(1, 0, 0) : new(0, 1, 0)), 4, seed: 1);
            Assert.Equal(new LightBytes(255, 0, 0), shown[0].Left);
            // Behind the picture by half a second to a second, however the cut falls: never at once, never stuck half way.
            Assert.Equal(new LightBytes(255, 0, 0), shown.Last(s => s.At < 2).Left);
            Assert.All(shown.Where(s => s.At > 3.8), s => Assert.Equal(new LightBytes(0, 255, 0), s.Left));
        }

        [Fact]
        public void AStillPictureStopsTheWriting()
        {
            // The same picture with a little noise in it, as a film's grain.
            var random = new Random(4);
            var shown = Shown(_ => Both(new(0.5 + random.NextDouble() * 0.01, 0.2, 0.1)), 10, seed: 2);
            Assert.Single(shown.Select(s => s.Left).Distinct());
        }

        // ── What is sent ──────────────────────────────────────────

        [Fact]
        public void OnlyTheSideThatChangesIsSent()
        {
            var red = new LightBytes(9, 0, 0);
            var blue = new LightBytes(0, 0, 9);
            byte[] Zones((LightBytes, LightBytes)? shown, LightBytes left, LightBytes right) =>
                StickLightingReports.ScreenChange(shown, left, right).Select(r => r[2]).ToArray();
            Assert.Empty(Zones((red, blue), red, blue));
            Assert.Equal(new byte[] { 1, 2 }, Zones((red, blue), new(1, 1, 1), blue));
            Assert.Equal(new byte[] { 3, 4 }, Zones((red, blue), red, new(1, 1, 1)));
            Assert.Equal(new byte[] { 0 }, Zones((red, blue), blue, blue)); // both the same now: one report for both
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, Zones(null, red, blue));
        }

        [Fact]
        public void AColourIsASteadyOneForItsZone()
        {
            byte[] report = StickLightingReports.ZoneColour(3, new(10, 20, 30));
            Assert.Equal(64, report.Length);
            Assert.Equal(new byte[] { 0x5A, 0xB3, 3, 0, 10, 20, 30, 0, 0 }, report.Take(9));
            Assert.All(report.Skip(9), b => Assert.Equal(0, b));
        }

        [Fact]
        public void NothingOfAGamesColoursGoesToTheChipsMemory()
        {
            var sent = StickLightingReports.ScreenStart(new(1, 2, 3), new(4, 5, 6)).Concat(StickLightingReports.ScreenChange(null, new(1, 2, 3), new(4, 5, 6)));
            Assert.DoesNotContain(sent, r => r[1] == 0xB4);
        }

        // ── When it runs ──────────────────────────────────────────

        private static StickLighting Matching(bool on = true, bool match = true) => new() { On = on, MatchScreen = match };

        private static readonly ScreenLightsState InAGame = new()
        {
            Offered = true, Lighting = Matching(), Supported = true, Path = StickLightingPath.Aura, InGame = true, OnBattery = true, BatteryPercent = 80,
        };

        [Fact]
        public void ItRunsInAGameAndNowhereElse()
        {
            Assert.Null(ScreenLightRules.WhyNot(InAGame));
            Assert.Equal("not in a game", ScreenLightRules.WhyNot(InAGame with { InGame = false }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { Offered = false }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { SafeStart = true }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { Supported = false }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { Lighting = null }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { Lighting = Matching(match: false) }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { Lighting = Matching(on: false) }));
            Assert.Equal("Armoury Crate has the lights", ScreenLightRules.WhyNot(InAGame with { HeldBy = "Armoury Crate" }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { Path = StickLightingPath.LampArray }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { Path = StickLightingPath.Unknown }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { Asleep = true }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { ScreenOff = true }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { MenuOpen = true }));
            Assert.NotNull(ScreenLightRules.WhyNot(InAGame with { Unreadable = true }));
        }

        [Theory]
        [InlineData(true, 20, false, true)]
        [InlineData(true, 19, false, false)]
        [InlineData(false, 5, false, true)] // charging
        [InlineData(true, 80, true, false)]
        public void OnBatteryItStopsBelowAFifthAndWithEnergySaver(bool battery, int percent, bool saver, bool runs) =>
            Assert.Equal(runs, ScreenLightRules.WhyNot(InAGame with { OnBattery = battery, BatteryPercent = percent, EnergySaver = saver }) == null);

        [Fact]
        public void SwitchedOffNothingWaitsForAGame()
        {
            Assert.False(ScreenLightRules.Wanted(new ScarlettSettingsData()));
            Assert.False(ScreenLightRules.Wanted(new ScarlettSettingsData { StickLighting = Matching(match: false) }));
            Assert.False(ScreenLightRules.Wanted(new ScarlettSettingsData { StickLighting = Matching(on: false) }));
            Assert.True(ScreenLightRules.Wanted(new ScarlettSettingsData { StickLighting = Matching() }));
            // Battery's own lights count only while they are used.
            var d = new ScarlettSettingsData { StickLighting = Matching(match: false), StickLightingBattery = Matching() };
            Assert.False(ScreenLightRules.Wanted(d));
            d.SeparateBatteryLights = true;
            Assert.True(ScreenLightRules.Wanted(d));
        }

        [Fact]
        public void ACopyOfTheLightsKeepsBothChoices()
        {
            // Every change of a lighting row, and the widget's, starts from a copy.
            var copy = new StickLighting { MatchScreen = true, ScreenOneColour = true }.Copy();
            Assert.True(copy.MatchScreen && copy.ScreenOneColour);
        }

        // ── When it stops itself ──────────────────────────────────

        [Fact]
        public void RefusalsWithinAMinuteStopIt()
        {
            var guard = new LightsGuard();
            Assert.Null(guard.Wrote(LightWrite.Refused, 1, 0));
            Assert.Null(guard.Wrote(LightWrite.Refused, 1, 30_000));
            Assert.Null(guard.Wrote(LightWrite.Refused, 1, 70_000)); // the first is over a minute ago
            Assert.NotNull(guard.Wrote(LightWrite.Refused, 1, 80_000));
        }

        [Fact]
        public void SlowWritesStopItAndQuickOnesNeverDo()
        {
            var guard = new LightsGuard();
            for (int i = 0; i < 5000; i++) Assert.Null(guard.Wrote(LightWrite.Taken, 5, i * 50));
            for (int i = 1; i < LightsGuard.MostSlow; i++) Assert.Null(guard.Wrote(LightWrite.Taken, 60, 300_000 + i * 1000));
            Assert.NotNull(guard.Wrote(LightWrite.Taken, 60, 310_000));
        }

        [Fact]
        public void AControllerThatIsAwayOrBusyIsNoTrouble()
        {
            var guard = new LightsGuard();
            for (int i = 0; i < 100; i++)
            {
                Assert.Null(guard.Wrote(LightWrite.Missing, 200, i * 1000));
                Assert.Null(guard.Wrote(LightWrite.Busy, 0, i * 1000));
            }
        }

        [Fact]
        public void AControllerLostWhileTheLightsChangeStopsIt()
        {
            Assert.True(LightsGuard.LostByLights(100_000, changedAt: 95_000, switchedAt: null, afterWake: false));
            Assert.False(LightsGuard.LostByLights(100_000, changedAt: null, switchedAt: null, afterWake: false));
            Assert.False(LightsGuard.LostByLights(100_000, changedAt: 80_000, switchedAt: null, afterWake: false));
            Assert.False(LightsGuard.LostByLights(100_000, changedAt: 95_000, switchedAt: 90_000, afterWake: false)); // Quick Resume reconnected it
            Assert.False(LightsGuard.LostByLights(100_000, changedAt: 95_000, switchedAt: null, afterWake: true));
        }

        [Fact]
        public void TroubleSwitchesItOffForBothPowerSourcesAndSaysSo()
        {
            var d = new ScarlettSettingsData { StickLighting = Matching(), StickLightingBattery = Matching(), SeparateBatteryLights = true };
            ScreenLightRules.SwitchOffForTrouble(d);
            Assert.False(ScreenLightRules.Wanted(d));
            Assert.True(d.StickLightsScreenTrouble);
            Assert.True(d.StickLighting!.On); // the chosen lights stay
        }

        // ── The two tests for a device ────────────────────────────

        private static ButtonsPart Part(string name, Action<PadWatch>? then = null, int changes = 100, int refused = 0)
        {
            var pad = new PadWatch();
            for (int i = 0; i < 100; i++) pad.See((uint)i, 255, i * 8);
            then?.Invoke(pad);
            return new(name, pad, changes, refused, 0, 2);
        }

        [Fact]
        public void TheButtonsTestHoldsThePartsAgainstTheOneWithoutLights()
        {
            var quiet = Part("no changes", changes: 0);
            Assert.StartsWith("Fine", StickLightsTestRules.Buttons([quiet, Part("10 a second")]));
            Assert.Contains("gone", StickLightsTestRules.Buttons([quiet, Part("10 a second", pad => pad.See(null, 0, 900))]));
            Assert.Contains("let go", StickLightsTestRules.Buttons([quiet, Part("10 a second", pad => pad.See(200, 0, 900))]));
            Assert.Contains("stood still", StickLightsTestRules.Buttons([quiet, Part("10 a second", pad => pad.See(200, 255, 1100))]));
            Assert.Contains("refused", StickLightsTestRules.Buttons([quiet, Part("10 a second", refused: 1)]));
            Assert.Contains("nothing was tested", StickLightsTestRules.Buttons([quiet, Part("10 a second", changes: 0)]));
            Assert.Contains("wasn't held", StickLightsTestRules.Buttons([new("no changes", new PadWatch(), 0, 0, 0, 0), Part("10 a second")]));
        }

        [Fact]
        public void TheCostTestSaysWhatItCosts()
        {
            List<CostSample> Samples(double fps, double watts) => Enumerable.Repeat(new CostSample(1000 / fps, watts), 20).ToList();
            Assert.Equal("Fine: frames a second 60.0 without, 59.8 with (-0.3%); battery 10.00 W without, 10.10 W with (+0.10 W).",
                StickLightsTestRules.Cost(Samples(59.8, 10.1), Samples(60, 10)));
            Assert.StartsWith("Costs too much", StickLightsTestRules.Cost(Samples(57, 10), Samples(60, 10)));
            Assert.StartsWith("Costs too much", StickLightsTestRules.Cost(Samples(60, 10.5), Samples(60, 10)));
            Assert.StartsWith("Nothing measured", StickLightsTestRules.Cost([], []));
        }
    }
}
