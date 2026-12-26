using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using Scarlett.Surfaces;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The game page with streaming routes: playing here keeps the main button, and streaming is one step away.</summary>
    public sealed class GamePageStreamsTests
    {
        private sealed class Harness
        {
            public readonly List<LibraryEntry> Entries = new();
            public readonly HashSet<StoreItem> Downloading = new();
            public readonly HashSet<string> Updates = new();
            public readonly List<string> Pressed = new();
            public readonly ContributionRegistry Registry = new();
            public readonly ContributionPoint<GamePageAction<string>, GamePageState> Point = new(GamePageViewModel.PointId);
            public readonly GamePageViewModel Model;

            /// <param name="streaming">Whether the feature is on: the page registers its buttons only then.</param>
            public Harness(bool streaming = true)
            {
                GamePageViewModel.AddBuiltInButtons(Registry, Point, Button(GamePageViewModel.ChooseStore), Button(GamePageViewModel.Options),
                    Button(GamePageViewModel.PauseDownload), Button(GamePageViewModel.CancelDownload), Button(GamePageViewModel.Update));
                if (streaming) GamePageViewModel.AddStreamButtons(Registry, Point, Button(GamePageViewModel.StreamNow), Button(GamePageViewModel.PlayOn));
                Model = new GamePageViewModel(() => Entries, _ => false, item => Downloading.Contains(item), () => false,
                    () => Pressed.Add(GamePageViewModel.Primary), GamePageViewModel.Buttons(Registry, Point), GamePageLayoutTests.DefaultGamePage(),
                    game => Updates.Contains(game.Key) ? GamePageUpdate.Offered : GamePageUpdate.None);
            }

            private GamePageAction<string> Button(string id) => new(id, () => Pressed.Add(id));
        }

        private static StreamRoute Console(bool detected, string id = "F400") =>
            new(PlayRoute.XboxConsole, id, id, detected ? RouteReach.Detected : RouteReach.Attemptable);

        private static StreamRoute Cloud(bool detected) =>
            new(PlayRoute.XboxCloud, "cloud", "Xbox Cloud Gaming", detected ? RouteReach.Detected : RouteReach.Attemptable, "9NKX70BBCDRN");

        private static LibraryEntry Installed(string name)
        {
            var entry = new LibraryEntry { Key = name.ToLowerInvariant(), Name = name, MatchName = name };
            entry.Games.Add(new Game { Key = "steam:" + name, Source = GameSource.Steam, Name = name });
            return entry;
        }

        [Fact]
        public void WithoutRoutesThePageIsAsBefore()
        {
            var on = new Harness();
            var off = new Harness(streaming: false);
            foreach (var h in new[] { on, off })
            {
                h.Model.Open(Installed("Hades"), null, null);
                Assert.Equal(new[] { GamePageViewModel.Primary, GamePageViewModel.ChooseStore, GamePageViewModel.Options }, h.Model.Actions);
                Assert.Null(h.Model.Streams);
                Assert.False(h.Model.Run(GamePageViewModel.StreamNow));
                Assert.False(h.Model.Run(GamePageViewModel.PlayOn));
            }
        }

        [Fact]
        public void ADetectedRouteAddsStreamAfterPlayWhichStaysTheMainButton()
        {
            var h = new Harness();
            h.Model.Open(Installed("Hades"), null, null);
            h.Model.ShowStreams(new[] { Console(true) }, null);

            Assert.Equal(GamePageButton.Play, h.Model.MainButton);
            Assert.Equal(new[] { GamePageViewModel.Primary, GamePageViewModel.StreamNow, GamePageViewModel.ChooseStore, GamePageViewModel.PlayOn,
                GamePageViewModel.Options }, h.Model.Actions);
            Assert.Equal(0, h.Model.Column); // the cursor starts on Play

            h.Model.Run(GamePageViewModel.Activate);
            Assert.Equal(new[] { GamePageViewModel.Primary }, h.Pressed);
            h.Model.Run(GamePageViewModel.Next);
            h.Model.Run(GamePageViewModel.Activate);
            Assert.Equal(GamePageViewModel.StreamNow, h.Pressed.Last());
            Assert.True(h.Model.Run(GamePageViewModel.PlayOn));
            Assert.Equal(GamePageViewModel.PlayOn, h.Pressed.Last());
        }

        [Fact]
        public void StreamHasAPlaceOfItsOwnBesideUpdate()
        {
            var h = new Harness();
            h.Updates.Add("steam:Hades");
            h.Model.Open(Installed("Hades"), null, null);
            h.Model.ShowStreams(new[] { Console(true) }, null);

            Assert.Equal(new[] { GamePageViewModel.Primary, GamePageViewModel.Update, GamePageViewModel.StreamNow, GamePageViewModel.ChooseStore,
                GamePageViewModel.PlayOn, GamePageViewModel.Options }, h.Model.Actions);
            Assert.Equal(new[] { 60, 150 }, h.Registry.All(h.Point).Where(c => c.Id is GamePageViewModel.StreamNow or GamePageViewModel.PlayOn).Select(c => c.Order));
        }

        [Fact]
        public void TheCursorStaysOnItsButtonAsTheRoutesComeInAndGo()
        {
            var h = new Harness();
            h.Model.Open(Installed("Hades"), null, null);
            h.Model.Run(GamePageViewModel.Next);
            h.Model.Run(GamePageViewModel.Next);
            Assert.Equal(GamePageViewModel.Options, h.Model.FocusId);

            h.Model.ShowStreams(new[] { Console(true) }, null);
            Assert.Equal(GamePageViewModel.Options, h.Model.FocusId);
            Assert.Equal(4, h.Model.Column);

            h.Model.ShowStreams([], null);
            Assert.Equal(GamePageViewModel.Options, h.Model.FocusId);
            Assert.Equal(2, h.Model.Column);
        }

        [Fact]
        public void RoutesOnlyWorthTryingShowPlayOnButNoStream()
        {
            var h = new Harness();
            h.Model.Open(Installed("Hades"), null, null);
            h.Model.ShowStreams(new[] { Console(false) }, null);

            Assert.DoesNotContain(GamePageViewModel.StreamNow, h.Model.Actions);
            Assert.Contains(GamePageViewModel.PlayOn, h.Model.Actions);
            Assert.Null(h.Model.Streams!.Quick);
        }

        [Fact]
        public void TheMainButtonStreamsOnlyWithNoCopyForThisDevice()
        {
            var h = new Harness();
            var product = new StoreGame { Key = "forza", Title = "Forza" };
            h.Model.Open(null, product, null);
            Assert.Equal(GamePageButton.NotAvailable, h.Model.MainButton);

            h.Model.ShowStreams(new[] { Console(false) }, null);
            Assert.Equal(GamePageButton.NotAvailable, h.Model.MainButton); // nothing confirmed

            h.Model.ShowStreams(new[] { Console(true) }, null);
            Assert.Equal(GamePageButton.Stream, h.Model.MainButton);
            Assert.Equal(new[] { GamePageViewModel.Primary, GamePageViewModel.PlayOn, GamePageViewModel.Options }, h.Model.Actions);

            // For sale is a copy for this device too.
            product.Offers.Add(new StoreOffer { Source = GameSource.Steam, Price = 10 });
            h.Model.Rebuild(null);
            Assert.Equal(GamePageButton.Buy, h.Model.MainButton);
            Assert.Contains(GamePageViewModel.StreamNow, h.Model.Actions);
        }

        [Fact]
        public void TheRouteUsedLastIsTheOnePress()
        {
            var h = new Harness();
            h.Model.Open(Installed("Forza"), null, null);
            h.Model.ShowStreams(new[] { Cloud(true), Console(true) }, "XboxCloud:cloud");

            Assert.Equal("cloud", h.Model.Streams!.Quick!.TargetId);
            Assert.Equal(new[] { "F400", "cloud" }, h.Model.Streams.Routes.Select(r => r.TargetId));
        }

        [Fact]
        public void TheStreamingButtonsStepAsideWhileTheCopyDownloads()
        {
            var h = new Harness();
            var item = new StoreItem { Id = "9X", Title = "Halo", Source = GameSource.Xbox };
            var entry = new LibraryEntry { Key = "halo", Name = "Halo", MatchName = "Halo" };
            entry.Owned.Add(item);
            h.Downloading.Add(item);
            h.Model.Open(entry, null, null);
            h.Model.ShowStreams(new[] { Cloud(true) }, null);

            Assert.Equal(new[] { GamePageViewModel.PauseDownload, GamePageViewModel.CancelDownload }, h.Model.Actions);
        }

        [Fact]
        public void TheRoutesGoWithTheirTitle()
        {
            var h = new Harness();
            h.Model.Open(Installed("Hades"), null, null);
            h.Model.ShowStreams(new[] { Console(true) }, null);

            h.Model.Open(Installed("Celeste"), null, null);
            Assert.Null(h.Model.Streams);
            Assert.DoesNotContain(GamePageViewModel.StreamNow, h.Model.Actions);

            h.Model.ShowStreams(new[] { Console(true) }, null);
            h.Model.Close();
            Assert.Null(h.Model.Streams);
        }

        [Fact]
        public void TheFeedsTellOnlyWhenTheRoutesChange()
        {
            var h = new Harness();
            h.Model.Open(Installed("Hades"), null, null);
            var told = new List<string>();
            h.Model.FeedChanged += id => told.Add(id);

            h.Model.ShowStreams(new[] { Console(true) }, null);
            Assert.Contains(GamePageViewModel.ActionsFeed, told);

            told.Clear();
            h.Model.ShowStreams(new[] { Console(true) }, null);
            Assert.Empty(told);
        }
    }
}
