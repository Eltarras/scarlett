using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// The overlay's Time item: the time of day as Windows writes it in its taskbar, 12 or 24 hour ("clock", next to it in
    /// the catalogue, is the CPU's clock speed). Asked on each of the overlay's own ticks, with no timer of its own: a new
    /// text is only made when the minute has changed or Windows' settings have (<see cref="SettingsChanged"/>), so the
    /// overlay repaints once a minute for it. One thread only: the overlay's.
    /// </summary>
    /// <param name="now">The hour (0–23) and minute on the PC's clock, in its time zone now.</param>
    /// <param name="format">How Windows writes a time now.</param>
    internal sealed class OverlayTime(Func<(int Hour, int Minute)> now, Func<OverlayTime.Format> format)
    {
        /// <summary>The item's id in OverlayService.Catalog and the saved style items.</summary>
        public const string ItemId = "time";

        /// <summary>Windows' short time ("h:mm tt", "HH:mm") and its words for before and after noon.</summary>
        internal sealed record Format(string Pattern, string Am, string Pm);

        /// <summary>The time, and the texts to leave room for so that the overlay is as wide at any time of day (<see cref="RoomFor"/>).</summary>
        internal sealed record Reading(string Text, IReadOnlyList<string> Room);

        private (int Hour, int Minute)? _at;
        private Reading? _last;
        private (Format For, IReadOnlyList<string> Texts)? _room;

        /// <summary>The time now: the same object until the minute or Windows' settings change.</summary>
        public Reading Read()
        {
            var at = now();
            if (_last != null && at == _at) return _last;
            var how = format();
            _at = at;
            // The same list while the format stays, so its width is measured once.
            if (_room is not { } room || room.For != how) _room = room = (how, RoomFor(how));
            return _last = new Reading(Text(at.Hour, at.Minute, how), room.Texts);
        }

        /// <summary>Windows says a setting has changed, which may be the time format: read it again on the next tick.</summary>
        public void SettingsChanged() => _at = null;

        /// <summary>A time as Windows writes it. A pattern that can't be used (none, or a damaged one) gives 24 hour time.</summary>
        internal static string Text(int hour, int minute, Format format)
        {
            var words = (DateTimeFormatInfo)CultureInfo.InvariantCulture.DateTimeFormat.Clone();
            words.AMDesignator = format.Am;
            words.PMDesignator = format.Pm;
            var time = new DateTime(2000, 1, 1, hour, minute, 0);
            string pattern = format.Pattern.Trim();
            try
            {
                // Windows' letters mean the same in .NET, but one letter alone would be read as the name of a standard format.
                if (pattern.Length > 1 && time.ToString(pattern, words).Trim() is { Length: > 0 } text) return text;
            }
            catch (FormatException) { }
            return time.ToString("HH:mm", words);
        }

        /// <summary>
        /// The forms a time takes through the day ("0:00 AM", "00:00 AM" and the same with PM, or just "00:00"), each filled
        /// with every digit in turn: in the overlay's font a 4 is the widest and a 1 much narrower. The widest of them is the
        /// room to leave.
        /// </summary>
        internal static IReadOnlyList<string> RoomFor(Format format)
        {
            string With(string time, char digit) => new(time.Select(c => char.IsAsciiDigit(c) ? digit : c).ToArray());
            var forms = Enumerable.Range(0, 24).Select(hour => With(Text(hour, 0, format), '0')).Distinct().ToList();
            return "0123456789".SelectMany(digit => forms.Select(form => With(form, digit))).ToList();
        }
    }
}
