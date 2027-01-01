using Scarlett.Services.Streaming;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>GeForce NOW's tile (<see cref="GeForceNow"/>): finding NVIDIA's app, when the tile shows and what it opens.</summary>
    public sealed class GeForceNowTests
    {
        private const string LocalAppData = @"C:\Users\Ana\AppData\Local";
        private const string App = @"C:\Users\Ana\AppData\Local\NVIDIA Corporation\GeForceNOW\CEF\GeForceNOW.exe";

        private static string? Find(string? linked, params string[] programs) =>
            GeForceNow.Find(linked, LocalAppData, path => programs.Contains(path, StringComparer.OrdinalIgnoreCase));

        private static string Source(params string[] path) =>
            File.ReadAllText(Path.Combine([LayoutCatalogTests.RepoRoot(), "Scarlett", .. path])).ReplaceLineEndings("\n");

        // ── Finding the app ─────────────────────────────────────────────

        [Fact]
        public void TheAppIsFoundByItsLinksOrWhereItsInstallerPutsIt()
        {
            Assert.Equal(App, Find(null, App));
            Assert.Equal(@"D:\NVIDIA\CEF\GeForceNOW.exe", Find(@"D:\NVIDIA\CEF\GeForceNOW.exe", App, @"D:\NVIDIA\CEF\GeForceNOW.exe"));
            Assert.Equal(App, Find(@"D:\Gone\GeForceNOW.exe", App));
            Assert.Null(Find(null));
            Assert.Null(Find(@"D:\Gone\GeForceNOW.exe"));
            Assert.Null(GeForceNow.Find(null, "", _ => true)); // Windows gave no folder
        }

        [Fact]
        public void ItsTwoProgramsAreTheOnesInItsFolder() =>
            Assert.Equal(new[] { App, App.Replace("GeForceNOW.exe", "GeForceNOWStreamer.exe") }, GeForceNow.Programs(App));

        // ── The switch and the pick ─────────────────────────────────────

        [Theory]
        [InlineData(null, false, false)] // nothing new for who doesn't use it
        [InlineData(null, true, true)]
        [InlineData(true, false, true)]
        [InlineData(false, true, false)]
        public void TheTileShowsByItselfOnlyWithTheApp(bool? chosen, bool installed, bool shows) =>
            Assert.Equal(shows, GeForceNow.Shows(chosen, installed));

        [Theory]
        [InlineData(null, true, false)]
        [InlineData(null, false, true)]
        [InlineData("web", true, true)]
        [InlineData("app", true, false)]
        [InlineData("app", false, true)] // uninstalled since
        [InlineData("something else", true, false)]
        public void TheAppOpensIfThereIsOneUnlessTheWebsiteWasPicked(string? picked, bool installed, bool website) =>
            Assert.Equal(website, GeForceNow.UsesWebsite(picked, installed));

        [Fact]
        public void OnlyTheSwitchAndThePickAreSaved()
        {
            var saved = JsonSerializer.SerializeToElement(new StreamingSettings { GeForceNow = true, GeForceNowIn = GeForceNow.WebTargetId });
            Assert.Equal(new[] { "GeForceNow", "GeForceNowIn" }, saved.EnumerateObject().Select(p => p.Name).Where(n => n.Contains("GeForce")));
            var before = JsonSerializer.Deserialize<StreamingSettings>("{\"XboxCloud\":false}")!;
            Assert.Null(before.GeForceNow);
            Assert.Null(before.GeForceNowIn);
        }

        // ── What it opens ───────────────────────────────────────────────

        [Fact]
        public void TheAppAndTheWebsiteAreTwoStreamsOfOneTitle()
        {
            var app = GeForceNow.Route(website: false);
            var web = GeForceNow.Route(website: true);
            Assert.Equal(("GeForceNow:app", "GeForceNow:web"), (app.Id, web.Id)); // the other one open is closed, not taken for it
            Assert.Equal(new[] { "GeForce NOW", "GeForce NOW" }, new[] { app.TargetName, web.TargetName });
            Assert.Equal(GeForceNow.Title.Name, app.TargetName); // named once, not "GeForce NOW on GeForce NOW"
            Assert.Equal("cloud:geforcenow", GeForceNow.Title.Key);
            Assert.False(app.Detected || web.Detected);
        }

        [Fact]
        public void OnlyNvidiasOwnPagesAreOpenedAndNothingIsToldThem()
        {
            Assert.Equal("https://play.geforcenow.com/", GeForceNow.Website);
            var page = new Uri(GeForceNow.DownloadPage);
            Assert.Equal(("https", "www.nvidia.com", ""), (page.Scheme, page.Host, page.Query));
        }

        [Fact]
        public void TheWebsiteHasAWindowAndAProfileOfItsOwn()
        {
            const string profile = @"C:\cache\geforcenow-player", xbox = @"C:\cache\xbox-player";
            string line = "msedge.exe " + XboxWebPlayer.EdgeArguments(GeForceNow.Website, profile);
            Assert.Contains("--app=\"https://play.geforcenow.com/\" --start-fullscreen", line);
            Assert.True(XboxWebPlayer.UsesProfile(line, profile));
            Assert.False(XboxWebPlayer.UsesProfile(line, xbox));
            Assert.Contains("XboxPlayerWindow.Open(GeForceNow.Website, ProfileDir)", Source("Services", "Streaming", "GeForceNowPlayer.cs"));
        }

        [Fact]
        public void TheAppIsStartedWithNothingSaidToItAndNvidiaIsAskedForNothing()
        {
            string player = Source("Services", "Streaming", "GeForceNowPlayer.cs");
            Assert.Contains("new ProcessStartInfo(program) {", player);
            Assert.DoesNotContain("Arguments", player);
            string rules = Source("Services", "Streaming", "Core", "GeForceNow.cs");
            foreach (var code in new[] { player, rules })
                Assert.DoesNotContain("HttpClient", code);
            foreach (var file in Directory.EnumerateFiles(Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett"), "*.cs", SearchOption.AllDirectories))
            {
                string code = File.ReadAllText(file);
                // The list behind NVIDIA's games page, its old public file, and the app's undocumented way to one game.
                Assert.DoesNotContain("gfngames", code, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("nvidiagrid", code, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("url-route", code, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public void WhatTheAppLeavesBehindWithoutAWindowIsNoStream()
        {
            string session = Source("Services", "Streaming", "StreamSession.cs");
            Assert.Contains("if (asked && app.Lingers && GameSession.MainWindow(ids.ToHashSet()) == IntPtr.Zero) ids.Clear();", session);
            Assert.Contains("lingers: geForceNow);", Source("Surfaces", "Launch", "LaunchSurface.Streaming.cs"));
        }

        // ── Where it isn't ──────────────────────────────────────────────

        [Fact]
        public void OnlyTheExperimentalChannelHasItsTileAndItsRows()
        {
            string player = Source("Services", "Streaming", "GeForceNowPlayer.cs");
            Assert.Contains("public static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.GeForceNowTile);", player);
            Assert.Contains("TileShows => On && SwitchedOn;", player);
            Assert.Contains("if (!On) return;", player); // the app isn't looked for
            Assert.Contains(".. GeForceNowPlayer.On ? GeForceNowRows() : [],", Source("Surfaces", "Settings", "Rows", "StreamingSettingsRows.cs"));
        }

        [Fact]
        public void ItIsNotOfferedForAGame() => // Scarlett doesn't know which games are there
            Assert.DoesNotContain("GeForceNow", Source("Services", "Streaming", "StreamRoutes.cs"));
    }
}
