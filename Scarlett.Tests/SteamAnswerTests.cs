using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Passing the player's answer on to Steam. A wrong button could cost a save, so everything here is found exactly or not
    /// at all, and pressed once or not at all.
    /// </summary>
    public sealed class SteamAnswerTests
    {
        // As Steam's interface files are written (client of December 2026), with made-up names and shortened.
        private const string List = "\"../../localization/shared_german.json\":()=>Dn(()=>import(`./chunk~aa11.js?contenthash=Xy`),[],import.meta.url),"
            + "\"../../localization/steamui_english.json\":()=>Dn(()=>import(`./chunk~bb22.js?contenthash=Zz`),[],import.meta.url),"
            + "\"../../localization/steamui_german.json\":()=>Dn(()=>import(`./chunk~cc33.js?contenthash=Zz`),[],import.meta.url)";
        private const string English = "var a=`Unable to Sync`,$b=`Play anyway`,c=`Cancel`,d=`Cloud Out of Date`,e=`Error - Steam`,f=`Continue`,g=`Steam - Setup failed`,h=`Continue anyway`,i=`Warning`;"
            + "var x={CloudSyncFailed_AppLaunch_Header:a,CloudSyncFailed_AppLaunch_Continue:$b,CloudSyncFailed_Cancel:c,CloudPendingOps_Header:d,CloudPendingOps_Continue:$b,CloudPendingOps_Cancel:c,"
            + "LaunchApp_OtherSessionPlaying_Title:e,LaunchApp_ContineLaunch:f,LaunchApp_InstallScript_Failed_Title:g,LaunchApp_InstallScript_Failed_Continue:h,Steam_OculusOnlyGameWarning_Title:i};"
            + "export{a as CloudSyncFailed_AppLaunch_Header,$b as CloudSyncFailed_AppLaunch_Continue};";
        private const string Shared = "var r=`Cancel`;var y={Button_OK:`OK`,Button_Cancel:r};";

        private static readonly SteamTexts Texts = new(new[] { English, Shared }, SteamDialog.Texts);

        [Theory]
        [InlineData("steamui", "german", "chunk~cc33.js")]
        [InlineData("steamui", "english", "chunk~bb22.js")]
        [InlineData("shared", "german", "chunk~aa11.js")]
        [InlineData("shared", "english", null)] // not the next one in the list
        [InlineData("steamui", "klingon", null)]
        [InlineData("steamui", "", null)]
        [InlineData("steamui", "..\\x", null)]
        public void EveryLanguageHasItsOwnFile(string set, string language, string? file) => Assert.Equal(file, SteamTexts.FileOf(List, set, language));

        [Fact]
        public void EveryTextTheQuestionsNeedIsFound() => Assert.All(SteamDialog.Texts, name => Assert.False(string.IsNullOrEmpty(Texts[name]), name));

        [Theory]
        [InlineData("var a=`One\\nTwo \\`x\\` \\u00e9`;var x={T:a}", "One\nTwo `x` é")]
        [InlineData("var a=\"It's\";var x={\"T\":a}", "It's")]
        [InlineData("var x={T:'OK',U:1}", "OK")]
        [InlineData("var a=`Hello ${b}`;var x={T:a}", null)]  // put together while it runs
        [InlineData("var a=`One`;a=`Two`;var x={T:a}", null)] // which of the two isn't known
        [InlineData("var ba=`One`;var x={T:a}", null)]
        [InlineData("var a=`One`;var x={AT:a}", null)]
        [InlineData("var a=`One", null)]
        [InlineData("", null)]
        public void ATextIsReadAsItIsOrNotAtAll(string file, string? text) => Assert.Equal(text, new SteamTexts(new[] { file }, new[] { "T" })["T"]);

        // ── Finding the question ────────────────────────────────────────

        private const int Pane = 16, Button = ReadElement.PushButton, Text = ReadElement.StaticText;

        /// <summary>A page: Steam's own buttons, then a dialog in a group of its own.</summary>
        private static List<ReadElement> Page(string title, string says, params string[] buttons)
        {
            var page = new List<ReadElement> { new(Pane, "", 0, -1), new(Pane, "", 0, 0), new(Button, "Play", 0, 1), new(Button, "Manage", 0, 1), new(Pane, "", 0, 0) };
            int dialog = page.Count - 1;
            page.Add(new(Text, title, 0, dialog));
            foreach (var line in says.Split('|')) page.Add(new(Text, line, 0, dialog));
            page.Add(new(Pane, "", 0, dialog));
            int row = page.Count - 1;
            page.AddRange(buttons.Select(b => new ReadElement(Button, b, 0, row)));
            return page;
        }

        private static FoundDialog? Find(SteamQuestion question, List<ReadElement> page) => SteamDialog.For(question)!.Find(page, Texts);

        [Theory]
        [InlineData(nameof(SteamQuestion.SavesNotSynced), "Unable to Sync", "Play anyway ", "Cancel")]
        [InlineData(nameof(SteamQuestion.SavesNotUploaded), "Cloud Out of Date", "Play anyway ", "Cancel")]
        [InlineData(nameof(SteamQuestion.OtherSession), "Error - Steam", "Continue ", "Cancel")]
        [InlineData(nameof(SteamQuestion.SetupFailed), "Steam - Setup failed", "Continue anyway ", "Cancel")]
        [InlineData(nameof(SteamQuestion.VrHeadset), "Warning", "OK ", "Cancel")]
        public void AQuestionHasSteamsWordsInSteamsOrderAndStartsOnCancel(string question, string title, string goOn, string cancel)
        {
            var page = Page(title, "Something  about Lowfathom.|And what may be lost.", goOn, cancel);
            var found = Find(Enum.Parse<SteamQuestion>(question), page)!;
            Assert.Equal(title, found.Title);
            Assert.Equal("Something about Lowfathom.\nAnd what may be lost.", found.Text);
            Assert.Equal(new[] { goOn.Trim(), cancel }, found.Options.Select(o => o.Label));
            Assert.Equal(1, found.Start);
            Assert.Equal(new[] { goOn, cancel }, found.Options.Select(o => page[o.At].Name));
            Assert.Equal(title, page[found.TitleAt].Name);
        }

        [Fact]
        public void TheOtherWayRoundItStillStartsOnCancel()
        {
            var found = Find(SteamQuestion.SavesNotSynced, Page("Unable to Sync", "Text", "Cancel", "Play anyway"))!;
            Assert.Equal(new[] { "Cancel", "Play anyway" }, found.Options.Select(o => o.Label));
            Assert.Equal(0, found.Start);
        }

        [Fact]
        public void AllOptionsOrNone()
        {
            const SteamQuestion q = SteamQuestion.SavesNotSynced;
            Assert.Null(Find(q, Page("Unable to Sync", "Text", "Play anyway")));
            Assert.Null(Find(q, Page("Unable to Sync", "Text", "Play anyway", "Cancel", "Troubleshoot")));
            Assert.Null(Find(q, Page("Unable to Sync", "Text", "Retry Sync", "Cancel"))); // the same dialog, not at a start
            Assert.Null(Find(q, Page("Cloud Out of Date", "Text", "Play anyway", "Cancel"))); // another question, same buttons
            Assert.Null(Find(q, Page("Incapaz de sincronizar", "Text", "Play anyway", "Cancel")));
            Assert.Null(Find(q, new List<ReadElement>()));
        }

        [Fact]
        public void AButtonThatCantBePressedMakesItUnreadable()
        {
            foreach (int state in new[] { 0x1, 0x8000 })
            {
                var page = Page("Unable to Sync", "Text", "Play anyway", "Cancel");
                page[^2] = page[^2] with { State = state };
                Assert.Null(Find(SteamQuestion.SavesNotSynced, page));
            }
        }

        [Fact]
        public void TwoPlacesLikeItAreOneTooMany()
        {
            var page = Page("Unable to Sync", "Text", "Play anyway", "Cancel");
            int shift = page.Count;
            page.AddRange(Page("Unable to Sync", "Text", "Play anyway", "Cancel").Select(e => e with { Parent = e.Parent < 0 ? 0 : e.Parent + shift }));
            Assert.Null(Find(SteamQuestion.SavesNotSynced, page));
        }

        [Fact]
        public void ATitleWithOtherButtonsInBetweenIsntTheQuestions()
        {
            var page = Page("Unable to Sync", "Text", "Play anyway", "Cancel");
            page.Insert(7, new(Button, "Help", 0, 4));
            for (int i = 8; i < page.Count; i++) if (page[i].Parent >= 7) page[i] = page[i] with { Parent = page[i].Parent + 1 };
            Assert.Null(Find(SteamQuestion.SavesNotSynced, page));
        }

        [Fact]
        public void WithoutSteamsTextsNothingIsFound() =>
            Assert.Null(SteamDialog.For(SteamQuestion.SavesNotSynced)!.Find(Page("Unable to Sync", "Text", "Play anyway", "Cancel"), new SteamTexts(new[] { Shared }, SteamDialog.Texts)));

        /// <summary>Licenses, keys and safety stay in Steam's window by rule; two saves or layouts take two presses there; the rest isn't known.</summary>
        [Fact]
        public void OnlyTheseFiveAreEverAnsweredHere() => Assert.Equal(
            new[] { SteamQuestion.SavesNotSynced, SteamQuestion.SavesNotUploaded, SteamQuestion.OtherSession, SteamQuestion.SetupFailed, SteamQuestion.VrHeadset },
            Enum.GetValues<SteamQuestion>().Where(q => SteamDialog.For(q) != null));

        // ── The press ───────────────────────────────────────────────────

        private static readonly DateTime Start = new(2026, 12, 30, 20, 0, 0, DateTimeKind.Utc);
        private readonly SteamAnswer _answer = new();
        private static readonly FoundDialog Asked = new("Unable to Sync", 5, "Text", new[] { ("Play anyway", 8), ("Cancel", 9) }, 1);

        private SteamAnswerStep Look(double at, int question = 1, bool readable = true) => _answer.Look(question, readable, Start.AddSeconds(at), out _);
        private bool Pick(int option, double at, int question = 1) => _answer.Pick(question, option, Start.AddSeconds(at));

        [Fact]
        public void AQuestionIsReadOnceAndThenHasItsOptions()
        {
            Assert.Equal(SteamAnswerStep.Reading, _answer.Look(1, true, Start, out bool read));
            Assert.True(read);
            Assert.Equal(SteamAnswerStep.Reading, _answer.Look(1, true, Start.AddSeconds(1), out read));
            Assert.False(read);
            Assert.False(Pick(0, 1)); // nothing to pick yet
            Assert.True(_answer.Read(1, Asked));
            Assert.Equal(SteamAnswerStep.Options, Look(600)); // it waits as long as the player does
            Assert.Equal(-1, _answer.Picked);
        }

        [Fact]
        public void OneThatCantBeReadIsAnsweredInSteamAndNeverChangesUnderTheThumb()
        {
            Assert.Equal(SteamAnswerStep.InSteam, Look(0, readable: false));
            Assert.Equal(SteamAnswerStep.Reading, Look(1, question: 2));
            Assert.False(_answer.Read(2, null));
            Assert.Equal(SteamAnswerStep.InSteam, Look(1.4, question: 2));
            Assert.Equal(SteamAnswerStep.Reading, Look(2, question: 3));
            Assert.Equal(SteamAnswerStep.InSteam, Look(6.1, question: 3));
            Assert.False(_answer.Read(3, Asked)); // too late: the card is up
            Assert.Equal(SteamAnswerStep.InSteam, Look(7, question: 3));
            Assert.False(Pick(0, 7, question: 3));
        }

        [Fact]
        public void APressIsPassedOnOnceWhateverHappensToIt()
        {
            Look(0);
            _answer.Read(1, Asked);
            Assert.False(Pick(-1, 3)); // nothing picked
            Assert.False(Pick(2, 3));
            Assert.True(Pick(0, 3));
            Assert.False(Pick(0, 3.1));
            Assert.False(Pick(1, 3.2));
            Assert.Equal(0, _answer.Picked);
            Assert.Equal(SteamAnswerStep.OnItsWay, Look(7.9));
            Assert.Equal(SteamAnswerStep.NotArrived, Look(8));
            Assert.False(Pick(0, 9));
            Assert.Equal(SteamAnswerStep.NotArrived, Look(60));
            Assert.False(_answer.Cancelled);
        }

        [Fact]
        public void TheCardGoesOnceSteamHasTheAnswerAlsoLate()
        {
            Look(0);
            _answer.Read(1, Asked);
            _answer.Gone(1); // nothing was pressed: Steam's log says what became of it
            Assert.Equal(SteamAnswerStep.Options, Look(2));
            Pick(0, 3);
            Look(9);
            _answer.Gone(1);
            Assert.Equal(SteamAnswerStep.Arrived, Look(9.5));
            Assert.False(_answer.Cancelled);
        }

        [Fact]
        public void CancelThatArrivedEndsTheStart()
        {
            Look(0);
            _answer.Read(1, Asked);
            Pick(1, 3);
            Assert.False(_answer.Cancelled); // not before Steam has it
            _answer.Gone(1);
            Assert.True(_answer.Cancelled);
        }

        [Fact]
        public void TheNextQuestionStartsAfresh()
        {
            Look(0);
            _answer.Read(1, Asked);
            Pick(1, 3);
            Assert.Equal(SteamAnswerStep.Reading, Look(4, question: 2));
            _answer.Gone(1); // of the question before
            Assert.False(_answer.Read(1, Asked));
            Assert.Equal(SteamAnswerStep.Reading, Look(4.5, question: 2));
            Assert.False(_answer.Cancelled);
            Assert.Null(_answer.Dialog);
            Assert.False(Pick(0, 5));
        }

        [Fact]
        public void TheLogCountsTheQuestionsOfAStart()
        {
            string text = "";
            var log = new SteamLaunchLog("7", () => { var now = text; text = ""; return now; });
            void Says(string what, string app = "7") { text = $"[2026-12-24 00:47:39] GameAction [AppID {app}, ActionID 1] : LaunchApp {what}\r\n"; log.Look(Start, true); }
            Assert.Equal(0, log.Turn);
            Says("waiting for user response to SynchronizingCloud \"syncfailed\"");
            Assert.Equal(1, log.Turn);
            log.Look(Start.AddSeconds(9), true);
            Assert.Equal(1, log.Turn);
            Says("continues with user response \"IgnoreCloud\"");
            Says("waiting for user response to SynchronizingCloud \"syncfailed\"", app: "8");
            Assert.Equal(1, log.Turn);
            Says("waiting for user response to SynchronizingCloud \"syncfailed\"");
            Assert.Equal(2, log.Turn);
        }
    }
}
