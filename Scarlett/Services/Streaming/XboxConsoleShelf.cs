using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// The player's consoles in the Library (Experimental: ExperimentalFeature.ConsoleLibrary; the rules are <see cref="ConsoleGames"/>):
    /// the tile that opens remote play, and the games on them. What was last read is kept on disk, so they are there at once
    /// and stay while a console is off. The consoles are asked for only once the Library shows (<see cref="LookSoon"/>), and
    /// everything here runs in the background: the Library takes <see cref="Current"/> as it is.
    /// </summary>
    internal static class XboxConsoleShelf
    {
        /// <summary>How long the Library is content with the last answer; a game's page asks more often (StreamRoutes.RefreshSoon).</summary>
        private const long LookEveryMs = 15 * 60_000;

        private static readonly string FilePath = Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "streaming", "xbox-consoles.json");

        /// <summary>One answer is worked into the kept list at a time.</summary>
        private static readonly SemaphoreSlim Working = new(1, 1);
        /// <summary>Guards the kept list, its file and what is shown. Never held during a request.</summary>
        private static readonly object Gate = new();
        private static KeptConsoles? _kept;
        private static bool _read;
        private static XboxConsoles? _taken;
        private static volatile ConsoleShelf _current = ConsoleShelf.None;
        private static int _started, _looking;
        private static string? _lookedFor;
        private static long _lookedAt;

        /// <summary>What the Library shows now.</summary>
        public static ConsoleShelf Current => _current;

        /// <summary><see cref="Current"/> is another one (any thread).</summary>
        public static event Action? Changed;

        private static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.ConsoleLibrary) && StreamRoutes.Settings.XboxConsoles;

        /// <summary>As Scarlett starts, with the stores' own lists: what was kept is shown again. Asks the network nothing.</summary>
        public static void LoadSoon()
        {
            if (On) _ = Task.Run(TakeAsync);
        }

        /// <summary>The Library shows: the consoles are asked for again if that was a while ago, or for another account.</summary>
        public static void LookSoon()
        {
            if (!On) { Publish(); return; }
            if (Interlocked.Exchange(ref _looking, 1) == 1) return;
            _ = Task.Run(async () =>
            {
                try
                {
                    await TakeAsync();
                    string? account = XboxFriends.Xuid;
                    if (_lookedAt != 0 && _lookedFor == account && Environment.TickCount64 - _lookedAt < LookEveryMs) return;
                    await StreamRoutes.ReadConsolesAsync();
                    (_lookedFor, _lookedAt) = (XboxFriends.Xuid, Environment.TickCount64);
                    await TakeAsync();
                }
                catch (Exception ex) { DebugLogger.Log($"[Stream] consoles for the Library: {ex.GetType().Name} {ex.Message}"); }
                finally { Interlocked.Exchange(ref _looking, 0); }
            });
        }

        /// <summary>Streaming or Xbox remote play was turned on or off: what is known already comes and goes at once.</summary>
        public static void SettingsChanged()
        {
            Publish();
            LoadSoon();
        }

        /// <summary>Signed out of Xbox: the list goes with the sign-in, from the disk too.</summary>
        public static void Forget()
        {
            lock (Gate) (_kept, _taken, _read) = (null, null, true);
            Publish();
            _ = Task.Run(() =>
            {
                lock (Gate)
                {
                    if (_kept != null) return; // signed in again meanwhile: its own list is written over it
                    try
                    {
                        if (File.Exists(FilePath)) SafeFile.WriteWithBackup(FilePath, JsonSerializer.Serialize(new KeptConsoles(), ScarlettJsonContext.Default.KeptConsoles));
                    }
                    catch (Exception ex) { DebugLogger.Log($"[Stream] the consoles' list couldn't be cleared: {ex.GetType().Name}"); }
                }
            });
        }

        /// <summary>
        /// Reads the kept list the first time, works the consoles' last answer into it with the names and art the Microsoft
        /// Store has, and shows what came of it. In the background.
        /// </summary>
        private static async Task TakeAsync()
        {
            await XboxFriends.SignInReadAsync();
            await Working.WaitAsync();
            try
            {
                if (Interlocked.Exchange(ref _started, 1) == 0)
                {
                    // A game's page or the settings read the consoles, or Windows said at last who is signed in.
                    StreamRoutes.Changed += LoadSoon;
                    SecretStore.Answered += name => { if (name == XboxFriends.SignInSecret) LoadSoon(); };
                }
                KeptConsoles? before;
                lock (Gate)
                {
                    if (!_read) _kept = SafeFile.Read(FilePath, json => JsonSerializer.Deserialize(json, ScarlettJsonContext.Default.KeptConsoles));
                    _read = true;
                    before = _kept;
                }
                if (XboxFriends.Xuid is not { } account || StreamRoutes.Consoles.Known is not { } now || ReferenceEquals(now, _taken)) return;
                var kept = ConsoleGames.Merge(before, account, now);
                string language = System.Globalization.CultureInfo.CurrentUICulture.Name;
                if (ConsoleGames.ToAsk(kept, language) is { Count: > 0 } ids)
                {
                    try { ConsoleGames.Take(kept, ids, await StoreCatalog.XboxProductsAsync(ids), language); }
                    // They have the console's own names meanwhile, and are asked for again with the next answer.
                    catch (Exception ex) { DebugLogger.Log($"[Stream] names for {ids.Count} console games: {ex.GetType().Name} {ex.Message}"); }
                }
                lock (Gate)
                {
                    if (XboxFriends.Xuid != account) return; // signed out meanwhile
                    (_kept, _taken) = (kept, now);
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                    SafeFile.Write(FilePath, JsonSerializer.Serialize(kept, ScarlettJsonContext.Default.KeptConsoles));
                }
                DebugLogger.Log($"[Stream] the Library's consoles: {kept.Consoles.Count}, with {kept.Games.Count} games");
            }
            catch (Exception ex) { DebugLogger.Log($"[Stream] the consoles' list: {ex.GetType().Name} {ex.Message}"); }
            finally
            {
                Working.Release();
                Publish();
            }
        }

        private static void Publish()
        {
            lock (Gate)
            {
                bool on = On; // off, not even the sign-in is asked about
                var state = !on || XboxFriends.XuidUnreadable ? ConsoleAccount.NotKnown
                    : !XboxFriends.SignedIn ? ConsoleAccount.SignedOut
                    : StreamRoutes.Consoles.Failed ? ConsoleAccount.NoAnswer : ConsoleAccount.SignedIn;
                var shelf = ConsoleGames.Shelf(on, state, on ? XboxFriends.Xuid : null, _kept);
                if (shelf.ShowsSame(_current)) return;
                _current = shelf;
            }
            Changed?.Invoke();
        }
    }
}
