using Scarlett.Services.Streaming;
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Fixed answers for fixed inputs. This file is the same in Scarlett and in Scarlett Host, as the three files it tests
    /// are (HostProtocol.cs, PinExchange.cs, PlayRoutes.cs): a change made to one side only fails the other's tests.
    /// </summary>
    public sealed class ProtocolTests
    {
        private static readonly string HostId = string.Concat(Enumerable.Repeat("aa", 16)), ClientId = string.Concat(Enumerable.Repeat("bb", 16)),
            PairingId = string.Concat(Enumerable.Repeat("0f", 16));

        private static byte[] Hex(string hex) => Convert.FromHexString(hex);

        private static ECDiffieHellman Key(string scalar) =>
            ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = Hex(scalar) });

        private const string ScalarA = "37574cfbf1b95ff6a8e2d7be462d4d01e6dde2618f34f4de9df869b24f532c5d",
            ScalarB = "e5672fc9eb4e721f41d80181ec4c9fd9886668acc48024d33c82bb102aecba52";

        // ── The PIN exchange against the published vectors ──────────────

        [Theory]
        [InlineData("", "f871caad25ea3b59c16cf87c1894902f7e7b2c822c3d3f73596c5ace8ddd14d1")]
        [InlineData("abc", "fc3f5d734e8dce41ddac49f47dd2b8a57257522a865c124ed02b92b5237befa4")]
        public void APointIsFoundAsRfc9380Says(string message, string x) =>
            Assert.Equal(x, PinExchange.Encode(Encoding.ASCII.GetBytes(message), Encoding.ASCII.GetBytes("QUUX-V01-CS02-with-P256_XMD:SHA-256_SSWU_NU_"))
                .X.ToString("x64")[^64..]);

        [Fact]
        public void TheExchangeGivesWhatTheCPaceDraftSays()
        {
            byte[] context = Hex("0b415f696e69746961746f720b425f726573706f6e646572"), session = Hex("34b36454cab2e7842c389f7d88ecb7df");

            Assert.Equal("39bff2b051701594d3e9c7e93be9213af15db42214dfc4f7ee929a6697f774d7",
                PinExchange.Generator(Encoding.ASCII.GetBytes("Password"), context, session).X.ToString("x64")[^64..]);
            using var a = PinExchange.Start("Password", context, session, Key(ScalarA));
            using var b = PinExchange.Start("Password", context, session, Key(ScalarB));
            Assert.Equal("cf55f0a53a1b4c43002e1be8171f42737cf20b7cd6177b901ef962c2e2d486b2", Convert.ToHexString(a.Share).ToLowerInvariant());
            Assert.Equal("6f538f9b8eb4e628bcace0fbba7d36fea44e98334d233c22101a2f28eb3afc1a", Convert.ToHexString(b.Share).ToLowerInvariant());
        }

        // ── Fixed answers both programs give ────────────────────────────

        [Fact]
        public void TheProtocolGivesTheSameAnswersInBothPrograms()
        {
            using var host = HostProtocol.Exchange("042917", PairingId, HostId, ClientId, Key(ScalarA));
            using var client = HostProtocol.Exchange("042917", PairingId, HostId, ClientId, Key(ScalarB));
            Assert.Equal("rhM6ZzUBInT6hQqqgUoPFZSoYv9u+k4VL6Sz3BePQ1I=", Convert.ToBase64String(host.Share));
            Assert.Equal("BjwcdztRPIH7npb/4DZacOE52MoEiuTZ1qRwGWt2rZI=", Convert.ToBase64String(client.Share));
            Assert.Equal("FCF79262AC210C9CAD12DAE1A77C7A765345B5933E0DBC9071444E21F8E60482", Convert.ToHexString(host.Finish(client.Share, first: true)!));
            Assert.Equal("FCF79262AC210C9CAD12DAE1A77C7A765345B5933E0DBC9071444E21F8E60482", Convert.ToHexString(client.Finish(host.Share, first: false)!));

            var secret = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
            var token = HostProtocol.Token(secret, "p1");
            Assert.Equal("qJ1b3eLGOVm9O0gO+/mkqJaG5yuO3bzEC5QLRxg4jAo=", HostProtocol.ClientProof(secret, "p1"));
            Assert.Equal("64Y7bm3nbY9ApBugryLV/RwnWokHlUtTD1PQKWHsbCs=", HostProtocol.HostProof(secret, "p1"));
            Assert.Equal("ptN1L4qQYxGDO2759U3RsEYzJWUIY3w6bECSBuN+pWo=", token);
            var signature = HostProtocol.SignRequest(token, "POST", "/v1/launch", 1800000000, "bm9uY2U=", Encoding.UTF8.GetBytes("{\"key\":\"steam:1030300\"}"));
            Assert.Equal("CgnXlIXC3/1SlnMZDcFmLOwSOXqKXTWevyqDaLNxyx4=", signature);
            Assert.Equal("e6seXbFA6WMv4kduScAGm+kXW3wscb2S7HVYyeoA1Ks=", HostProtocol.SignAnswer(token, signature, 204, null));
            Assert.Equal((1, 47630, 47631, "SCARLETT-HOST? 1"), (HostProtocol.Version, HostProtocol.DiscoveryPort, HostProtocol.ApiPort, HostProtocol.Probe));
        }

        // ── What the PIN exchange is for ────────────────────────────────

        [Fact]
        public void AnotherPinPairingOrDeviceGivesAnotherSecret()
        {
            using var host = HostProtocol.Exchange("042917", PairingId, HostId, ClientId);
            byte[] Secret(string pin, string pairing, string hostId, string clientId)
            {
                using var other = HostProtocol.Exchange(pin, pairing, hostId, clientId);
                var theirs = host.Finish(other.Share, first: true)!;
                var ours = other.Finish(host.Share, first: false)!;
                return theirs.SequenceEqual(ours) ? theirs : [];
            }

            Assert.NotEmpty(Secret("042917", PairingId, HostId, ClientId));
            Assert.Empty(Secret("042918", PairingId, HostId, ClientId));
            Assert.Empty(Secret("042917", HostId, HostId, ClientId));
            Assert.Empty(Secret("042917", PairingId, ClientId, ClientId));
            Assert.Empty(Secret("042917", PairingId, HostId, HostId));
        }

        /// <summary>
        /// The attack the first version was open to. Somebody between the two answers the handheld as the PC, gets its proof,
        /// and tries PINs against it. Knowing their own scalar, they can only have started at one PIN's point: with any other
        /// PIN, what they'd have to compute is as hard as Diffie-Hellman itself. So of all PINs tried afterwards, only the
        /// one they bet on beforehand can fit.
        /// </summary>
        [Fact]
        public void TheOneInTheMiddleCanTryOnlyThePinTheyBetOn()
        {
            const string right = "042917";
            using var fake = HostProtocol.Exchange("111111", PairingId, HostId, ClientId);
            using var handheld = HostProtocol.Exchange(right, PairingId, HostId, ClientId);
            var proof = HostProtocol.ClientProof(handheld.Finish(fake.Share, first: false)!, PairingId);

            // Everything they know, for the PIN they bet on: it doesn't fit. And there is no PIN left in what they compute:
            // the same scalar with the right PIN's point has another share than the one they had to send before.
            Assert.False(HostProtocol.Same(proof, HostProtocol.ClientProof(fake.Finish(handheld.Share, first: true)!, PairingId)));
            using var scalar = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var one = PinExchange.Start("111111", [1], [2], scalar).Share;
            Assert.NotEqual(one, PinExchange.Start(right, [1], [2], scalar).Share);
        }

        [Fact]
        public void WhatIsntAPointOfTheCurveIsRefused()
        {
            using var side = HostProtocol.Exchange("042917", PairingId, HostId, ClientId);
            Assert.Null(side.Finish([], first: true));
            Assert.Null(side.Finish(new byte[31], first: true));
            Assert.Null(side.Finish(Enumerable.Repeat((byte)0xFF, 32).ToArray(), first: true)); // not below the prime
            int refused = 0;
            for (byte i = 0; i < 32; i++)
            {
                var x = new byte[32];
                x[31] = i;
                if (side.Finish(x, first: true) == null) refused++;
            }
            Assert.InRange(refused, 1, 31); // about half of all numbers are the x of no point
        }

        // ── The other pieces ────────────────────────────────────────────

        [Fact]
        public void TheEnginesPinIsReadableOnlyWithTheToken()
        {
            string token = Convert.ToBase64String(new byte[32]), other = Convert.ToBase64String(Enumerable.Repeat((byte)1, 32).ToArray());
            var sealedPin = HostProtocol.SealPin(token, "0427");

            Assert.DoesNotContain("0427", sealedPin);
            Assert.NotEqual(sealedPin, HostProtocol.SealPin(token, "0427"));
            Assert.Equal("0427", HostProtocol.OpenPin(token, sealedPin));
            Assert.Null(HostProtocol.OpenPin(other, sealedPin));
            Assert.Null(HostProtocol.OpenPin(token, "0427"));
            Assert.Null(HostProtocol.OpenPin(token, null));
            Assert.Null(HostProtocol.OpenPin(token, HostProtocol.SealPin(token, "a\"&b")));
        }

        [Fact]
        public void PinsAndIdsHaveTheirShape()
        {
            for (int i = 0; i < 50; i++)
            {
                Assert.True(HostProtocol.NewPin() is { Length: 6 } pin && pin.All(char.IsAsciiDigit));
                Assert.True(HostProtocol.IsEnginePin(HostProtocol.NewEnginePin()));
                Assert.True(HostProtocol.IsId(HostProtocol.NewId()));
            }
            Assert.False(HostProtocol.IsId("../host"));
            Assert.False(HostProtocol.IsId(null));
        }

        [Theory]
        [InlineData("AA-BB-CC-DD-EE-FF", true)]
        [InlineData("aa:bb:cc:dd:ee:ff", true)]
        [InlineData("AABBCCDDEEFF", true)]
        [InlineData("AA-BB-CC-DD-EE", false)]
        [InlineData("AA-BB-CC-DD-EE-FG", false)]
        [InlineData(null, false)]
        public void HardwareAddressesAreRead(string? mac, bool valid) =>
            Assert.Equal(valid ? new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF } : null, HostProtocol.ParseMac(mac));

        [Fact]
        public void AMagicPacketIsSixFfsAndTheAddressSixteenTimes()
        {
            var mac = new byte[] { 1, 2, 3, 4, 5, 6 };
            var packet = HostProtocol.MagicPacket(mac);
            Assert.Equal(102, packet.Length);
            Assert.All(packet[..6], b => Assert.Equal(0xFF, b));
            for (int i = 0; i < 16; i++) Assert.Equal(mac, packet[(6 + i * 6)..(12 + i * 6)]);
        }

        [Theory]
        [InlineData("scarlett://play/steam%3A1030300", "steam:1030300")]
        [InlineData("scarlett://play/steam:1030300", "steam:1030300")]
        [InlineData("SCARLETT://PLAY/steam:1030300/", "steam:1030300")]
        [InlineData("scarlett://play/", null)]
        [InlineData("scarlett://library/steam:1", null)]
        [InlineData("scarlett://", null)]
        [InlineData("https://play/steam:1", null)]
        [InlineData("scarlett://play/a%0Ab", null)]
        public void APlayLinkNamesItsGame(string link, string? key) => Assert.Equal(key, StreamLinks.PlayKey(new Uri(link)));

        [Fact]
        public void AnyLibraryKeySurvivesItsPlayLink()
        {
            foreach (var key in new[] { "steam:1030300", "xbox:Contoso.Game_8wekyb3d8bbwe!App", "epic:Fortnite", "manual:C:\\Games\\Ori & co\\ori.exe", "gog:1207664663" })
                Assert.Equal(key, StreamLinks.PlayKey(new Uri(StreamLinks.PlayLink(key))));
            Assert.Null(StreamLinks.PlayKey(new Uri(StreamLinks.PlayLink(new string('x', 201)))));
        }
    }
}
