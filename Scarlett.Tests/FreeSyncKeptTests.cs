using Scarlett.Services;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>FreeSync put back as it was before a game's preset changed it (FreeSyncKept).</summary>
    public class FreeSyncKeptTests
    {
        private const string Panel = "panel", Monitor = "monitor";
        private static readonly Dictionary<string, bool> Nothing = new();

        [Fact]
        public void The_first_change_of_a_preset_is_what_is_put_back()
        {
            var kept = FreeSyncKept.Changing(Nothing, Panel, now: true);
            kept = FreeSyncKept.Changing(kept, Panel, now: false); // the next game's preset, from the first one's
            Assert.True(kept[Panel]);
        }

        [Fact]
        public void A_change_leaves_the_dictionary_being_saved_alone()
        {
            var kept = FreeSyncKept.Changing(Nothing, Panel, now: true);
            Assert.Empty(Nothing);
            FreeSyncKept.With(kept, Panel, false);
            FreeSyncKept.Without(kept, Panel);
            Assert.True(kept[Panel]);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Put_back_and_forgotten_once_the_driver_took_it(bool before)
        {
            var kept = FreeSyncKept.Changing(Nothing, Panel, before);
            bool now = !before;
            var (left, answer) = FreeSyncKept.PutBack(kept, Panel, now, on => { now = on; return FreeSyncAnswer.Taken; });
            Assert.Equal(before, now);
            Assert.Equal(FreeSyncAnswer.Taken, answer);
            Assert.Empty(left);
        }

        [Theory]
        [InlineData(FreeSyncAnswer.Refused)]
        [InlineData(FreeSyncAnswer.Later)]
        public void Kept_for_the_next_start_when_the_driver_turned_it_down(object answered)
        {
            var kept = FreeSyncKept.Changing(Nothing, Panel, now: true);
            var (left, answer) = FreeSyncKept.PutBack(kept, Panel, now: false, _ => (FreeSyncAnswer)answered);
            Assert.Equal((FreeSyncAnswer)answered, answer);
            Assert.True(left[Panel]);
        }

        [Fact]
        public void Nothing_is_written_when_it_is_back_already()
        {
            var kept = FreeSyncKept.Changing(Nothing, Panel, now: true);
            var (left, answer) = FreeSyncKept.PutBack(kept, Panel, now: true, _ => throw new Xunit.Sdk.XunitException("written"));
            Assert.Null(answer);
            Assert.Empty(left);
        }

        [Fact]
        public void Another_screen_or_an_unreadable_one_is_left_alone_and_kept()
        {
            var kept = FreeSyncKept.Changing(Nothing, Panel, now: true);
            foreach (var (screen, now) in new (string, bool?)[] { (Monitor, false), (Panel, null) })
            {
                var (left, answer) = FreeSyncKept.PutBack(kept, screen, now, _ => throw new Xunit.Sdk.XunitException("written"));
                Assert.Null(answer);
                Assert.True(left[Panel]);
            }
        }

        [Fact]
        public void A_choice_the_driver_had_not_taken_yet_is_the_one_put_back()
        {
            var kept = FreeSyncKept.With(FreeSyncKept.Changing(Nothing, Panel, now: false), Panel, true);
            Assert.True(kept[Panel]);
        }
    }
}
