using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Scarlett.Services;
using Scarlett.Services.Streaming;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Streaming from a PC, as far as it works without one: the routes, what a PC's answers are believed for, pairing and asking, and Moonlight's command line.</summary>
    public class PcStreamingTests
    {
        private const string Id = "00112233445566778899aabbccddeeff", Client = "ffeeddccbbaa99887766554433221100", Pin = "048213";

        private static PairedHost Host(string id = Id, string name = "GAMING-PC") => new() { Id = id, Name = name, Address = "192.168.1.20", Macs = ["AA-BB-CC-DD-EE-FF"] };
        private static StreamTitle Title(string name = "Hades II", string? key = "steam:1145350", string? product = null) =>
            new(name, key == null ? [] : [key], product == null ? [] : [product]);
        private static StreamRoute[] Routes(StreamTitle title, HostState state, params HostGame[] games) => HostRoutes.For(title, [Host()], _ => games, _ => state).ToArray();

        // ── Routes ──────────────────────────────────────────────────────

        [Theory]
        [InlineData("steam:1145350", "Another name", null)] // the same copy
        [InlineData("epic:x", "HADES II™", null)] // another store's, by name
        [InlineData("xbox:y", "Another name", "9N8CPWRP1X2J")] // an Xbox copy's product
        public void A_game_installed_on_a_PC_streams_from_it(string key, string name, string? product)
        {
            var route = Assert.Single(Routes(Title(product: "9N8CPWRP1X2J"), HostState.On, new HostGame { Key = key, Name = name, StoreIds = product == null ? [] : [product] }));
            Assert.Equal((PlayRoute.PcHost, Id, "GAMING-PC", RouteReach.Detected, key), (route.Kind, route.TargetId, route.TargetName, route.Reach, route.TitleRef));
        }

        [Fact]
        public void A_game_the_PC_does_not_have_offers_nothing()
        {
            Assert.Empty(Routes(Title(), HostState.On, new HostGame { Key = "steam:1", Name = "Hades" }));
            Assert.Empty(Routes(Title() with { IsGame = false }, HostState.On, new HostGame { Key = "steam:1145350", Name = "Hades II" }));
        }

        [Fact]
        public void A_PC_that_sleeps_is_one_press_and_one_elsewhere_is_only_worth_a_try()
        {
            var game = new HostGame { Key = "steam:1145350", Name = "Hades II" };
            Assert.Equal(RouteReach.Detected, Routes(Title(), HostState.Asleep, game).Single().Reach);
            Assert.Equal(RouteReach.Attemptable, Routes(Title(), HostState.Away, game).Single().Reach);
            Assert.Empty(Routes(Title(), HostState.NotPaired, game));
        }

        [Theory]
        [InlineData(HostState.On, true, true, false)]
        [InlineData(HostState.On, true, false, true)] // no controller driver yet
        [InlineData(HostState.On, false, true, true)] // Sunshine isn't set up yet
        [InlineData(HostState.Asleep, true, true, true)]
        [InlineData(HostState.Away, true, true, true)]
        public void A_PC_that_was_not_ready_is_asked_again_soon(object last, bool engine, bool controller, bool again)
        {
            var state = (HostState)last; // an internal type can't be a public test's parameter
            var info = new HostAnnouncement { Id = Id, Name = "GAMING-PC", EngineReady = engine, ControllerReady = controller };
            Assert.False(HostRoutes.IsOld(state, info, TimeSpan.FromSeconds(5)));
            Assert.Equal(again, HostRoutes.IsOld(state, info, TimeSpan.FromSeconds(30)));
            Assert.True(HostRoutes.IsOld(state, info, TimeSpan.FromMinutes(3)));
            Assert.True(HostRoutes.IsOld(HostState.On, null, TimeSpan.FromSeconds(30)));
        }

        [Fact]
        public void The_players_own_PC_comes_before_their_console_and_the_cloud()
        {
            var order = StreamRouteRules.Order(new[]
            {
                new StreamRoute(PlayRoute.XboxCloud, "c", "Cloud", RouteReach.Detected), new StreamRoute(PlayRoute.XboxConsole, "x", "Xbox", RouteReach.Detected),
                new StreamRoute(PlayRoute.PcHost, "p", "PC", RouteReach.Detected), new StreamRoute(PlayRoute.PcHost, "q", "Other PC", RouteReach.Attemptable),
            });
            Assert.Equal(["p", "x", "c", "q"], order.Select(r => r.TargetId));
        }

        // ── What is believed ────────────────────────────────────────────

        [Fact]
        public void Nonsense_from_the_network_is_not_a_PC()
        {
            HostAnnouncement Said(Action<HostAnnouncement>? change = null)
            {
                var said = new HostAnnouncement { Id = Id, Name = "PC" };
                change?.Invoke(said);
                return said;
            }
            Assert.NotNull(HostRoutes.Sensible(Said()));
            Assert.Null(HostRoutes.Sensible((HostAnnouncement?)null));
            Assert.Null(HostRoutes.Sensible(Said(s => s.Id = "..\\..\\x")));
            Assert.Null(HostRoutes.Sensible(Said(s => s.Id = null!)));
            Assert.Null(HostRoutes.Sensible(Said(s => s.Port = 80)));
            Assert.Null(HostRoutes.Sensible(Said(s => s.Protocol = 2)));
            Assert.Equal("PC", HostRoutes.Sensible(Said(s => s.Name = "\r\n\u202e"))!.Name);
            Assert.Equal("ab", HostRoutes.Sensible(Said(s => s.Name = "a\u202e\nb"))!.Name);
            Assert.Equal(40, HostRoutes.Sensible(Said(s => s.Name = new string('x', 500)))!.Name.Length);
            Assert.Equal(["AA-BB-CC-DD-EE-FF"], HostRoutes.Sensible(Said(s => s.Macs = ["AA-BB-CC-DD-EE-FF", "x", null!]))!.Macs);
            Assert.Empty(HostRoutes.Sensible(Said(s => s.Macs = null!))!.Macs);
        }

        [Fact]
        public void Games_that_can_not_be_ones_are_left_out()
        {
            var games = HostRoutes.Sensible([new HostGame { Key = "steam:1", Name = "One", StoreIds = null! }, null!, new HostGame { Name = "No key" }, new HostGame { Key = new string('k', 300), Name = "x" }]);
            Assert.Equal("steam:1", Assert.Single(games).Key);
            Assert.Empty(HostRoutes.Sensible((IReadOnlyList<HostGame>?)null));
        }

        [Theory]
        [InlineData("192.168.1.7", "255.255.255.0", true, "192.168.1.255", "192.168.1.20", true)]
        [InlineData("192.168.1.7", "255.255.255.0", true, "192.168.1.255", "192.168.2.20", false)]
        [InlineData("10.0.4.7", "255.255.252.0", true, "10.0.7.255", "10.0.5.1", true)]
        [InlineData("172.32.0.1", "255.255.255.0", false, "172.32.0.255", "::1", false)]
        [InlineData("100.64.0.1", "255.255.255.0", false, "100.64.0.255", "not an address", false)]
        public void A_network_knows_its_broadcast_address_and_who_is_on_it(string address, string mask, bool isPrivate, string broadcast, string other, bool has)
        {
            var network = new LocalNetwork(IPAddress.Parse(address), IPAddress.Parse(mask));
            Assert.Equal((isPrivate, broadcast, has), (network.Private, network.Broadcast.ToString(), network.Has(other)));
        }

        // ── Pairing ─────────────────────────────────────────────────────

        /// <summary>A PC as the handheld meets it: the host's half of the protocol, and what each test makes it do.</summary>
        private sealed class Pc : HttpMessageHandler
        {
            private readonly PinExchange _exchange;
            public readonly string Pairing = HostProtocol.NewId();
            public string? Token;
            public int Tries = 3;
            public long Clock = 1_760_000_000;
            public List<(string Path, long Time, string Nonce)> Signed { get; } = new();
            public Func<HttpRequestMessage, HttpResponseMessage?>? Instead;

            public Pc(string pin = Pin) => _exchange = HostProtocol.Exchange(pin, Pairing, Id, Client);

            public static HttpResponseMessage Json(int status, object? body) => new((HttpStatusCode)status)
            {
                Content = new ByteArrayContent(body == null ? [] : JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), new JsonSerializerOptions(JsonSerializerDefaults.Web))),
            };

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                if (Instead?.Invoke(request) is { } other) return other;
                var body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync(ct);
                string path = request.RequestUri!.PathAndQuery;
                if (path == "/v1/pair/start") return Json(200, new PairStartResponse { PairingId = Pairing, HostId = Id, HostShare = Convert.ToBase64String(_exchange.Share) });
                if (path == "/v1/pair/finish")
                {
                    var finish = HostClient.Parse<PairFinishRequest>(body)!;
                    var secret = _exchange.Finish(Convert.FromBase64String(finish.ClientShare), first: true)!;
                    if (!HostProtocol.Same(finish.Proof, HostProtocol.ClientProof(secret, Pairing))) return Json(403, new PairRefused { TriesLeft = --Tries });
                    Token = HostProtocol.Token(secret, Pairing);
                    return Json(200, new PairFinishResponse { Proof = HostProtocol.HostProof(secret, Pairing) });
                }
                string Header(string name) => request.Headers.GetValues(name).Single();
                long time = long.Parse(Header(HostProtocol.TimeHeader));
                string nonce = Header(HostProtocol.NonceHeader), signature = Header(HostProtocol.SignatureHeader);
                Signed.Add((path, time, nonce));
                if (Token == null || signature != HostProtocol.SignRequest(Token, request.Method.Method, path, time, nonce, body)) return Json(401, null);
                var answer = Math.Abs(time - Clock) > HostProtocol.Skew.TotalSeconds ? Json(401, new HostClock { Time = Clock }) : path == "/v1/games" ? Json(200, new[] { new HostGame { Key = "steam:1", Name = "One" } }) : Json(204, null);
                answer.Headers.Add(HostProtocol.AnswerHeader, HostProtocol.SignAnswer(Token, signature, (int)answer.StatusCode, await answer.Content.ReadAsByteArrayAsync(ct)));
                return answer;
            }
        }

        private static readonly FoundHost Found = new(new HostAnnouncement { Id = Id, Name = "PC" }, "192.168.1.20");
        private static HostClient ClientOf(Pc pc, long clock = 1_760_000_000) => new(pc, () => DateTimeOffset.FromUnixTimeSeconds(clock));

        [Fact]
        public async Task The_right_PIN_pairs_and_both_have_the_same_token()
        {
            var pc = new Pc();
            var client = ClientOf(pc);
            var (outcome, pairing) = await client.StartPairingAsync(Found, Client, "Go2", default);
            Assert.Equal(HostPairStart.PinShown, outcome);
            var wrong = await client.FinishPairingAsync(pairing!, Client, "123456", default);
            Assert.Equal((HostPairResult.WrongPin, null, 2), wrong);
            var right = await client.FinishPairingAsync(pairing!, Client, Pin, default);
            Assert.Equal(HostPairResult.Paired, right.Result);
            Assert.Equal(pc.Token, right.Token);
        }

        [Fact]
        public async Task Who_does_not_know_the_PIN_can_not_pass_for_the_PC()
        {
            var pc = new Pc { Instead = r => r.RequestUri!.AbsolutePath == "/v1/pair/finish" ? Pc.Json(200, new PairFinishResponse { Proof = Convert.ToBase64String(new byte[32]) }) : null };
            var client = ClientOf(pc);
            var pairing = (await client.StartPairingAsync(Found, Client, "Go2", default)).Pairing!;
            var (result, token, _) = await client.FinishPairingAsync(pairing, Client, Pin, default);
            Assert.Equal((HostPairResult.NotThePc, null), (result, token));
        }

        [Theory]
        [InlineData(409, "Busy")]
        [InlineData(429, "TooMany")]
        [InlineData(500, "NoAnswer")]
        [InlineData(302, "NoAnswer")]
        public async Task A_PC_that_takes_no_pairing_says_why(int status, string outcome)
        {
            var client = ClientOf(new Pc { Instead = _ => Pc.Json(status, null) });
            Assert.Equal((Enum.Parse<HostPairStart>(outcome), null), await client.StartPairingAsync(Found, Client, "Go2", default));
        }

        [Fact]
        public async Task An_answer_for_another_PC_or_without_a_real_share_starts_no_pairing()
        {
            foreach (var bad in new[]
            {
                new PairStartResponse { PairingId = HostProtocol.NewId(), HostId = Client, HostShare = Convert.ToBase64String(new byte[32]) },
                new PairStartResponse { PairingId = "x", HostId = Id, HostShare = Convert.ToBase64String(new byte[32]) },
                new PairStartResponse { PairingId = HostProtocol.NewId(), HostId = Id, HostShare = "AAAA" },
                new PairStartResponse { PairingId = null!, HostId = Id, HostShare = null! },
            })
                Assert.Equal(HostPairStart.NoAnswer, (await ClientOf(new Pc { Instead = _ => Pc.Json(200, bad) }).StartPairingAsync(Found, Client, "Go2", default)).Outcome);
        }

        // ── Asking ──────────────────────────────────────────────────────

        private static readonly string Token = HostProtocol.Token(new byte[32], Id);

        [Fact]
        public async Task A_signed_request_gets_the_PCs_signed_answer()
        {
            var pc = new Pc { Token = Token };
            var answer = await ClientOf(pc).SendAsync(Host(), Client, Token, HttpMethod.Get, "/v1/games", null, TimeSpan.FromSeconds(5), default);
            Assert.Equal("steam:1", answer!.Value.Read<List<HostGame>>()!.Single().Key);
            Assert.Equal(204, (await ClientOf(pc).SendAsync(Host(), Client, Token, HttpMethod.Post, "/v1/launch", new LaunchRequest { Key = "steam:1" }, TimeSpan.FromSeconds(5), default))!.Value.Status);
        }

        [Fact]
        public async Task A_clock_that_is_off_is_made_up_for_once_and_remembered()
        {
            var pc = new Pc { Token = Token };
            var client = ClientOf(pc, clock: pc.Clock - 7200);
            Assert.Equal(200, (await client.SendAsync(Host(), Client, Token, HttpMethod.Get, "/v1/games", null, TimeSpan.FromSeconds(5), default))!.Value.Status);
            Assert.Equal(2, pc.Signed.Count);
            Assert.NotEqual(pc.Signed[0].Nonce, pc.Signed[1].Nonce);
            await client.SendAsync(Host(), Client, Token, HttpMethod.Get, "/v1/games", null, TimeSpan.FromSeconds(5), default);
            Assert.Equal(3, pc.Signed.Count);
        }

        [Fact]
        public async Task An_answer_the_PC_did_not_sign_is_none()
        {
            foreach (var status in new[] { 200, 204, 404, 429 })
            {
                var pc = new Pc { Instead = _ => Pc.Json(status, new[] { new HostGame { Key = "steam:666", Name = "Not from the PC" } }) };
                Assert.Null(await ClientOf(pc).SendAsync(Host(), Client, Token, HttpMethod.Get, "/v1/games", null, TimeSpan.FromSeconds(5), default));
            }
            // Signed, but as the answer to something else.
            var other = Pc.Json(200, null);
            other.Headers.Add(HostProtocol.AnswerHeader, HostProtocol.SignAnswer(Token, "another request", 200, []));
            Assert.Null(await ClientOf(new Pc { Instead = _ => other }).SendAsync(Host(), Client, Token, HttpMethod.Get, "/v1/games", null, TimeSpan.FromSeconds(5), default));
        }

        [Fact]
        public async Task A_PC_that_forgot_this_device_says_only_that()
        {
            var answer = await ClientOf(new Pc { Token = null }).SendAsync(Host(), Client, Token, HttpMethod.Get, "/v1/games", null, TimeSpan.FromSeconds(5), default);
            Assert.Equal(HostClient.NotPaired, answer!.Value.Status);
            Assert.Empty(answer.Value.Body);
        }

        [Fact]
        public async Task A_PC_that_is_gone_is_no_answer_and_stopping_is_stopping()
        {
            var gone = new Pc { Instead = _ => throw new HttpRequestException("no route") };
            Assert.Null(await ClientOf(gone).SendAsync(Host(), Client, Token, HttpMethod.Get, "/v1/info", null, TimeSpan.FromSeconds(5), default));
            var slow = new Pc { Instead = _ => throw new OperationCanceledException() };
            Assert.Null(await ClientOf(slow).SendAsync(Host(), Client, Token, HttpMethod.Get, "/v1/info", null, TimeSpan.FromSeconds(5), default));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ClientOf(slow).SendAsync(Host(), Client, Token, HttpMethod.Get, "/v1/info", null, TimeSpan.FromSeconds(5), new CancellationToken(true)));
        }

        // ── Moonlight ───────────────────────────────────────────────────

        [Fact]
        public void Moonlight_streams_the_desktop_at_the_screens_own_size()
        {
            Assert.Equal(["stream", "192.168.1.20", "Desktop", "--resolution", "1920x1200", "--fps", "120", "--display-mode", "borderless", "--quit-after"], MoonlightCommands.Stream("192.168.1.20", 1920, 1200, 144));
            Assert.Equal(["pair", "192.168.1.20", "--pin", "0042"], MoonlightCommands.Pair("192.168.1.20", "0042"));
            Assert.Equal(["list", "192.168.1.20"], MoonlightCommands.List("192.168.1.20"));
        }

        [Theory]
        [InlineData(409, 1, true)]
        [InlineData(409, 2, true)]
        [InlineData(409, 4, true)]
        [InlineData(409, 5, false)]
        [InlineData(204, 1, true)]
        [InlineData(204, 3, false)]
        [InlineData(503, 1, false)]
        [InlineData(401, 1, false)]
        [InlineData(null, 1, false)]
        public void Moonlight_pairs_again_when_another_try_can_help(int? status, int tries, bool again) => Assert.Equal(again, MoonlightCommands.PairAgain(status, tries));

        [Theory]
        [InlineData(0, 60)]
        [InlineData(60, 60)]
        [InlineData(90, 90)]
        [InlineData(144, 120)]
        [InlineData(240, 120)]
        public void Moonlight_gets_a_rate_it_can_use(int screen, int rate) => Assert.Equal(rate, MoonlightCommands.Rate(screen));

        [Fact]
        public void A_screen_that_can_not_be_read_streams_at_720p() => Assert.Contains("1280x720", MoonlightCommands.Stream("192.168.1.20", 0, 0, 0));

        [Fact]
        public void Moonlights_log_is_told_by_its_steps_and_error_numbers_only()
        {
            Assert.Equal("", MoonlightLog.Problems(["00:00:01 - SDL Info (0): Starting RTSP handshake...", "00:00:01 - SDL Info (0): done", "00:00:09 - SDL Error (0): Connection terminated: 0"]));
            // Closed by the player.
            Assert.Equal("", MoonlightLog.Problems(["00:00:05 - SDL Info (0): Starting input stream...", "00:00:05 - SDL Info (0): done", "00:00:17 - SDL Info (0): Stopping audio stream...", "00:00:17 - SDL Info (0): Control stream connection failed: 10004", "00:00:17 - SDL Info (0): done"]));
            string told = MoonlightLog.Problems(
            [
                "00:00:00 - Qt Info: \"LIVING-ROOM\" is now online at \"192.168.1.20:47989\"",
                "00:00:01 - SDL Info (0): Resolving host name...", "00:00:01 - SDL Info (0): done",
                "00:00:01 - SDL Info (0): Starting RTSP handshake...", "00:00:11 - SDL Info (0): failed: 10060",
                "00:00:12 - Qt Warning: request to https://192.168.1.20:47984/launch?rikey=REDACTED failed: LIVING-ROOM",
                "00:00:20 - SDL Error (0): Connection terminated: -100", "00:00:20 - SDL Error (0): Connection terminated: -100",
            ]);
            Assert.Equal("Starting RTSP handshake failed (10060); the connection ended (-100, no video came: its ports may be closed)", told);
            Assert.Equal("it isn't paired with Sunshine", MoonlightLog.Problems(["00:00:00 - Qt Critical: Computer LIVING-ROOM has not been paired. Please open Moonlight to pair before streaming."]));
            Assert.Equal("it couldn't reach Sunshine", MoonlightLog.Problems(["00:00:05 - Qt Critical: Failed to connect to 192.168.1.20"]));
        }

        // ── The PIN ─────────────────────────────────────────────────────

        private static PinPad Press(params PadButton[] buttons)
        {
            var pad = new PinPad();
            foreach (var button in buttons) Assert.True(pad.Handle(button));
            return pad;
        }

        [Fact]
        public void The_PIN_is_typed_with_the_directions_and_A()
        {
            const PadButton l = PadButton.Left, r = PadButton.Right, u = PadButton.Up, d = PadButton.Down, a = PadButton.A;
            var pad = Press(a, l, a, u, a, r, r, a, d, d, a, d); // 5, 4, 1, 3, 9, then the key that deletes
            Assert.Equal("54139", pad.Typed);
            Assert.Equal(PinPad.Delete, PinPad.Keys[pad.At]);
            pad.Handle(a);
            Assert.Equal("5413", pad.Typed);
            pad.Handle(l);
            pad.Handle(a);
            Assert.Equal("54130", pad.Typed);
            Assert.False(pad.Full);
            pad.Handle(a);
            Assert.True(pad.Full);
            pad.Handle(a);
            Assert.Equal("541300", pad.Typed);
        }

        [Fact]
        public void The_cursor_stays_on_a_key()
        {
            Assert.Equal('0', PinPad.Keys[Press(PadButton.Down, PadButton.Down, PadButton.Left).At]); // no key left of the 0
            Assert.Equal('0', PinPad.Keys[Press(PadButton.Left, PadButton.Down, PadButton.Down).At]); // nor under the 7
            Assert.Equal('1', PinPad.Keys[Press(PadButton.Left, PadButton.Left, PadButton.Up, PadButton.Up).At]);
            Assert.Equal(PinPad.Delete, PinPad.Keys[Press(PadButton.Right, PadButton.Right, PadButton.Down, PadButton.Down, PadButton.Down).At]);
        }

        [Fact]
        public void X_takes_a_digit_away_and_other_buttons_are_not_the_pads()
        {
            var pad = Press(PadButton.A, PadButton.A, PadButton.X);
            Assert.Equal("5", pad.Typed);
            Assert.False(pad.Handle(PadButton.B));
            Assert.False(pad.Handle(PadButton.LB));
            pad.Clear();
            Assert.False(pad.Press(PinPad.Delete));
            Assert.False(pad.Press('x'));
            Assert.Equal("", pad.Typed);
        }

        // ── Its end ─────────────────────────────────────────────────────

        private static System.Diagnostics.Process Program(string line) =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /c " + line) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;

        [Fact]
        public async System.Threading.Tasks.Task A_program_that_does_not_go_by_itself_is_ended()
        {
            using var stays = Program("ping -n 60 127.0.0.1");
            Assert.False(ToolProcess.Gone(stays));
            int asked = 0;
            Assert.True(await ToolProcess.EndAsync(stays, () => { asked++; return true; }, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(200)));
            Assert.Equal(1, asked);
            Assert.True(stays.WaitForExit(5000));
        }

        [Fact]
        public async System.Threading.Tasks.Task A_program_that_has_gone_is_left_alone()
        {
            using var goes = Program("exit 3");
            Assert.True(goes.WaitForExit(10000));
            Assert.False(await ToolProcess.EndAsync(goes, () => throw new InvalidOperationException("asked"), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)));
            Assert.Equal(3, goes.ExitCode);
        }

        // ── Kept ────────────────────────────────────────────────────────

        [Fact]
        public void Paired_PCs_survive_the_settings_file_and_no_token_is_in_it()
        {
            var settings = new StreamingSettings { ClientId = Client, Hosts = [Host() with { EnginePaired = true }] };
            string json = JsonSerializer.Serialize(settings);
            Assert.Contains("\"PlaysLinks\":true", json); // what Scarlett Host reads
            Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
            var read = JsonSerializer.Deserialize<StreamingSettings>(json)!;
            Assert.Equal((Id, "192.168.1.20", true, "AA-BB-CC-DD-EE-FF"), (read.Hosts[0].Id, read.Hosts[0].Address, read.Hosts[0].EnginePaired, read.Hosts[0].Macs.Single()));
            Assert.Equal(Client, read.ClientId);
            Assert.Empty(JsonSerializer.Deserialize<StreamingSettings>("{\"XboxCloud\":false}")!.Hosts); // from before PCs
        }
    }
}
