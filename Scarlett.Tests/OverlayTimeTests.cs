using System.Linq;
using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests;

/// <summary>The overlay's Time item: written as Windows writes it, one width all day, a new text only when there is something new to say.</summary>
public class OverlayTimeTests
{
    private static readonly OverlayTime.Format Us = new("h:mm tt", "AM", "PM"), German = new("HH:mm", "", "");

    [Theory]
    // The United States, Germany, Finland, a single-figure 24 hour clock, Korea (the word first), quoted letters (French Canada).
    [InlineData("h:mm tt", "AM", "PM", "12:05 AM", "9:07 AM", "12:00 PM", "11:59 PM")]
    [InlineData("HH:mm", "", "", "00:05", "09:07", "12:00", "23:59")]
    [InlineData("H.mm", "ap.", "ip.", "0.05", "9.07", "12.00", "23.59")]
    [InlineData("H:mm", "", "", "0:05", "9:07", "12:00", "23:59")]
    [InlineData("tt h:mm", "오전", "오후", "오전 12:05", "오전 9:07", "오후 12:00", "오후 11:59")]
    [InlineData("HH 'h' mm", "", "", "00 h 05", "09 h 07", "12 h 00", "23 h 59")]
    [InlineData("hh:mm tt", "ص", "م", "12:05 ص", "09:07 ص", "12:00 م", "11:59 م")]
    // 12 hour time in a region without words for it.
    [InlineData("h:mm tt", "", "", "12:05", "9:07", "12:00", "11:59")]
    public void The_time_is_written_as_in_Windows(string pattern, string am, string pm, string night, string morning, string noon, string late)
    {
        var format = new OverlayTime.Format(pattern, am, pm);
        Assert.Equal(new[] { night, morning, noon, late },
            new[] { (0, 5), (9, 7), (12, 0), (23, 59) }.Select(t => OverlayTime.Text(t.Item1, t.Item2, format)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("t")] // alone, .NET would take it for one of its own formats
    [InlineData("HH:mm 'h")] // the quote isn't closed
    public void A_format_that_cannot_be_read_gives_24_hour_time(string pattern) =>
        Assert.Equal("21:07", OverlayTime.Text(21, 7, new OverlayTime.Format(pattern, "AM", "PM")));

    [Fact]
    public void The_format_is_Windows_own_whatever_language_Scarlett_runs_in() =>
        RegionalSettings.With("fi-FI", () => Assert.Equal("9:07 AM", OverlayTime.Text(9, 7, Us))); // Finland writes 9.07

    [Fact]
    public void There_is_room_for_every_time_of_the_day()
    {
        // One and two digits for the hour, both words, and every digit: they aren't equally wide.
        foreach (string text in new[] { "00:00 AM", "0:00 AM", "00:00 PM", "4:44 PM", "44:44 PM", "99:99 AM" }) Assert.Contains(text, OverlayTime.RoomFor(Us));
        Assert.Equal(new[] { "00:00", "11:11", "22:22", "33:33", "44:44", "55:55", "66:66", "77:77", "88:88", "99:99" }, OverlayTime.RoomFor(German));
    }

    [Fact]
    public void Nothing_is_made_anew_until_the_minute_changes()
    {
        var at = (Hour: 9, Minute: 59);
        int asked = 0;
        var time = new OverlayTime(() => at, () => { asked++; return Us; });
        var first = time.Read();
        Assert.Equal("9:59 AM", first.Text);
        for (int tick = 0; tick < 20; tick++) Assert.Same(first, time.Read());
        Assert.Equal(1, asked);

        at = (10, 0);
        Assert.Equal("10:00 AM", time.Read().Text);
        Assert.NotEqual(first, time.Read()); // the overlay repaints on a reading that differs
        Assert.Same(first.Room, time.Read().Room); // and measures the room it leaves only for another format
    }

    [Fact]
    public void Another_time_zone_shows_at_once()
    {
        var at = (Hour: 14, Minute: 30);
        var time = new OverlayTime(() => at, () => German);
        Assert.Equal("14:30", time.Read().Text);
        at = (15, 30);
        Assert.Equal("15:30", time.Read().Text);
    }

    [Fact]
    public void Another_time_format_shows_at_once_when_Windows_says_so()
    {
        var format = Us;
        var time = new OverlayTime(() => (14, 30), () => format);
        Assert.Equal("2:30 PM", time.Read().Text);
        format = German;
        time.SettingsChanged();
        Assert.Equal("14:30", time.Read().Text);
        Assert.DoesNotContain(time.Read().Room, text => text.Contains("PM"));
    }
}
