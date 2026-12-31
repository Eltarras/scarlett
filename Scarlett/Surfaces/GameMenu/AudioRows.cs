using Scarlett.Services;
using System;
using System.Collections.Generic;

namespace Scarlett.Surfaces
{
    /// <summary>What a row of the menu's sound list is: a heading, a line that only says something, a gap, a device, or Windows' sound settings.</summary>
    internal enum AudioRowKind { Heading, Line, Gap, Output, Input, WindowsSettings }

    /// <summary>One row of the sound list. <see cref="Key"/> says which row is which when the list is read again.</summary>
    internal sealed record AudioRow(AudioRowKind Kind, string Key, string Label, bool Current = false)
    {
        /// <summary>The cursor can be on it.</summary>
        public bool Lands => Kind is not (AudioRowKind.Heading or AudioRowKind.Line or AudioRowKind.Gap);
    }

    /// <summary>
    /// The menu's sound list (GameMenuSurface.AudioDevices): the outputs under their heading, then the inputs, then Windows'
    /// sound settings. A side without a device says so in a line, so it is never blank. Free of XAML, so it is tested.
    /// </summary>
    internal static class AudioRows
    {
        /// <param name="text">A text by its resource name.</param>
        public static List<AudioRow> For(AudioDeviceChoice outputs, AudioDeviceChoice inputs, Func<string, string> text)
        {
            var rows = new List<AudioRow>();
            Add(outputs, AudioRowKind.Output, "AudioOutput", "NoAudioOutput");
            Add(inputs, AudioRowKind.Input, "AudioInput", "NoMicrophone");
            rows.Add(new(AudioRowKind.Gap, "#gap", "")); // or the settings would read as one more microphone
            rows.Add(new(AudioRowKind.WindowsSettings, "#settings", text("WindowsSoundSettings")));
            return rows;

            void Add(AudioDeviceChoice choice, AudioRowKind kind, string heading, string none)
            {
                rows.Add(new(AudioRowKind.Heading, "#" + heading, text(heading)));
                var devices = choice.Devices;
                string? current = choice.Current?.Id;
                foreach (var device in devices) rows.Add(new(kind, device.Id, device.Name, device.Id == current));
                if (devices.Count == 0) rows.Add(new(AudioRowKind.Line, "#" + none, text(choice.Known ? none : "Checking")));
            }
        }

        /// <summary>The next row the cursor can be on that way, or where it is when there is none.</summary>
        public static int Step(IReadOnlyList<AudioRow> rows, int from, int dir)
        {
            for (int i = from + dir; i >= 0 && i < rows.Count; i += dir)
                if (rows[i].Lands) return i;
            return from;
        }

        /// <summary>
        /// Where the cursor goes when the list is read again: the row it was on (<paramref name="key"/>), or, that device
        /// having gone, the nearest row in its place. Without a key (the list opens), the output in use.
        /// </summary>
        public static int Place(IReadOnlyList<AudioRow> rows, string? key, int was)
        {
            for (int i = 0; i < rows.Count; i++)
                if (key != null ? rows[i].Key == key : rows[i].Current) return i;
            int at = Math.Clamp(was, 0, rows.Count - 1);
            if (rows[at].Lands) return at;
            int up = Step(rows, at, -1);
            return up != at ? up : Step(rows, at, +1);
        }
    }
}
