using Scarlett.Services.Power;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The slow and fast limits that go with a steady one (PowerBoost), and Armoury Crate's own (MakerLimits).</summary>
    public sealed class PowerBoostTests
    {
        private const PowerSource Battery = PowerSource.Battery, Plugged = PowerSource.Plugged;

        /// <summary>A Legion Go 2's own table, as read on one on battery (2026-12-11).</summary>
        private static readonly BoostTable Go2 = new(LimitBasis.Read, new(7, 15, 20), new(15, 25, 30), new(20, 32, 35), new(35, 37, 45));

        public static IEnumerable<object[]> EveryTable() =>
            from model in AllyModel.Models
            from source in new[] { Battery, Plugged }
            where MakerLimits.Ally(model.BoardPrefix, source) != null
            select new object[] { model.BoardPrefix, (int)source };

        private static BoostTable Table(string board, PowerSource source) => MakerLimits.Ally(board, source)!;

        // ── The maker's own modes ───────────────────────────────────────

        [Theory]
        [InlineData("RC73X", (int)Battery, 13, 19, 23)]
        [InlineData("RC73X", (int)Battery, 17, 24, 30)]
        [InlineData("RC73X", (int)Battery, 25, 30, 35)]
        [InlineData("RC73X", (int)Plugged, 13, 19, 23)]
        [InlineData("RC73X", (int)Plugged, 35, 45, 55)]
        [InlineData("RC72L", (int)Battery, 17, 24, 29)]
        [InlineData("RC72L", (int)Plugged, 30, 43, 53)]
        [InlineData("RC71L", (int)Battery, 10, 14, 17)]
        [InlineData("RC71L", (int)Battery, 15, 20, 25)]
        [InlineData("RC71L", (int)Plugged, 30, 43, 53)]
        public void AtArmouryCratesWattsTheLimitsAreItsOwn(string board, int source, int steady, int slow, int fast) =>
            Assert.Equal(new BoostLimits(steady, slow, fast), PowerBoost.For(steady, Table(board, (PowerSource)source)));

        [Theory]
        [InlineData(7, 15, 20)]
        [InlineData(15, 25, 30)]
        [InlineData(20, 32, 35)]
        [InlineData(35, 37, 45)]
        public void AtLenovosWattsTheLimitsAreItsOwn(int steady, int slow, int fast) =>
            Assert.Equal(new BoostLimits(steady, slow, fast), PowerBoost.For(steady, Go2));

        // ── Watts set by hand ───────────────────────────────────────────

        [Theory]
        [InlineData(5, 11, 14)]
        [InlineData(12, 21, 26)]
        [InlineData(18, 29, 33)]
        [InlineData(25, 34, 38)]
        public void WattsBetweenLenovosModesGetLimitsInBetween(int steady, int slow, int fast) =>
            Assert.Equal(new BoostLimits(steady, slow, fast), PowerBoost.For(steady, Go2));

        [Theory]
        [InlineData(5, 9, 14)]
        [InlineData(7, 13, 19)]
        [InlineData(12, 18, 22)]
        [InlineData(18, 25, 31)]
        [InlineData(30, 38, 45)]
        public void WattsBetweenArmouryCratesModesGetLimitsInBetween(int steady, int slow, int fast) =>
            Assert.Equal(new BoostLimits(steady, slow, fast), PowerBoost.For(steady, Table("RC73X", Battery)));

        [Fact]
        public void ALimitPastTheMakersMostKeepsItsBoostThere()
        {
            // An original Ally on battery takes 30 W in Scarlett; Armoury Crate goes to 25 / 30 / 35 W there.
            Assert.Equal(new BoostLimits(30, 30, 35), PowerBoost.For(30, Table("RC71L", Battery)));
            Assert.Equal(new BoostLimits(35, 35, 35), PowerBoost.For(35, Table("RC72L", Battery)));
        }

        [Theory]
        [MemberData(nameof(EveryTable))]
        public void MoreWattsNeverMeanLessBoostAndNothingPassesTheMost(string board, int source)
        {
            var table = Table(board, (PowerSource)source);
            var before = BoostLimits.Level(0);
            for (int watts = 1; watts <= 60; watts++)
            {
                var now = PowerBoost.For(watts, table);
                Assert.Equal(watts, now.Steady);
                Assert.True(now.Slow >= now.Steady && now.Fast >= now.Slow, $"{watts} W: {now}");
                Assert.True(now.Slow >= before.Slow && now.Fast >= before.Fast, $"{before} then {now}");
                Assert.True(now.Slow <= System.Math.Max(watts, table.Highest.Slow) && now.Fast <= System.Math.Max(watts, table.Highest.Fast), $"{watts} W: {now}");
                before = now;
            }
        }

        // ── Where nothing may boost ─────────────────────────────────────

        [Fact]
        public void StoppedIsLevel() => Assert.Equal(BoostLimits.Level(13), PowerBoost.For(13, Table("RC73X", Battery), stopped: true));

        [Fact]
        public void WithoutTheMakersLimitsThereIsNoBoost()
        {
            Assert.Equal(BoostLimits.Level(13), PowerBoost.For(13, null));
            Assert.False(PowerBoost.For(13, null).Boosts);
        }

        [Theory]
        [InlineData(0)]  // Windows decides
        [InlineData(-1)]
        public void NoLimitStaysNoLimit(int watts) => Assert.Equal(BoostLimits.Level(watts), PowerBoost.For(watts, Go2));

        [Fact]
        public void WhatWasNotReadIsLeftOut()
        {
            // Only its steady watts are known, and ASUS says it settles at the slow limit.
            Assert.Null(MakerLimits.Ally("RC73Y", Battery));
            Assert.Null(MakerLimits.Ally("RC73Y", Plugged));
            Assert.Null(MakerLimits.Ally("RC75XA", Battery)); // an Ally Scarlett doesn't know yet
            // The X20's slow limits and the Ally X's Silent.
            Assert.Equal(new BoostLimits(13, 13, 23), PowerBoost.For(13, Table("RC74X", Battery)));
            Assert.Equal(BoostLimits.Level(13), PowerBoost.For(13, Table("RC72L", Battery)));
            Assert.Equal(BoostLimits.Level(8), PowerBoost.For(8, Table("RC72L", Battery)));
        }

        // ── The player's own ────────────────────────────────────────────

        [Fact]
        public void ThePlayersOwnLimitsReplaceTheLevelsAndTheWattsAroundFollow()
        {
            var own = new BoostLimits?[] { null, new(17, 20, 30), null };
            var table = Table("RC73X", Battery);
            Assert.Equal(new BoostLimits(17, 20, 30), PowerBoost.For(17, table, own));
            Assert.Equal(new BoostLimits(13, 19, 23), PowerBoost.For(13, table, own));
            Assert.Equal(new BoostLimits(15, 20, 27), PowerBoost.For(15, table, own)); // 22 with Armoury Crate's
        }

        [Fact]
        public void ALevelMovedWithItsOwnBoostTakesItAlong()
        {
            // Silent set to 10 W with its own boost: Armoury Crate's 13 / 19 / 23 no longer counts.
            var own = new BoostLimits?[] { new(10, 12, 14), null, null };
            Assert.Equal(new BoostLimits(10, 12, 14), PowerBoost.For(10, Table("RC73X", Battery), own));
            Assert.Equal(new BoostLimits(13, 17, 21), PowerBoost.For(13, Table("RC73X", Battery), own));
        }

        [Fact]
        public void ThePlayersOwnLimitsStayInsideTheMakersMost()
        {
            var own = new BoostLimits?[] { new(13, 80, 90), null, null };
            Assert.Equal(new BoostLimits(13, 45, 55), PowerBoost.For(13, Table("RC73X", Battery), own));
            var crossed = new BoostLimits?[] { new(13, 25, 9), null, null }; // a damaged file
            Assert.Equal(BoostLimits.Level(13), PowerBoost.For(13, Table("RC73X", Battery), crossed));
        }

        // ── What the log says ───────────────────────────────────────────

        [Fact]
        public void TheLogSaysWhichBoostALimitHas() =>
            Assert.Equal(", boosting (13/19/23 W)", PowerBoost.Said(new BoostLimits(13, 19, 23), makersMode: false, stopBoosting: false, chosen: false, known: true));

        [Theory]
        [InlineData(false, true, false, true, ", no boost (Stop boosting is on)")]
        [InlineData(false, false, true, true, ", no boost")]                                              // Dynamic, Battery life…
        [InlineData(false, false, false, false, ", no boost (the maker's limits aren't known here)")]     // a ROG Xbox Ally
        [InlineData(false, false, false, true, ", no boost (the maker has none at this limit)")]          // an Ally X's Silent
        [InlineData(true, false, false, false, ", in the maker's own mode with its own boost")]           // a plugged-in Legion Go's level
        public void TheLogSaysWhyALimitHasNone(bool makersMode, bool stopBoosting, bool chosen, bool known, string said) =>
            Assert.Equal(said, PowerBoost.Said(BoostLimits.Level(13), makersMode, stopBoosting, chosen, known));

        [Fact]
        public void NoLimitSaysNothingAboutBoosting() =>
            Assert.Equal("", PowerBoost.Said(BoostLimits.Level(0), makersMode: false, stopBoosting: true, chosen: false, known: true));

        // ── Where Stop boosting is offered ──────────────────────────────

        [Theory]
        [InlineData("Scarlett/Surfaces/Settings/Rows/PerformanceSettingsRows.cs", "rows.Add(StopBoostingRow());")]
        [InlineData("Scarlett/Surfaces/GameMenu/GameMenuSurface.cs", "MenuToggleStopBoosting()")]
        [InlineData("ScarlettWidget/MainPage.xaml.cs", "MoreSetting(list, \"Stop boosting\"")]
        // Where it can't be used it is greyed out with the reason, in the same words everywhere.
        [InlineData("Scarlett/Surfaces/Settings/Rows/PerformanceSettingsRows.cs", "Blocked = PowerService.StopBoostingBlocked,")]
        [InlineData("Scarlett/Surfaces/GameMenu/GameMenuSurface.cs", "if (PowerService.StopBoostingBlocked() is { } why)")]
        [InlineData("Scarlett/Surfaces/GameOptions/GameOptionsPanels.Preset.cs", "case PresetRow.StopBoosting when PowerService.StopBoostingBlocked() != null:")]
        [InlineData("ScarlettWidget/MainPage.xaml.cs", "MoreUnavailable(list, \"Stop boosting\", why)")]
        // Settings changes the normal setting, never the running game's preset.
        [InlineData("Scarlett/Surfaces/Settings/Rows/PerformanceSettingsRows.cs", "[\"t\"] = \"stopBoosting\", [\"on\"] = !GamePresets.NormalStopBoosting, [\"scope\"] = \"default\"")]
        // No dead tile on Command Center.
        [InlineData("Scarlett/Surfaces/GameMenu/GameMenuSurface.cs", "StopBoosting = PowerService.CanBoost,")]
        public void EveryPlaceWithCpuBoostHasStopBoostingToo(string file, string offered)
        {
            // The widget had CPU boost alone: a player looking for Stop boosting there took it for that (J 0 X on Discord).
            string source = File.ReadAllText(Path.Combine(LayoutCatalogTests.RepoRoot(), file.Replace('/', Path.DirectorySeparatorChar)));
            Assert.Contains(offered, source);
        }

        [Fact]
        public void TheWidgetUsesTheNamesScarlettSendsAndTakes()
        {
            string root = LayoutCatalogTests.RepoRoot();
            string bridge = File.ReadAllText(Path.Combine(root, "Scarlett", "Services", "CommandCenterBridge.cs"));
            string widget = File.ReadAllText(Path.Combine(root, "ScarlettWidget", "MainPage.xaml.cs"));
            Assert.Contains("[\"stopBoosting\"] = PowerService.Supported && PowerService.CanBoost", bridge);
            Assert.Contains("case \"stopBoosting\":", bridge);
            Assert.Contains("[\"stopBoostingWhy\"] = PowerService.StopBoostingBlocked()", bridge);
            Assert.Contains("Str(\"stopBoostingWhy\")", widget);
            // Usable only where Scarlett says the limits boost.
            Assert.Contains("sys?.Bool(\"stopBoosting\") != null", widget);
            Assert.Contains("Bridge.Cmd(\"stopBoosting\").With(\"on\", on)", widget);
        }

        // ── Why it can't be used ────────────────────────────────────────

        [Theory]
        // An Ally or a Legion Go under Scarlett's control.
        [InlineData(true, true, true, false, "None", null)]
        // A Legion Go's helper that is behind for something else still boosts.
        [InlineData(true, true, true, true, "None", null)]
        [InlineData(true, true, false, true, "HelperOutdated", "LegionHelperNeeded")]
        // Armoury Crate has an Ally whose limits could boost; Legion Space a Legion Go, whose helper doesn't answer then.
        [InlineData(true, false, true, false, "OtherAppInControl", "StopBoostingOtherApp0")]
        [InlineData(true, false, false, false, "OtherAppInControl", "StopBoostingOtherApp0")]
        // A ROG Xbox Ally: that is the reason whoever is in control.
        [InlineData(false, true, false, false, "NeverBoosts", "StopBoostingNotHere")]
        [InlineData(false, false, false, false, "NeverBoosts", "StopBoostingNotHere")]
        public void StopBoostingSaysWhyItCantBeUsed(bool mayBoost, bool scarlettControls, bool canBoost, bool helperOutdated, string block, string? key)
        {
            var why = StopBoostingAvailability.Why(mayBoost, scarlettControls, canBoost, helperOutdated);
            Assert.Equal(block, why.ToString());
            Assert.Equal(key, StopBoostingAvailability.ReasonKey(why));
        }

        // ── What an Ally writes ─────────────────────────────────────────

        [Fact]
        public void AnAllyNeverWritesABoostPastWhatArmouryCrateAllows()
        {
            var original = AllyModel.Models.Single(m => m.BoardPrefix == "RC71L");
            Assert.Equal(new BoostLimits(10, 14, 17), original.PowerLimits(new BoostLimits(10, 14, 17)));
            Assert.Equal(new BoostLimits(25, 43, 53), original.PowerLimits(new BoostLimits(25, 90, 90)));
            Assert.Equal(BoostLimits.Level(10), original.PowerLimits(new BoostLimits(10, 3, 3)));
            // Past the model's range without boost: the range's end, not a boost up to what was asked.
            Assert.Equal(BoostLimits.Level(30), original.PowerLimits(BoostLimits.Level(50)));
            // A model whose limits aren't known stays level whatever it is handed.
            var xbox = AllyModel.Models.Single(m => m.BoardPrefix == "RC73Y");
            Assert.Equal(BoostLimits.Level(15), xbox.PowerLimits(new BoostLimits(15, 25, 30)));
        }
    }
}
