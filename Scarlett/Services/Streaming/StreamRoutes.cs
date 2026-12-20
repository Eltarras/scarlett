using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// One way of streaming (Xbox Cloud Gaming, an Xbox, a PlayStation, a PC): which of its targets have a title, and how
    /// to start it there. <see cref="RoutesFor"/> answers from what the provider last found, at once and on any thread;
    /// <see cref="RefreshAsync"/> looks again on the network.
    /// </summary>
    internal interface IStreamProvider
    {
        PlayRoute Kind { get; }

        IEnumerable<StreamRoute> RoutesFor(StreamTitle title);

        Task RefreshAsync(CancellationToken ct);

        /// <summary>
        /// Gets the target ready (wakes a console, starts the game on it, downloads chiaki-ng…), telling the loading screen
        /// each step, and gives the program to start: the window the player streams in. Throws with a message for the
        /// player when it can't.
        /// </summary>
        Task<ProcessStartInfo> PrepareAsync(StreamRoute route, StreamTitle title, Action<string> say, CancellationToken ct);
    }

    /// <summary>
    /// Every streaming route Scarlett knows of, from each provider (Experimental: ExperimentalFeature.Streaming). The game page
    /// asks <see cref="For"/> when it opens and whenever <see cref="Changed"/> says the providers found something new; the
    /// route a title was last streamed with is kept (<see cref="Remember"/>) so its one press picks it first.
    /// </summary>
    internal static class StreamRoutes
    {
        public static readonly XboxCloudStreams XboxCloud = new();
        public static readonly XboxConsoleStreams XboxConsoles = new();
        public static readonly PlayStationStreams PlayStation = new();
        public static readonly PcHostStreams PcHosts = new();

        private static readonly IStreamProvider[] Providers = { PcHosts, XboxConsoles, PlayStation, XboxCloud };

        /// <summary>How long a look on the network is good for before the page opening asks again.</summary>
        private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2);
        private static DateTime _lookedAt = DateTime.MinValue;
        private static int _looking;

        /// <summary>A provider found something new (another thread): routes asked for again may differ.</summary>
        public static event Action? Changed;

        public static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.Streaming);

        public static StreamingSettings Settings => SettingsStore.Data.Streaming ??= new StreamingSettings();

        /// <summary>A library title's or Store product's streaming routes, as the providers last found them. None when streaming is off.</summary>
        public static IReadOnlyList<StreamRoute> For(LibraryEntry? entry, StoreGame? product)
        {
            if (!On || StreamTitles.From(entry, product) is not { IsGame: true } title) return Array.Empty<StreamRoute>();
            var routes = new List<StreamRoute>();
            foreach (var provider in Providers)
            {
                try { routes.AddRange(provider.RoutesFor(title)); }
                catch (Exception ex) { DebugLogger.Log($"[Stream] {provider.Kind}: routes for {title.Name}: {ex.GetType().Name} {ex.Message}"); }
            }
            return StreamRouteRules.Order(routes);
        }

        /// <summary>The route the title was last streamed with, or null.</summary>
        public static string? LastUsed(LibraryEntry? entry, StoreGame? product) =>
            StreamTitles.From(entry, product) is { } title && Settings.LastRoute.TryGetValue(title.Key, out var id) ? id : null;

        public static void Remember(StreamTitle title, StreamRoute route)
        {
            if (Settings.LastRoute.TryGetValue(title.Key, out var id) && id == route.Id) return;
            Settings.LastRoute[title.Key] = route.Id;
            SettingsStore.Save();
        }

        public static IStreamProvider Provider(PlayRoute kind) => Providers.First(p => p.Kind == kind);

        /// <summary>
        /// Looks again on the network, in the background, unless it did lately (<paramref name="force"/>: now). Each provider
        /// that finds something tells <see cref="Changed"/> once it has.
        /// </summary>
        public static void RefreshSoon(bool force = false)
        {
            if (!On || (!force && DateTime.UtcNow - _lookedAt < Fresh)) return;
            if (Interlocked.Exchange(ref _looking, 1) == 1) return;
            _lookedAt = DateTime.UtcNow;
            _ = Task.Run(async () =>
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                    await Task.WhenAll(Providers.Select(async p =>
                    {
                        try { await p.RefreshAsync(cts.Token); }
                        catch (Exception ex) { DebugLogger.Log($"[Stream] {p.Kind}: couldn't look: {ex.GetType().Name} {ex.Message}"); }
                    }));
                }
                finally
                {
                    Interlocked.Exchange(ref _looking, 0);
                    Changed?.Invoke();
                }
            });
        }

        /// <summary>Tells the game page to ask again (Settings changed what is set up).</summary>
        public static void Announce() => Changed?.Invoke();

        /// <summary>A target's name as the page shows it: "Xbox Cloud Gaming", "Living room (Xbox Series X)", "PS5-123", "Desk PC".</summary>
        public static string Describe(StreamRoute route) => route.Kind switch
        {
            PlayRoute.XboxCloud => L10n.Get("XboxCloudGaming"),
            PlayRoute.XboxConsole => XboxConsoles.Model(route.TargetId) is string model ? $"{route.TargetName} ({model})" : route.TargetName,
            _ => route.TargetName,
        };
    }

    /// <summary>
    /// The title a stream starts, as a game the loading screen can start: its own key ("stream:" then the route and the
    /// title), the title's name, and the program (Edge, chiaki-ng) filled in once <see cref="StartAsync"/> has it. The
    /// loading screen, the in-game menu and the return to Home then treat the stream's window as they treat a game's.
    /// </summary>
    internal static class StreamGames
    {
        public const string KeyPrefix = "stream:";

        private static readonly Dictionary<string, (StreamRoute Route, StreamTitle Title)> Pending = new();
        private static readonly object Gate = new();

        public static bool IsStream(Game g) => g.Key.StartsWith(KeyPrefix, StringComparison.Ordinal);

        public static Game For(StreamTitle title, StreamRoute route, string shownName)
        {
            string key = $"{KeyPrefix}{route.Id}:{title.Key}";
            lock (Gate) Pending[key] = (route, title);
            return new Game
            {
                Key = key, Source = GameSource.Manual, SourceId = key, Name = shownName,
                LaunchKind = LaunchKind.Exe, LaunchTarget = "",
            };
        }

        /// <summary>
        /// Starts the stream (LibraryService.LaunchAsync, for a game of <see cref="For"/>): the provider gets the target
        /// ready, then its program starts. Returns that program's process.
        /// </summary>
        public static async Task<int?> StartAsync(Game game, Action<string>? say)
        {
            (StreamRoute Route, StreamTitle Title) pending;
            lock (Gate)
                if (!Pending.TryGetValue(game.Key, out pending)) throw new InvalidOperationException(L10n.Get("StreamNotReady"));
            var (route, title) = pending;
            DebugLogger.Log($"[Stream] {title.Name}: starting on {route.Kind} {route.TargetName} ({route.Reach})");
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var start = await StreamRoutes.Provider(route.Kind).PrepareAsync(route, title, step => say?.Invoke(step), cts.Token);
            // What the launch follows: the program (its exact path), in a folder of its own where it has one.
            game.LaunchTarget = start.FileName;
            game.LaunchArgs = start.Arguments;
            game.WorkingDir = start.WorkingDirectory;
            StreamRoutes.Remember(title, route);
            using var process = Process.Start(start);
            try { return process?.Id; }
            catch (InvalidOperationException) { return null; } // already gone
        }
    }
}
