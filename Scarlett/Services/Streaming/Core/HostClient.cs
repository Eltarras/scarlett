using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Streaming
{
    /// <summary>A PC that answered a search, and where.</summary>
    internal sealed record FoundHost(HostAnnouncement Info, string Address);

    internal enum HostPairStart { PinShown, NoAnswer, Busy, TooMany }

    internal enum HostPairResult
    {
        Paired,
        WrongPin,
        /// <summary>It ran out, or was refused on the PC.</summary>
        Over,
        NoAnswer,
        /// <summary>Something answered that doesn't know the PIN: it isn't the PC that shows it.</summary>
        NotThePc,
    }

    /// <summary>A pairing begun: what finishing it needs once the player has typed the PIN the PC shows.</summary>
    internal sealed record HostPairing(FoundHost Host, string PairingId, byte[] HostShare);

    /// <summary>A PC's answer to a signed request, known to be from it.</summary>
    internal readonly record struct HostAnswer(int Status, byte[] Body)
    {
        public T? Read<T>() where T : class => HostClient.Parse<T>(Body);
    }

    /// <summary>
    /// The handheld's half of <see cref="HostProtocol"/>: pairing, and signed requests whose answers are checked. An answer to
    /// a signed request that isn't signed itself counts as none, whatever it says, except that the PC doesn't know this device
    /// (it can't sign that). Free of WinUI and of the settings.
    /// </summary>
    internal sealed class HostClient(HttpMessageHandler handler, Func<DateTimeOffset>? clock = null)
    {
        /// <summary>The PC answered and doesn't take what this device signs: they aren't paired (any more).</summary>
        public const int NotPaired = 401;

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private readonly HttpClient _http = new(handler) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 4 * 1024 * 1024 };
        private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
        /// <summary>How far each PC's clock is from this one, in seconds, once it said so.</summary>
        private readonly ConcurrentDictionary<string, long> _clocks = new();

        /// <summary>Never through a proxy and never sent on somewhere else: these are PCs on this network.</summary>
        public static HttpMessageHandler Network() => new SocketsHttpHandler
        {
            UseProxy = false, AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(3), PooledConnectionLifetime = TimeSpan.Zero,
        };

        public static T? Parse<T>(byte[] body) where T : class
        {
            try { return JsonSerializer.Deserialize<T>(body, Json); }
            catch (JsonException) { return null; }
        }

        // ── Pairing ─────────────────────────────────────────────────────

        /// <summary>Has the PC show a PIN.</summary>
        public async Task<(HostPairStart Outcome, HostPairing? Pairing)> StartPairingAsync(FoundHost host, string clientId, string clientName, CancellationToken ct)
        {
            if (await PostAsync(host, "/v1/pair/start", new PairStartRequest { ClientId = clientId, ClientName = clientName }, ct) is not { } answer) return (HostPairStart.NoAnswer, null);
            return answer.Status switch
            {
                200 when answer.Read<PairStartResponse>() is { } start && start.HostId == host.Info.Id && HostProtocol.IsId(start.PairingId)
                    && HostProtocol.FromBase64(start.HostShare) is { Length: PinExchange.ShareLength } share
                    => (HostPairStart.PinShown, new HostPairing(host, start.PairingId, share)),
                409 => (HostPairStart.Busy, null),
                429 => (HostPairStart.TooMany, null),
                _ => (HostPairStart.NoAnswer, null),
            };
        }

        /// <summary>
        /// Tries the PIN the player typed. The PC gets a proof that this device was told it, and has to prove the same; the
        /// token comes from the secret both then have. Tries left: what the PC says after a wrong one.
        /// </summary>
        public async Task<(HostPairResult Result, string? Token, int TriesLeft)> FinishPairingAsync(HostPairing pairing, string clientId, string pin, CancellationToken ct)
        {
            // A new share for each PIN: with the one before, somebody between the two would learn about both.
            using var exchange = HostProtocol.Exchange(pin, pairing.PairingId, pairing.Host.Info.Id, clientId);
            if (exchange.Finish(pairing.HostShare, first: false) is not { } secret) return (HostPairResult.NotThePc, null, 0);
            try
            {
                var request = new PairFinishRequest
                {
                    PairingId = pairing.PairingId, ClientShare = Convert.ToBase64String(exchange.Share), Proof = HostProtocol.ClientProof(secret, pairing.PairingId),
                };
                if (await PostAsync(pairing.Host, "/v1/pair/finish", request, ct) is not { } answer) return (HostPairResult.NoAnswer, null, 0);
                switch (answer.Status)
                {
                    case 200:
                        return answer.Read<PairFinishResponse>() is { Proof: { } proof } && HostProtocol.Same(proof, HostProtocol.HostProof(secret, pairing.PairingId))
                            ? (HostPairResult.Paired, HostProtocol.Token(secret, pairing.PairingId), 0) : (HostPairResult.NotThePc, null, 0);
                    case 403:
                        return (HostPairResult.WrongPin, null, Math.Clamp(answer.Read<PairRefused>()?.TriesLeft ?? 0, 0, 9));
                    case 404: return (HostPairResult.Over, null, 0);
                    default: return (HostPairResult.NoAnswer, null, 0);
                }
            }
            finally { CryptographicOperations.ZeroMemory(secret); }
        }

        private async Task<HostAnswer?> PostAsync(FoundHost host, string path, object body, CancellationToken ct)
        {
            using var request = Request(HttpMethod.Post, host.Address, host.Info.Port, path, JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), Json));
            return await SendAsync(request, TimeSpan.FromSeconds(10), ct) is { } answer ? new HostAnswer(answer.Status, answer.Body) : null;
        }

        /// <summary>The ID of the PC at an address, as it says itself to anybody; null when none answers.</summary>
        public async Task<string?> WhoAsync(string address, int port, TimeSpan limit, CancellationToken ct)
        {
            using var request = Request(HttpMethod.Get, address, port, "/v1/info", []);
            return await SendAsync(request, limit, ct) is { Status: 200 } answer ? Parse<HostAnnouncement>(answer.Body)?.Id : null;
        }

        // ── Signed requests ─────────────────────────────────────────────

        /// <summary>
        /// The PC's answer to a request signed with <paramref name="token"/>, or null when it didn't answer, or something else
        /// did in its place. A clock that is off is made up for once: the PC says its time in an answer it signed.
        /// </summary>
        public async Task<HostAnswer?> SendAsync(PairedHost host, string clientId, string token, HttpMethod method, string path, object? body, TimeSpan limit, CancellationToken ct)
        {
            var bytes = body == null ? [] : JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), Json);
            for (int again = 0; ; again++)
            {
                long time = _clock().ToUnixTimeSeconds() + _clocks.GetValueOrDefault(host.Id);
                string nonce = HostProtocol.NewNonce(), signature = HostProtocol.SignRequest(token, method.Method, path, time, nonce, bytes);
                using var request = Request(method, host.Address, host.Port, path, bytes);
                request.Headers.Add(HostProtocol.ClientHeader, clientId);
                request.Headers.Add(HostProtocol.TimeHeader, time.ToString(CultureInfo.InvariantCulture));
                request.Headers.Add(HostProtocol.NonceHeader, nonce);
                request.Headers.Add(HostProtocol.SignatureHeader, signature);
                if (await SendAsync(request, limit, ct) is not { } answer) return null;
                bool signed = answer.Signature != null && HostProtocol.Same(answer.Signature, HostProtocol.SignAnswer(token, signature, answer.Status, answer.Body));
                if (!signed) return answer.Status == NotPaired ? new HostAnswer(NotPaired, []) : null;
                if (answer.Status != NotPaired) return new HostAnswer(answer.Status, answer.Body);
                if (again > 0 || Parse<HostClock>(answer.Body) is not { Time: > 0 } there) return null;
                _clocks[host.Id] = there.Time - _clock().ToUnixTimeSeconds();
            }
        }

        private static HttpRequestMessage Request(HttpMethod method, string address, int port, string path, byte[] body)
        {
            var request = new HttpRequestMessage(method, new UriBuilder("http", address, port, path).Uri);
            if (method == HttpMethod.Post) request.Content = new ByteArrayContent(body) { Headers = { ContentType = new("application/json") } };
            return request;
        }

        private async Task<(int Status, byte[] Body, string? Signature)?> SendAsync(HttpRequestMessage request, TimeSpan limit, CancellationToken ct)
        {
            using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limited.CancelAfter(limit);
            try
            {
                using var response = await _http.SendAsync(request, limited.Token).ConfigureAwait(false);
                var body = await response.Content.ReadAsByteArrayAsync(limited.Token).ConfigureAwait(false);
                return ((int)response.StatusCode, body, response.Headers.TryGetValues(HostProtocol.AnswerHeader, out var proof) ? proof.FirstOrDefault() : null);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !ct.IsCancellationRequested)) { return null; }
        }
    }
}
