using Scarlett.Services.Downloads;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// chiaki-ng (github.com/streetpea/chiaki-ng, AGPL-3.0), the PlayStation remote play client. Scarlett downloads a
    /// verified release when the player sets up a PlayStation and runs it as a separate program: it is not linked into or
    /// shipped with Scarlett (THIRD-PARTY-NOTICES.md). Registering a console (its PIN) happens once in chiaki-ng's own
    /// window, which works with a controller; after that Scarlett starts streams with its command line.
    /// </summary>
    internal static class ChiakiNg
    {
        public const string Version = "1.10.1";
        private static bool IsArm => RuntimeInformation.OSArchitecture == Architecture.Arm64;
        private static string Arch => IsArm ? "arm64" : "x64";
        private static string Url => $"https://github.com/streetpea/chiaki-ng/releases/download/v{Version}/chiaki-ng-win_{Arch}-MSYS2-portable-{Version}.zip";
        private static string Sha256 => IsArm
            ? "b69f753e076a59b2c13f1358a2bcb4a2e2a9d36f183a1614027f8d23ddf3779d"
            : "6ca3f5e6780608104d79345ab7755cfa77fefc33a41ae10651a874c43f54ea57";

        private static string Folder => Path.Combine(ApplicationData.Current.LocalFolder.Path, "tools", $"chiaki-ng-{Version}");
        public static string Exe => Path.Combine(Folder, "chiaki-ng-Win", "chiaki.exe");
        public static bool IsInstalled => File.Exists(Exe);
        private static readonly SemaphoreSlim DownloadLock = new(1, 1);

        /// <summary>Downloads and unpacks chiaki-ng when it isn't there, telling <paramref name="say"/> how far it is.</summary>
        public static async Task EnsureInstalledAsync(Action<string>? say, CancellationToken ct)
        {
            if (IsInstalled) return;
            await DownloadLock.WaitAsync(ct);
            try
            {
                if (IsInstalled) return;
                DebugLogger.Log($"[Stream] downloading chiaki-ng {Version} ({Arch})");
                var zip = Path.Combine(Path.GetTempPath(), $"scarlett-chiaki-ng-{Version}-{Arch}.zip");
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Scarlett-Launcher/1.0");
                    using var response = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct);
                    response.EnsureSuccessStatusCode();
                    long total = response.Content.Headers.ContentLength ?? 0;
                    await using var source = await response.Content.ReadAsStreamAsync(ct);
                    await using var file = File.Create(zip);
                    var buffer = new byte[1 << 16];
                    long read = 0;
                    int lastPercent = -1, n;
                    while ((n = await source.ReadAsync(buffer, ct)) > 0)
                    {
                        await file.WriteAsync(buffer.AsMemory(0, n), ct);
                        read += n;
                        int percent = total > 0 ? (int)(read * 100 / total) : -1;
                        if (percent != lastPercent && percent % 5 == 0)
                        {
                            lastPercent = percent;
                            say?.Invoke(L10n.Format("DownloadingChiakiNg0", percent));
                        }
                    }
                }
                string hash;
                await using (var check = File.OpenRead(zip)) hash = Convert.ToHexString(await SHA256.HashDataAsync(check, ct));
                if (!hash.Equals(Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(zip);
                    throw new InvalidDataException(L10n.Get("ChiakiNgCouldntBeVerified"));
                }
                say?.Invoke(L10n.Get("InstallingChiakiNg"));
                var staging = Folder + ".tmp";
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
                // ExtractToDirectory refuses entries that would land outside the folder.
                ZipFile.ExtractToDirectory(zip, staging);
                if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
                Directory.Move(staging, Folder);
                File.Delete(zip);
                if (!IsInstalled) throw new InvalidDataException(L10n.Get("ChiakiNgCouldntBeVerified"));
                DebugLogger.Log("[Stream] chiaki-ng installed");
            }
            finally { DownloadLock.Release(); }
        }

        /// <summary>chiaki-ng's own window, to register a console (its PIN) or change its settings. Returns when it closes.</summary>
        public static async Task RunWindowAsync(CancellationToken ct)
        {
            await EnsureInstalledAsync(null, ct);
            using var process = Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Exe)! });
            if (process != null) await process.WaitForExitAsync(ct);
        }

        /// <summary>The consoles registered in chiaki-ng, by nickname (its <c>list</c> command).</summary>
        public static async Task<IReadOnlyList<string>> RegisteredAsync(CancellationToken ct)
        {
            if (!IsInstalled) return Array.Empty<string>();
            var psi = new ProcessStartInfo(Exe, "list")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(Exe)!,
            };
            using var process = Process.Start(psi);
            if (process == null) return Array.Empty<string>();
            ChildProcessJob.Add(process, "chiaki-ng");
            var output = await process.StandardOutput.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return PlayStationRemote.ParseList(output);
        }

        public static ProcessStartInfo Stream(PlayStationConsole console) =>
            new(Exe, PlayStationRemote.StreamArguments(console, StreamRoutes.Settings.DualSenseHaptics))
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(Exe)!,
            };
    }

    /// <summary>
    /// PlayStation remote play: the consoles registered in chiaki-ng (Settings → Library → Streaming), found on the network
    /// by Scarlett's own search (<see cref="PlayStationRemote"/>), and the games seen running on each.
    /// </summary>
    internal sealed class PlayStationStreams : IStreamProvider
    {
        private static readonly TimeSpan Listen = TimeSpan.FromSeconds(1.5);
        private IReadOnlyList<PlayStationHost> _found = Array.Empty<PlayStationHost>();

        public PlayRoute Kind => PlayRoute.PlayStation;

        /// <summary>The consoles that answered the last search.</summary>
        public IReadOnlyList<PlayStationHost> Found => _found;

        private static StreamingSettings Settings => StreamRoutes.Settings;

        public IEnumerable<StreamRoute> RoutesFor(StreamTitle title) =>
            PlayStationRemote.Routes(title, Settings.PlayStationConsoles, _found, Settings.PlayStation && ChiakiNg.IsInstalled);

        public async Task RefreshAsync(CancellationToken ct)
        {
            if (!Settings.PlayStation && Settings.PlayStationConsoles.Count == 0) return;
            _found = await SearchAsync(ct);
            bool changed = false;
            foreach (var console in Settings.PlayStationConsoles)
            {
                var here = _found.FirstOrDefault(h => (console.HostId != null && h.HostId == console.HostId)
                                                      || string.Equals(h.HostName, console.Nickname, StringComparison.OrdinalIgnoreCase));
                if (here == null) continue;
                if (console.Address != here.Address) { console.Address = here.Address; changed = true; }
                if (console.HostId != here.HostId && here.HostId != null) { console.HostId = here.HostId; changed = true; }
                if (console.Ps5 != here.Ps5) { console.Ps5 = here.Ps5; changed = true; }
                changed |= PlayStationRemote.NoteRunning(console, here);
            }
            if (changed) SettingsStore.Save();
        }

        /// <summary>Asks every PlayStation on the network (PS4 and PS5 searches, broadcast) and gathers the answers.</summary>
        public static async Task<IReadOnlyList<PlayStationHost>> SearchAsync(CancellationToken ct)
        {
            var found = new Dictionary<string, PlayStationHost>();
            using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            foreach (var (port, ps5) in new[] { (PlayStationRemote.Ps5Port, true), (PlayStationRemote.Ps4Port, false) })
            {
                var search = PlayStationRemote.Search(ps5);
                foreach (var target in StreamNetwork.BroadcastAddresses())
                {
                    try { await udp.SendAsync(search, search.Length, new IPEndPoint(target, port)); }
                    catch (SocketException) { }
                }
            }
            using var listen = CancellationTokenSource.CreateLinkedTokenSource(ct);
            listen.CancelAfter(Listen);
            try
            {
                while (true)
                {
                    var answer = await udp.ReceiveAsync(listen.Token);
                    var address = answer.RemoteEndPoint.Address.ToString();
                    if (PlayStationRemote.ParseReply(Encoding.UTF8.GetString(answer.Buffer), address) is { } host) found[address] = host;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            return found.Values.ToArray();
        }

        public async Task<ProcessStartInfo> PrepareAsync(StreamRoute route, StreamTitle title, Action<string> say, CancellationToken ct)
        {
            var console = Settings.PlayStationConsoles.FirstOrDefault(c => c.Nickname == route.TargetId)
                ?? throw new InvalidOperationException(L10n.Get("StreamNotReady"));
            await ChiakiNg.EnsureInstalledAsync(say, ct);
            say(L10n.Format("ConnectingTo0", console.Nickname));
            return ChiakiNg.Stream(console);
        }

        /// <summary>
        /// Settings' set-up: chiaki-ng's window to register consoles, then each console it has registered is kept here with
        /// the address the search finds it at. Returns how many are set up.
        /// </summary>
        public async Task<int> SetUpAsync(CancellationToken ct)
        {
            await ChiakiNg.RunWindowAsync(ct);
            var nicknames = await ChiakiNg.RegisteredAsync(ct);
            var found = await SearchAsync(ct);
            _found = found;
            var consoles = Settings.PlayStationConsoles;
            consoles.RemoveAll(c => !nicknames.Contains(c.Nickname));
            foreach (var nickname in nicknames)
            {
                var console = consoles.FirstOrDefault(c => c.Nickname == nickname);
                if (console == null) consoles.Add(console = new PlayStationConsole { Nickname = nickname });
                if (found.FirstOrDefault(h => string.Equals(h.HostName, nickname, StringComparison.OrdinalIgnoreCase)) is { } here)
                {
                    console.Address = here.Address;
                    console.HostId = here.HostId;
                    console.Ps5 = here.Ps5;
                }
            }
            Settings.PlayStation = consoles.Count > 0;
            SettingsStore.Save();
            DebugLogger.Log($"[Stream] PlayStation set-up: {consoles.Count} registered, {consoles.Count(c => c.Address.Length > 0)} found on the network");
            return consoles.Count;
        }
    }

    /// <summary>Where a search on the local network is sent: each IPv4 adapter's broadcast address, and the general one.</summary>
    internal static class StreamNetwork
    {
        public static IReadOnlyList<IPAddress> BroadcastAddresses()
        {
            var list = new List<IPAddress> { IPAddress.Broadcast };
            try
            {
                foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(unicast.Address)) continue;
                        var ip = unicast.Address.GetAddressBytes();
                        var mask = unicast.IPv4Mask.GetAddressBytes();
                        var broadcast = new byte[4];
                        for (int i = 0; i < 4; i++) broadcast[i] = (byte)(ip[i] | ~mask[i]);
                        var address = new IPAddress(broadcast);
                        if (!list.Contains(address)) list.Add(address);
                    }
                }
            }
            catch (System.Net.NetworkInformation.NetworkInformationException) { }
            return list;
        }
    }
}
