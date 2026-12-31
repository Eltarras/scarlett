using Scarlett.Models;
using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Steam's question (DesktopFacts.SteamQuestion) and Enhanced trackpad over the same window: the stick and the pad may both
    /// move the pointer there, but never at once, and a press lands where the pointer is seen.
    /// </summary>
    public sealed class SteamQuestionTrackpadTests
    {
        private static readonly DesktopFacts Asking = new()
        {
            ProcessId = 4321, ProgramPath = @"C:\Program Files (x86)\Steam\bin\cef\cef.win64\steamwebhelper.exe", WindowClass = "SDL_app", FullScreen = true, SteamQuestion = true,
        };

        private static TrackpadStartFacts Facts(DesktopFacts window) => new(Chosen: true, UpdateChannel.Experimental, "legion-go-2",
            TrackpadStartGate.FrontOf(screen: false, game: false, window), DesktopControls: true, FrontIsAdministrator: false, TrackpadNear.Nothing);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ThePadOnlyPutsThePointerInItsPlace(bool fullScreen)
        {
            // Not taken for a game over the whole screen: there movement would be sent, and glide on while the stick is pushed.
            Assert.Equal(TrackpadWay.Place, TrackpadStartGate.WayOf(Facts(Asking with { FullScreen = fullScreen })));
        }

        [Fact]
        public void NothingGlidesThere()
        {
            foreach (string saved in TrackpadGlideRules.Saved)
            {
                Assert.Equal(TrackpadGlideLength.Off, TrackpadGlideRules.OverPrograms(saved, steamAsks: true));
                Assert.Equal(TrackpadGlideRules.LengthOf(saved), TrackpadGlideRules.OverPrograms(saved, steamAsks: false));
            }
        }

        [Fact]
        public void AGlideThereEndsWithTheStickAPressAndTheWindow()
        {
            foreach (var end in new[] { GlideEnd.Controller, GlideEnd.Click, GlideEnd.Movement, GlideEnd.Window, GlideEnd.Touch })
                Assert.True(TrackpadGlideRules.Ends(end, GlideOver.Pointer));
        }

        [Fact]
        public void EveryButtonThatClicksThereEndsAGlideFirst()
        {
            var s = DesktopControls.QuestionSettings(new DesktopControlsSettings());
            foreach (var id in DesktopMap.Buttons)
            {
                var kind = DesktopMap.KindOf(DesktopMap.Get(s, id));
                // Mouse buttons go through ApplyMouse and Tap, which end it before the press goes out; nothing else may answer.
                Assert.True(kind is DesktopFunctionKind.Mouse or DesktopFunctionKind.Nothing || DesktopMap.Get(s, id).Key is 0 or >= 0x25 and <= 0x28, $"{id}: {kind}");
            }
        }
    }
}
