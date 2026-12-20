using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class StreamProvidersTests
    {
        private static StreamTitle Title(string name, string[]? keys = null, string[]? products = null, bool game = true) =>
            new(name, keys ?? Array.Empty<string>(), products ?? Array.Empty<string>(), game);

        // ── Titles ──────────────────────────────────────────────────────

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
            Assert.Equal(new[] { "9NKX70BBCDRN" }, title.XboxProductIds);
            Assert.True(title.IsGame);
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
            Assert.Empty(XboxCloudCatalog.Routes(Title("Discord", products: new[] { "9X" }, game: false), new HashSet<string> { "9X" }, true, "Cloud"));
        }

        [Fact]
        public void NoTitleWithoutAName() => Assert.Null(StreamTitles.From(null, null));

        // ── Xbox Cloud Gaming ───────────────────────────────────────────

        [Fact]
        public void TheCloudListIsReadFromItsIds()
        {
            const string json = """[{"siglId":"29a81209","title":"Cloud"},{"id":"9nkx70bbcdrn"},{"id":"9PH339L3Z99C"},{"other":1}]""";

            Assert.Equal(new[] { "9NKX70BBCDRN", "9PH339L3Z99C" }, XboxCloudCatalog.ParseList(json).OrderBy(x => x));
            Assert.Empty(XboxCloudCatalog.ParseList("not json"));
            Assert.Empty(XboxCloudCatalog.ParseList("""{"id":"9X"}"""));
        }

        [Fact]
        public void AGameInTheCloudCatalogIsDetected()
        {
            var route = Assert.Single(XboxCloudCatalog.Routes(Title("Forza", products: new[] { "9NKX70BBCDRN" }),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "9nkx70bbcdrn" }, true, "Xbox Cloud Gaming"));

            Assert.Equal(RouteReach.Detected, route.Reach);
            Assert.Equal("9NKX70BBCDRN", route.TitleRef);
        }

        [Fact]
        public void AnXboxGameOutsideTheCatalogCanStillBeTried()
        {
            var route = Assert.Single(XboxCloudCatalog.Routes(Title("Starfield", products: new[] { "9NCJSXWZTP88" }), new HashSet<string>(), true, "Cloud"));

            Assert.Equal(RouteReach.Attemptable, route.Reach);
        }

        [Fact]
        public void CloudOffersNothingForAGameWithNoXboxProductOrWhenOff()
        {
            Assert.Empty(XboxCloudCatalog.Routes(Title("Hades"), new HashSet<string>(), true, "Cloud"));
            Assert.Empty(XboxCloudCatalog.Routes(Title("Forza", products: new[] { "9X" }), new HashSet<string> { "9X" }, false, "Cloud"));
        }

        [Theory]
        [InlineData("Forza Horizon 5: Premium Edition", "forza-horizon-5-premium-edition")]
        [InlineData("  ™ ", "game")]
        [InlineData(null, "game")]
        public void TheLaunchPageHasASlugFromTheTitle(string? title, string slug) => Assert.Equal(slug, XboxWebPlayer.Slug(title));

        [Fact]
        public void TheCloudLaunchPageNamesTheProduct() =>
            Assert.Equal("https://www.xbox.com/play/launch/forza-horizon-5/9NKX70BBCDRN", XboxWebPlayer.CloudLaunchUrl("9nkx70bbcdrn", "Forza Horizon 5"));

        [Theory]
        [InlineData(@"C:\Users\me\Edge", "\"C:\\Users\\me\\Edge\"")]
        [InlineData(@"C:\trailing\", "\"C:\\trailing\\\\\"")]
        [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
        public void ArgumentsAreQuotedAsWindowsReadsThem(string value, string quoted) => Assert.Equal(quoted, XboxWebPlayer.Quote(value));

        [Fact]
        public void EdgeOpensThePlayerInItsOwnProfileFullScreen()
        {
            var args = XboxWebPlayer.EdgeArguments("https://www.xbox.com/remoteplay", @"C:\cache\xbox-player");

            Assert.Contains("--user-data-dir=\"C:\\cache\\xbox-player\"", args);
            Assert.Contains("--app=\"https://www.xbox.com/remoteplay\"", args);
            Assert.Contains("--start-fullscreen", args);
        }

        // ── Xbox consoles ───────────────────────────────────────────────

        private const string Consoles = """
            {"status":{"errorCode":"OK","errorMessage":null},"result":[
              {"id":"F400","name":"Living room","consoleType":"XboxSeriesX","powerState":"ConnectedStandby","remoteManagementEnabled":true,"consoleStreamingEnabled":true},
              {"id":"F401","name":"Bedroom","consoleType":"XboxOneS","powerState":"Off","remoteManagementEnabled":true,"consoleStreamingEnabled":true},
              {"id":"F402","name":"Office","consoleType":"XboxSeriesS","powerState":"On","remoteManagementEnabled":false,"consoleStreamingEnabled":false},
              {"name":"no id"}],"agentUserId":null}
            """;

        private const string Installed = """
            {"result":[
              {"oneStoreProductId":"9nkx70bbcdrn","titleId":1,"name":"Forza Horizon 5","isGame":true,"contentType":"Game"},
              {"oneStoreProductId":null,"titleId":2,"name":"Elden Ring","isGame":true,"contentType":"Game"},
              {"oneStoreProductId":"9WZDNCRFJ3TJ","titleId":3,"name":"Netflix","isGame":false,"contentType":"App"}],"status":{"errorCode":"OK"}}
            """;

        [Fact]
        public void ConsolesAreReadWithTheirStateAndModel()
        {
            var consoles = XboxConsoleRemote.ParseConsoles(Consoles);

            Assert.Equal(new[] { "F400", "F401", "F402" }, consoles.Select(c => c.Id));
            Assert.Equal("Xbox Series X", consoles[0].Model);
            Assert.True(consoles[0].Reachable);   // asleep, woken remotely
            Assert.False(consoles[1].Reachable);  // shut down
            Assert.False(consoles[2].Reachable);  // remote play off
            Assert.Empty(XboxConsoleRemote.ParseConsoles("<html>"));
        }

        [Fact]
        public void InstalledAppsKeepTheirProductAndWhetherTheyAreGames()
        {
            var apps = XboxConsoleRemote.ParseInstalled(Installed);

            Assert.Equal(new[] { "9NKX70BBCDRN", null, "9WZDNCRFJ3TJ" }, apps.Select(a => a.ProductId));
            Assert.Equal(new[] { true, true, false }, apps.Select(a => a.IsGame));
        }

        [Fact]
        public void AGameInstalledOnAReachableConsoleIsDetected()
        {
            var consoles = XboxConsoleRemote.ParseConsoles(Consoles);
            var installed = new Dictionary<string, IReadOnlyList<XboxInstalledApp>>
            {
                ["F400"] = XboxConsoleRemote.ParseInstalled(Installed),
                ["F401"] = XboxConsoleRemote.ParseInstalled(Installed),
            };

            var routes = XboxConsoleRemote.Routes(Title("Forza Horizon 5", products: new[] { "9NKX70BBCDRN" }), consoles, installed, true).ToArray();

            Assert.Equal(new[] { "F400", "F401" }, routes.Select(r => r.TargetId)); // the console without remote play is left out
            Assert.Equal(RouteReach.Detected, routes[0].Reach);
            Assert.Equal("9NKX70BBCDRN", routes[0].TitleRef);
            Assert.Equal(RouteReach.Attemptable, routes[1].Reach); // installed, but the console is shut down
        }

        [Fact]
        public void AGameFromAnotherStoreMatchesTheConsolesCopyByName()
        {
            var consoles = XboxConsoleRemote.ParseConsoles(Consoles);
            var installed = new Dictionary<string, IReadOnlyList<XboxInstalledApp>> { ["F400"] = XboxConsoleRemote.ParseInstalled(Installed) };

            var route = XboxConsoleRemote.Routes(Title("ELDEN RING™", keys: new[] { "steam:1245620" }), consoles, installed, true).First();

            Assert.Equal(RouteReach.Detected, route.Reach);
            Assert.Null(route.TitleRef); // no product to start: remote play opens the console's Home
        }

        [Fact]
        public void AnXboxGameNotInstalledCanBeTriedButOthersAreNotOffered()
        {
            var consoles = XboxConsoleRemote.ParseConsoles(Consoles);
            var none = new Dictionary<string, IReadOnlyList<XboxInstalledApp>>();

            Assert.All(XboxConsoleRemote.Routes(Title("Halo", products: new[] { "9X" }), consoles, none, true), r => Assert.Equal(RouteReach.Attemptable, r.Reach));
            Assert.Empty(XboxConsoleRemote.Routes(Title("Hades", keys: new[] { "steam:1145360" }), consoles, none, true));
            Assert.Empty(XboxConsoleRemote.Routes(Title("Halo", products: new[] { "9X" }), consoles, none, false));
        }

        [Fact]
        public void ConsoleCommandsNameTheConsoleAndTheGame()
        {
            var wake = System.Text.Json.JsonDocument.Parse(XboxConsoleRemote.Wake("F400", "s1")).RootElement;
            var start = System.Text.Json.JsonDocument.Parse(XboxConsoleRemote.StartGame("F400", "9NKX70BBCDRN", "s1")).RootElement;

            Assert.Equal("Power", wake.GetProperty("type").GetString());
            Assert.Equal("WakeUp", wake.GetProperty("command").GetString());
            Assert.Equal("F400", wake.GetProperty("linkedXboxId").GetString());
            Assert.Equal("ActivateApplicationWithOneStoreProductId", start.GetProperty("command").GetString());
            Assert.Equal("9NKX70BBCDRN", start.GetProperty("parameters")[0].GetProperty("oneStoreProductId").GetString());
        }

        // ── PlayStation ─────────────────────────────────────────────────

        [Fact]
        public void TheSearchNamesTheConsolesProtocol()
        {
            Assert.Equal("SRCH * HTTP/1.1\ndevice-discovery-protocol-version:00030010\n", Encoding.ASCII.GetString(PlayStationRemote.Search(ps5: true)));
            Assert.Equal("SRCH * HTTP/1.1\ndevice-discovery-protocol-version:00020020\n", Encoding.ASCII.GetString(PlayStationRemote.Search(ps5: false)));
        }

        [Fact]
        public void AnAnswerGivesTheConsolesStateAndGame()
        {
            const string ready = "HTTP/1.1 200 Ok\nhost-id:AABBCC\nhost-type:PS5\nhost-name:PS5-123\nhost-request-port:997\n"
                                 + "device-discovery-protocol-version:00030010\nrunning-app-titleid:PPSA01284\nrunning-app-name:Returnal\n";
            var host = PlayStationRemote.ParseReply(ready, "192.168.1.20")!;

            Assert.Equal(PlayStationState.Ready, host.State);
            Assert.True(host.Ps5);
            Assert.Equal("AABBCC", host.HostId);
            Assert.Equal("Returnal", host.RunningTitleName);
            Assert.Equal(PlayStationState.Standby, PlayStationRemote.ParseReply("HTTP/1.1 620 Server Standby\r\nhost-type:PS4\r\n", "x")!.State);
            Assert.Null(PlayStationRemote.ParseReply("SRCH * HTTP/1.1\n", "x"));
        }

        [Fact]
        public void ChiakiNgsListGivesTheNicknames() =>
            Assert.Equal(new[] { "PS5-123", "Living room PS4" }, PlayStationRemote.ParseList("Host: PS5-123 \r\nHost: Living room PS4\nother\n"));

        [Fact]
        public void ChiakiNgStreamsFullScreenAndClosesWithTheStream()
        {
            var console = new PlayStationConsole { Nickname = "PS5-123", Address = "192.168.1.20", Ps5 = true };

            Assert.Equal("stream \"PS5-123\" \"192.168.1.20\" --fullscreen --exit-app-on-stream-exit --dualsense",
                PlayStationRemote.StreamArguments(console, dualSense: true));
            console.Ps5 = false;
            Assert.DoesNotContain("--dualsense", PlayStationRemote.StreamArguments(console, dualSense: true));
        }

        [Fact]
        public void AGameSeenOnAConsoleThatIsOnIsDetected()
        {
            var console = new PlayStationConsole { Nickname = "PS5-123", Address = "10.0.0.5", HostId = "AA" };
            var found = new PlayStationHost("10.0.0.5", PlayStationState.Ready, "AA", "PS5-123", true, "PPSA01284", "Returnal");
            Assert.True(PlayStationRemote.NoteRunning(console, found));
            Assert.False(PlayStationRemote.NoteRunning(console, found)); // already first

            var routes = PlayStationRemote.Routes(Title("Returnal"), new[] { console }, new[] { found }, true).ToArray();
            Assert.Equal(RouteReach.Detected, Assert.Single(routes).Reach);

            var asleep = found with { State = PlayStationState.Standby };
            Assert.Equal(RouteReach.Attemptable, PlayStationRemote.Routes(Title("Returnal"), new[] { console }, new[] { asleep }, true).Single().Reach);
            Assert.Equal(RouteReach.Attemptable, PlayStationRemote.Routes(Title("Hades"), new[] { console }, new[] { found }, true).Single().Reach);
            Assert.Empty(PlayStationRemote.Routes(Title("Returnal"), new[] { console }, new[] { found }, false));
        }

        [Fact]
        public void TheGamesSeenAreKeptNewestFirstAndCapped()
        {
            var console = new PlayStationConsole();
            foreach (var name in new[] { "A", "B", "C", "A" })
                PlayStationRemote.NoteRunning(console, new PlayStationHost("x", PlayStationState.Ready, null, null, true, null, name), keep: 2);

            Assert.Equal(new[] { "A", "C" }, console.SeenTitles);
        }
    }
}
