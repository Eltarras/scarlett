using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// Every streaming route Scarlett knows of (Experimental: ExperimentalFeature.Streaming). The game page asks
    /// <see cref="For"/> when it shows a title and again whenever <see cref="Changed"/> says something new was found; the
    /// route a title was last streamed with is kept (<see cref="Remember"/>) so its one press picks it first. Nothing is read
    /// before a game's page or the Streaming settings are opened (<see cref="RefreshSoon"/>), or the Library for the consoles
    /// (<see cref="XboxConsoleShelf"/>).
    /// </summary>
    internal static class StreamRoutes
    {
        private static readonly XboxCloudStreams Cloud = new();
        public static readonly XboxConsoleStreams Consoles = new();
        public static readonly PcHostStreams Pcs = new(() => Changed?.Invoke());
        private static int _looking;

        /// <summary>The catalog, the consoles or the PCs were read (another thread): routes asked for again may differ.</summary>
        public static event Action? Changed;

        public static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.Streaming);

        public static StreamingSettings Settings => SettingsStore.Data.Streaming ??= new StreamingSettings();

        /// <summary>A title's streaming routes, as last found, in Play on…'s order. None when streaming is off or it isn't a game.</summary>
        public static IReadOnlyList<StreamRoute> For(StreamTitle? title)
        {
            if (!On || title is not { IsGame: true }) return [];
            var routes = new List<StreamRoute>();
            routes.AddRange(Pcs.RoutesFor(title));
            if (Settings.XboxConsoles) routes.AddRange(Consoles.RoutesFor(title));
            if (Settings.XboxCloud) routes.AddRange(Cloud.RoutesFor(title));
            return StreamRouteRules.Order(routes);
        }

        /// <summary>The route the title was last streamed with, or null.</summary>
        public static string? LastUsed(StreamTitle title) => Settings.LastRoute.GetValueOrDefault(title.Key);

        public static void Remember(StreamTitle title, StreamRoute route)
        {
            if (LastUsed(title) == route.Id) return;
            Settings.LastRoute[title.Key] = route.Id;
            SettingsStore.Save();
        }

        /// <summary>
        /// Looks again in the background; each part asks the network only when what it has is old. <see cref="Changed"/> comes
        /// once something was read.
        /// </summary>
        public static void RefreshSoon()
        {
            if (!On || Interlocked.Exchange(ref _looking, 1) == 1) return;
            bool cloud = Settings.XboxCloud, consoles = Settings.XboxConsoles;
            _ = Task.Run(async () =>
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                bool[] read = await Task.WhenAll(cloud ? LookAsync("cloud catalog", Cloud.RefreshAsync, cts.Token) : Task.FromResult(false),
                    consoles ? LookAsync("consoles", Consoles.RefreshAsync, cts.Token) : Task.FromResult(false),
                    LookAsync("PCs", Pcs.RefreshAsync, cts.Token));
                Interlocked.Exchange(ref _looking, 0);
                if (read.Contains(true)) Changed?.Invoke();
            });
        }

        /// <summary>The consoles alone, for the Library (<see cref="XboxConsoleShelf.LookSoon"/>). Off the UI thread.</summary>
        public static async Task ReadConsolesAsync()
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            if (await LookAsync("consoles", Consoles.RefreshAsync, cts.Token)) Changed?.Invoke();
        }

        private static async Task<bool> LookAsync(string what, Func<CancellationToken, Task<bool>> look, CancellationToken ct)
        {
            try { return await look(ct); }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Stream] {what}: couldn't look: {ex.GetType().Name} {ex.Message}");
                return true; // what was read before it failed, and that it failed, show too
            }
        }

        /// <summary>A route's name as the page shows it: "Xbox Cloud Gaming", "Living room", "GAMING-PC".</summary>
        public static string Describe(StreamRoute route) => route.TargetName;

        /// <summary>What Play on… says under a route: the PC or the console and what it can do now, or what kind of streaming it is.</summary>
        public static string Detail(StreamRoute route)
        {
            if (route.Kind == PlayRoute.XboxCloud) return L10n.Get("CloudStreaming");
            if (route.Kind == PlayRoute.PcHost)
                return PcHostStreams.Find(route.TargetId) is { } pc ? $"{L10n.Get("GamingPc")} · {Describe(Pcs.StateOf(pc))}" : L10n.Get("GamingPc");
            if (route.TargetId == XboxConsoleRemote.WebTargetId) return L10n.Get("PickYourConsoleThere");
            if (Consoles.Find(route.TargetId) is not { } console) return L10n.Get("XboxRemotePlay");
            return console.State switch
            {
                XboxConsoleState.RemoteFeaturesOff => $"{console.Model} · {L10n.Get("RemoteFeaturesAreOff")}",
                XboxConsoleState.Off => $"{console.Model} · {L10n.Get("XboxSwitchedOff")}",
                XboxConsoleState.Asleep => $"{console.Model} · {L10n.Get("XboxAsleep")}",
                _ => $"{console.Model} · {L10n.Get("XboxRemotePlay")}",
            };
        }

        /// <summary>A paired PC's state in a word or two.</summary>
        public static string Describe(HostState state) => L10n.Get(state switch
        {
            HostState.On => "PcIsOn", HostState.Asleep => "PcAsleepOrOff", HostState.NotPaired => "PcPairAgain", _ => "PcNotFound",
        });
    }
}
