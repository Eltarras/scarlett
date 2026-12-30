using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// A Windows box is asked on the loading screen with all of what it offers, or not at all: buttons without the tick box
    /// or the license above them would have the player agree to something they didn't see.
    /// </summary>
    public sealed class DialogReaderTests
    {
        private static DialogControl Button(string text, int kind = 0, bool enabled = true) => new("Button", 0x50010000 | kind, text, enabled, (IntPtr)text.Length);
        private static DialogControl Label(string text) => new("Static", 0x50000000, text, true, IntPtr.Zero);
        private static DialogControl Other(string name, string text = "") => new(name, 0x50000000, text, true, IntPtr.Zero);

        [Fact]
        public void APlainBoxIsAskedWithItsButtonsInItsOrder()
        {
            var box = DialogReader.Read(new[] { Label(""), Label("Lanternmoor can't find its files."), Button("&Retry", 1), Button("Cancel") });
            Assert.Equal("Lanternmoor can't find its files.", box.Text);
            Assert.Equal(new[] { "Retry", "Cancel" }, box.Buttons.Select(b => b.Label));
            Assert.False(box.OnlyThere || box.Drawn);
        }

        [Theory]
        [InlineData(0x2)] // check box
        [InlineData(0x3)]
        [InlineData(0x4)] // radio button
        [InlineData(0x6)] // three states
        [InlineData(0x9)]
        [InlineData(0xB)] // drawn by the program: its label may not be what it shows
        [InlineData(0xC)] // with a menu
        public void AnotherKindOfButtonLeavesItToItsOwnWindow(int kind)
        {
            var box = DialogReader.Read(new[] { Label("Start it?"), Button("Don't ask again", kind), Button("OK") });
            Assert.True(box.OnlyThere);
            Assert.Empty(box.Buttons);
        }

        [Theory]
        [InlineData("Edit")] // an installer's license is a field that can't be written in
        [InlineData("RichEdit20W")]
        [InlineData("RICHEDIT50W")]
        [InlineData("ComboBox")]
        [InlineData("ComboBoxEx32")]
        [InlineData("SysListView32")]
        [InlineData("SysTreeView32")]
        [InlineData("Internet Explorer_Server")]
        public void SomethingToFillInOrReadThroughDoesToo(string control)
        {
            var box = DialogReader.Read(new[] { Label("License agreement"), Other(control, "The terms…"), Button("I accept"), Button("Cancel") });
            Assert.True(box.OnlyThere);
            Assert.Empty(box.Buttons);
        }

        [Fact]
        public void AButtonWithoutAnyTextIsntLeftOut()
        {
            Assert.True(DialogReader.Read(new[] { Label("Start it?"), Button(""), Button("OK") }).OnlyThere);
        }

        [Fact]
        public void AFrameAroundControlsAndAButtonThatCantBePressedAreNoOptions()
        {
            var box = DialogReader.Read(new[] { Button("Options", 0x7), Label("Start it?"), Button("Next", enabled: false), Button("Cancel") });
            Assert.False(box.OnlyThere);
            Assert.Equal(new[] { "Cancel" }, box.Buttons.Select(b => b.Label));
        }

        [Fact]
        public void ANewerBoxHasItsCommandLinksAndSaysThatItsTextIsDrawn()
        {
            var box = DialogReader.Read(new[] { Other("DirectUIHWND"), Button("Repair the game", 0xE), Button("Start anyway", 0xF), Button("Close") });
            Assert.True(box.Drawn);
            Assert.Equal(new[] { "Repair the game", "Start anyway", "Close" }, box.Buttons.Select(b => b.Label));
        }

        // As Windows described a stand-in of ours with TaskDialogIndirect: the tick box has no window of its own.
        private static readonly DrawnElement[] TaskDialog =
        {
            new(50020, "Two of the game's files are damaged", "", false, false),
            new(50020, "They can be downloaded again before the game starts.", "", false, false),
            new(50033, "Repair the game", "Takes about a minute", false, true),
            new(50033, "Start anyway", "", false, true),
            new(50033, "Cancel", "", false, true),
            new(50000, "Close", "", false, false, "Close"), // in its title bar
        };

        private static DialogContent TaskControls() =>
            DialogReader.Read(new[] { Other("DirectUIHWND"), Button("Repair the game", 0xF), Button("Start anyway", 0xE), Button("Cancel") });

        [Fact]
        public void ANewerBoxSaysWhatItDrawsAndTheNotesUnderItsLinks()
        {
            var box = DialogReader.WithDrawn(TaskControls(), TaskDialog);
            Assert.Equal("Two of the game's files are damaged\nThey can be downloaded again before the game starts.", box.Text);
            Assert.Equal(new[] { "Repair the game\nTakes about a minute", "Start anyway", "Cancel" }, box.Buttons.Select(b => b.Label));
            Assert.False(box.OnlyThere);
        }

        [Theory]
        [InlineData(50002)] // "Don't ask again"
        [InlineData(50000)] // "See details"
        [InlineData(50013)]
        public void ANewerBoxWithSomethingElseToPressIsAnsweredThere(int type)
        {
            var box = DialogReader.WithDrawn(TaskControls(), TaskDialog.Append(new(type, "Don't ask again", "", false, false)).ToList());
            Assert.True(box.OnlyThere);
            Assert.Empty(box.Buttons);
        }

        [Fact]
        public void ANewerBoxWhoseTextCantBeReadIsAnsweredThere() => Assert.True(DialogReader.WithDrawn(TaskControls(), Array.Empty<DrawnElement>()).OnlyThere);

        [Fact]
        public void ALinkIsReadAsText()
        {
            Assert.Equal("See the help page.", DialogReader.Read(new[] { Other("SysLink", "See the <a href=\"x\">help page</a>."), Button("OK") }).Text);
        }
    }

    /// <summary>What is asked when Epic's downloader didn't start a game.</summary>
    public sealed class EpicStartTests
    {
        [Fact]
        public void AnUpdateCanBeInstalledOrLeft()
        {
            var ask = EpicStart.Ask(LegendaryRefusal.OutOfDate, offline: false)!.Value;
            Assert.Equal(new[] { EpicAnswer.Update, EpicAnswer.PlayAsItIs }, ask.Answers); // starts on the one that loses nothing
        }

        [Fact]
        public void WithoutAConnectionOfflineIsOfferedOnlyWhereEpicAllowsIt()
        {
            Assert.Equal(new[] { EpicAnswer.PlayOffline, EpicAnswer.TryAgain }, EpicStart.Ask(LegendaryRefusal.SignIn, offline: true)!.Value.Answers);
            Assert.Equal(new[] { EpicAnswer.TryAgain }, EpicStart.Ask(LegendaryRefusal.SignIn, offline: false)!.Value.Answers);
        }

        [Fact]
        public void SignedOutLeadsOnlyToTheSignIn()
        {
            Assert.Equal(new[] { EpicAnswer.SignIn }, EpicStart.Ask(LegendaryRefusal.SignedOut, offline: true)!.Value.Answers);
            Assert.Null(EpicStart.Ask(LegendaryRefusal.Other, offline: true));
        }

        [Fact]
        public void EveryAnswerHasAButton()
        {
            foreach (var answer in Enum.GetValues<EpicAnswer>()) Assert.NotEmpty(EpicStart.Label(answer));
        }

        [Theory]
        [InlineData("{\"Catnip\":{\"can_run_offline\":true}}", true)]
        [InlineData("{\"Catnip\":{\"can_run_offline\":false}}", false)]
        [InlineData("{\"Catnip\":{\"can_run_offline\":\"true\"}}", false)]
        [InlineData("{\"Catnip\":{}}", false)]
        [InlineData("{\"Other\":{\"can_run_offline\":true}}", false)]
        [InlineData("[]", false)]
        [InlineData("{", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void OfflineIsWhatLegendarysRecordSays(string? json, bool allowed) => Assert.Equal(allowed, EpicStart.OfflineAllowed(json, "Catnip"));
    }
}
