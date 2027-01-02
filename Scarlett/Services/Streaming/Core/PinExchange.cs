using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Scarlett.Services.Streaming
{
    // This file is shared word for word by Scarlett and Scarlett Host, as HostProtocol.cs is.

    /// <summary>
    /// Turns the PIN both sides know into a strong secret they share, over a network somebody else may listen to or sit in
    /// the middle of: CPace (draft-irtf-cfrg-cpace, the balanced PAKE the IETF's crypto group chose), on P-256 with SHA-256.
    /// <para>
    /// Both sides make a point of the curve from the PIN and the names of this pairing, and exchange Diffie-Hellman shares
    /// that start at that point instead of at the usual one. A share says nothing about the PIN, and a side that used
    /// another PIN ends up with another secret. So whoever pretends to be the PC, or the handheld, finds out about one PIN
    /// for each time somebody answers them, never about all of them afterwards. A plain key exchange with a proof of the PIN
    /// on top doesn't give that: the one in the middle has the key, and can try the million PINs against the proof at home.
    /// </para>
    /// Only the x coordinates travel (32 bytes), and the scalar arithmetic is Windows' own (ECDiffieHellman). What is done
    /// with numbers here is finding the point for the PIN and the y of a received x. That isn't constant-time; the PIN it
    /// could hint at is used once, for minutes, and is measured at most once per pairing.
    /// </summary>
    public sealed class PinExchange : IDisposable
    {
        public const int ShareLength = 32;

        private const string Dsi = "CPaceP256_XMD:SHA-256_SSWU_NU_";
        private readonly ECDiffieHellman _key;
        private readonly byte[] _session;

        /// <summary>This side's share, for the other one.</summary>
        public byte[] Share { get; }

        private PinExchange(ECDiffieHellman key, byte[] session, byte[] share) => (_key, _session, Share) = (key, session, share);

        /// <summary>
        /// Starts this side's half: <paramref name="context"/> names both sides and <paramref name="session"/> this pairing;
        /// both must be the same on both sides for the secrets to be. <paramref name="key"/> only for tests; otherwise a new one.
        /// </summary>
        public static PinExchange Start(string pin, byte[] context, byte[] session, ECDiffieHellman? key = null)
        {
            var (x, y) = Generator(Encoding.UTF8.GetBytes(pin), context, session);
            key ??= ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            return new PinExchange(key, session, Agree(key, x, y));
        }

        /// <summary>
        /// The secret, once the other side's share is here; <paramref name="first"/>: this side's share is the one that was
        /// sent first (the host's). Null when what came isn't a point of the curve.
        /// </summary>
        public byte[]? Finish(byte[] theirs, bool first)
        {
            if (theirs.Length != ShareLength || Lift(theirs) is not { } point) return null;
            var agreed = Agree(_key, point.X, point.Y);
            var secret = SHA256.HashData(Lengths(Encoding.ASCII.GetBytes(Dsi + "_ISK"), _session, agreed,
                first ? Share : theirs, Array.Empty<byte>(), first ? theirs : Share, Array.Empty<byte>()));
            CryptographicOperations.ZeroMemory(agreed);
            return secret;
        }

        public void Dispose() => _key.Dispose();

        /// <summary>The x coordinate of the key's scalar times the point.</summary>
        private static byte[] Agree(ECDiffieHellman key, BigInteger x, BigInteger y)
        {
            using var point = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = Bytes(x), Y = Bytes(y) },
            });
            return key.DeriveRawSecretAgreement(point.PublicKey);
        }

        // ── The point for a PIN (RFC 9380: hash_to_field and the simplified SWU map for P-256) ──────────────────

        private static readonly BigInteger P = Number("ffffffff00000001000000000000000000000000ffffffffffffffffffffffff");
        private static readonly BigInteger A = P - 3;
        private static readonly BigInteger B = Number("5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b");
        private static readonly BigInteger Z = P - 10;

        /// <summary>CPace's generator: the PIN filled up to the hash's block, so that how long it takes doesn't tell its length.</summary>
        internal static (BigInteger X, BigInteger Y) Generator(byte[] pin, byte[] context, byte[] session)
        {
            var dsi = Encoding.ASCII.GetBytes(Dsi);
            int fill = Math.Max(0, 64 - 1 - Lengths(pin).Length - Lengths(dsi).Length);
            return Encode(Lengths(dsi, pin, new byte[fill], context, session), Encoding.ASCII.GetBytes(Dsi + "_DST"));
        }

        /// <summary>encode_to_curve of RFC 9380, suite P256_XMD:SHA-256_SSWU_NU_.</summary>
        internal static (BigInteger X, BigInteger Y) Encode(byte[] message, byte[] tag)
        {
            var u = Number(Expand(message, tag, 48)) % P;
            var t = Mod(Z * Z * BigInteger.ModPow(u, 4, P) + Z * u * u);
            var x = t.IsZero ? Mod(B * Inverse(Mod(Z * A))) : Mod(-B * Inverse(A) * (1 + Inverse(t)));
            var y = Root(Curve(x));
            if (y == null)
            {
                x = Mod(Z * u * u * x);
                y = Root(Curve(x)) ?? throw new CryptographicException("No point for this PIN.");
            }
            return (x, y.Value.IsEven == u.IsEven ? y.Value : P - y.Value);
        }

        /// <summary>expand_message_xmd with SHA-256.</summary>
        private static byte[] Expand(byte[] message, byte[] tag, int length)
        {
            var end = tag.Append((byte)tag.Length).ToArray();
            var first = SHA256.HashData(Join(new byte[64], message, new byte[] { (byte)(length >> 8), (byte)length, 0 }, end));
            var output = new byte[length];
            var block = new byte[32];
            for (int i = 1, at = 0; at < length; i++, at += 32)
            {
                for (int b = 0; b < 32; b++) block[b] ^= first[b];
                block = SHA256.HashData(Join(block, new[] { (byte)i }, end));
                Buffer.BlockCopy(block, 0, output, at, Math.Min(32, length - at));
            }
            return output;
        }

        /// <summary>A point with this x, or null when the curve has none. Which of the two doesn't matter: only x goes on.</summary>
        private static (BigInteger X, BigInteger Y)? Lift(byte[] share)
        {
            var x = Number(share);
            return x < P && Root(Curve(x)) is { } y ? (x, y) : null;
        }

        private static BigInteger Curve(BigInteger x) => Mod(BigInteger.ModPow(x, 3, P) + A * x + B);

        private static BigInteger? Root(BigInteger square)
        {
            var root = BigInteger.ModPow(square, (P + 1) / 4, P);
            return Mod(root * root) == square ? root : null;
        }

        private static BigInteger Inverse(BigInteger v) => BigInteger.ModPow(v, P - 2, P);

        private static BigInteger Mod(BigInteger v)
        {
            v %= P;
            return v.Sign < 0 ? v + P : v;
        }

        private static BigInteger Number(string hex) => Number(Convert.FromHexString(hex));

        private static BigInteger Number(byte[] bytes) => new(bytes, isUnsigned: true, isBigEndian: true);

        private static byte[] Bytes(BigInteger v)
        {
            var bytes = v.ToByteArray(isUnsigned: true, isBigEndian: true);
            var filled = new byte[32];
            Buffer.BlockCopy(bytes, 0, filled, 32 - bytes.Length, bytes.Length);
            return filled;
        }

        /// <summary>Each part with its length in front (LEB128), so that no two sets of parts read the same.</summary>
        internal static byte[] Lengths(params byte[][] parts)
        {
            using var all = new MemoryStream();
            foreach (var part in parts)
            {
                int n = part.Length;
                for (; n >= 128; n >>= 7) all.WriteByte((byte)(n & 127 | 128));
                all.WriteByte((byte)n);
                all.Write(part);
            }
            return all.ToArray();
        }

        private static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
    }
}
