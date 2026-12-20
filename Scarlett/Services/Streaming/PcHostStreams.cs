using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Streaming
{
    /// <summary>A host that answered a search, and where.</summary>
    internal sealed record FoundHost(HostAnnouncement Info, string Address);

    /// <summary>A pairing begun with a host: what finishing it needs once the player has typed the PIN the host shows.</summary>
    internal sealed class HostPairing : IDisposable
    {
        public required FoundHost Host { get; init; }
        public required string PairingId { get; init; }
        public required byte[] Shared { get; init; }
        public void Dispose() => CryptographicOperations.ZeroMemory(Shared);
    }

    /// <summary>
    /// Gaming PCs running Scarlett Host (<see cref="HostProtocol"/>): found on the network, paired once with a PIN, and
    /// asked what they have installed. Starting a stream wakes the host when it sleeps, has it start the game (through
    /// Scarlett on the host when it has it), and opens the picture: Moonlight, when it is installed here and the host
    /// streams with Sunshine. Which program streams the picture is still to be settled; see PrepareAsync.
    /// </summary>
    internal sealed class PcHostStreams : IStreamProvider
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
        private static readonly TimeSpan Listen = TimeSpan.FromSeconds(1.5);
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private IReadOnlySet<string> _online = new HashSet<string>();
        private IReadOnlyList<FoundHost> _found = Array.Empty<FoundHost>();

        public PlayRoute Kind => PlayRoute.PcHost;

        /// <summary>Every host that answered the last search, paired or not (Settings offers to pair the others).</summary>
        public IReadOnlyList<FoundHost> Found => _found;

        public bool IsOnline(string hostId) => _online.Contains(hostId);

        private static StreamingSettings Settings => StreamRoutes.Settings;

        private static string ClientId
        {
            get
            {
                if (Settings.ClientId.Length == 0)
                {
                    Settings.ClientId = Guid.NewGuid().ToString("N");
                    SettingsStore.Save();
                }
                return Settings.ClientId;
            }
        }

        public IEnumerable<StreamRoute> RoutesFor(StreamTitle title) => HostProtocol.Routes(title, Settings.Hosts, _online, enabled: true);

        public async Task RefreshAsync(CancellationToken ct)
        {
            _found = await SearchAsync(ct);
            var online = new HashSet<string>();
            bool changed = false;
            foreach (var host in Settings.Hosts)
            {
                if (_found.FirstOrDefault(f => f.Info.Id == host.Id) is not { } here) continue;
                online.Add(host.Id);
                if (host.Address != here.Address || host.Port != here.Info.Port || host.Name != here.Info.Name || !host.Macs.SequenceEqual(here.Info.Macs))
                {
                    host.Address = here.Address;
                    host.Port = here.Info.Port;
                    host.Name = here.Info.Name;
                    host.Macs = here.Info.Macs.ToList();
                    changed = true;
                }
                try
                {
                    var games = await SignedAsync<List<HostGame>>(host, HttpMethod.Get, "/v1/games", null, ct);
                    if (games != null)
                    {
                        host.Games = games;
                        changed = true;
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
                {
                    DebugLogger.Log($"[Stream] host {host.Name}: games: {ex.GetType().Name} {ex.Message}");
                }
            }
            _online = online;
            if (changed) SettingsStore.Save();
        }

        /// <summary>Asks every Scarlett Host on the network to say who it is, and gathers the answers.</summary>
        public static async Task<IReadOnlyList<FoundHost>> SearchAsync(CancellationToken ct)
        {
            var found = new Dictionary<string, FoundHost>();
            using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            var probe = Encoding.ASCII.GetBytes(HostProtocol.Probe);
            foreach (var target in StreamNetwork.BroadcastAddresses())
            {
                try { await udp.SendAsync(probe, probe.Length, new IPEndPoint(target, HostProtocol.DiscoveryPort)); }
                catch (SocketException) { }
            }
            using var listen = CancellationTokenSource.CreateLinkedTokenSource(ct);
            listen.CancelAfter(Listen);
            try
            {
                while (true)
                {
                    var answer = await udp.ReceiveAsync(listen.Token);
                    try
                    {
                        if (JsonSerializer.Deserialize<HostAnnouncement>(answer.Buffer, Json) is { Id.Length: > 0, Protocol: HostProtocol.Version } info)
                            found[info.Id] = new FoundHost(info, answer.RemoteEndPoint.Address.ToString());
                    }
                    catch (JsonException) { }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            return found.Values.ToArray();
        }

        // ── Pairing ─────────────────────────────────────────────────────

        /// <summary>Starts pairing with a host: it shows a PIN on its screen, which the player types here (<see cref="FinishPairingAsync"/>).</summary>
        public async Task<HostPairing> StartPairingAsync(FoundHost host, CancellationToken ct)
        {
            using var key = HostProtocol.NewKey();
            var request = new PairStartRequest { ClientId = ClientId, ClientName = Environment.MachineName, ClientKey = HostProtocol.PublicKey(key) };
            var answer = await PostAsync<PairStartResponse>(Base(host.Address, host.Info.Port) + "/v1/pair/start", request, ct)
                ?? throw new InvalidOperationException(L10n.Get("HostDidntAnswer"));
            if (answer.HostId != host.Info.Id) throw new InvalidOperationException(L10n.Get("HostDidntAnswer"));
            return new HostPairing { Host = host, PairingId = answer.PairingId, Shared = HostProtocol.Shared(key, answer.HostKey) };
        }

        /// <summary>
        /// Finishes pairing with the PIN the player typed: the host checks it, and proves it knows it too. Returns false for a
        /// wrong PIN; the host is kept (with its token, which never crossed the network) when it was right.
        /// </summary>
        public async Task<bool> FinishPairingAsync(HostPairing pairing, string pin, CancellationToken ct)
        {
            pin = new string(pin.Where(char.IsDigit).ToArray());
            var request = new PairFinishRequest { PairingId = pairing.PairingId, Proof = HostProtocol.ClientProof(pairing.Shared, pairing.PairingId, pin) };
            var url = Base(pairing.Host.Address, pairing.Host.Info.Port) + "/v1/pair/finish";
            using var content = new StringContent(JsonSerializer.Serialize(request, Json), Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(url, content, ct);
            if (response.StatusCode == HttpStatusCode.Forbidden) return false;
            response.EnsureSuccessStatusCode();
            var answer = JsonSerializer.Deserialize<PairFinishResponse>(await response.Content.ReadAsStringAsync(ct), Json);
            if (answer == null || !HostProtocol.Same(answer.Proof, HostProtocol.HostProof(pairing.Shared, pairing.PairingId, pin)))
            {
                DebugLogger.Log($"[Stream] host {pairing.Host.Info.Name}: its proof didn't match; not paired");
                return false;
            }
            var hosts = Settings.Hosts;
            hosts.RemoveAll(h => h.Id == pairing.Host.Info.Id);
            hosts.Add(new PairedHost
            {
                Id = pairing.Host.Info.Id, Name = pairing.Host.Info.Name, Address = pairing.Host.Address, Port = pairing.Host.Info.Port,
                Macs = pairing.Host.Info.Macs.ToList(), Token = HostProtocol.Token(pairing.Shared, pairing.PairingId, pin),
            });
            SettingsStore.Save();
            DebugLogger.Log($"[Stream] paired with host {pairing.Host.Info.Name}");
            return true;
        }

        public void Forget(PairedHost host)
        {
            Settings.Hosts.RemoveAll(h => h.Id == host.Id);
            SettingsStore.Save();
        }

        // ── Starting a stream ───────────────────────────────────────────

        public async Task<ProcessStartInfo> PrepareAsync(StreamRoute route, StreamTitle title, Action<string> say, CancellationToken ct)
        {
            var host = Settings.Hosts.FirstOrDefault(h => h.Id == route.TargetId) ?? throw new InvalidOperationException(L10n.Get("StreamNotReady"));
            if (!_online.Contains(host.Id)) await WakeAsync(host, say, ct);
            say(L10n.Format("Starting0On1", title.Name, host.Name));
            if (route.TitleRef is { Length: > 0 } key)
                await SignedAsync<object>(host, HttpMethod.Post, "/v1/launch",
                    JsonSerializer.SerializeToUtf8Bytes(new LaunchRequest { Key = key }, Json), ct);
            return Picture(host);
        }

        /// <summary>
        /// The program that shows the host's picture. Until the streaming engine is settled, that is Moonlight when it is
        /// installed here (it streams from Sunshine, which a host may run); otherwise the player is told what's missing.
        /// </summary>
        private static ProcessStartInfo Picture(PairedHost host)
        {
            var moonlight = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
                .Select(f => Path.Combine(Environment.GetFolderPath(f), "Moonlight Game Streaming", "Moonlight.exe"))
                .FirstOrDefault(File.Exists);
            if (moonlight == null) throw new InvalidOperationException(L10n.Get("PcStreamingNeedsMoonlight"));
            return new ProcessStartInfo(moonlight, $"stream {XboxWebPlayer.Quote(host.Address)} \"Desktop\"")
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(moonlight)!,
            };
        }

        /// <summary>Wakes the host over the network (each of its adapters) and waits up to a minute for it to answer.</summary>
        private async Task WakeAsync(PairedHost host, Action<string> say, CancellationToken ct)
        {
            say(L10n.Format("Waking0", host.Name));
            using (var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true })
                foreach (var mac in host.Macs.Select(HostProtocol.ParseMac).OfType<byte[]>())
                {
                    var packet = HostProtocol.MagicPacket(mac);
                    foreach (var target in StreamNetwork.BroadcastAddresses())
                        for (int port = 7; port <= 9; port += 2)
                        {
                            try { await udp.SendAsync(packet, packet.Length, new IPEndPoint(target, port)); }
                            catch (SocketException) { }
                        }
                }
            for (var waited = TimeSpan.Zero; waited < TimeSpan.FromMinutes(1) && !ct.IsCancellationRequested; waited += TimeSpan.FromSeconds(3))
            {
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
                var found = await SearchAsync(ct);
                if (found.FirstOrDefault(f => f.Info.Id == host.Id) is { } here)
                {
                    host.Address = here.Address;
                    _online = new HashSet<string>(_online) { host.Id };
                    return;
                }
            }
            throw new InvalidOperationException(L10n.Format("0DidntWake", host.Name));
        }

        // ── Requests ────────────────────────────────────────────────────

        private static string Base(string address, int port) =>
            $"http://{(IPAddress.TryParse(address, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address)}:{port}";

        private static async Task<T?> PostAsync<T>(string url, object body, CancellationToken ct)
        {
            using var content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(url, content, ct);
            response.EnsureSuccessStatusCode();
            return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(ct), Json);
        }

        /// <summary>A request signed with the host's token (<see cref="HostProtocol.SignRequest"/>). Null when the host refused it.</summary>
        private static async Task<T?> SignedAsync<T>(PairedHost host, HttpMethod method, string path, byte[]? body, CancellationToken ct)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            using var request = new HttpRequestMessage(method, Base(host.Address, host.Port) + path);
            request.Headers.TryAddWithoutValidation(HostProtocol.ClientHeader, ClientId);
            request.Headers.TryAddWithoutValidation(HostProtocol.TimeHeader, now.ToString(System.Globalization.CultureInfo.InvariantCulture));
            request.Headers.TryAddWithoutValidation(HostProtocol.SignatureHeader, HostProtocol.SignRequest(host.Token, method.Method, path, now, body));
            if (body != null) request.Content = new ByteArrayContent(body) { Headers = { { "Content-Type", "application/json" } } };
            using var response = await Http.SendAsync(request, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                DebugLogger.Log($"[Stream] host {host.Name} refused {path}: pair again");
                return default;
            }
            response.EnsureSuccessStatusCode();
            var text = await response.Content.ReadAsStringAsync(ct);
            return text.Length == 0 ? default : JsonSerializer.Deserialize<T>(text, Json);
        }
    }
}
