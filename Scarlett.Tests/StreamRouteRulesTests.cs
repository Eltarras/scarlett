using Scarlett.Services.Streaming;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class StreamRouteRulesTests
    {
        private static StreamRoute Route(PlayRoute kind, string target, bool detected) =>
            new(kind, target, target, detected ? RouteReach.Detected : RouteReach.Attemptable);

        [Fact]
        public void DetectedRoutesComeFirstThenTheOwnConsoleBeforeTheCloud()
        {
            var routes = new[]
            {
                Route(PlayRoute.XboxCloud, "cloud", true),
                Route(PlayRoute.XboxConsole, "attic", false),
                Route(PlayRoute.XboxConsole, "office", true),
                Route(PlayRoute.XboxConsole, "den", true),
            };

            Assert.Equal(new[] { "den", "office", "cloud", "attic" }, StreamRouteRules.Order(routes).Select(r => r.TargetId));
        }

        [Fact]
        public void TheSameTargetTwiceKeepsTheDetectedOne()
        {
            var routes = StreamRouteRules.Order(new[] { Route(PlayRoute.XboxConsole, "x", false), Route(PlayRoute.XboxConsole, "x", true) });

            Assert.Equal(RouteReach.Detected, Assert.Single(routes).Reach);
        }

        [Fact]
        public void OnePressPicksTheRouteUsedLastWhenItIsDetected()
        {
            var routes = new[] { Route(PlayRoute.XboxConsole, "den", true), Route(PlayRoute.XboxCloud, "cloud", true) };

            Assert.Equal("den", StreamRouteRules.Quick(routes, null)!.TargetId);
            Assert.Equal("cloud", StreamRouteRules.Quick(routes, "XboxCloud:cloud")!.TargetId);
            Assert.Equal("den", StreamRouteRules.Quick(routes, "XboxConsole:sold")!.TargetId);
        }

        [Fact]
        public void TheRouteUsedLastIsntPickedWhenItIsOnlyWorthTrying()
        {
            var routes = new[] { Route(PlayRoute.XboxConsole, "den", false), Route(PlayRoute.XboxCloud, "cloud", true) };

            Assert.Equal("cloud", StreamRouteRules.Quick(routes, "XboxConsole:den")!.TargetId);
        }

        [Fact]
        public void NothingStreamsWithOnePressUntilARouteIsDetected()
        {
            Assert.Null(StreamRouteRules.Quick(new[] { Route(PlayRoute.XboxConsole, "den", false), Route(PlayRoute.XboxCloud, "cloud", false) }, "XboxCloud:cloud"));
            Assert.Null(StreamRouteRules.Quick(Array.Empty<StreamRoute>(), null));
        }

        [Theory]
        [InlineData("Hades II", "HADES II™", true)]
        [InlineData("Forza Horizon 5", "Forza Horizon 4", false)]
        [InlineData("", "", false)]
        public void NamesMatchAcrossStores(string a, string b, bool same) => Assert.Equal(same, StreamNames.Same(a, b));
    }
}
