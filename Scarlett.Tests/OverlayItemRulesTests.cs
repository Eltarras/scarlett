using System.Collections.Generic;
using Scarlett.Services;
using Scarlett.Services.Power;
using Xunit;

namespace Scarlett.Tests;

public class OverlayItemRulesTests
{
    // The catalogue's order, as OverlayService.Catalog has it.
    private static readonly string[] Order =
        { "fps", "low", "frametime", "framelimit", "preset", "cpu", "gpu", "temp", "clock", "power", "apu", "draw", "ram", "vram", "bat", "fan", "frozen" };

    [Fact]
    public void New_items_go_into_a_saved_full_list_in_catalogue_order()
    {
        var saved = new List<string> { "fps", "cpu", "gpu", "temp", "apu", "draw", "ram", "bat", "fan" };
        var after = OverlayItemRules.WithAdded(saved, OverlayItemRules.AddedToFull, Order);
        Assert.Equal(new[] { "fps", "framelimit", "preset", "cpu", "gpu", "temp", "clock", "power", "apu", "draw", "ram", "vram", "bat", "fan", "frozen" }, after);
    }

    [Fact]
    public void Items_the_player_had_stay_and_the_graph_is_not_added()
    {
        // The frame time graph is off by default: an update adds only the new readings.
        var after = OverlayItemRules.WithAdded(new[] { "fps", "frametime" }, OverlayItemRules.AddedToFull, Order);
        Assert.Contains("frametime", after);
        Assert.DoesNotContain("frametime", OverlayItemRules.AddedToFull);
    }

    [Fact]
    public void Ids_the_catalogue_does_not_have_are_dropped() =>
        Assert.Equal(new[] { "fps", "framelimit", "preset", "clock", "power", "vram", "frozen" },
            OverlayItemRules.WithAdded(new[] { "fps", "gone" }, OverlayItemRules.AddedToFull, Order));

    [Fact]
    public void Every_added_item_is_in_the_catalogue()
    {
        foreach (var id in OverlayItemRules.AddedToFull) Assert.Contains(id, Order);
    }

    [Theory]
    [InlineData("row", true)]
    [InlineData("compact", true)]
    // Full has the 1% low beside its frame rate already; Minimal shows bare values.
    [InlineData("full", false)]
    [InlineData("minimal", false)]
    [InlineData("off", false)]
    public void The_one_percent_low_is_an_item_in_row_and_compact_only(string style, bool drawn)
    {
        Assert.Equal(drawn, OverlayItemRules.LowDrawnIn(style));
        // Off until chosen: an update never puts it in a saved Full list.
        Assert.DoesNotContain(OverlayItemRules.LowId, OverlayItemRules.AddedToFull);
    }

    [Theory]
    // The theme's own alpha (0x8C today) unless the player chose otherwise.
    [InlineData("normal", 0x8C, 0x8C)]
    [InlineData(null, 0x8C, 0x8C)]
    [InlineData("", 0x8C, 0x8C)]
    [InlineData("something else", 0x8C, 0x8C)]
    [InlineData("solid", 0x8C, 255)]
    [InlineData("faint", 0x8C, 0x46)]
    // A theme with a solid or clear background of its own.
    [InlineData("faint", 255, 127)]
    [InlineData("faint", 0, 0)]
    [InlineData("normal", 300, 255)]
    [InlineData("normal", -5, 0)]
    public void The_background_is_as_see_through_as_chosen(string? background, int themeAlpha, int alpha)
    {
        Assert.Equal(alpha, OverlayItemRules.BackgroundAlpha(themeAlpha, background));
    }

    [Theory]
    // A 1000-wide work area starting at 100, a 200-wide overlay, a 12 pixel margin.
    [InlineData("top-left", 112)]
    [InlineData("bottom-left", 112)]
    [InlineData("top", 500)]
    [InlineData("bottom", 500)]
    [InlineData("top-right", 888)]
    [InlineData("bottom-right", 888)]
    // Anything unknown sits where the default (top right) does.
    [InlineData("middle", 888)]
    [InlineData(null, 888)]
    public void The_overlay_sits_against_an_edge_or_centred(string? position, int left)
    {
        Assert.Equal(left, OverlayItemRules.LeftEdge(position, workLeft: 100, workRight: 1100, width: 200, margin: 12));
    }

    [Theory]
    [InlineData("bottom-left", true)]
    [InlineData("bottom", true)]
    [InlineData("bottom-right", true)]
    [InlineData("top-left", false)]
    [InlineData("top", false)]
    [InlineData("top-right", false)]
    [InlineData(null, false)]
    public void Only_the_bottom_positions_are_along_the_bottom_edge(string? position, bool bottom)
    {
        Assert.Equal(bottom, OverlayItemRules.AtBottom(position));
    }

