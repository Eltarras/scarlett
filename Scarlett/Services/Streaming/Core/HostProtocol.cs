using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Scarlett.Services.Streaming
{
    // The protocol between Scarlett (on the handheld) and Scarlett Host (on a gaming PC). This file, PinExchange.cs and
    // PlayRoutes.cs are shared word for word by both programs, with the same fixed test vectors: a change here is a change
    // to both.
    //
    //   Finding hosts   UDP broadcast of "SCARLETT-HOST? 1" to port 47630; each host answers with a HostAnnouncement (JSON).
    //   Its API         HTTP on the port it announces (47631 by default), under /v1/, on the local network only.
    //   Pairing         Once per handheld. The handheld asks (pair/start); the host shows a six-digit PIN on its screen and
    //                   answers with its share of the PIN exchange (PinExchange.cs). The player enters the PIN on the
    //                   handheld, which sends its own share and a proof that it reached the same secret (pair/finish); the
    //                   host answers with its proof. Both derive the same token from the secret; it never crosses the
    //                   network, and neither does anything a PIN could be tried against afterwards.
    //   Requests        After pairing, each request is signed with the token (SignRequest) with its time and a random value:
    //                   the host takes only recent ones, once each. It signs its answers to them too (SignAnswer), so what
    //                   the handheld learns (games, a new address) is really from the PC it paired with. A signed request
    //                   whose time is off is answered with the host's own time, and the handheld asks once more with that.
    //                   Requests and answers are not encrypted: who listens on the network can read which games there are.
    //   The picture     Sunshine on the host (which Scarlett Host installs and sets up) and Moonlight on the handheld
    //                   (which Scarlett downloads). They pair once without the player: Moonlight starts pairing with a
    //                   PIN Scarlett picks, and Scarlett hands the host the same PIN (engine/pair, signed, the PIN itself
    //                   encrypted), which the host gives Sunshine. Moonlight then streams the host's Desktop, where the
    //                   game was started.
    //   Its display     A launch can say how big the handheld's screen is. The host then makes a display of that size, which
    //                   is the main one while the handheld streams, and answers which display is streamed (LaunchAnswer). For
    //                   as long as it is the handheld's own, the handheld says every few seconds that it is still there, and
    //                   at the end that it is over (stream); silence ends it too. A host from before this answers a launch
    //                   without a word about displays, and a handheld from before it gets no display of its own.

    /// <summary>
    /// What a host says about itself: in answer to a search and to anyone at GET /v1/info only who it is, and to a handheld
    /// it paired with everything.
    /// </summary>
    public sealed class HostAnnouncement
    {
        public int Protocol { get; set; } = HostProtocol.Version;
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Port { get; set; } = HostProtocol.ApiPort;
        public string Version { get; set; } = "";
        /// <summary>The host's network adapters' hardware addresses ("AA-BB-CC-DD-EE-FF"), to wake it over the network.</summary>
        public List<string> Macs { get; set; } = new();
        /// <summary>Scarlett is installed on the host and can start games for it.</summary>
        public bool Scarlett { get; set; }
        /// <summary>The program that streams the picture ("sunshine"), and whether it is installed, set up and running.</summary>
        public string? Engine { get; set; }
        public bool EngineReady { get; set; }
        /// <summary>The host has a driver that can play a controller to its games. Without one the handheld's does nothing there.</summary>
        public bool ControllerReady { get; set; }

        /// <summary>The part anyone on the network may see.</summary>
        public HostAnnouncement Public() => new() { Protocol = Protocol, Id = Id, Name = Name, Port = Port, Version = Version };
    }

    /// <summary>A game installed on the host, at GET /v1/games.</summary>
    public sealed class HostGame
    {
        /// <summary>The game's library key, as Scarlett writes it ("steam:1030300"): the same game here has the same key.</summary>
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>Microsoft Store product IDs of an Xbox copy.</summary>
        public List<string> StoreIds { get; set; } = new();
    }

    public sealed class PairStartRequest
    {
        public string ClientId { get; set; } = "";
        public string ClientName { get; set; } = "";
    }

    public sealed class PairStartResponse
    {
        public string PairingId { get; set; } = "";
        public string HostId { get; set; } = "";
        /// <summary>The host's share of the PIN exchange (32 bytes, base64).</summary>
        public string HostShare { get; set; } = "";
    }

    public sealed class PairFinishRequest
    {
        public string PairingId { get; set; } = "";
        /// <summary>The handheld's share, a new one for each PIN tried, and its proof.</summary>
        public string ClientShare { get; set; } = "";
        public string Proof { get; set; } = "";
    }

    public sealed class PairFinishResponse
    {
        public string Proof { get; set; } = "";
    }

    /// <summary>The answer to a wrong PIN (403): how many tries this pairing still has. Only to say it; nothing depends on it.</summary>
    public sealed class PairRefused
    {
        public int TriesLeft { get; set; }
    }

    /// <summary>The signed answer to a rightly signed request whose time is off (401): the host's own time (unix seconds).</summary>
    public sealed class HostClock
    {
        public long Time { get; set; }
    }

    public sealed class LaunchRequest
    {
        public string Key { get; set; } = "";
        /// <summary>What Moonlight will ask for: the size and rate of the handheld's screen. 0 from a Scarlett that doesn't say.</summary>
        public int Width { get; set; }
        public int Height { get; set; }
        public int Rate { get; set; }
        /// <summary>A new one for each start (<see cref="HostProtocol.NewId"/>), which the words about this stream then carry.</summary>
        public string Stream { get; set; } = "";
    }

    /// <summary>The answer (200) to a launch that said how big the screen is: which display is streamed. Without that it is 204.</summary>
    public sealed class LaunchAnswer
    {
        /// <summary>One of <see cref="StreamedDisplay"/>.</summary>
        public string Display { get; set; } = "";
    }

    /// <summary>Which display of the host is streamed, and why it isn't the handheld's own.</summary>
    public static class StreamedDisplay
    {
        /// <summary>One of the handheld's own. All the others are the host's normal screen: the player turned it off there, it was never installed, it couldn't be made.</summary>
        public const string Own = "own", Off = "off", Missing = "missing", Failed = "failed";
    }

    /// <summary>POST /v1/stream: the handheld is still there, or its stream is over. 204 while the display is its own, 410 when it isn't (any more).</summary>
    public sealed class StreamWord
    {
        public bool Over { get; set; }
        /// <summary>Which one, as its launch named it: the end of one stream can arrive after the start of the next, whose display stays.</summary>
        public string Stream { get; set; } = "";
    }

    /// <summary>POST /v1/engine/pair: the PIN Moonlight is pairing with (<see cref="HostProtocol.SealPin"/>), for the host to give Sunshine.</summary>
    public sealed class EnginePairRequest
    {
        public string SealedPin { get; set; } = "";
    }

    public static class HostProtocol
    {
        public const int Version = 1;
        public const int DiscoveryPort = 47630, ApiPort = 47631;
        public const string Probe = "SCARLETT-HOST? 1";
        public const string ClientHeader = "X-Scarlett-Client", TimeHeader = "X-Scarlett-Time", NonceHeader = "X-Scarlett-Nonce",
            SignatureHeader = "X-Scarlett-Signature", AnswerHeader = "X-Scarlett-Answer";
        /// <summary>How far apart the two clocks and a request's travel may be before a signed request is refused.</summary>
        public static readonly TimeSpan Skew = TimeSpan.FromMinutes(2);
        /// <summary>How often a handheld says that it still streams from its own display, and how long the host waits for that word.</summary>
        public static readonly TimeSpan StreamWordEvery = TimeSpan.FromSeconds(10), StreamWordLimit = TimeSpan.FromMinutes(1);
        public const int PinLength = 6;
        /// <summary>The program that streams the picture, as a host announces it, and what of it Moonlight streams.</summary>
        public const string Sunshine = "sunshine", StreamedApp = "Desktop";

        /// <summary>An ID of a host or a handheld: 32 lowercase hex digits, made once at random.</summary>
        public static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

        public static bool IsId(string? id) => id is { Length: 32 } && id.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

        // ── Pairing ─────────────────────────────────────────────────────

        /// <summary>A random PIN of <see cref="PinLength"/> digits, leading zeros kept.</summary>
        public static string NewPin() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);

        /// <summary>Starts one side's half of the PIN exchange for this pairing between this host and this handheld.</summary>
        public static PinExchange Exchange(string pin, string pairingId, string hostId, string clientId, ECDiffieHellman? key = null) =>
            PinExchange.Start(pin, Utf8($"scarlett-host {Version.ToString(CultureInfo.InvariantCulture)}\n{hostId}\n{clientId}"), Utf8(pairingId), key);

        public static string ClientProof(byte[] secret, string pairingId) => Mac(secret, "scarlett-pair-client|" + pairingId);

        public static string HostProof(byte[] secret, string pairingId) => Mac(secret, "scarlett-pair-host|" + pairingId);

        /// <summary>The token both sides keep after pairing: never sent, only used to sign and to encrypt.</summary>
        public static string Token(byte[] secret, string pairingId) => Mac(secret, "scarlett-token|" + pairingId);

        /// <summary>Compares two proofs without giving away, by the time it takes, how much of one matched.</summary>
        public static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Utf8(a), Utf8(b));

        /// <summary>Bytes sent as base64; null when they aren't that.</summary>
        public static byte[]? FromBase64(string? text)
        {
            if (text is not { Length: > 0 and <= 1024 }) return null;
            var bytes = new byte[text.Length];
            return Convert.TryFromBase64String(text, bytes, out int length) ? bytes[..length] : null;
        }

        // ── Signed requests, and their answers ──────────────────────────

        public static string NewNonce() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(12));

        /// <summary>A request's signature: the method, the path with its query, the time (unix seconds), a random value and the body's hash.</summary>
        public static string SignRequest(string token, string method, string pathAndQuery, long unixSeconds, string nonce, byte[]? body) =>
            Mac(Convert.FromBase64String(token), string.Join('\n', "request", method.ToUpperInvariant(), pathAndQuery,
                unixSeconds.ToString(CultureInfo.InvariantCulture), nonce, Hash(body)));

        /// <summary>The signature of an answer: the signature of the request it answers, the status and the body's hash.</summary>
        public static string SignAnswer(string token, string requestSignature, int status, byte[]? body) =>
            Mac(Convert.FromBase64String(token), string.Join('\n', "answer", requestSignature, status.ToString(CultureInfo.InvariantCulture), Hash(body)));

        // ── The PIN Moonlight and Sunshine pair with ────────────────────

        /// <summary>A Moonlight pairing PIN: four digits.</summary>
        public static string NewEnginePin() => RandomNumberGenerator.GetInt32(0, 10_000).ToString("D4", CultureInfo.InvariantCulture);

        public static bool IsEnginePin(string? pin) => pin is { Length: 4 } && pin.All(char.IsAsciiDigit);

        /// <summary>The PIN encrypted with a key from the token (AES-GCM: a random 12 bytes, the PIN, its tag; base64).</summary>
        public static string SealPin(string token, string pin)
        {
            var plain = Utf8(pin);
            var all = new byte[12 + plain.Length + 16];
            RandomNumberGenerator.Fill(all.AsSpan(0, 12));
            using var aes = new AesGcm(PinKey(token), 16);
            aes.Encrypt(all.AsSpan(0, 12), plain, all.AsSpan(12, plain.Length), all.AsSpan(12 + plain.Length));
            return Convert.ToBase64String(all);
        }

        /// <summary>The PIN again, or null when it wasn't encrypted with this token, or isn't one.</summary>
        public static string? OpenPin(string token, string? sealedPin)
        {
            if (FromBase64(sealedPin) is not { Length: 32 } all) return null;
            var plain = new byte[4];
            using var aes = new AesGcm(PinKey(token), 16);
            try { aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(12, 4), all.AsSpan(16), plain); }
            catch (CryptographicException) { return null; }
            var pin = Encoding.ASCII.GetString(plain);
            return IsEnginePin(pin) ? pin : null;
        }

        private static byte[] PinKey(string token) => HMACSHA256.HashData(Convert.FromBase64String(token), Utf8("scarlett-engine-pin"));

        private static string Mac(byte[] key, string text) => Convert.ToBase64String(HMACSHA256.HashData(key, Utf8(text)));

        private static string Hash(byte[]? body) => Convert.ToHexString(SHA256.HashData(body ?? Array.Empty<byte>()));

        private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

        // ── Waking a host ───────────────────────────────────────────────

        /// <summary>"AA-BB-CC-DD-EE-FF", "aa:bb:cc:dd:ee:ff" or "AABBCCDDEEFF" as six bytes; null otherwise.</summary>
        public static byte[]? ParseMac(string? mac)
        {
            if (mac == null) return null;
            var hex = new string(mac.Where(char.IsAsciiHexDigit).ToArray());
            return hex.Length == 12 && mac.All(c => char.IsAsciiHexDigit(c) || c is '-' or ':' or ' ') ? Convert.FromHexString(hex) : null;
        }

        /// <summary>A wake-on-LAN "magic packet": six 0xFF bytes, then the address sixteen times.</summary>
        public static byte[] MagicPacket(byte[] mac)
        {
            if (mac.Length != 6) throw new ArgumentException("A hardware address is six bytes.", nameof(mac));
            var packet = new byte[6 + 16 * 6];
            for (int i = 0; i < 6; i++) packet[i] = 0xFF;
            for (int i = 0; i < 16; i++) Buffer.BlockCopy(mac, 0, packet, 6 + i * 6, 6);
            return packet;
        }
    }
}
