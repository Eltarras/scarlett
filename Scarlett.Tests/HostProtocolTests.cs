using Scarlett.Services.Streaming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class HostProtocolTests
    {
        [Fact]
        public void PairingGivesBothSidesTheSameTokenWithoutSendingIt()
        {
            using var handheld = HostProtocol.NewKey();
            using var host = HostProtocol.NewKey();
            const string pairing = "p1", pin = "042917";

            var handheldSecret = HostProtocol.Shared(handheld, HostProtocol.PublicKey(host));
            var hostSecret = HostProtocol.Shared(host, HostProtocol.PublicKey(handheld));

            Assert.Equal(handheldSecret, hostSecret);
            // The host checks the handheld's proof, and the handheld the host's: each needs the PIN and the shared secret.
            Assert.True(HostProtocol.Same(HostProtocol.ClientProof(handheldSecret, pairing, pin), HostProtocol.ClientProof(hostSecret, pairing, pin)));
            Assert.False(HostProtocol.Same(HostProtocol.ClientProof(handheldSecret, pairing, "000000"), HostProtocol.ClientProof(hostSecret, pairing, pin)));
            Assert.NotEqual(HostProtocol.ClientProof(hostSecret, pairing, pin), HostProtocol.HostProof(hostSecret, pairing, pin));
            Assert.Equal(HostProtocol.Token(handheldSecret, pairing, pin), HostProtocol.Token(hostSecret, pairing, pin));
        }

        [Fact]
        public void AnEavesdropperWithTheProofButNotTheSecretGetsADifferentToken()
        {
            using var a = HostProtocol.NewKey();
            using var b = HostProtocol.NewKey();
            using var stranger = HostProtocol.NewKey();
            var real = HostProtocol.Shared(a, HostProtocol.PublicKey(b));
            var guessed = HostProtocol.Shared(stranger, HostProtocol.PublicKey(b));

            Assert.NotEqual(HostProtocol.Token(real, "p", "123456"), HostProtocol.Token(guessed, "p", "123456"));
        }

        /// <summary>
        /// Fixed answers for fixed inputs. Scarlett and Scarlett Host each keep a copy of HostProtocol.cs and this same test:
        /// a change to one copy that the other lacks fails here.
        /// </summary>
        [Fact]
        public void TheProtocolGivesTheSameAnswersInBothPrograms()
        {
            var shared = new byte[32];
            for (int i = 0; i < 32; i++) shared[i] = (byte)i;
            var token = HostProtocol.Token(shared, "p1", "042917");

            Assert.Equal("gUhAnG4jdHgh3dw7QHe2Vvm7zMCb7lqFgrXvJOm7RKI=", HostProtocol.ClientProof(shared, "p1", "042917"));
            Assert.Equal("SeXSlW73088cwp3/7PyIPe06FEKjMzseooQ9v8BYEE0=", HostProtocol.HostProof(shared, "p1", "042917"));
            Assert.Equal("qRk7u8Is4RG2s9aEAzHWF+C9HAKjCdwd0KMOsIJwYgo=", token);
            Assert.Equal("Bsa+p9znNKNOiYOt0DkGHYh5UiD62zaT22JT9WDXed8=", HostProtocol.SignRequest(token, "POST", "/v1/launch", 1800000000,
                System.Text.Encoding.UTF8.GetBytes("{\"key\":\"steam:1030300\"}")));
            Assert.Equal((1, 47630, 47631, "SCARLETT-HOST? 1"), (HostProtocol.Version, HostProtocol.DiscoveryPort, HostProtocol.ApiPort, HostProtocol.Probe));
        }

        [Fact]
        public void MoonlightPairsWithAFourDigitPinAndStreamsTheDesktop()
        {
            for (int i = 0; i < 50; i++) Assert.True(HostProtocol.IsEnginePin(HostProtocol.NewEnginePin()));
            Assert.False(HostProtocol.IsEnginePin("12345"));
            Assert.False(HostProtocol.IsEnginePin("12a4"));
            Assert.Equal("pair \"192.168.1.20\" --pin 0427", MoonlightCommands.Pair("192.168.1.20", "0427"));
            Assert.Equal("stream \"192.168.1.20\" \"Desktop\" --display-mode fullscreen", MoonlightCommands.Stream("192.168.1.20"));
        }

        [Fact]
        public void PinsAreSixDigits()
        {
            for (int i = 0; i < 50; i++)
            {
                var pin = HostProtocol.NewPin();
                Assert.Equal(6, pin.Length);
                Assert.True(pin.All(char.IsDigit));
            }
        }

        [Fact]
        public void ASignedRequestIsCheckedForItsTokenBodyAndTime()
        {
            var token = Convert.ToBase64String(Encoding.UTF8.GetBytes("a token of thirty-two bytes, ok!"));
            var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
            var body = Encoding.UTF8.GetBytes("""{"key":"steam:1030300"}""");
            var signature = HostProtocol.SignRequest(token, "post", "/v1/launch", now.ToUnixTimeSeconds(), body);
            string time = now.ToUnixTimeSeconds().ToString();

            Assert.True(HostProtocol.Verify(token, "POST", "/v1/launch", time, signature, body, now.AddSeconds(30)));
            Assert.False(HostProtocol.Verify(token, "POST", "/v1/launch", time, signature, Encoding.UTF8.GetBytes("{}"), now));
            Assert.False(HostProtocol.Verify(token, "POST", "/v1/games", time, signature, body, now));
            Assert.False(HostProtocol.Verify(token, "POST", "/v1/launch", time, signature, body, now.AddMinutes(5)));
            Assert.False(HostProtocol.Verify(token, "POST", "/v1/launch", "soon", signature, body, now));
            Assert.False(HostProtocol.Verify(token, "POST", "/v1/launch", time, null, body, now));
            var other = Convert.ToBase64String(Encoding.UTF8.GetBytes("another token, also 32 bytes...!"));
            Assert.False(HostProtocol.Verify(other, "POST", "/v1/launch", time, signature, body, now));
        }

        [Theory]
        [InlineData("AA-BB-CC-DD-EE-FF")]
        [InlineData("aa:bb:cc:dd:ee:ff")]
        [InlineData("AABBCCDDEEFF")]
        public void HardwareAddressesAreReadInTheUsualForms(string mac) =>
            Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF }, HostProtocol.ParseMac(mac));

        [Theory]
        [InlineData("AA-BB-CC-DD-EE")]
        [InlineData("AA/BB/CC/DD/EE/FF")]
        [InlineData(null)]
        public void OtherTextIsNoAddress(string? mac) => Assert.Null(HostProtocol.ParseMac(mac));

        [Fact]
        public void TheMagicPacketRepeatsTheAddressSixteenTimes()
        {
            var mac = new byte[] { 1, 2, 3, 4, 5, 6 };
            var packet = HostProtocol.MagicPacket(mac);

            Assert.Equal(102, packet.Length);
            Assert.All(packet.Take(6), b => Assert.Equal(0xFF, b));
            Assert.Equal(mac, packet.Skip(6 + 15 * 6).ToArray());
        }

        private static PairedHost Host(string id, params HostGame[] games)
        {
            var host = new PairedHost { Id = id, Name = id };
            host.Games.AddRange(games);
            return host;
        }

        [Fact]
        public void AHostsGameMatchesByKeyThenProductThenName()
        {
            var games = new[]
            {
                new HostGame { Key = "epic:fn", Name = "Fortnite" },
                new HostGame { Key = "xbox:fh5", Name = "Forza Horizon 5 (PC)", StoreIds = { "9NKX70BBCDRN" } },
                new HostGame { Key = "steam:1030300", Name = "Hollow Knight: Silksong" },
            };

            Assert.Equal("steam:1030300", HostProtocol.Find(games, new StreamTitle("Silksong", new[] { "steam:1030300" }, Array.Empty<string>()))!.Key);
            Assert.Equal("xbox:fh5", HostProtocol.Find(games, new StreamTitle("Forza Horizon 5", Array.Empty<string>(), new[] { "9NKX70BBCDRN" }))!.Key);
            Assert.Equal("epic:fn", HostProtocol.Find(games, new StreamTitle("FORTNITE", new[] { "steam:none" }, Array.Empty<string>()))!.Key);
            Assert.Null(HostProtocol.Find(games, new StreamTitle("Hades", Array.Empty<string>(), Array.Empty<string>())));
        }

        [Fact]
        public void AHostWithTheGameIsDetectedWhenItAnswersAndWorthTryingWhenAsleep()
        {
            var hosts = new[] { Host("desk", new HostGame { Key = "steam:1", Name = "Hades" }), Host("den", new HostGame { Key = "steam:2", Name = "Other" }) };
            var title = new StreamTitle("Hades", new[] { "steam:1" }, Array.Empty<string>());

            var awake = Assert.Single(HostProtocol.Routes(title, hosts, new HashSet<string> { "desk", "den" }, true));
            Assert.Equal(RouteReach.Detected, awake.Reach);
            Assert.Equal("steam:1", awake.TitleRef);
            Assert.Equal(RouteReach.Attemptable, Assert.Single(HostProtocol.Routes(title, hosts, new HashSet<string>(), true)).Reach);
            Assert.Empty(HostProtocol.Routes(title, hosts, new HashSet<string> { "desk" }, false));
        }
    }
}
