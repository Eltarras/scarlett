using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The game page with streaming routes: local play keeps the main button, and streaming is always one step away.</summary>
    public sealed class GamePageStreamsTests
    {
        private sealed class Harness
        {
            public readonly List<LibraryEntry> Entries = new();
            public readonly HashSet<StoreItem> Downloading = new();
            public readonly List<string> Pressed = new();
            public readonly ContributionRegistry Registry = new();
            public readonly ContributionPoint<GamePageAction<string>, GamePageState> Point = new(GamePageViewModel.PointId);
            public readonly GamePageViewModel Model;

            public Harness()
            {
                GamePageViewModel.AddBuiltInButtons(Registry, Point, Button(GamePageViewModel.ChooseStore), Button(GamePageViewModel.Options),
                    Button(GamePageViewModel.PauseDownload), Button(GamePageViewModel.CancelDownload));
                GamePageViewModel.AddStreamButtons(Registry, Point, Button(GamePageViewModel.StreamNow), Button(GamePageViewModel.PlayOn));
                Model = new GamePageViewModel(() => Entries, _ => false, item => Downloading.Contains(item), () => false,
                    () => Pressed.Add(GamePageViewModel.Primary), GamePageViewModel.Buttons(Registry, Point), GamePageLayoutTests.DefaultGamePage());
            }

            private GamePageAction<string> Button(string id) => new(id, () => Pressed.Add(id));
        }

        private static StreamRoute Route(PlayRoute kind, string target, bool detected) =>
            new(kind, target, target, detected ? RouteReach.Detected : RouteReach.Attemptable);

        private static LibraryEntry Installed(string name)
        {
            var entry = new LibraryEntry { Key = name.ToLowerInvariant(), Name = name, MatchName = name };
            entry.Games.Add(new Game { Key = "steam:" + name, Source = GameSource.Steam, Name = name });
            return entry;
        }

        [Fact]
        public void WithoutRoutesThePageIsAsBefore()
        {
            var h = new Harness();
            h.Model.Open(Installed("Hades"), null, null);

            Assert.Equal(new[] { GamePageViewModel.Primary, GamePageViewModel.ChooseStore, GamePageViewModel.Options }, h.Model.Actions);
            Assert.Null(h.Model.Streams);
        }

        [Fact]
        public void ADetectedRouteAddsOnePressStreamAfterPlayWhichStaysFirst()
        {
            var h = new Harness();
            h.Model.Open(Installed("Hades"), null, null);
            h.Model.ShowStreams(new[] { Route(PlayRoute.PcHost, "desk", true) }, null);

            Assert.Equal(GamePageButton.Play, h.Model.MainButton);
            Assert.Equal(new[] { GamePageViewModel.Primary, GamePageViewModel.StreamNow, GamePageViewModel.ChooseStore, GamePageViewModel.PlayOn,
                GamePageViewModel.Options }, h.Model.Actions);
            Assert.Equal(0, h.Model.Column); // the cursor starts on Play

            h.Model.Run(GamePageViewModel.Activate);
            Assert.Equal(new[] { GamePageViewModel.Primary }, h.Pressed);
            h.Model.Run(GamePageViewModel.Next);
            h.Model.Run(GamePageViewModel.Activate);
            Assert.Equal(GamePageViewModel.StreamNow, h.Pressed.Last());
        }

        [Fact]
        public void RoutesOnlyWorthTryingShowPlayOnButNoOnePressStream()
        {
            var h = new Harness();
            h.Model.Open(Installed("Hades"), null, null);
            h.Model.ShowStreams(new[] { Route(PlayRoute.PlayStation, "PS5", false) }, null);

            Assert.DoesNotContain(GamePageViewModel.StreamNow, h.Model.Actions);
            Assert.Contains(GamePageViewModel.PlayOn, h.Model.Actions);
            Assert.Null(h.Model.Streams!.Quick);
        }

        [Fact]
        public void WithNothingForThisDeviceTheMainButtonStreams()
        {
            var h = new Harness();
            h.Model.Open(null, new StoreGame { Key = "returnal", Title = "Returnal" }, null);
            Assert.Equal(GamePageButton.NotAvailable, h.Model.MainButton);

            h.Model.ShowStreams(new[] { Route(PlayRoute.PlayStation, "PS5", true) }, null);

            Assert.Equal(GamePageButton.Stream, h.Model.MainButton);
            Assert.Equal(new[] { GamePageViewModel.Primary, GamePageViewModel.PlayOn, GamePageViewModel.Options }, h.Model.Actions);
        }

        [Fact]
        public void TheRouteUsedLastIsTheOnePress()
        {
            var h = new Harness();
            h.Model.Open(Installed("Forza"), null, null);
            h.Model.ShowStreams(new[] { Route(PlayRoute.XboxConsole, "x", true), Route(PlayRoute.XboxCloud, "cloud", true) }, "XboxCloud:cloud");

            Assert.Equal("cloud", h.Model.Streams!.Quick!.TargetId);
            Assert.Equal(new[] { "x", "cloud" }, h.Model.Streams.Routes.Select(r => r.TargetId));
        }

        [Fact]
        public void StreamingButtonsStepAsideWhileTheCopyDownloads()
        {
            var h = new Harness();
            var item = new StoreItem { Id = "9X", Title = "Halo", Source = GameSource.Xbox };
            var entry = new LibraryEntry { Key = "halo", Name = "Halo", MatchName = "Halo" };
            entry.Owned.Add(item);
            h.Downloading.Add(item);
            h.Model.Open(entry, null, null);
            h.Model.ShowStreams(new[] { Route(PlayRoute.XboxCloud, "cloud", true) }, null);

            Assert.DoesNotContain(GamePageViewModel.StreamNow, h.Model.Actions);
            Assert.DoesNotContain(GamePageViewModel.PlayOn, h.Model.Actions);
        }

        [Fact]
        public void RoutesGoWithTheTitleWhenAnotherOpens()
        {
            var h = new Harness();
            h.Model.Open(Installed("Hades"), null, null);
            h.Model.ShowStreams(new[] { Route(PlayRoute.PcHost, "desk", true) }, null);
            h.Model.BeginStream(new Game { Key = "stream:x", Name = "Hades" });

            h.Model.Open(Installed("Celeste"), null, null);

            Assert.Null(h.Model.Streams);
            Assert.Null(h.Model.StreamGame);
            Assert.DoesNotContain(GamePageViewModel.StreamNow, h.Model.Actions);
        }

        [Fact]
        public void TheActionsFeedTellsWhenTheButtonsChange()
        {
            var h = new Harness();
            h.Model.Open(Installed("Hades"), null, null);
            var told = new List<string>();
            h.Model.FeedChanged += id => told.Add(id);

            h.Model.ShowStreams(new[] { Route(PlayRoute.PcHost, "desk", true) }, null);
            Assert.Contains(GamePageViewModel.ActionsFeed, told);

            told.Clear();
            h.Model.ShowStreams(new[] { Route(PlayRoute.PcHost, "desk", true) }, null);
            Assert.Empty(told);
        }

        [Fact]
        public void TheStreamingButtonsAreActions()
        {
            var h = new Harness();
            h.Model.Open(Installed("Hades"), null, null);
            h.Model.ShowStreams(new[] { Route(PlayRoute.PcHost, "desk", true) }, null);

            Assert.True(h.Model.Run(GamePageViewModel.PlayOn));
            Assert.Equal(GamePageViewModel.PlayOn, h.Pressed.Last());
        }
    }
}
