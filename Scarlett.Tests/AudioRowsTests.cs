using Scarlett.Services;
using Scarlett.Surfaces;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class AudioRowsTests
    {
        private static AudioDeviceChoice Choice(string? current, params AudioDevice[] devices)
        {
            var choice = new AudioDeviceChoice(() => (devices, current), _ => { }, work => work());
            choice.Refresh();
            return choice;
        }

        private static List<AudioRow> Rows(AudioDeviceChoice outputs, AudioDeviceChoice inputs) => AudioRows.For(outputs, inputs, name => name);

        private static readonly AudioDevice Speakers = new("out1", "Speakers"), Headset = new("out2", "Headset"), Microphone = new("in1", "Microphone");

        [Fact]
        public void TheOutputsComeFirstThenTheInputsThenWindowsSettings()
        {
            var rows = Rows(Choice("out2", Speakers, Headset), Choice("in1", Microphone));
            Assert.Equal(new[] { "AudioOutput", "Speakers", "Headset", "AudioInput", "Microphone", "", "WindowsSoundSettings" }, rows.Select(r => r.Label));
            Assert.Equal(new[] { "Headset", "Microphone" }, rows.Where(r => r.Current).Select(r => r.Label));
            Assert.Equal(2, AudioRows.Place(rows, null, 0)); // it opens on the output in use
        }

        [Fact]
        public void ASideWithoutADeviceSaysSo()
        {
            var rows = Rows(Choice("out1", Speakers), Choice(null));
            Assert.Contains(rows, r => r.Kind == AudioRowKind.Line && r.Label == "NoMicrophone");
            rows = Rows(Choice(null), Choice(null));
            Assert.Contains(rows, r => r.Label == "NoAudioOutput");
            Assert.Equal(rows.Count - 1, AudioRows.Place(rows, null, 0)); // only Windows' settings are left to land on
        }

        [Fact]
        public void UntilTheyAreReadItSaysChecking()
        {
            var unread = new AudioDeviceChoice(() => (new[] { Speakers }, "out1"), _ => { }, _ => { });
            Assert.Equal(2, Rows(unread, unread).Count(r => r.Label == "Checking"));
        }

        [Fact]
        public void TheCursorPassesOverHeadingsLinesAndTheGap()
        {
            var rows = Rows(Choice("out1", Speakers), Choice(null));
            // AudioOutput, Speakers, AudioInput, NoMicrophone, the gap, WindowsSoundSettings
            Assert.Equal(5, AudioRows.Step(rows, 1, +1));
            Assert.Equal(1, AudioRows.Step(rows, 5, -1));
            Assert.Equal(1, AudioRows.Step(rows, 1, -1));
            Assert.Equal(5, AudioRows.Step(rows, 5, +1));
        }

        [Fact]
        public void TheCursorStaysOnItsRowWhenADeviceComesOrGoes()
        {
            var before = Rows(Choice("out1", Speakers), Choice("in1", Microphone));
            var after = Rows(Choice("out2", Headset, Speakers), Choice("in1", Microphone));
            int at = before.FindIndex(r => r.Key == "in1");
            Assert.Equal("in1", after[AudioRows.Place(after, "in1", at)].Key);
            Assert.Equal("out1", after[AudioRows.Place(after, "out1", 1)].Key);

            // The headset under the cursor goes: the device left in its place, never a heading.
            int headset = after.FindIndex(r => r.Key == "out2");
            Assert.Equal("out1", before[AudioRows.Place(before, "out2", headset)].Key);
            var two = Rows(Choice("out1", Speakers, Headset), Choice("in1", Microphone));
            Assert.Equal("out1", before[AudioRows.Place(before, "out2", two.FindIndex(r => r.Key == "out2"))].Key);
        }
    }
}
