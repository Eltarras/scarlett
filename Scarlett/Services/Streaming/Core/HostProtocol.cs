using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Scarlett.Services.Streaming
{
    // The protocol between Scarlett (on the handheld) and Scarlett Host (on a gaming PC). This file is shared word for word
    // by both programs: Scarlett Host keeps a copy, and a change here is a change to both.
    //
    //   Finding hosts   UDP broadcast of "SCARLETT-HOST? 1" to port 47630; each host answers with a HostAnnouncement (JSON).
    //   Its API         HTTP on the port it announces (47631 by default), under /v1/.
    //   Pairing         Once per handheld. Both sides make a P-256 key pair and exchange the public keys (pair/start); the
    //                   host shows a six-digit PIN on its screen, which the player enters on the handheld with the
    //                   controller (pair/finish). Each side proves it holds the shared secret and the PIN; both then derive
    //                   the same token, which never crosses the network.
    //   Requests        After pairing, each request is signed with the token (SignRequest): the host answers only signed,
    //                   recent requests from a handheld it paired with.
    //   The picture     Sunshine on the host (which Scarlett Host installs and sets up) and Moonlight on the handheld
    //                   (which Scarlett downloads). They pair once without the player: Moonlight starts pairing with a
    //                   PIN Scarlett picks, and Scarlett hands the host the same PIN (engine/pair, signed), which the
    //                   host gives Sunshine. Moonlight then streams the host's Desktop, where the game was started.

    /// <summary>What a host says about itself in answer to a search, and at GET /v1/info.</summary>
    public sealed class HostAnnouncement
    {
        public int Protocol { get; set; } = HostProtocol.Version;
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Port { get; set; } = HostProtocol.ApiPort;
        public string Version { get; set; } = "";
        /// <summary>The host's network adapters' hardware addresses ("AA-BB-CC-DD-EE-FF"), to wake it over the network.</summary>
        public List<string> Macs { get; set; } = new();
        /// <summary>Scarlett is installed on the host: games start through it there.</summary>
        public bool Scarlett { get; set; }
        /// <summary>The program that streams the picture ("sunshine"), and whether it is installed and running.</summary>
        public string? Engine { get; set; }
        public bool EngineReady { get; set; }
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
        /// <summary>The handheld's public key (P-256, SubjectPublicKeyInfo, base64).</summary>
        public string ClientKey { get; set; } = "";
    }

    public sealed class PairStartResponse
    {
        public string PairingId { get; set; } = "";
        public string HostId { get; set; } = "";
        public string HostKey { get; set; } = "";
    }

    public sealed class PairFinishRequest
    {
        public string PairingId { get; set; } = "";
        public string Proof { get; set; } = "";
    }

    public sealed class PairFinishResponse
    {
        public string Proof { get; set; } = "";
    }

    public sealed class LaunchRequest
    {
        public string Key { get; set; } = "";
    }

    /// <summary>POST /v1/engine/pair: the PIN Moonlight is pairing with, for the host to give Sunshine.</summary>
    public sealed class EnginePairRequest
    {
        public string Pin { get; set; } = "";
        public string Name { get; set; } = "";
    }

    /// <summary>A host the handheld paired with, as Scarlett keeps it.</summary>
    public sealed class PairedHost
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Address { get; set; } = "";
        public int Port { get; set; } = HostProtocol.ApiPort;
        public string Token { get; set; } = "";
        public List<string> Macs { get; set; } = new();
        /// <summary>The host's games when it was last reached, so an asleep host's games can still be offered (it is woken).</summary>
        public List<HostGame> Games { get; set; } = new();
        /// <summary>Moonlight on the handheld is paired with Sunshine on the host.</summary>
        public bool EnginePaired { get; set; }
    }

    public static class HostProtocol
    {
        public const int Version = 1;
        public const int DiscoveryPort = 47630, ApiPort = 47631;
        public const string Probe = "SCARLETT-HOST? 1";
        public const string ClientHeader = "X-Scarlett-Client", TimeHeader = "X-Scarlett-Time", SignatureHeader = "X-Scarlett-Signature";
        /// <summary>How far apart the two clocks and a request's travel may be before a signed request is refused.</summary>
        public static readonly TimeSpan Skew = TimeSpan.FromMinutes(2);
        public const int PinLength = 6;
        /// <summary>The program that streams the picture, as a host announces it, and the app Moonlight streams.</summary>
        public const string Sunshine = "sunshine", StreamedApp = "Desktop";

        /// <summary>A Moonlight pairing PIN: four digits.</summary>
        public static string NewEnginePin() => RandomNumberGenerator.GetInt32(0, 10_000).ToString("D4", CultureInfo.InvariantCulture);

        public static bool IsEnginePin(string? pin) => pin is { Length: 4 } && pin.All(char.IsAsciiDigit);

        // ── Pairing ─────────────────────────────────────────────────────

        public static ECDiffieHellman NewKey() => ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);

        public static string PublicKey(ECDiffieHellman key) => Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

        /// <summary>The secret both sides share after exchanging public keys. Throws on a key that isn't a P-256 public key.</summary>
        public static byte[] Shared(ECDiffieHellman mine, string theirs)
        {
            using var other = ECDiffieHellman.Create();
            other.ImportSubjectPublicKeyInfo(Convert.FromBase64String(theirs), out _);
            return mine.DeriveKeyFromHash(other.PublicKey, HashAlgorithmName.SHA256);
        }

        /// <summary>A random PIN of <see cref="PinLength"/> digits, leading zeros kept.</summary>
        public static string NewPin() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);

        public static string ClientProof(byte[] shared, string pairingId, string pin) => Mac(shared, $"scarlett-pair-client|{pairingId}|{pin}");

        public static string HostProof(byte[] shared, string pairingId, string pin) => Mac(shared, $"scarlett-pair-host|{pairingId}|{pin}");

        /// <summary>The token both sides keep after pairing: never sent, only used to sign.</summary>
        public static string Token(byte[] shared, string pairingId, string pin) => Mac(shared, $"scarlett-token|{pairingId}|{pin}");

        /// <summary>Compares two proofs without giving away, by the time it takes, how much of one matched.</summary>
        public static bool Same(string a, string b) =>
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

        // ── Signed requests ─────────────────────────────────────────────

        /// <summary>A request's signature: the method, the path with its query, the time (unix seconds) and the body's hash.</summary>
        public static string SignRequest(string token, string method, string pathAndQuery, long unixSeconds, byte[]? body)
        {
            var hash = Convert.ToHexString(SHA256.HashData(body ?? Array.Empty<byte>()));
            return Mac(Convert.FromBase64String(token), $"{method.ToUpperInvariant()}\n{pathAndQuery}\n{unixSeconds.ToString(CultureInfo.InvariantCulture)}\n{hash}");
        }

        /// <summary>
        /// A signed request is good when its time is within <see cref="Skew"/> of now and its signature is the one the token
        /// makes. The host also refuses one it has seen before (its own record of recent signatures).
        /// </summary>
        public static bool Verify(string token, string method, string pathAndQuery, string? time, string? signature, byte[]? body, DateTimeOffset now)
        {
            if (signature == null || !long.TryParse(time, NumberStyles.Integer, CultureInfo.InvariantCulture, out long seconds)) return false;
            if (Math.Abs(now.ToUnixTimeSeconds() - seconds) > Skew.TotalSeconds) return false;
            return Same(SignRequest(token, method, pathAndQuery, seconds, body), signature);
        }

        private static string Mac(byte[] key, string text) => Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text)));

        // ── Waking a host ───────────────────────────────────────────────

        /// <summary>"AA-BB-CC-DD-EE-FF", "aa:bb:cc:dd:ee:ff" or "AABBCCDDEEFF" as six bytes; null otherwise.</summary>
        public static byte[]? ParseMac(string? mac)
        {
            if (mac == null) return null;
            var hex = new string(mac.Where(Uri.IsHexDigit).ToArray());
            if (hex.Length != 12 || mac.Count(c => !Uri.IsHexDigit(c) && c is not ('-' or ':' or ' ')) > 0) return null;
            return Convert.FromHexString(hex);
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

        // ── Routes ──────────────────────────────────────────────────────

        /// <summary>The host's copy of a title: the same library key, an Xbox copy's product ID, or the same name.</summary>
        public static HostGame? Find(IEnumerable<HostGame> games, StreamTitle title)
        {
            var list = games as IReadOnlyCollection<HostGame> ?? games.ToArray();
            return list.FirstOrDefault(g => title.HasKey(g.Key))
                   ?? list.FirstOrDefault(g => g.StoreIds.Any(title.HasProduct))
                   ?? list.FirstOrDefault(g => StreamNames.Same(g.Name, title.Name));
        }

        /// <summary>
        /// Each paired host's route for a title it has installed: detected when the host answers now, worth trying when it
        /// doesn't (it is woken over the network). A host without the game offers nothing for it.
        /// </summary>
        public static IEnumerable<StreamRoute> Routes(StreamTitle title, IReadOnlyList<PairedHost> hosts, IReadOnlySet<string> online, bool enabled)
        {
            if (!enabled || !title.IsGame) yield break;
            foreach (var host in hosts)
                if (Find(host.Games, title) is { } game)
                    yield return new StreamRoute(PlayRoute.PcHost, host.Id, host.Name,
                        online.Contains(host.Id) ? RouteReach.Detected : RouteReach.Attemptable, game.Key);
        }
    }

    /// <summary>Moonlight's command line, as Scarlett runs it for a PC stream.</summary>
    public static class MoonlightCommands
    {
        /// <summary>Pairs with a host using a PIN Scarlett picked (which the host gives Sunshine).</summary>
        public static string Pair(string address, string pin) => $"pair {Quote(address)} --pin {pin}";

        /// <summary>Streams the host's Desktop, full screen: the game was started on it already.</summary>
        public static string Stream(string address) => $"stream {Quote(address)} {Quote(HostProtocol.StreamedApp)} --display-mode fullscreen";

        private static string Quote(string value) => "\"" + value.Replace("\"", "") + "\"";
    }
}
