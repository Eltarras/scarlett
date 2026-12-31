using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class XboxStreamingTests
    {
        private static StreamTitle Title(string name, string[]? keys = null, string[]? products = null, bool game = true) =>
            new(name, keys ?? [], products ?? [], game);

        // ── Titles ──────────────────────────────────────────────────────

        [Theory]
        [InlineData("en-US", "https://www.xbox.com/en-US/remoteplay")]
        [InlineData("pt-br", "https://www.xbox.com/pt-BR/remoteplay")]
        [InlineData("zh-Hans-CN", "https://www.xbox.com/zh-CN/remoteplay")]
        [InlineData("ar", "https://www.xbox.com/remoteplay")]
        [InlineData("es-419", "https://www.xbox.com/remoteplay")]
        [InlineData("", "https://www.xbox.com/remoteplay")]
        [InlineData(null, "https://www.xbox.com/remoteplay")]
        public void RemotePlayOpensInThePlayersLanguage(string? language, string url) =>
            Assert.Equal(url, XboxWebPlayer.RemotePlayUrl(language));

        [Fact]
        public void ATitleGathersItsKeysAndXboxProductsFromEveryCopy()
        {
            var entry = new LibraryEntry { Key = "forza", Name = "Forza Horizon 5", MatchName = "Forza Horizon 5" };
            entry.Games.Add(new Game { Key = "xbox:forza", Source = GameSource.Xbox, StoreId = "9nkx70bbcdrn", Name = "Forza Horizon 5" });
            entry.Owned.Add(new StoreItem { Id = "1551360", Source = GameSource.Steam, Title = "Forza Horizon 5" });
            var product = new StoreGame { Key = "forza", Title = "Forza Horizon 5" };
            product.Offers.Add(new StoreOffer { Source = GameSource.Xbox, Item = new StoreItem { Id = "9NKX70BBCDRN", Source = GameSource.Xbox } });

            var title = StreamTitles.From(entry, product)!;

            Assert.Equal(new[] { "xbox:forza", "steam:1551360" }, title.GameKeys);
            Assert.Equal("9NKX70BBCDRN", Assert.Single(title.XboxProductIds), ignoreCase: true);
            Assert.True(title.IsGame);
            Assert.Equal("xbox:forza", title.Key);
        }

        [Fact]
        public void AnXboxOfferThatIsOnlyForSaleGivesItsProductToo()
        {
            var product = new StoreGame { Key = "halo", Title = "Halo" };
            product.Offers.Add(new StoreOffer { Source = GameSource.Xbox, Price = 60, CheckoutUri = "ms-windows-store://pdp/?productid=9PP5G1F0C2B6&mode=mini" });
            product.Offers.Add(new StoreOffer { Source = GameSource.Epic, Price = 60, CheckoutUri = "https://store.epicgames.com/p/halo" });

            Assert.Equal(new[] { "9PP5G1F0C2B6" }, StreamTitles.From(null, product)!.XboxProductIds);
        }

        [Fact]
        public void AppsAndEmulatedGamesAreNotStreamed()
        {
            var app = new LibraryEntry { Key = "discord", Name = "Discord", MatchName = "Discord" };
            app.Games.Add(new Game { Key = "manual:discord", Source = GameSource.Manual, IsApp = true, Name = "Discord" });
            var rom = new LibraryEntry { Key = "mario", Name = "Mario", MatchName = "Mario" };
            rom.Games.Add(new Game { Key = "emu:mario", Source = GameSource.Emulated, Name = "Mario" });

            Assert.False(StreamTitles.From(app, null)!.IsGame);
            Assert.False(StreamTitles.From(rom, null)!.IsGame);
            Assert.Empty(XboxCloudCatalog.Routes(Title("Discord", products: ["9X"], game: false), new HashSet<string> { "9X" }, "Cloud"));
            Assert.Empty(XboxConsoleRemote.Routes(Title("Discord", products: ["9X"], game: false), null, "Remote play"));
        }

        [Fact]
        public void NoTitleWithoutAName() => Assert.Null(StreamTitles.From(null, null));

        // ── Xbox Cloud Gaming ───────────────────────────────────────────

        [Fact]
        public void TheCloudListIsReadFromItsIds()
        {
            const string json = """[{"siglId":"29a81209","title":"Cloud"},{"id":"9nkx70bbcdrn"},{"id":"9PH339L3Z99C"},{"other":1}]""";

            Assert.Equal(new[] { "9NKX70BBCDRN", "9PH339L3Z99C" }, XboxCloudCatalog.ParseList(json)!.OrderBy(x => x));
        }

        [Fact]
        public void AFailedAnswerIsNotAnEmptyList()
        {
            // Where cloud gaming isn't offered the list has its heading only: an answer, unlike an error page.
            Assert.Empty(XboxCloudCatalog.ParseList("""[{"siglId":"29a81209","title":"All games"}]""")!);
            Assert.Null(XboxCloudCatalog.ParseList("not json"));
            Assert.Null(XboxCloudCatalog.ParseList("""{"id":"9X"}"""));
        }

        [Fact]
        public void AGameInTheCloudCatalogIsDetected()
        {
            var route = Assert.Single(XboxCloudCatalog.Routes(Title("Forza", products: ["9XOTHER00000", "9NKX70BBCDRN"]),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "9nkx70bbcdrn" }, "Xbox Cloud Gaming"));

            Assert.Equal(RouteReach.Detected, route.Reach);
            Assert.Equal("9NKX70BBCDRN", route.TitleRef);
        }

        [Fact]
        public void AnXboxGameOutsideTheCatalogOrBeforeItIsReadCanStillBeTried()
        {
            var title = Title("Starfield", products: ["9NCJSXWZTP88"]);

            Assert.Equal(RouteReach.Attemptable, Assert.Single(XboxCloudCatalog.Routes(title, new HashSet<string> { "9X" }, "Cloud")).Reach);
            Assert.Equal(RouteReach.Attemptable, Assert.Single(XboxCloudCatalog.Routes(title, null, "Cloud")).Reach);
        }

        [Fact]
        public void TheCloudOffersNothingWithoutAnXboxProductOrWhereItIsNotAvailable()
        {
            Assert.Empty(XboxCloudCatalog.Routes(Title("Hades"), new HashSet<string> { "9X" }, "Cloud"));
            Assert.Empty(XboxCloudCatalog.Routes(Title("Forza", products: ["9X"]), new HashSet<string>(), "Cloud"));
        }

        [Theory]
        [InlineData("Forza Horizon 5: Premium Edition", "forza-horizon-5-premium-edition")]
        [InlineData("  ™ ", "game")]
        [InlineData(null, "game")]
        public void TheLaunchPageHasASlugFromTheTitle(string? title, string slug) => Assert.Equal(slug, XboxWebPlayer.Slug(title));

        [Fact]
        public void TheCloudLaunchPageNamesTheProduct() =>
            Assert.Equal("https://www.xbox.com/en-US/play/launch/forza-horizon-5/9NKX70BBCDRN", XboxWebPlayer.CloudLaunchUrl("9nkx70bbcdrn", "Forza Horizon 5", "en-US"));

        // ── The Edge window ─────────────────────────────────────────────

        private const string Profile = @"C:\Users\me\AppData\Local\Packages\Scarlett_x\LocalCache\xbox-player";
        private const string Edge = "\"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe\"";

        [Theory]
        [InlineData(@"C:\Users\me\Edge", "\"C:\\Users\\me\\Edge\"")]
        [InlineData(@"C:\trailing\", "\"C:\\trailing\\\\\"")]
        [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
        public void ArgumentsAreQuotedAsWindowsReadsThem(string value, string quoted) => Assert.Equal(quoted, XboxWebPlayer.Quote(value));

        [Fact]
        public void EdgeOpensThePlayerInItsOwnProfileFullScreen()
        {
            var args = XboxWebPlayer.EdgeArguments(XboxWebPlayer.RemotePlayUrl("en-US"), @"C:\cache\xbox-player");

            Assert.Contains("--user-data-dir=\"C:\\cache\\xbox-player\"", args);
            Assert.Contains("--app=\"https://www.xbox.com/en-US/remoteplay\"", args);
            Assert.Contains("--start-fullscreen", args);
            Assert.Contains("--disable-features=Translate", args);
        }

        [Theory]
        [InlineData(Profile)]
        [InlineData(@"C:\Users\Ana María\xbox-player")]
        [InlineData(@"D:\")]
        public void TheWindowScarlettOpensIsKnownByItsProfile(string profile) =>
            Assert.True(XboxWebPlayer.UsesProfile(Edge + " " + XboxWebPlayer.EdgeArguments(XboxWebPlayer.RemotePlayUrl("en-US"), profile), profile));

        [Theory]
        [InlineData(Edge + " --type=renderer --user-data-dir=\"" + Profile + "\" --lang=en")]
        [InlineData(Edge + " --type=gpu-process \"--user-data-dir=" + Profile + "\"")]
        [InlineData(Edge + " --USER-DATA-DIR=c:/users/ME/appdata/local/packages/scarlett_X/localcache/xbox-player/")]
        public void SoAreTheProcessesEdgeStartsForIt(string commandLine) => Assert.True(XboxWebPlayer.UsesProfile(commandLine, Profile));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(Edge)]
        [InlineData(Edge + " --app=https://www.xbox.com/remoteplay --start-fullscreen")]
        [InlineData(Edge + " --user-data-dir=\"C:\\Users\\me\\AppData\\Local\\Microsoft\\Edge\\User Data\"")]
        [InlineData(Edge + " --user-data-dir=\"" + Profile + "-2\"")]
        [InlineData(Edge + " \"https://example.com/?q=--user-data-dir=" + Profile + "\"")]
        public void ThePlayersOwnEdgeNeverIs(string? commandLine) => Assert.False(XboxWebPlayer.UsesProfile(commandLine, Profile));

        // ── Xbox consoles ───────────────────────────────────────────────

        private const string ConsolesJson = """
            {"status":{"errorCode":"OK","errorMessage":null},"result":[
              {"id":"F400","name":"Living room","consoleType":"XboxSeriesX","powerState":"ConnectedStandby","remoteManagementEnabled":true,"consoleStreamingEnabled":true},
              {"id":"F401","name":"Bedroom","consoleType":"XboxOneS","powerState":"Off","remoteManagementEnabled":true,"consoleStreamingEnabled":true},
              {"id":"F402","name":"Office","consoleType":"XboxSeriesS","powerState":"On","remoteManagementEnabled":false,"consoleStreamingEnabled":false},
              {"id":"F403","name":"Den","consoleType":"XboxOne","powerState":"On","remoteManagementEnabled":false,"consoleStreamingEnabled":true},
              {"id":"F404","name":"Attic","consoleType":"New","powerState":"ConnectedStandby","remoteManagementEnabled":false,"consoleStreamingEnabled":true},
              {"name":"no id"}],"agentUserId":null}
            """;

        private const string InstalledJson = """
            {"result":[
              {"oneStoreProductId":"9nkx70bbcdrn","titleId":1,"name":"Forza Horizon 5","isGame":true,"contentType":"Game"},
              {"oneStoreProductId":null,"titleId":2,"name":"Elden Ring","isGame":true,"contentType":"Game"},
              {"oneStoreProductId":"9WZDNCRFJ3TJ","titleId":3,"name":"Netflix","isGame":false,"contentType":"App"}],"status":{"errorCode":"OK"}}
            """;

        /// <summary>The consoles above, the game list of these on each named.</summary>
        private static XboxConsoles Consoles(params string[] withGames) =>
            new(XboxConsoleRemote.ParseConsoles(ConsolesJson)!, withGames.ToDictionary(id => id, _ => XboxConsoleRemote.ParseInstalled(InstalledJson)!));

        [Fact]
        public void ConsolesAreReadWithTheirStateAndModel()
        {
            var consoles = XboxConsoleRemote.ParseConsoles(ConsolesJson)!;

            Assert.Equal(new[] { "F400", "F401", "F402", "F403", "F404" }, consoles.Select(c => c.Id));
            Assert.Equal(new[] { "Xbox Series X", "Xbox One S", "Xbox Series S", "Xbox One", "Xbox" }, consoles.Select(c => c.Model));
            // The last one sleeps too, but doesn't let itself be woken.
            Assert.Equal(new[] { XboxConsoleState.Asleep, XboxConsoleState.Off, XboxConsoleState.RemoteFeaturesOff, XboxConsoleState.On, XboxConsoleState.Off },
                consoles.Select(c => c.State));
            Assert.Equal(new[] { "F400", "F403" }, consoles.Where(c => c.Reachable).Select(c => c.Id));
        }

        [Fact]
        public void AFailedAnswerIsNotNoConsoles()
        {
            Assert.Null(XboxConsoleRemote.ParseConsoles("<html>"));
            Assert.Null(XboxConsoleRemote.ParseConsoles("""{"status":{"errorCode":"Unauthorized"}}"""));
            Assert.Empty(XboxConsoleRemote.ParseConsoles("""{"result":[]}""")!);
            Assert.Null(XboxConsoleRemote.ParseInstalled("<html>"));
        }

        [Fact]
        public void InstalledAppsKeepTheirProductAndWhetherTheyAreGames()
        {
            var apps = XboxConsoleRemote.ParseInstalled(InstalledJson)!;

            Assert.Equal(new[] { "9NKX70BBCDRN", null, "9WZDNCRFJ3TJ" }, apps.Select(a => a.ProductId));
            Assert.Equal(new[] { true, true, false }, apps.Select(a => a.IsGame));
        }

        [Fact]
        public void AGameIsDetectedOnAConsoleThatIsOnOrCanBeWokenAndCanBeTriedOnTheOthers()
        {
            var routes = XboxConsoleRemote.Routes(Title("Forza Horizon 5", products: ["9NKX70BBCDRN"]), Consoles("F400", "F401", "F402"), "Remote play").ToArray();

            // Remote features off, or switched off: listed all the same, so the player learns why it isn't ready.
            Assert.Equal(new[] { "F400", "F401", "F402", "F403", "F404" }, routes.Select(r => r.TargetId));
            Assert.Equal(new[] { "F400" }, routes.Where(r => r.Detected).Select(r => r.TargetId));
            Assert.Equal("9NKX70BBCDRN", routes[0].TitleRef);
            Assert.Null(routes[3].TitleRef); // not installed there: nothing to start
        }

        [Fact]
        public void AGameFromAnotherStoreMatchesTheConsolesCopyByName()
        {
            var route = Assert.Single(XboxConsoleRemote.Routes(Title("ELDEN RING™", keys: ["steam:1245620"]), Consoles("F400"), "Remote play"));

            Assert.True(route.Detected);
            Assert.Null(route.TitleRef); // no product to start: remote play opens the console's Home
            Assert.Empty(XboxConsoleRemote.Routes(Title("Netflix"), Consoles("F400"), "Remote play")); // an app there, not a game
        }

        [Fact]
        public void AnXboxGameNotInstalledCanBeTriedButOthersAreNotOffered()
        {
            Assert.All(XboxConsoleRemote.Routes(Title("Halo", products: ["9X"]), Consoles(), "Remote play"), r => Assert.False(r.Detected));
            Assert.Empty(XboxConsoleRemote.Routes(Title("Hades", keys: ["steam:1145360"]), Consoles(), "Remote play"));
        }

        [Fact]
        public void WithoutTheConsoleListRemotePlayCanStillBeOpened()
        {
            var route = Assert.Single(XboxConsoleRemote.Routes(Title("Halo", products: ["9X"]), null, "Xbox remote play"));

            Assert.Equal((XboxConsoleRemote.WebTargetId, "Xbox remote play", RouteReach.Attemptable, null), (route.TargetId, route.TargetName, route.Reach, route.TitleRef));
            Assert.Empty(XboxConsoleRemote.Routes(Title("Hades", keys: ["steam:1145360"]), null, "Xbox remote play"));
            // An account without a console has nothing to play from.
            Assert.Empty(XboxConsoleRemote.Routes(Title("Halo", products: ["9X"]),
                new XboxConsoles([], new Dictionary<string, IReadOnlyList<XboxInstalledApp>>()), "Xbox remote play"));
        }

        [Fact]
        public void ConsoleCommandsNameTheConsoleAndTheGame()
        {
            var wake = JsonDocument.Parse(XboxConsoleRemote.Wake("F400", "s1")).RootElement;
            var start = JsonDocument.Parse(XboxConsoleRemote.StartGame("F400", "9NKX70BBCDRN", "s1")).RootElement;

            Assert.Equal("Power", wake.GetProperty("type").GetString());
            Assert.Equal("WakeUp", wake.GetProperty("command").GetString());
            Assert.Equal("F400", wake.GetProperty("linkedXboxId").GetString());
            Assert.Equal("ActivateApplicationWithOneStoreProductId", start.GetProperty("command").GetString());
            Assert.Equal("9NKX70BBCDRN", start.GetProperty("parameters")[0].GetProperty("oneStoreProductId").GetString());
        }

        // ── What the app does with a stream ─────────────────────────────

        private static string Source(params string[] path) => File.ReadAllText(Path.Combine([LayoutCatalogTests.RepoRoot(), "Scarlett", .. path]));

        [Fact]
        public void AStreamIsNobodysProgramAndNeverEndsThePlayersOwnPrograms()
        {
            // The classes need Windows, so their code is read: every place that names or ends processes asks whose they are.
            Assert.Contains("StreamSession.Owns(pid, path) ? (null, null)", Source("Services", "Power", "PowerService.cs"));
            Assert.Contains("if (StreamSession.IsStream(g)) return StreamSession.ProcessIds();", Source("Services", "Power", "PowerService.cs"));
            Assert.Contains("StreamSession.Owns((int)pid, path)", Source("Services", "LaunchMonitor.cs"));
            var session = Source("Services", "Streaming", "StreamSession.cs");
            var ids = session[session.IndexOf("private static List<int> OwnIds()", StringComparison.Ordinal)..];
            ids = ids[..ids.IndexOf("return ids;", StringComparison.Ordinal)];
            Assert.Contains("if (OwnEdge(process.Id)) ids.Add", ids);
            Assert.Contains("if (OwnMoonlight(process.Id, ProgramPath(process.Id))) ids.Add", ids);
            Assert.Contains("OwnEdge(int pid) => XboxWebPlayer.UsesProfile(CommandLine(pid), XboxPlayerWindow.ProfileDir);", session);
            Assert.Contains("string.Equals(path, Moonlight.Tool.Exe, StringComparison.OrdinalIgnoreCase)", session);
            Assert.DoesNotContain("PlayStats", session);
            Assert.DoesNotContain("QuickResume", session);
        }

        [Fact]
        public void AStreamIsNeverSuspendedNorTakenForALaunchersGame()
        {
            // A stream counts as an app, added by hand: frozen, its picture would stop and the PC would hang up.
            var session = Source("Services", "Streaming", "StreamSession.cs");
            Assert.Contains("Source = GameSource.Manual, SourceId = key, Name = name, IsApp = true,", session);
            Assert.Null(LauncherGames.Of(GameSource.Manual));
            var over = new GameMenuWhere(GameMenuViewModel.QuickContext, HasGame: false, HasApp: true);
            Assert.DoesNotContain(GameMenuEntries.Pick(GameMenuEntries.Actions, over), a => a == GameMenuViewModel.Suspend);
            Assert.DoesNotContain(MenuTab.Achievements, GameMenuEntries.Pick(GameMenuEntries.Tabs, over));
            // Every way into the freeze, and so into the full stop of a game's threads, passes over apps.
            Assert.Contains("if (game.IsApp || QuickResume.IsSuspended(game.Key)) continue;", Source("Services", "Sleep", "SleepCoordinator.cs"));
            Assert.Contains("RunningGameProcesses().Where(g => !g.Game.IsApp)", Source("Services", "Sleep", "SuspendCatch.cs"));
            Assert.Contains("CanSuspend(Game g) => !g.IsApp &&", Source("Surfaces", "Home", "HomeSurface.cs"));
            Assert.Contains("g.IsApp || QuickResume.IsSuspended(g.Key)) return true;", Source("Surfaces", "GameMenu", "GameMenuSurface.cs"));
        }

        [Fact]
        public void NothingIsAskedOfTheNetworkWhileNoPcIsPaired()
        {
            var pcs = Source("Services", "Streaming", "PcHostStreams.cs");
            var refresh = pcs[pcs.IndexOf("public async Task<bool> RefreshAsync(", StringComparison.Ordinal)..];
            // Before anything else in it.
            int none = refresh.IndexOf("if (hosts.Count == 0) return false;", StringComparison.Ordinal);
            Assert.InRange(none, 0, refresh.IndexOf("Networks()", StringComparison.Ordinal));
            Assert.InRange(none, 0, refresh.IndexOf("LookAsync(", StringComparison.Ordinal));
            Assert.DoesNotContain("Timer", pcs); // and nothing looks by the clock
        }

        [Fact]
        public void PcStreamingStaysOnTheExperimentalChannelWithoutTheXbox()
        {
            // Streaming from an Xbox is on both channels; everything of a PC's asks for its own feature first.
            Assert.Contains("public static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.PcStreaming);", Source("Services", "Streaming", "PcHostStreams.cs"));
            var routes = Source("Services", "Streaming", "StreamRoutes.cs");
            Assert.Contains("if (PcHostStreams.On) routes.AddRange(Pcs.RoutesFor(title));", routes);
            Assert.Contains("pcs ? LookAsync(\"PCs\", Pcs.RefreshAsync, cts.Token)", routes);
            Assert.Contains("pcs = PcHostStreams.On;", routes);
            Assert.Contains(".. PcHostStreams.On ? PcRows() : [],", Source("Surfaces", "Settings", "Rows", "StreamingSettingsRows.cs"));
            Assert.Contains("PcHostStreams.On && OwnMoonlight(pid, path)", Source("Services", "Streaming", "StreamSession.cs"));
            var link = Source("App.xaml.cs");
            link = link[link.IndexOf("public static void PlayFromLink(string key)", StringComparison.Ordinal)..];
            Assert.InRange(link.IndexOf("if (!Services.Streaming.PcHostStreams.On)", StringComparison.Ordinal), 0, link.IndexOf("w.PlayGame(key)", StringComparison.Ordinal));
        }

        [Fact]
        public void ThePlayStationsTileStaysOnTheExperimentalChannelWithoutTheXbox()
        {
            var remote = Source("Services", "Streaming", "PlayStationRemote.cs");
            Assert.Contains("public static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.PlayStationTile);", remote);
            Assert.Contains("public static bool TileShows => On && ", remote);
            Assert.Contains("if (!On) return;", remote[remote.IndexOf("public static void Find()", StringComparison.Ordinal)..]);
            Assert.Contains(".. PlayStationRemote.On ? [PlayStationRow()]", Source("Surfaces", "Settings", "Rows", "StreamingSettingsRows.cs"));
        }

        [Fact]
        public void NothingIsLookedUpBeforeAGamesPageOrTheSettingsAreOpen()
        {
            var callers = Directory.EnumerateFiles(Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(d => d is "bin" or "obj"))
                .Where(f => File.ReadAllText(f).Contains("StreamRoutes.RefreshSoon(")).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal);

            Assert.Equal(new[] { "GamePageSurface.Streaming.cs", "StreamingSettingsRows.Pcs.cs", "StreamingSettingsRows.cs" }, callers);
        }
    }
}
