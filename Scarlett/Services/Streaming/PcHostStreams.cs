using Scarlett.Services.Downloads;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services.Streaming
{
    /// <summary>A stream that can't go on, in words for the player.</summary>
    internal sealed class StreamRefusedException(string message) : Exception(message);

    /// <summary>
    /// The player's own gaming PCs, each running Scarlett Host (<see cref="HostProtocol"/>): searched for, paired with a PIN,
    /// asked what is installed, woken, and told to start a game, which Moonlight then shows here. Nothing goes out on the
    /// network while no PC is paired, except when the player opens Pair with a PC; with one, it is asked when a game's page or
    /// the Streaming settings open, at most every two minutes, or every ten seconds while something is still to be done there.
    /// </summary>
    internal sealed class PcHostStreams(Action changed)
    {
        private static readonly TimeSpan Listen = TimeSpan.FromSeconds(1.5), Quick = TimeSpan.FromSeconds(4);
        /// <summary>
        /// How long a PC gets to wake up, and its Sunshine to answer once it has: Sunshine looks for controllers and encoders
        /// first, which took it 30 to 45 seconds on a PC without ViGEmBus.
        /// </summary>
        private static readonly TimeSpan WakeLimit = TimeSpan.FromSeconds(75), EngineLimit = TimeSpan.FromSeconds(75);
        /// <summary>How long all the steps may take, and the download of Moonlight on its own: long, for one that is slow but moves
        /// (one that stops is given up by itself).</summary>
        public static readonly TimeSpan StartLimit = TimeSpan.FromMinutes(4), DownloadLimit = TimeSpan.FromMinutes(60);
        /// <summary>How long the loading screen says what the player should know before the stream opens.</summary>
        private static readonly TimeSpan NoteTime = TimeSpan.FromSeconds(4);

        private static readonly HostClient Client = new(HostClient.Network());
        private static readonly object SettingsGate = new();

        /// <summary>What was last found of a paired PC, and when. Its games are kept in a file too (<see cref="GamesFile"/>).</summary>
        private sealed record Seen(HostState State, HostAnnouncement? Info, DateTime At);
        private readonly ConcurrentDictionary<string, Seen> _seen = new();
        private readonly ConcurrentDictionary<string, IReadOnlyList<HostGame>> _games = new();

        /// <summary>Whether PCs can be streamed from, and this one plays what a handheld asks for: on the Experimental channel.</summary>
        public static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.PcStreaming);

        public static IReadOnlyList<PairedHost> Paired => StreamRoutes.Settings.Hosts;
        public static PairedHost? Find(string id) => Paired.FirstOrDefault(h => h.Id == id);

        public IEnumerable<StreamRoute> RoutesFor(StreamTitle title) => HostRoutes.For(title, Paired, GamesOf, StateOf);
        public HostState StateOf(PairedHost host) => _seen.TryGetValue(host.Id, out var seen) ? seen.State : HostState.Away;
        /// <summary>What the PC said of itself when it last answered; null when it hasn't lately.</summary>
        public HostAnnouncement? InfoOf(string id) => _seen.TryGetValue(id, out var seen) ? seen.Info : null;
        public bool Looked(string id) => _seen.ContainsKey(id);
        public IReadOnlyList<HostGame> GamesOf(string id) => _games.TryGetValue(id, out var games) ? games : [];

        // ── Looking ─────────────────────────────────────────────────────

        /// <summary>The paired PCs again when they weren't asked lately. True when anything was read. Off the UI thread.</summary>
        public async Task<bool> RefreshAsync(CancellationToken ct)
        {
            var hosts = Paired;
            if (hosts.Count == 0) return false;
            // What each had last time first: a PC that sleeps takes a few seconds not to answer.
            bool read = false;
            var networks = Networks();
            foreach (var host in hosts.Where(h => !_games.ContainsKey(h.Id)))
            {
                _games[host.Id] = ReadGames(host.Id);
                _seen.TryAdd(host.Id, new Seen(Silent(host, networks), null, default));
                read = true;
            }
            if (read) changed();
            var old = hosts.Where(h => !_seen.TryGetValue(h.Id, out var seen) || HostRoutes.IsOld(seen.State, seen.Info, DateTime.UtcNow - seen.At)).ToArray();
            if (old.Length == 0) return read;
            await Task.WhenAll(old.Select(host => LookAsync(host, ct)));
            return true;
        }

        /// <summary>Asked again the next time, however lately it was.</summary>
        public void Forget(string id) => _seen.TryRemove(id, out _);

        private async Task LookAsync(PairedHost host, CancellationToken ct)
        {
            var (state, info) = await ReachAsync(host, search: true, ct);
            if (state == HostState.On && await AskAsync(host.Id, HttpMethod.Get, "/v1/games", null, TimeSpan.FromSeconds(20), ct) is { Status: 200 } answer
                && answer.Read<List<HostGame>>() is { } games)
            {
                var sensible = HostRoutes.Sensible(games);
                _games[host.Id] = sensible;
                WriteGames(host.Id, sensible);
            }
            _seen[host.Id] = new Seen(state, info, DateTime.UtcNow);
            DebugLogger.Log($"[Stream] paired PC {Array.FindIndex(Paired.ToArray(), h => h.Id == host.Id) + 1}: {state}, {GamesOf(host.Id).Count} games");
        }

        /// <summary>
        /// Whether the PC answers: where it was last, else where a search finds it. What it says is kept (it may have moved)
        /// only from an answer it signed.
        /// </summary>
        private async Task<(HostState State, HostAnnouncement? Info)> ReachAsync(PairedHost host, bool search, CancellationToken ct)
        {
            for (int attempt = 0; attempt < (search ? 2 : 1); attempt++)
            {
                var at = host;
                if (attempt == 1)
                {
                    if ((await SearchAsync(ct)).FirstOrDefault(f => f.Info.Id == host.Id) is not { } found) break;
                    at = host with { Address = found.Address, Port = found.Info.Port };
                }
                if (await AskAsync(at, HttpMethod.Get, "/v1/info", null, Quick, ct) is not { } answer) continue;
                if (answer.Status == 200 && HostRoutes.Sensible(answer.Read<HostAnnouncement>()) is { } info && info.Id == host.Id)
                {
                    Update(host.Id, h => h with { Address = at.Address, Port = info.Port, Name = info.Name, Macs = info.Macs.Count > 0 ? info.Macs : h.Macs });
                    return (HostState.On, info);
                }
                // Another PC may have its address now: only one that says it is this one says that this device isn't paired.
                if (answer.Status == HostClient.NotPaired && await Client.WhoAsync(at.Address, at.Port, Quick, ct) == host.Id) return (HostState.NotPaired, null);
            }
            return (Silent(host, Networks()), null);
        }

        private static HostState Silent(PairedHost host, IReadOnlyList<LocalNetwork> networks) =>
            host.Macs.Count > 0 && networks.Any(n => n.Has(host.Address)) ? HostState.Asleep : HostState.Away;

        /// <summary>Asks every Scarlett Host on the network to say who it is, and gathers the answers.</summary>
        public static async Task<IReadOnlyList<FoundHost>> SearchAsync(CancellationToken ct)
        {
            var networks = Networks();
            var found = new Dictionary<string, FoundHost>();
            if (networks.Count == 0) return [];
            using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            // Windows reports a PC that refuses the packet as an error of the next receive (SIO_UDP_CONNRESET): not asked for here.
            udp.Client.IOControl(unchecked((int)0x9800000C), [0], null);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            var probe = Encoding.ASCII.GetBytes(HostProtocol.Probe);
            using var listen = CancellationTokenSource.CreateLinkedTokenSource(ct);
            listen.CancelAfter(Listen);
            var asking = Task.Run(async () =>
            {
                for (int i = 0; i < 2; i++) // a packet may be lost
                {
                    await BroadcastAsync(udp, probe, networks, HostProtocol.DiscoveryPort);
                    await Task.Delay(400, CancellationToken.None);
                }
            }, CancellationToken.None);
            try
            {
                while (found.Count < 32)
                {
                    var answer = await udp.ReceiveAsync(listen.Token);
                    string from = answer.RemoteEndPoint.Address.ToString();
                    if (answer.Buffer.Length <= 4096 && networks.Any(n => n.Has(from)) && HostRoutes.Sensible(HostClient.Parse<HostAnnouncement>(answer.Buffer)) is { } info)
                        found.TryAdd(info.Id, new FoundHost(info, from));
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            await asking;
            return found.Values.ToArray();
        }

        private static async Task BroadcastAsync(UdpClient udp, byte[] packet, IReadOnlyList<LocalNetwork> networks, int port)
        {
            foreach (var to in networks.Select(n => n.Broadcast).Distinct())
                try { await udp.SendAsync(packet, packet.Length, new IPEndPoint(to, port)); }
                catch (SocketException) { } // an adapter that is just going away
        }

        /// <summary>The private IPv4 networks this device is on now.</summary>
        private static IReadOnlyList<LocalNetwork> Networks()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => new LocalNetwork(a.Address, a.IPv4Mask)).Where(n => n.Private).ToArray();
            }
            catch (NetworkInformationException) { return []; }
        }

        // ── Pairing ─────────────────────────────────────────────────────

        /// <summary>Has the PC show a PIN, for this device by its name.</summary>
        public static Task<(HostPairStart Outcome, HostPairing? Pairing)> StartPairingAsync(FoundHost host, CancellationToken ct) =>
            Client.StartPairingAsync(host, ClientId(), Environment.MachineName, ct);

        /// <summary>Tries the PIN the player typed. Once it is right the PC is kept, its token in Windows' Credential Locker.</summary>
        public async Task<(HostPairResult Result, int TriesLeft)> FinishPairingAsync(HostPairing pairing, string pin, CancellationToken ct)
        {
            var (result, token, tries) = await Client.FinishPairingAsync(pairing, ClientId(), pin, ct);
            DebugLogger.Log($"[Stream] pairing with a PC: {result}");
            if (result != HostPairResult.Paired || token == null) return (result, tries);
            var (info, address) = pairing.Host;
            if (!await SecretStore.SetAsync(TokenName(info.Id), token)) throw new IOException("Windows didn't keep the token");
            lock (SettingsGate)
            {
                StreamRoutes.Settings.Hosts = StreamRoutes.Settings.Hosts.Where(h => h.Id != info.Id)
                    .Append(new PairedHost { Id = info.Id, Name = info.Name, Address = address, Port = info.Port, Macs = info.Macs }).ToList();
                SettingsStore.Save();
            }
            _games[info.Id] = [];
            Forget(info.Id);
            return (result, 0);
        }

        /// <summary>
        /// Forgets a PC: here at once, and there when it answers, which also takes this device out of its Sunshine. With the
        /// last one goes Moonlight.
        /// </summary>
        public async Task ForgetAsync(PairedHost host)
        {
            string? token = (await SecretStore.ReadAsync(TokenName(host.Id))).Value;
            lock (SettingsGate)
            {
                StreamRoutes.Settings.Hosts = StreamRoutes.Settings.Hosts.Where(h => h.Id != host.Id).ToList();
                SettingsStore.Save();
            }
            _seen.TryRemove(host.Id, out _);
            _games.TryRemove(host.Id, out _);
            changed();
            try { File.Delete(GamesFile(host.Id)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _ = SecretStore.SetAsync(TokenName(host.Id), null);
            _ = SayForgottenAsync(host, token); // the PC may be off: its row doesn't stay until it was given up on
        }

        /// <summary>The PC is told, so it forgets this device too, and Moonlight goes with the last PC.</summary>
        private async Task SayForgottenAsync(PairedHost host, string? token)
        {
            var answer = token == null ? null : await Client.SendAsync(host, ClientId(), token, HttpMethod.Post, "/v1/unpair", new object(), TimeSpan.FromSeconds(15), CancellationToken.None);
            DebugLogger.Log($"[Stream] a PC forgotten; {(answer?.Status == 204 ? "it forgot this device too" : "it didn't answer, and still lists this device")}");
            if (Paired.Count == 0 && !StreamSession.Open) await Moonlight.Tool.RemoveAsync();
        }

        private static string ClientId()
        {
            lock (SettingsGate)
            {
                if (HostProtocol.IsId(StreamRoutes.Settings.ClientId)) return StreamRoutes.Settings.ClientId!;
                StreamRoutes.Settings.ClientId = HostProtocol.NewId();
                SettingsStore.Save();
                return StreamRoutes.Settings.ClientId;
            }
        }

        // ── Starting a game ─────────────────────────────────────────────

        /// <summary>
        /// Everything before the picture: the PC woken, Moonlight here and paired with it, and the game started there. Then
        /// Moonlight, which it returns. Throws <see cref="StreamRefusedException"/> with what is in the way. <paramref name="allow"/>
        /// gives the next step its time.
        /// </summary>
        public async Task<Process> StartAsync(StreamRoute route, StreamTitle title, Action<string, double> say, Action<TimeSpan> allow, CancellationToken ct)
        {
            var host = Find(route.TargetId) ?? throw new StreamRefusedException(L10n.Format("PairWith0Again", route.TargetName));
            say(L10n.Format("ConnectingTo0", host.Name), 0.1);
            var info = await WakeAsync(host, say, ct);
            host = Find(host.Id) ?? host; // where it is now
            if (!info.EngineReady) throw new StreamRefusedException(L10n.Format("Pc0NotSetUp", host.Name));

            if (!Moonlight.Tool.Installed)
            {
                allow(DownloadLimit);
                say(L10n.Format("DownloadingMoonlight0", 0), 0.2);
                try { await Moonlight.Tool.InstallAsync(percent => say(L10n.Format("DownloadingMoonlight0", percent), 0.2 + percent * 0.003), ct); }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    DebugLogger.Log($"[Stream] Moonlight not installed: {ex.GetType().Name} {ex.Message}");
                    throw new StreamRefusedException(L10n.Get(ex is InvalidDataException ? "MoonlightNotGenuine" : "MoonlightNotDownloaded"));
                }
                allow(StartLimit);
            }
            if (!host.EnginePaired)
            {
                say(L10n.Format("PairingMoonlightWith0", host.Name), 0.5);
                if (!await PairEngineAsync(host, ct)) throw new StreamRefusedException(L10n.Format("MoonlightDidntPairWith0", host.Name));
                Update(host.Id, h => h with { EnginePaired = true });
            }
            if (!info.ControllerReady)
            {
                say(L10n.Get("ThePcHasNoControllerDriver"), 0.6);
                await Task.Delay(NoteTime, ct);
            }

            say(L10n.Format("StartingGame0OnXbox1", title.Name, host.Name), 0.7);
            var (width, height, hz) = CommandCenterBridge.CurrentDisplayMode();
            var screen = MoonlightCommands.Mode(width, height, hz);
            string stream = HostProtocol.NewId();
            bool mayHaveOne = true; // the PC may have made a display for this device, which goes when it is told that nothing is streamed
            try
            {
                var (outcome, display) = HostDisplay.Read(await AskAsync(host.Id, HttpMethod.Post, "/v1/launch",
                    new LaunchRequest { Key = route.TitleRef ?? "", Width = screen.Width, Height = screen.Height, Rate = screen.Rate, Stream = stream }, TimeSpan.FromSeconds(45), ct));
                DebugLogger.Log($"[Stream] the PC was asked to start it: {outcome}; display: {display switch { null => "not spoken of", StreamedDisplay.Own => "this device's own", StreamedDisplay.Off => "off there", StreamedDisplay.Missing => "not set up there", _ => "couldn't be made" }}");
                mayHaveOne = outcome is LaunchOutcome.NoAnswer || display == StreamedDisplay.Own;
                if (outcome != LaunchOutcome.Started)
                    throw new StreamRefusedException(outcome switch
                    {
                        LaunchOutcome.NotThere => L10n.Format("Game0IsntOn1", title.Name, host.Name),
                        LaunchOutcome.NotPaired => L10n.Format("PairWith0Again", host.Name),
                        LaunchOutcome.NoAnswer => L10n.Format("Pc0DidntAnswer", host.Name),
                        LaunchOutcome.InUse => L10n.Format("Pc0StreamsToAnotherDevice", host.Name),
                        _ => L10n.Format("Pc0CouldntStart1", host.Name, title.Name),
                    });
                if (HostDisplay.WorthANote(display, host.Id, _toldNoDisplay))
                {
                    say(L10n.Get("ThePcsNormalScreenIsStreamed"), 0.75);
                    await Task.Delay(NoteTime, ct);
                }
                ct.ThrowIfCancellationRequested();
                var moonlight = Moonlight.Start(MoonlightCommands.Stream(host.Address, width, height, hz));
                if (display == StreamedDisplay.Own) _ = KeepDisplayAsync(host, moonlight.Id, stream);
                mayHaveOne = false;
                return moonlight;
            }
            finally { if (mayHaveOne) _ = TellAsync(host, stream, over: true); }
        }

        /// <summary>The PCs the player was told about since Scarlett started, that they have no display for this device.</summary>
        private readonly HashSet<string> _toldNoDisplay = [];

        /// <summary>Keeps the PC's display for this device there while this Moonlight runs, and has it go with it.</summary>
        private static async Task KeepDisplayAsync(PairedHost host, int moonlight, string stream)
        {
            try
            {
                // Held here on its own: the stream's is let go once its window has closed.
                using var process = Process.GetProcessById(moonlight);
                await HostDisplay.KeepAsync(() => !process.HasExited, over => TellAsync(host, stream, over));
                DebugLogger.Log("[Stream] the PC's display for this device is let go");
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { await TellAsync(host, stream, over: true); } // gone already
            catch (Exception ex) { DebugLogger.Log($"[Stream] the PC's display: {ex.GetType().Name}"); }
        }

        private static async Task<HostAnswer?> TellAsync(PairedHost host, string stream, bool over)
        {
            try { return await AskAsync(host.Id, HttpMethod.Post, "/v1/stream", new StreamWord { Over = over, Stream = stream }, TimeSpan.FromSeconds(8), CancellationToken.None); }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Stream] the PC wasn't told about the stream: {ex.GetType().Name}");
                return null;
            }
        }

        /// <summary>Moonlight's picture never came: it may not be paired any more (Sunshine was set up again), which the next start then does.</summary>
        public static void StreamDidntOpen(StreamRoute route) => Update(route.TargetId, h => h with { EnginePaired = false });

        /// <summary>The PC's word that it is on, woken first when it doesn't answer, with its Sunshine there when it is set up.</summary>
        private async Task<HostAnnouncement> WakeAsync(PairedHost host, Action<string, double> say, CancellationToken ct)
        {
            var (state, info) = await ReachAsync(host, search: false, ct);
            var started = Stopwatch.StartNew();
            var limit = WakeLimit;
            if (info == null && state != HostState.NotPaired)
            {
                if (state == HostState.Asleep) await SendWakeAsync(host); // at once: whether it only moved is looked into while it wakes
                (state, info) = await ReachAsync(host, search: true, ct);
                // On another network a wake-up call goes nowhere.
                if (info == null && state == HostState.Asleep) say(L10n.Format("WakingXbox0", host.Name), 0.2);
                else limit = TimeSpan.Zero;
            }
            for (int i = 0; info == null && state != HostState.NotPaired && started.Elapsed < limit; i++)
            {
                if (i % 3 == 0) await SendWakeAsync(host);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
                (state, info) = await ReachAsync(host, search: i % 3 == 2, ct);
            }
            // Just woken or just started: Sunshine comes up after Scarlett Host.
            for (var engine = Stopwatch.StartNew(); info is { EngineReady: false, Engine: not null } && engine.Elapsed < EngineLimit;)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
                (state, info) = await ReachAsync(host, search: false, ct);
            }
            _seen[host.Id] = new Seen(state, info, DateTime.UtcNow);
            if (state == HostState.NotPaired) throw new StreamRefusedException(L10n.Format("PairWith0Again", host.Name));
            return info ?? throw new StreamRefusedException(L10n.Format("Pc0DidntAnswer", host.Name));
        }

        /// <summary>The wake-up call, to each of the PC's adapters on each network this device is on.</summary>
        private static async Task SendWakeAsync(PairedHost host)
        {
            var networks = Networks();
            using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            foreach (var mac in host.Macs.Select(HostProtocol.ParseMac).OfType<byte[]>())
                await BroadcastAsync(udp, HostProtocol.MagicPacket(mac), networks, 9);
        }

        /// <summary>
        /// Pairs Moonlight here with Sunshine there without the player: Moonlight asks for it with a PIN Scarlett picks, which
        /// the PC gets sealed and gives Sunshine. True once Moonlight can use it. More than one try, each with a PIN of its
        /// own (<see cref="MoonlightCommands.PairAgain"/>).
        /// </summary>
        private async Task<bool> PairEngineAsync(PairedHost host, CancellationToken ct)
        {
            for (int tries = 1; ; tries++)
            {
                if (await MoonlightPairedAsync(host, ct)) return true;
                var (paired, status) = await PairEngineOnceAsync(host, ct);
                if (paired) return true;
                if (!MoonlightCommands.PairAgain(status, tries)) return false;
                DebugLogger.Log($"[Stream] Moonlight didn't pair, try {tries}");
            }
        }

        private async Task<(bool Paired, int? Status)> PairEngineOnceAsync(PairedHost host, CancellationToken ct)
        {
            if ((await SecretStore.ReadAsync(TokenName(host.Id))).Value is not { } token) return (false, null);
            string pin = HostProtocol.NewEnginePin();
            using var moonlight = Moonlight.Start(MoonlightCommands.Pair(host.Address, pin));
            ChildProcessJob.Add(moonlight, "Moonlight, pairing");
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1.5), ct); // until it has reached Sunshine; the PC waits a little too
                var answer = await AskAsync(host.Id, HttpMethod.Post, "/v1/engine/pair", new EnginePairRequest { SealedPin = HostProtocol.SealPin(token, pin) }, TimeSpan.FromSeconds(60), ct);
                DebugLogger.Log($"[Stream] the PC was asked to pair Moonlight: {answer?.Status.ToString() ?? "no answer"}");
                if (answer?.Status != 204) return (false, answer?.Status);
                await Task.Delay(TimeSpan.FromSeconds(1.5), ct); // it writes what it was given
            }
            finally { await Moonlight.EndAsync(moonlight); } // its window stays however it went
            return (await MoonlightPairedAsync(host, ct), 204);
        }

        private static async Task<bool> MoonlightPairedAsync(PairedHost host, CancellationToken ct)
        {
            using var list = Moonlight.Start(MoonlightCommands.List(host.Address));
            ChildProcessJob.Add(list, "Moonlight, looking");
            try
            {
                // Asked for its exit code, not waited for: one that hangs while it exits never goes by itself (ToolProcess).
                for (var until = DateTime.UtcNow + TimeSpan.FromSeconds(20); !list.HasExited; await Task.Delay(150, ct))
                    if (DateTime.UtcNow >= until) return false;
                return list.ExitCode == 0;
            }
            finally { await Moonlight.EndAsync(list); }
        }

        // ── Asking ──────────────────────────────────────────────────────

        private static Task<HostAnswer?> AskAsync(string id, HttpMethod method, string path, object? body, TimeSpan limit, CancellationToken ct) =>
            Find(id) is { } host ? AskAsync(host, method, path, body, limit, ct) : Task.FromResult<HostAnswer?>(null);

        private static async Task<HostAnswer?> AskAsync(PairedHost host, HttpMethod method, string path, object? body, TimeSpan limit, CancellationToken ct)
        {
            var token = await SecretStore.ReadAsync(TokenName(host.Id));
            // Windows doesn't have it any more (the settings came from another device): only pairing again helps.
            if (token.State == SecretState.None) return new HostAnswer(HostClient.NotPaired, []);
            return token.Value == null ? null : await Client.SendAsync(host, ClientId(), token.Value, method, path, body, limit, ct);
        }

        private static string TokenName(string id) => "ScarlettHost:" + id;

        /// <summary>A paired PC as it is known now, saved when that is news.</summary>
        private static void Update(string id, Func<PairedHost, PairedHost> change)
        {
            lock (SettingsGate)
            {
                if (Find(id) is not { } before || change(before) is var after && Same(before, after)) return;
                StreamRoutes.Settings.Hosts = StreamRoutes.Settings.Hosts.Select(h => h.Id == id ? change(h) : h).ToList();
                SettingsStore.Save();
            }
        }

        private static bool Same(PairedHost a, PairedHost b) => a with { Macs = b.Macs } == b && a.Macs.SequenceEqual(b.Macs);

        // ── The games, kept ─────────────────────────────────────────────

        private static string GamesFile(string id) => Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "streaming", $"pc-{id}.json");

        private static IReadOnlyList<HostGame> ReadGames(string id)
        {
            try { return HostProtocol.IsId(id) && File.Exists(GamesFile(id)) ? HostRoutes.Sensible(HostClient.Parse<List<HostGame>>(File.ReadAllBytes(GamesFile(id)))) : []; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
        }

        private static void WriteGames(string id, IReadOnlyList<HostGame> games)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(GamesFile(id))!);
                File.WriteAllBytes(GamesFile(id), JsonSerializer.SerializeToUtf8Bytes(games));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { DebugLogger.Log($"[Stream] a PC's games not kept: {ex.GetType().Name}"); }
        }
    }
}
