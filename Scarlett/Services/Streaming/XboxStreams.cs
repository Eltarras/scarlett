using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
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
    /// Xbox Cloud Gaming: the cloud catalog (<see cref="XboxCloudCatalog"/>) for the player's country, read once a day and
    /// kept on disk.
    /// </summary>
    internal sealed class XboxCloudStreams
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly TimeSpan KeepFor = TimeSpan.FromDays(1), TryAgainAfter = TimeSpan.FromMinutes(10);

        /// <summary>The catalog and the country it is for, replaced as one: other threads read it.</summary>
        private sealed record Catalog(string Country, IReadOnlySet<string> Games);
        private volatile Catalog? _catalog;
        private DateTime _failedAt;

        public IEnumerable<StreamRoute> RoutesFor(StreamTitle title) =>
            XboxCloudCatalog.Routes(title, _catalog is { } known && known.Country == UnifiedStore.Country ? known.Games : null, L10n.Get("XboxCloudGaming"));

        /// <summary>The catalog again when it is a day old: from its file, else the network. True when it was read. Off the UI thread.</summary>
        public async Task<bool> RefreshAsync(CancellationToken ct)
        {
            bool read = false;
            string country = UnifiedStore.Country;
            string file = Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "streaming", $"xcloud-{country}.json");
            bool fresh = File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < KeepFor;
            if (_catalog?.Country != country && File.Exists(file) && XboxCloudCatalog.ParseList(await File.ReadAllTextAsync(file, ct)) is { } kept)
            {
                _catalog = new Catalog(country, kept);
                read = true;
            }
            if ((fresh && _catalog?.Country == country) || DateTime.UtcNow - _failedAt < TryAgainAfter) return read;
            _failedAt = DateTime.UtcNow; // until the answer is in
            string language = CultureInfo.CurrentUICulture.Name is { Length: > 0 } l ? l.ToLowerInvariant() : "en-us";
            var json = await Http.GetStringAsync($"https://catalog.gamepass.com/sigls/v2?id={XboxCloudCatalog.CloudListId}&language={language}&market={country}", ct);
            if (XboxCloudCatalog.ParseList(json) is not { } games)
            {
                DebugLogger.Log("[Stream] cloud catalog: the answer isn't a list");
                return read;
            }
            DebugLogger.Log($"[Stream] cloud catalog: {games.Count} games");
            // None is an answer too (cloud gaming isn't offered there): it is kept for the day like any other.
            _catalog = new Catalog(country, games);
            _failedAt = default;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, json, ct);
            return true;
        }
    }

    /// <summary>
    /// Remote play from the player's own Xbox (<see cref="XboxConsoleRemote"/>), with Scarlett's Xbox sign-in (Settings →
    /// Accounts): the consoles and what each has installed, and a console woken and a game started on it. The stream itself is
    /// Xbox's remote play page, which opens whatever came of that.
    /// </summary>
    internal sealed class XboxConsoleStreams
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
        private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2), NoneFor = TimeSpan.FromHours(1), TryAgainAfter = TimeSpan.FromMinutes(10);
        /// <summary>How long a console gets to wake up.</summary>
        private static readonly TimeSpan WakeLimit = TimeSpan.FromSeconds(30);
        /// <summary>How long all of it may take before remote play is opened without waiting any longer.</summary>
        private static readonly TimeSpan PrepareLimit = TimeSpan.FromSeconds(55);
        private static readonly string SessionId = Guid.NewGuid().ToString();

        /// <summary>The last answer and the account it is for, replaced as one: other threads read it. Consoles null: the service didn't answer.</summary>
        private sealed record Answer(string? Account, XboxConsoles? Consoles, DateTime At);
        private volatile Answer? _answer;

        /// <summary>The consoles as last read; null while they aren't known (signed out, not read yet, or the service didn't answer).</summary>
        public XboxConsoles? Known => XboxFriends.SignedIn && _answer is { } a && a.Account == XboxFriends.Xuid ? a.Consoles : null;

        /// <summary>The service was asked for this account and didn't answer.</summary>
        public bool Failed => XboxFriends.SignedIn && _answer is { Consoles: null } a && a.Account == XboxFriends.Xuid;

        public XboxConsole? Find(string consoleId) => Known?.List.FirstOrDefault(c => c.Id == consoleId);

        public IEnumerable<StreamRoute> RoutesFor(StreamTitle title) => XboxConsoleRemote.Routes(title, Known, L10n.Get("XboxRemotePlay"));

        /// <summary>The consoles again, unless they were read lately. True when they were asked for. Off the UI thread.</summary>
        public async Task<bool> RefreshAsync(CancellationToken ct)
        {
            // A game's page and the Library may both want them: the second one finds the first one's answer.
            await _reading.WaitAsync(ct);
            try { return await ReadAsync(ct); }
            finally { _reading.Release(); }
        }

        private readonly SemaphoreSlim _reading = new(1, 1);

        private async Task<bool> ReadAsync(CancellationToken ct)
        {
            await XboxFriends.SignInReadAsync();
            if (!XboxFriends.SignedIn)
            {
                bool had = _answer != null;
                _answer = null;
                return had;
            }
            string? account = XboxFriends.Xuid;
            if (_answer is { } last && last.Account == account
                && DateTime.UtcNow - last.At < (last.Consoles == null ? TryAgainAfter : last.Consoles.List.Count == 0 ? NoneFor : Fresh)) return false;
            XboxConsoles? found = null;
            try
            {
                if (await ListAsync(ct) is { } consoles)
                {
                    var installed = new Dictionary<string, IReadOnlyList<XboxInstalledApp>>();
                    foreach (var console in consoles)
                        if (await SendAsync(HttpMethod.Get, XboxConsoleRemote.InstalledPath(console.Id), null, ct) is string answer
                            && XboxConsoleRemote.ParseInstalled(answer) is { } apps && XboxConsoleRemote.Tells(console, apps))
                            installed[console.Id] = apps;
                    found = new XboxConsoles(consoles, installed);
                    DebugLogger.Log($"[Stream] Xbox consoles: {(consoles.Count == 0 ? "none" : string.Join(", ", consoles.Select(c => $"{c.Model} {c.State}")))}; "
                        + $"{installed.Values.Sum(a => a.Count)} installed titles read");
                }
            }
            finally { _answer = new Answer(XboxFriends.Xuid ?? account, found, DateTime.UtcNow); }
            return true;
        }

        /// <summary>
        /// Gets the route's console ready: wakes it when it sleeps and starts the game on it, telling the loading screen each
        /// step. Null when that went well (or there was nothing to do); otherwise why not, for the player: remote play opens
        /// all the same, and they can start the game there. Throws only when <paramref name="left"/> is cancelled.
        /// </summary>
        public async Task<string?> PrepareAsync(StreamRoute route, StreamTitle title, Action<string> say, CancellationToken left)
        {
            using var limited = CancellationTokenSource.CreateLinkedTokenSource(left);
            limited.CancelAfter(PrepareLimit);
            var ct = limited.Token;
            if (route.TargetId == XboxConsoleRemote.WebTargetId) return null;
            string name = route.TargetName;
            string noAnswer = L10n.Format("Xbox0DidntAnswer", name);
            try
            {
                say(L10n.Format("ConnectingToXbox0", name));
                // Its state now: the one the page was shown with may be minutes old.
                if ((await ListAsync(ct))?.FirstOrDefault(c => c.Id == route.TargetId) is not { } console) return noAnswer;
                bool woken = false;
                switch (console.State)
                {
                    case XboxConsoleState.RemoteFeaturesOff: return L10n.Format("TurnOnRemoteFeaturesOn0", name);
                    case XboxConsoleState.Off: return L10n.Format("Xbox0IsSwitchedOff", name);
                    case XboxConsoleState.Asleep:
                        say(L10n.Format("WakingXbox0", name));
                        if (await SendAsync(HttpMethod.Post, XboxConsoleRemote.CommandsPath, XboxConsoleRemote.Wake(console.Id, SessionId), ct) == null) return noAnswer;
                        for (var until = DateTime.UtcNow + WakeLimit; !woken;)
                        {
                            if (DateTime.UtcNow > until) return L10n.Format("Xbox0DidntWakeUp", name);
                            await Task.Delay(TimeSpan.FromSeconds(2.5), ct);
                            woken = await IsOnAsync(console.Id, ct);
                        }
                        break;
                }
                if (route.TitleRef is not { Length: > 0 } product) return null;
                say(L10n.Format("StartingGame0OnXbox1", title.Name, name));
                string start = XboxConsoleRemote.StartGame(console.Id, product, SessionId);
                if (await SendAsync(HttpMethod.Post, XboxConsoleRemote.CommandsPath, start, ct) != null) return null;
                if (!woken) return noAnswer;
                // Just woken, it may not take commands yet: once more.
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
                return await SendAsync(HttpMethod.Post, XboxConsoleRemote.CommandsPath, start, ct) != null ? null : noAnswer;
            }
            catch (Exception ex) when (!left.IsCancellationRequested)
            {
                DebugLogger.Log($"[Stream] console: {ex.GetType().Name} {ex.Message}");
                return noAnswer;
            }
        }

        /// <summary>Whether a console being woken is on yet; a look that fails isn't the end of the wait.</summary>
        private static async Task<bool> IsOnAsync(string consoleId, CancellationToken ct)
        {
            try { return (await ListAsync(ct))?.FirstOrDefault(c => c.Id == consoleId)?.State == XboxConsoleState.On; }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                DebugLogger.Log($"[Stream] console not on yet: {ex.GetType().Name}");
                return false;
            }
        }

        private static async Task<IReadOnlyList<XboxConsole>?> ListAsync(CancellationToken ct) =>
            await SendAsync(HttpMethod.Get, XboxConsoleRemote.DevicesPath, null, ct) is string json ? XboxConsoleRemote.ParseConsoles(json) : null;

        /// <summary>The service's answer, or null (logged) when it refused or there is no Xbox sign-in; a refused token is renewed next time.</summary>
        private static async Task<string?> SendAsync(HttpMethod method, string path, string? body, CancellationToken ct)
        {
            if (await XboxFriends.AuthorizationAsync().WaitAsync(ct) is not string auth)
            {
                DebugLogger.Log("[Stream] Xbox console service: not asked, no Xbox Live token");
                return null;
            }
            using var request = new HttpRequestMessage(method, XboxConsoleRemote.Service + path);
            request.Headers.TryAddWithoutValidation("Authorization", auth);
            foreach (var (name, value) in XboxConsoleRemote.Headers) request.Headers.TryAddWithoutValidation(name, value);
            request.Headers.TryAddWithoutValidation("Accept-Language", CultureInfo.CurrentUICulture.Name);
            if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await Http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) XboxFriends.ForgetToken();
            DebugLogger.Log($"[Stream] Xbox console service refused {path.Split('?')[0]}: {(int)response.StatusCode}");
            return null;
        }
    }
}
