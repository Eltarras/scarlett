using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Scarlett.Services.Streaming;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The display a PC makes for this device while it streams: what its answer means, when the player is told, and the word that keeps it there.</summary>
    public class PcStreamDisplayTests
    {
        private const string Desk = "00112233445566778899aabbccddeeff", Other = "ffeeddccbbaa99887766554433221100";

        private static HostAnswer Said(int status, string? display = null) => new(status, display == null ? [] : Encoding.UTF8.GetBytes($"{{\"display\":\"{display}\"}}"));

        [Fact]
        public void Old_and_new_PCs_say_whether_the_game_started()
        {
            Assert.Equal((LaunchOutcome.Started, null), HostDisplay.Read(Said(204))); // a Scarlett Host from before it
            Assert.Equal((LaunchOutcome.Started, StreamedDisplay.Own), HostDisplay.Read(Said(200, "own")));
            Assert.Equal((LaunchOutcome.Started, StreamedDisplay.Failed), HostDisplay.Read(Said(200, "failed")));
            Assert.Equal((LaunchOutcome.Started, null), HostDisplay.Read(Said(200))); // without a readable word
            Assert.Equal(LaunchOutcome.InUse, HostDisplay.Read(Said(409)).Outcome);
            Assert.Equal(LaunchOutcome.NotThere, HostDisplay.Read(Said(404)).Outcome);
            Assert.Equal(LaunchOutcome.NotPaired, HostDisplay.Read(Said(401)).Outcome);
            Assert.Equal(LaunchOutcome.Failed, HostDisplay.Read(Said(503)).Outcome);
            Assert.Equal(LaunchOutcome.NoAnswer, HostDisplay.Read(null).Outcome);
        }

        [Fact]
        public void The_player_is_told_of_the_normal_screen_but_not_of_their_own_choice()
        {
            var told = new HashSet<string>();
            Assert.True(HostDisplay.WorthANote(StreamedDisplay.Failed, Desk, told));
            Assert.True(HostDisplay.WorthANote(StreamedDisplay.Failed, Desk, told)); // each time
            Assert.True(HostDisplay.WorthANote(StreamedDisplay.Missing, Desk, told));
            Assert.False(HostDisplay.WorthANote(StreamedDisplay.Missing, Desk, told)); // once
            Assert.True(HostDisplay.WorthANote(StreamedDisplay.Missing, Other, told));
            foreach (var display in new[] { StreamedDisplay.Own, StreamedDisplay.Off, null, "from a later version" }) Assert.False(HostDisplay.WorthANote(display, Desk, told));
        }

        [Fact]
        public async Task The_PC_hears_from_this_device_while_it_streams_and_when_it_is_over()
        {
            var words = new List<bool>();
            await Keep(() => words.Count < 3, over => { words.Add(over); return Said(204); });
            Assert.Equal([false, false, false, true], words);
        }

        [Fact]
        public async Task A_PC_that_took_the_display_back_is_not_told_any_more()
        {
            int told = 0;
            await Keep(() => true, _ => { told++; return Said(410); });
            Assert.Equal(1, told);
        }

        [Fact]
        public async Task A_PC_that_does_not_answer_for_a_moment_is_told_again()
        {
            int told = 0;
            await Keep(() => told < 4, _ => ++told < 4 ? null : Said(204));
            Assert.Equal(5, told); // three unanswered, one answered, and the end
        }

        [Fact]
        public async Task The_end_is_told_three_times_and_then_left_to_the_PC()
        {
            var words = new List<bool>();
            await Keep(() => false, over => { words.Add(over); return words.Count < 2 ? null : Said(204); });
            Assert.Equal([true, true], words);
            words.Clear();
            await Keep(() => false, over => { words.Add(over); return null; });
            Assert.Equal([true, true, true], words);
        }

        private static Task Keep(Func<bool> streams, Func<bool, HostAnswer?> tell) =>
            HostDisplay.KeepAsync(streams, over => Task.FromResult(tell(over)), TimeSpan.FromMilliseconds(1), TimeSpan.Zero).WaitAsync(TimeSpan.FromSeconds(20));

        [Theory]
        [InlineData(1920, 1200, 120, 1920, 1200, 120)]
        [InlineData(2880, 1800, 144, 2880, 1800, 120)]
        [InlineData(1281, 801, 60, 1280, 800, 60)]
        [InlineData(0, 0, 0, 1280, 720, 60)]
        public void The_PC_makes_the_display_Moonlight_asks_for(int width, int height, int hz, int w, int h, int rate)
        {
            Assert.Equal((w, h, rate), MoonlightCommands.Mode(width, height, hz));
            Assert.Contains($"{w}x{h}", MoonlightCommands.Stream("192.168.1.20", width, height, hz));
        }
    }
}
