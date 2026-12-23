using Scarlett.Services;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Boost on a Legion Go: Lenovo's limits as the firmware gives them, and when a level runs in Lenovo's own mode.</summary>
    public sealed class LegionBoostTests
    {
        /// <summary>A Go 2's answer, with the values read on one on battery (2026-12-11).</summary>
        private const string Go2 = "ok caps splmin 5 splmax 35 quiet 7 balanced 15 performance 20 slowmax 37 fastmax 45"
            + " quietslow 15 balancedslow 25 performanceslow 32 quietfast 20 balancedfast 30 performancefast 35";

        private static BoostTable? Table(string answer) => LegionBoost.TableFrom(LegionHelperProtocol.Values(answer));

        [Fact]
        public void LenovosLimitsComeFromTheFirmware()
        {
            var table = Table(Go2)!;
            Assert.Equal(new BoostLimits(7, 15, 20), table.Silent);
            Assert.Equal(new BoostLimits(15, 25, 30), table.Performance);
            Assert.Equal(new BoostLimits(20, 32, 35), table.Turbo);
            Assert.Equal(new BoostLimits(35, 37, 45), table.Highest);
            Assert.Equal(LimitBasis.Read, table.Basis);
        }

        [Theory]
        [InlineData("ok caps splmin 5 splmax 35 quiet 7 balanced 15 performance 20")] // a helper before protocol 7
        [InlineData("error bad request")]
        [InlineData("")]
        public void WithoutThemThereIsNoTable(string answer) => Assert.Null(Table(answer));

        [Theory]
        [InlineData("quietslow 15", "quietslow -")]              // not read
        [InlineData("quietslow 15", "quietslow 0")]
        [InlineData("quietslow 15", "quietslow 6")]              // below the steady limit
        [InlineData("performancefast 35", "performancefast 31")] // the fast limit below the slow one
        [InlineData("balanced 15", "balanced 7")]                // two modes at the same watts
        [InlineData("fastmax 45", "fastmax 4500")]               // not watts
        public void ATableThatMakesNoSenseIsNotBelieved(string from, string to) => Assert.Null(Table(Go2.Replace(from, to)));

        [Fact]
        public void ANarrowedRangeAtLowBatteryKeepsLenovosModes()
        {
            var table = Table(Go2.Replace("splmax 35", "splmax 25").Replace("slowmax 37", "slowmax 25").Replace("fastmax 45", "fastmax 30"))!;
            Assert.Equal(new BoostLimits(20, 32, 35), PowerBoost.For(20, table));
        }

        [Fact]
        public void PluggedInStaysWithoutBoostUntilItIsRead()
        {
            Assert.True(LegionBoost.TableStandsOn(PowerSource.Battery));
            Assert.False(LegionBoost.TableStandsOn(PowerSource.Plugged));
        }

        [Fact]
        public void OnStableALegionsLimitsAreWrittenAsBefore()
        {
            var read = Table(Go2);
            foreach (var source in new[] { PowerSource.Battery, PowerSource.Plugged })
            {
                var table = LegionBoost.Usable(read, source, UpdateChannel.Stable);
                Assert.Null(table);
                for (int watts = 5; watts <= 35; watts++)
                {
                    // The request 0.2.8 sent, in Custom mode, for a power level as for watts set by hand.
                    var limits = PowerBoost.For(watts, table);
                    Assert.Equal("watts " + watts, LegionBoost.Request(watts, limits, new BoostLimits(35, 37, 45)));
                    foreach (var level in new[] { null, "silent", "perf", "turbo" })
                        Assert.Null(LegionBoost.OwnMode(level, limits, table, fanAutomatic: true));
                }
            }
            Assert.Same(read, LegionBoost.Usable(read, PowerSource.Battery, UpdateChannel.Experimental));
        }

        [Fact]
        public void OnlyTheExperimentalChannelAsksForTheNewHelper()
        {
            // A renewal is an administrator prompt: 0.2.8's helper (6) is still enough on Stable.
            Assert.Equal(6, LegionHelperProtocol.Needed(UpdateChannel.Stable));
            Assert.Equal(7, LegionHelperProtocol.Needed(UpdateChannel.Experimental));
            Assert.Equal(LegionHelperProtocol.Version, LegionHelperProtocol.Needed(UpdateChannel.Experimental));
        }

        // ── Lenovo's own modes ──────────────────────────────────────────

        [Theory]
        [InlineData("silent", 7, 1u)]
        [InlineData("perf", 15, 2u)]
        [InlineData("turbo", 20, 3u)]
        public void AnUnchangedLevelRunsInLenovosOwnMode(string level, int watts, uint mode)
        {
            var table = Table(Go2)!;
            Assert.Equal(mode, LegionBoost.OwnMode(level, PowerBoost.For(watts, table), table, fanAutomatic: true));
        }

        [Fact]
        public void EverythingElseRunsInCustomMode()
        {
            var table = Table(Go2)!;
            var quiet = PowerBoost.For(7, table);
            Assert.Null(LegionBoost.OwnMode(null, quiet, table, fanAutomatic: true));                              // 7 W set by hand
            Assert.Null(LegionBoost.OwnMode("silent", PowerBoost.For(13, table), table, fanAutomatic: true));      // the level moved, or ASUS's watts
            Assert.Null(LegionBoost.OwnMode("silent", BoostLimits.Level(7), table, fanAutomatic: true));           // Stop boosting
            Assert.Null(LegionBoost.OwnMode("silent", new BoostLimits(7, 12, 20), table, fanAutomatic: true));     // the player's own boost
            Assert.Null(LegionBoost.OwnMode("silent", quiet, table, fanAutomatic: false));                         // a fan choice
            Assert.Null(LegionBoost.OwnMode("silent", quiet, null, fanAutomatic: true));                           // plugged in, or not read
        }

        [Fact]
        public void LenovosModeIsSentUntilTheHelperKnowsItsBoost()
        {
            Assert.False(LegionBoost.SendMode(now: 1, mode: 1, levelMode: 1, again: false)); // a check: in place
            Assert.True(LegionBoost.SendMode(now: 255, mode: 1, levelMode: 1, again: false));
            // Already in it, but not by this level (the limit was "Not set", or control changed).
            Assert.True(LegionBoost.SendMode(now: 1, mode: 1, levelMode: null, again: false));
            // A wake or a new helper.
            Assert.True(LegionBoost.SendMode(now: 1, mode: 1, levelMode: 1, again: true));
            Assert.False(LegionBoost.SendMode(now: null, mode: 1, levelMode: null, again: true)); // no answer
        }

        [Fact]
        public void ALimitThatBoostsAsksForAllThree()
        {
            var most = new BoostLimits(35, 37, 45);
            Assert.Equal("limits 12 21 26", LegionBoost.Request(12, new BoostLimits(12, 21, 26), most));
            Assert.Equal("watts 12", LegionBoost.Request(12, BoostLimits.Level(12), most));
            // Asked past the range: its end, and no boost that wasn't asked for.
            Assert.Equal("watts 35", LegionBoost.Request(35, BoostLimits.Level(40), most));
            Assert.Equal("limits 35 37 45", LegionBoost.Request(35, new BoostLimits(40, 60, 60), most));
        }

        [Fact]
        public void EveryModelsMostRises()
        {
            foreach (var model in LegionModel.Models)
                Assert.True(model.MostBoost.Steady == model.MaxWatts && model.MostBoost.Slow > model.MaxWatts && model.MostBoost.Fast > model.MostBoost.Slow, model.Name);
        }
    }
}
