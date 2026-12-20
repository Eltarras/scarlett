using Scarlett.Services.Streaming;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class StreamRouteRulesTests
    {
        private static StreamRoute Route(PlayRoute kind, string target, bool detected, string? name = null) =>
            new(kind, target, name ?? target, detected ? RouteReach.Detected : RouteReach.Attemptable);

        [Fact]
        public void DetectedRoutesComeFirstThenOwnHardwareBeforeTheCloud()
        {
            var routes = new[]
            {
                Route(PlayRoute.XboxCloud, "cloud", true),
                Route(PlayRoute.PlayStation, "PS5", false),
                Route(PlayRoute.XboxConsole, "series-x", true),
                Route(PlayRoute.PcHost, "desk", false),
                Route(PlayRoute.PcHost, "den", true),
            };

            Assert.Equal(new[] { "den", "series-x", "cloud", "desk", "PS5" }, StreamRouteRules.Order(routes).Select(r => r.TargetId));
        }

        [Fact]
        public void TheSameTargetTwiceKeepsTheDetectedOne()
        {
            var merged = StreamRouteRules.Merge(new[] { Route(PlayRoute.XboxConsole, "x", false), Route(PlayRoute.XboxConsole, "x", true) });

            Assert.Equal(RouteReach.Detected, Assert.Single(merged).Reach);
        }

        [Fact]
        public void LocalIsNeverAStreamingRoute()
        {
            Assert.Empty(StreamRouteRules.Merge(new[] { Route(PlayRoute.Local, "here", true) }));
            Assert.False(StreamRouteRules.ShowsPlayOn(new[] { Route(PlayRoute.Local, "here", true) }));
        }

        [Fact]
        public void OnePressPicksTheRouteUsedLastWhenItIsDetected()
        {
            var routes = new[] { Route(PlayRoute.PcHost, "desk", true), Route(PlayRoute.XboxCloud, "cloud", true) };

            Assert.Equal("desk", StreamRouteRules.Quick(routes, null)!.TargetId);
            Assert.Equal("cloud", StreamRouteRules.Quick(routes, "XboxCloud:cloud")!.TargetId);
        }

        [Fact]
        public void TheRouteUsedLastIsntPickedWhenItIsOnlyWorthTrying()
        {
            var routes = new[] { Route(PlayRoute.PcHost, "desk", false), Route(PlayRoute.XboxCloud, "cloud", true) };

            Assert.Equal("cloud", StreamRouteRules.Quick(routes, "PcHost:desk")!.TargetId);
        }

        [Fact]
        public void NothingStreamsWithOnePressUntilARouteIsDetected()
        {
            var routes = new[] { Route(PlayRoute.PcHost, "desk", false), Route(PlayRoute.PlayStation, "PS5", false) };

            Assert.Null(StreamRouteRules.Quick(routes, null));
            Assert.False(StreamRouteRules.ShowsStreamButton(localOption: true, routes));
            Assert.False(StreamRouteRules.MainStreams(localOption: false, routes));
            Assert.True(StreamRouteRules.ShowsPlayOn(routes));
        }

        [Fact]
        public void LocalPlayKeepsTheMainButton()
        {
            var routes = new[] { Route(PlayRoute.XboxCloud, "cloud", true) };

            Assert.False(StreamRouteRules.MainStreams(localOption: true, routes));
            Assert.True(StreamRouteRules.ShowsStreamButton(localOption: true, routes));
        }

        [Fact]
        public void WithNothingLocalTheMainButtonStreams()
        {
            var routes = new[] { Route(PlayRoute.PlayStation, "PS5", true) };

            Assert.True(StreamRouteRules.MainStreams(localOption: false, routes));
            Assert.False(StreamRouteRules.ShowsStreamButton(localOption: false, routes));
        }

        [Fact]
        public void PlayOnIsAbsentWithoutRoutes() => Assert.False(StreamRouteRules.ShowsPlayOn(Array.Empty<StreamRoute>()));

        [Theory]
        [InlineData("Hades II", "HADES II™", true)]
        [InlineData("Forza Horizon 5", "Forza Horizon 4", false)]
        [InlineData("", "", false)]
        public void NamesMatchAcrossStores(string a, string b, bool same) => Assert.Equal(same, StreamNames.Same(a, b));
    }
}

namespace Scarlett.Tests
{
    public sealed class StreamLinksTests
    {
        [Theory]
        [InlineData("scarlett://play/steam:1030300", "steam:1030300")]
        [InlineData("scarlett://play/steam%3A1030300", "steam:1030300")]
        [InlineData("scarlett://PLAY/xbox:Microsoft.Forza_8wekyb3d8bbwe", "xbox:Microsoft.Forza_8wekyb3d8bbwe")]
        [InlineData("scarlett://", null)]
        [InlineData("scarlett://play/", null)]
        [InlineData("scarlett://home/steam:1", null)]
        [InlineData("https://play/steam:1", null)]
        [InlineData("scarlett://play/steam:1%22%20--evil", null)]
        public void APlayLinkNamesALibraryKey(string link, string? key) => Assert.Equal(key, StreamLinks.PlayKey(new System.Uri(link)));

        [Fact]
        public void APlayLinkReadsBackItsKey() =>
            Assert.Equal("epic:Fortnite Battle", StreamLinks.PlayKey(new System.Uri(StreamLinks.PlayLink("epic:Fortnite Battle"))));
    }
}