    [Theory]
    // Battery life short of time says so even before a limit is known (the floor is held).
    [InlineData(PowerWays.BatteryId, true, false, null, 0, "CantLast")]
    [InlineData(PowerWays.BatteryId, true, true, null, 9, "CantLast")]
    [InlineData(PowerWays.BatteryId, false, true, null, 9, "NoFrames")]
    [InlineData(PowerWays.DynamicId, false, true, 30, 13, "NoFrames")]
    [InlineData(PowerWays.DynamicId, false, false, 30, 13, "CantReach")]
    [InlineData(PowerWays.DynamicId, false, false, null, 13, "None")]
    // No limit in force yet: nothing to say it holds.
    [InlineData(PowerWays.DynamicId, false, true, 30, 0, "None")]
    // "reach" is Dynamic's only, and Manual says nothing.
    [InlineData(PowerWays.BatteryId, false, false, 30, 13, "None")]
    [InlineData(PowerWays.ManualId, false, false, null, 15, "None")]
    public void Status_line_follows_the_power_tiles_order(string way, bool shortOfTime, bool quiet, int? reach, int applied, string expected) =>
        // By name: the enum is internal, and a public test's parameters can't be.
        Assert.Equal(expected, OverlayItemRules.Status(way, shortOfTime, quiet, reach, applied).ToString());

    [Theory]
    [InlineData(60, null, 60)]
    [InlineData(60, 0, 60)]      // what the driver has wins: Scarlett's choice may not be written yet
    [InlineData(0, 45, 45)]      // not read yet, but Scarlett keeps 45: shown as 45 until the driver is read
    [InlineData(0, 0, 0)]        // Scarlett keeps it off: off
    [InlineData(0, null, null)]  // nothing read and nothing chosen: unknown, not "off"
    public void Frame_limit_is_shown_only_when_known(int seen, int? scarlett, int? shown) =>
        Assert.Equal(shown, OverlayItemRules.FrameLimitShown(seen, scarlett));

    [Theory]
    [InlineData(3300.0, 100.0, 3.3)]
    [InlineData(3300.0, 140.0, 4.6)]   // boosting: over 100 %
    [InlineData(2000.0, 41.0, 0.8)]
    public void Clock_speed_is_nominal_times_performance(double mhz, double pct, double ghz) =>
        Assert.Equal(ghz, OverlayItemRules.ClockGhz(mhz, pct));

    [Theory]
    [InlineData(null, 100.0)]
    [InlineData(3300.0, null)]
    [InlineData(0.0, 100.0)]
    [InlineData(3300.0, 0.0)]
    [InlineData(3300.0, 1000.0)] // 33 GHz is a bad reading
    public void Clock_speed_without_a_sound_reading_is_unknown(double? mhz, double? pct) =>
        Assert.Null(OverlayItemRules.ClockGhz(mhz, pct));

    [Fact]
    public void Gigabytes_have_one_decimal()
    {
        Assert.Equal(3.5, OverlayItemRules.Gigabytes(3758096384));
        Assert.Equal(4.0, OverlayItemRules.Gigabytes(4L * 1024 * 1024 * 1024));
        Assert.Null(OverlayItemRules.Gigabytes(0));
        Assert.Null(OverlayItemRules.Gigabytes(null));
    }

    [Theory]
    [InlineData(185, 3, 5)]
    [InlineData(40, 0, 40)]
    [InlineData(-5, 0, 0)]
    public void Hours_and_minutes(int minutes, int hours, int rest) =>
        Assert.Equal((hours, rest), OverlayItemRules.HoursMinutes(minutes));

    [Theory]
    [InlineData(true, "turbo", "silent", "turbo")]   // the preset's mode, before the saved choice catches up
    [InlineData(true, null, "silent", "silent")]     // a preset that holds no fan mode leaves the saved one
    [InlineData(false, "turbo", "silent", "silent")] // preset off (or not in force here)
    [InlineData(false, null, null, null)]
    public void Fan_mode_in_force_follows_the_game_preset(bool presetInForce, string? presetFan, string? saved, string? shown) =>
        Assert.Equal(shown, OverlayItemRules.FanModeInForce(presetInForce, presetFan, saved));

    [Fact]
    public void Refresh_is_asked_once_a_second_for_the_same_items()
    {
        var gate = new OverlayRefreshGate(every: 1, giveUp: 5);
        Assert.True(gate.Ask(0, "full:power"));
        gate.Answered();
        Assert.False(gate.Ask(0.5, "full:power"));
        Assert.True(gate.Ask(1.0, "full:power"));
    }

    [Fact]
    public void Other_items_are_asked_for_at_once()
    {
        var gate = new OverlayRefreshGate(every: 1, giveUp: 5);
        Assert.True(gate.Ask(0, "full:power"));
        gate.Answered();
        Assert.True(gate.Ask(0.2, "full:power,preset"));
    }

    [Fact]
    public void Nothing_is_asked_while_an_ask_is_on_its_way_until_it_is_given_up()
    {
        var gate = new OverlayRefreshGate(every: 1, giveUp: 5);
        Assert.True(gate.Ask(0, "full:power"));
        Assert.False(gate.Ask(2, "full:power"));
        Assert.False(gate.Ask(3, "full:preset")); // not even for other items: one at a time
        Assert.True(gate.Ask(5.5, "full:power")); // the UI thread never ran it: asked again
    }
}
