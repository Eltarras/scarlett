using Microsoft.Win32;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// Xbox's web player in a Microsoft Edge window of Scarlett's own (<see cref="XboxWebPlayer"/>): its own profile folder,
    /// so the Microsoft sign-in made in it the first time stays, apart from the player's browser.
    /// </summary>
    internal static class XboxPlayerWindow
    {
        private static string ProfileDir => Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "xbox-player");

        /// <summary>Edge's program, as Windows registers it (App Paths), or where it installs; null when there's none.</summary>
        public static string? EdgePath()
        {
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                try
                {
                    using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe");
                    if (key?.GetValue(null) is string path && File.Exists(path)) return path;
                }
                catch { }
            }
            foreach (var root in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            {
                var path = Path.Combine(Environment.GetFolderPath(root), @"Microsoft\Edge\Application\msedge.exe");
                if (File.Exists(path)) return path;
            }
            return null;
        }

        public static ProcessStartInfo Open(string url)
        {
            var edge = EdgePath() ?? throw new InvalidOperationException(L10n.Get("StreamNeedsEdge"));
            Directory.CreateDirectory(ProfileDir);
            return new ProcessStartInfo(edge, XboxWebPlayer.EdgeArguments(url, ProfileDir))
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(edge) ?? "",
            };
        }
    }

    /// <summary>
    /// Xbox Cloud Gaming: the cloud catalog (<see cref="XboxCloudCatalog"/>), read once a day and kept on disk, and a cloud
    /// game started in Xbox's web player.
    /// </summary>
    internal sealed class XboxCloudStreams : IStreamProvider
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly TimeSpan KeepFor = TimeSpan.FromDays(1);
        private static string CacheFile => Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "streaming", "xcloud.json");

        private IReadOnlySet<string> _cloud = new HashSet<string>();
        private bool _read;

        public PlayRoute Kind => PlayRoute.XboxCloud;

        /// <summary>How many games the catalog lists (0 until it is read), for Settings.</summary>
        public int Count => Cloud().Count;

        public IEnumerable<StreamRoute> RoutesFor(StreamTitle title) =>
            XboxCloudCatalog.Routes(title, Cloud(), StreamRoutes.Settings.XboxCloud, L10n.Get("XboxCloudGaming"));

        /// <summary>The catalog as last read, from the file kept on disk the first time.</summary>
        private IReadOnlySet<string> Cloud()
        {
            if (!_read)
            {
                _read = true;
                try { if (File.Exists(CacheFile)) _cloud = XboxCloudCatalog.ParseList(File.ReadAllText(CacheFile)); }
                catch (Exception ex) { DebugLogger.Log($"[Stream] cloud catalog file: {ex.GetType().Name}"); }
            }
            return _cloud;
        }

        public async Task RefreshAsync(CancellationToken ct)
        {
            if (!StreamRoutes.Settings.XboxCloud) return;
            Cloud();
            if (File.Exists(CacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(CacheFile) < KeepFor && _cloud.Count > 0) return;
            string language = CultureInfo.CurrentUICulture.Name.ToLowerInvariant() is { Length: > 0 } l ? l : "en-us";
            string url = $"https://catalog.gamepass.com/sigls/v2?id={XboxCloudCatalog.CloudListId}&language={language}&market={UnifiedStore.Country}";
            var json = await Http.GetStringAsync(url, ct);
            var ids = XboxCloudCatalog.ParseList(json);
            DebugLogger.Log($"[Stream] cloud catalog: {ids.Count} games");
            if (ids.Count == 0) return;
            _cloud = ids;
            Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
            await File.WriteAllTextAsync(CacheFile, json, ct);
        }

        public Task<ProcessStartInfo> PrepareAsync(StreamRoute route, StreamTitle title, Action<string> say, CancellationToken ct)
        {
            if (route.TitleRef is not { Length: > 0 } product) throw new InvalidOperationException(L10n.Get("StreamNotReady"));
            say(L10n.Get("OpeningXboxCloudGaming"));
            return Task.FromResult(XboxPlayerWindow.Open(XboxWebPlayer.CloudLaunchUrl(product, title.Name)));
        }
    }

    /// <summary>
    /// Remote play from the player's own Xbox (<see cref="XboxConsoleRemote"/>), with Scarlett's Xbox sign-in (Settings →
    /// Accounts): the consoles and what each has installed, looked at again when the game page opens; starting a stream
    /// wakes the console, starts the game on it, and opens Xbox's remote play in the web player.
    /// </summary>
    internal sealed class XboxConsoleStreams : IStreamProvider
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly string SessionId = Guid.NewGuid().ToString();

        private IReadOnlyList<XboxConsole> _consoles = Array.Empty<XboxConsole>();
        private IReadOnlyDictionary<string, IReadOnlyList<XboxInstalledApp>> _installed = new Dictionary<string, IReadOnlyList<XboxInstalledApp>>();

        public PlayRoute Kind => PlayRoute.XboxConsole;

        public IReadOnlyList<XboxConsole> Consoles => _consoles;

        /// <summary>Why no console is listed, for Settings: not signed in, or Xbox refused. Null when it answered.</summary>
        public string? Problem { get; private set; }

        public string? Model(string consoleId) => _consoles.FirstOrDefault(c => c.Id == consoleId)?.Model;

        public IEnumerable<StreamRoute> RoutesFor(StreamTitle title) =>
            XboxConsoleRemote.Routes(title, _consoles, _installed, StreamRoutes.Settings.XboxConsoles && XboxFriends.SignedIn);

        public async Task RefreshAsync(CancellationToken ct)
        {
            if (!StreamRoutes.Settings.XboxConsoles) return;
            if (!XboxFriends.SignedIn)
            {
                Problem = L10n.Get("SignInToXboxForConsoles");
                _consoles = Array.Empty<XboxConsole>();
                return;
            }
            var devices = await GetAsync(XboxConsoleRemote.DevicesPath, ct);
            if (devices == null) return;
            var consoles = XboxConsoleRemote.ParseConsoles(devices);
            var installed = new Dictionary<string, IReadOnlyList<XboxInstalledApp>>();
            foreach (var console in consoles.Where(c => c.Streaming))
                if (await GetAsync(XboxConsoleRemote.InstalledPath(console.Id), ct) is string apps)
                    installed[console.Id] = XboxConsoleRemote.ParseInstalled(apps);
            DebugLogger.Log($"[Stream] Xbox consoles: {string.Join(", ", consoles.Select(c => $"{c.Model} {c.PowerState}{(c.Streaming ? "" : " (remote play off)")}"))}"
                + (consoles.Count == 0 ? "none" : "") + $"; {installed.Values.Sum(a => a.Count)} installed titles read");
            _consoles = consoles;
            _installed = installed;
            Problem = null;
        }

        public async Task<ProcessStartInfo> PrepareAsync(StreamRoute route, StreamTitle title, Action<string> say, CancellationToken ct)
        {
            var console = _consoles.FirstOrDefault(c => c.Id == route.TargetId);
            if (console != null && !console.Awake)
            {
                say(L10n.Format("Waking0", console.Name));
                await PostAsync(XboxConsoleRemote.Wake(console.Id, SessionId), ct);
                // It takes a few seconds to wake: wait until the service says it is on (or give it a moment and go on).
                for (int i = 0; i < 12 && !ct.IsCancellationRequested; i++)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2.5), ct);
                    if (await GetAsync(XboxConsoleRemote.DevicesPath, ct) is string json
                        && XboxConsoleRemote.ParseConsoles(json).FirstOrDefault(c => c.Id == console.Id) is { Awake: true }) break;
                }
            }
            if (route.TitleRef is { Length: > 0 } product)
            {
                say(L10n.Format("Starting0On1", title.Name, console?.Name ?? route.TargetName));
                await PostAsync(XboxConsoleRemote.StartGame(route.TargetId, product, SessionId), ct);
            }
            say(L10n.Get("OpeningXboxRemotePlay"));
            return XboxPlayerWindow.Open(XboxWebPlayer.RemotePlayUrl);
        }

        private static async Task<string?> GetAsync(string path, CancellationToken ct)
        {
            using var request = await RequestAsync(HttpMethod.Get, path, null);
            if (request == null) return null;
            using var response = await Http.SendAsync(request, ct);
            return await ReadAsync(response, path, ct);
        }

        private static async Task PostAsync(string body, CancellationToken ct)
        {
            using var request = await RequestAsync(HttpMethod.Post, XboxConsoleRemote.CommandsPath, body)
                ?? throw new InvalidOperationException(L10n.Get("SignInToXboxForConsoles"));
            using var response = await Http.SendAsync(request, ct);
            if (await ReadAsync(response, XboxConsoleRemote.CommandsPath, ct) == null)
                throw new InvalidOperationException(L10n.Get("XboxConsoleDidntAnswer"));
        }

        private static async Task<HttpRequestMessage?> RequestAsync(HttpMethod method, string path, string? body)
        {
            if (await XboxFriends.AuthorizationAsync() is not string auth) return null;
            var request = new HttpRequestMessage(method, XboxConsoleRemote.Service + path);
            request.Headers.TryAddWithoutValidation("Authorization", auth);
            foreach (var (name, value) in XboxConsoleRemote.Headers) request.Headers.TryAddWithoutValidation(name, value);
            request.Headers.TryAddWithoutValidation("Accept-Language", CultureInfo.CurrentUICulture.Name);
            if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            return request;
        }

        /// <summary>The answer's text, or null (logged) when the service refused: a refused token is renewed next time.</summary>
        private static async Task<string?> ReadAsync(HttpResponseMessage response, string path, CancellationToken ct)
        {
            if (response.IsSuccessStatusCode) return await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) XboxFriends.ForgetToken();
            DebugLogger.Log($"[Stream] Xbox console service refused {path.Split('?')[0]}: {(int)response.StatusCode}");
            return null;
        }
    }
}
