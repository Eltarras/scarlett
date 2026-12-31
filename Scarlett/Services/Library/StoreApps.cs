using Scarlett.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Asks Microsoft's store catalogue which of the installed Store apps are games (<see cref="StoreAppKinds"/>), once for
    /// each, and remembers the answers: a scan reads only those, so it never waits for the network and works offline.
    /// </summary>
    internal static class StoreApps
    {
        private static readonly string PathOnDisk = Path.Combine(ApplicationData.Current.LocalFolder.Path, "store-apps.json");
        private static readonly HttpClient Http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(25) };
        /// <summary>The waits before asking once more without a connection: a handheld that just started may not be on Wi-Fi yet.</summary>
        private static readonly TimeSpan[] TryAgainAfter = { TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5) };

        private static readonly Lazy<ConcurrentDictionary<string, StoreAppAnswer>> Answers = new(() => new(
            SafeFile.Read(PathOnDisk, text => JsonSerializer.Deserialize(text, ScarlettJsonContext.Default.DictionaryStringStoreAppAnswer)) ?? new(),
            StringComparer.OrdinalIgnoreCase));
        /// <summary>Packages with nothing to start (codecs, extensions): not asked about.</summary>
        private static readonly ConcurrentDictionary<string, byte> NothingToStart = new(StringComparer.OrdinalIgnoreCase);
        private static int _asking;

        static StoreApps() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("Scarlett-Launcher/1.0");

        /// <summary>What is known about a package; null when it has to be asked about (<see cref="Ask"/>).</summary>
        public static StoreAppAnswer? Known(string family) =>
            NothingToStart.ContainsKey(family) ? new StoreAppAnswer()
            : Answers.Value.TryGetValue(family, out var answer) && !answer.Stale(DateTimeOffset.UtcNow) ? answer : null;

        /// <summary>Ask about these packages in the background. The library is scanned again when one turns out to be a game.</summary>
        public static void Ask(IReadOnlyList<string> families)
        {
            if (families.Count == 0 || Interlocked.Exchange(ref _asking, 1) != 0) return;
            _ = Task.Run(async () =>
            {
                bool game = false;
                try { game = await AskAsync(families); }
                catch (Exception ex) { DebugLogger.Log($"[Library] asking about Store apps failed: {ex.Message}"); }
                finally { Volatile.Write(ref _asking, 0); }
                if (game) await LibraryService.RefreshAsync();
            });
        }

        private static async Task<bool> AskAsync(IReadOnlyList<string> families)
        {
            var left = families.Where(HasTile).ToList();
            bool game = false;
            for (int turn = 0; left.Count > 0; turn++)
            {
                var unanswered = new ConcurrentBag<string>();
                string? why = null;
                await Parallel.ForEachAsync(left, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (family, _) =>
                {
                    try
                    {
                        var answer = await AskAsync(family);
                        Answers.Value[family] = answer;
                        if (!answer.Game) return;
                        Volatile.Write(ref game, true);
                        DebugLogger.Log($"[Library] {family} is a game to the Microsoft Store ({answer.ProductId})");
                    }
                    catch (Exception ex)
                    {
                        unanswered.Add(family);
                        why = ex.Message;
                    }
                });
                int asked = left.Count;
                left = unanswered.ToList();
                if (left.Count < asked) Save();
                DebugLogger.Log($"[Library] asked the Microsoft Store about {asked} apps, {left.Count} without an answer{(why != null ? $": {why}" : "")}");
                // A game found is listed now; what is left is asked about after that scan.
                if (game || left.Count == 0 || turn == TryAgainAfter.Length) break;
                await Task.Delay(TryAgainAfter[turn]);
            }
            return game;
        }

        private static async Task<StoreAppAnswer> AskAsync(string family)
        {
            var answer = await InAsync(UnifiedStore.Country);
            return answer.ProductId != null ? answer : await InAsync("neutral");

            async Task<StoreAppAnswer> InAsync(string market)
            {
                using var doc = await Http.GetJsonAsync(StoreAppKinds.Url(family, market));
                return StoreAppKinds.Read(doc.RootElement, family, DateTimeOffset.UtcNow);
            }
        }

        private static bool HasTile(string family)
        {
            try
            {
                var packages = new Windows.Management.Deployment.PackageManager().FindPackagesForUser(string.Empty, family);
                if (packages.Any(package => package.GetAppListEntries().Count > 0)) return true;
            }
            catch (Exception ex) { DebugLogger.Log($"[Library] {family} can't be read: {ex.Message}"); }
            NothingToStart[family] = 0;
            return false;
        }

        private static void Save()
        {
            try { SafeFile.Write(PathOnDisk, JsonSerializer.Serialize(new Dictionary<string, StoreAppAnswer>(Answers.Value), ScarlettJsonContext.Default.DictionaryStringStoreAppAnswer)); }
            catch (Exception ex) { DebugLogger.Log($"[Library] Store apps not saved: {ex.Message}"); }
        }
    }
}
