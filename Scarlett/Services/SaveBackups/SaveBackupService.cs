using Microsoft.UI.Dispatching;
using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services.SaveBackups
{
    /// <summary>How a backup or a restore ended.</summary>
    internal enum SaveOutcome
    {
        Done,
        /// <summary>The newest copy already has these saves.</summary>
        Same,
        /// <summary>The saves are older than the newest copy: not copied unless the player says so.</summary>
        Older,
        /// <summary>No saves were found.</summary>
        Nothing,
        /// <summary>Which game it is has to be said by the player first.</summary>
        NotSure,
        /// <summary>Nothing in the list is like it, or the game picked is no longer in it.</summary>
        NoMatch,
        /// <summary>The game runs or is suspended.</summary>
        Running,
        /// <summary>A restore: the saves there are now couldn't be copied first, so nothing was changed.</summary>
        NotKept,
        Failed,
    }

    /// <summary>A copy of a game's saves.</summary>
    /// <param name="Folder">The folder Ludusavi finds it in.</param>
    /// <param name="BeforeRestoring">It was made just before a restore, and is kept apart from the others.</param>
    internal sealed record SaveCopy(string Title, string Id, DateTimeOffset When, string Folder, bool BeforeRestoring);

    /// <summary>What there is to copy now.</summary>
    /// <param name="Written">When the newest of the files was last written.</param>
    internal sealed record CurrentSaves(int Files, long Bytes, DateTimeOffset? Written, bool Known);

    /// <summary>
    /// Save backups (Settings → Library → Save backups; Experimental channel, off at first): dated copies of the saves of
    /// games added by hand, made with <see cref="Ludusavi"/> after such a game closes, and put back when the player asks.
    /// </summary>
    /// <remarks>
    /// A game that is started is marked as played, in save-backups.json. The mark goes once its saves were looked at after
    /// it closed, so whichever way it ended (closed, crashed, closed from Quick Resume, or while Scarlett itself was closed)
    /// there is one backup: at the next look, or the next start. Nothing here asks Windows to stay awake: a backup that sleep
    /// or a shutdown cuts off leaves the earlier copies whole, and the mark brings it back.
    /// </remarks>
    internal static class SaveBackupService
    {
        private static readonly string StatePath = Path.Combine(ApplicationData.Current.LocalFolder.Path, "save-backups.json");
        private static readonly object Gate = new();
        private static SaveBackupState? _state;

        /// <summary>The time a game's last writes get after it closed, and what a file still held gets before the second try.</summary>
        private static readonly TimeSpan Settle = TimeSpan.FromSeconds(5), TryAgain = TimeSpan.FromSeconds(20);

        private static DispatcherQueueTimer? _timer;
        private static Action<string, NoticeKind>? _notice;

        /// <summary>Games left alone until they are played again: their backup failed, or Scarlett can't tell when they run (UI thread).</summary>
        private static readonly HashSet<string> Tried = new();
        /// <summary>The backup under way for a game, to be cut off when it starts.</summary>
        private static readonly Dictionary<string, CancellationTokenSource> UnderWay = new();
        private static readonly HashSet<string> RestoringNow = new();

        /// <summary>On the Experimental channel: on Stable nothing is shown, downloaded or run.</summary>
        public static bool Offered => ExperimentalFeatures.IsOn(ExperimentalFeature.SaveBackups);

        public static bool On => Offered && SettingsStore.Data.SaveBackups;

        /// <summary>
        /// Where copies go unless the player picked a folder: in the user's own folder, which stays when Scarlett is
        /// uninstalled and which OneDrive doesn't take up as it can Documents. Outside AppData on purpose (see Ludusavi).
        /// </summary>
        public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Scarlett Save Backups");

        public static string Folder => SettingsStore.Clean(SettingsStore.Data.SaveBackupFolder) ?? DefaultFolder;

        private static int CopiesToKeep => SaveBackupRules.Copies(SettingsStore.Data.SaveBackupCopies);

        // ── When ───────────────────────────────────────────────────────

        /// <summary>Call once, on the UI thread. Games played before Scarlett last closed are looked at shortly after.</summary>
        public static void Start(DispatcherQueue ui, Action<string, NoticeKind> notice)
        {
            _notice = notice;
            _timer = ui.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(30);
            _timer.Tick += (_, _) => Look();
            // The launch's own watch and Quick Resume see a game end at once; play time notices within half a minute.
            HostEvents.Bus.Subscribe<GameExited>(e =>
            {
                if (On && Waiting().Find(key => GameInfo.IdFor(key) == e.Game.Id) is { } key) PlayStats.LookNow(key);
            }, post: DispatcherPost.To(ui));
            Wake();
        }

        /// <summary>A backup or a restore of this game (its key) ended, or what it is matched with changed (UI thread).</summary>
        public static event Action<string>? Updated;

        /// <summary>Downloads what save backups need, as they are turned on. False when that failed: the next backup tries again.</summary>
        public static async Task<bool> PrepareAsync()
        {
            try
            {
                await Task.Run(async () =>
                {
                    await Ludusavi.EnsureInstalledAsync();
                    await ListAsync(CancellationToken.None);
                });
                return true;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Saves] not ready: {ex.GetType().Name} {ex.Message}");
                return false;
            }
        }

        /// <summary>The switch or the channel was changed: what is waiting is looked at, or left alone.</summary>
        public static void Changed()
        {
            if (!On)
                foreach (var backup in UnderWay.Values) backup.Cancel();
            Wake();
        }

        /// <summary>The timer runs only while a played game waits to be looked at.</summary>
        private static void Wake()
        {
            if (On && Waiting().Count > 0) _timer?.Start();
            else _timer?.Stop();
        }

        private static List<string> Waiting()
        {
            lock (Gate) return State.Games.Where(g => g.Value.Played != null && !Tried.Contains(g.Key)).Select(g => g.Key).ToList();
        }

        /// <summary>A game was started, or seen running (UI thread; PlayStats).</summary>
        public static void Played(Game game)
        {
            if (!On || !SaveBackupRules.Covers(game)) return;
            Tried.Remove(game.Key);
            Edit(game, g => g.Played = DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            StopFor(game);
            Wake();
        }

        /// <summary>
        /// The player starts this game: a backup of it under way is cut off, to be made after the game. False while its
        /// saves are being put back, when it can't start.
        /// </summary>
        public static bool MayStart(Game game)
        {
            if (RestoringNow.Contains(game.Key)) return false;
            StopFor(game);
            return true;
        }

        private static void StopFor(Game game)
        {
            if (UnderWay.TryGetValue(game.Key, out var backup)) backup.Cancel();
        }

        /// <summary>A game was taken out of the library. Its copies stay: added again under its name, it takes them up.</summary>
        public static void Removed(Game game)
        {
            lock (Gate)
            {
                if (!State.Games.TryGetValue(game.Key, out var entry) || entry.Played == null) return;
                entry.Played = null;
                Save();
            }
        }

        private static bool _looking;

        /// <summary>Backs up the games that were played and have closed (UI thread). Safe to call at any time.</summary>
        public static async void Look()
        {
            if (_looking || !On) { Wake(); return; }
            _looking = true;
            try
            {
                var waiting = Waiting();
                var games = LibraryService.Games.Where(g => waiting.Contains(g.Key) && SaveBackupRules.Covers(g)).ToList();
                if (games.Count == 0) return;
                var closed = await ClosedAsync(games);
                if (closed.Count == 0) return;
                await Task.Delay(Settle);
                // Looked at again: it may have been started in the meantime, or was only between two of its programs.
                foreach (var game in await ClosedAsync(closed)) await BackUpByItselfAsync(game);
            }
            catch (Exception ex) { DebugLogger.Log($"[Saves] look failed: {ex}"); }
            finally
            {
                _looking = false;
                Wake();
            }
        }

        private static async Task<List<Game>> ClosedAsync(List<Game> games)
        {
            games = games.Where(g => !PlayStats.InSession(g.Key)).ToList(); // play time looks at those already
            if (games.Count == 0) return games;
            var (running, known) = await Task.Run(() => (PowerService.RunningAmong(games), games.Where(CanTell).Select(g => g.Key).ToHashSet()));
            // Its last session didn't show which program it is: left alone until it is started again, not looked at for ever.
            foreach (var game in games.Where(g => !known.Contains(g.Key))) Tried.Add(game.Key);
            return games.Where(g => SaveBackupRules.IsDue(IsWaiting(g.Key), running.Contains(g.Key), QuickResume.IsSuspended(g.Key),
                PlayStats.InSession(g.Key), known.Contains(g.Key), Tried.Contains(g.Key))).ToList();
        }

        private static bool IsWaiting(string key)
        {
            lock (Gate) return State.Games.TryGetValue(key, out var g) && g.Played != null;
        }

        /// <summary>
        /// Whether Scarlett would see the game running. A link to another launcher is only known by its program once it was
        /// started here; until then its saves are only copied when the player says so.
        /// </summary>
        public static bool CanTell(Game game) =>
            GameIdentity.Programs(game).Count > 0 || GameIdentity.Folder(game) != null || LaunchIdentity.PackageFamily(game) != null;

        private static async Task BackUpByItselfAsync(Game game)
        {
            var outcome = await BackUpAsync(game, byHand: false);
            if (outcome == SaveOutcome.Failed)
            {
                await Task.Delay(TryAgain); // a program of the game's may have held a file on its way out
                if (!On || await IsRunningAsync(game)) return;
                outcome = await BackUpAsync(game, byHand: false);
            }
            switch (outcome)
            {
                case SaveOutcome.Failed:
                    Tried.Add(game.Key);
                    _notice?.Invoke(L10n.Format("SavesNotBackedUp0", game.Name), NoticeKind.Error);
                    break;
                case SaveOutcome.NotSure: TellOnce("SavesWhichGame0"); break;
                case SaveOutcome.NoMatch or SaveOutcome.Nothing: TellOnce("SavesNoneFound0"); break;
            }

            // Not a failure, but the player thinks the game is backed up: said once for a game, not after every session.
            void TellOnce(string text)
            {
                bool told = true;
                Edit(game, g => (told, g.Told) = (g.Told, true));
                if (!told) _notice?.Invoke(L10n.Format(text, game.Name), NoticeKind.Info);
            }
        }

        private static async Task<bool> IsRunningAsync(Game game) =>
            QuickResume.IsSuspended(game.Key) || await Task.Run(() => GameSession.IsRunning(game));

        // ── Backing up and restoring ───────────────────────────────────

        /// <summary>
        /// Copies a game's saves when there is something new. By itself it never copies saves older than the newest copy;
        /// by hand it says so (<see cref="SaveOutcome.Older"/>) and does it with <paramref name="evenOlder"/>.
        /// </summary>
        public static async Task<SaveOutcome> BackUpAsync(Game game, bool byHand, bool evenOlder = false)
        {
            if (!On || RestoringNow.Contains(game.Key)) return SaveOutcome.Failed;
            if (UnderWay.ContainsKey(game.Key)) return SaveOutcome.Same; // it is being made
            using var cut = new CancellationTokenSource();
            UnderWay[game.Key] = cut;
            try
            {
                if (await IsRunningAsync(game)) return SaveOutcome.Running;
                using var watch = WatchForStart(game, cut);
                var outcome = await Task.Run(() => CopyAsync(game, evenOlder, cut.Token));
                DebugLogger.Log($"[Saves] {game.Name}{(byHand ? ", by hand" : "")}: {outcome}");
                Edit(game, g =>
                {
                    g.Failed = outcome == SaveOutcome.Failed;
                    if (outcome is SaveOutcome.Done or SaveOutcome.Same) g.Told = false; // found now: worth saying again if they go
                    if (outcome is not (SaveOutcome.Failed or SaveOutcome.Running)) g.Played = null;
                });
                return outcome;
            }
            catch (OperationCanceledException)
            {
                DebugLogger.Log($"[Saves] {game.Name}: cut off, as the game starts or save backups were turned off");
                return SaveOutcome.Running;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Saves] {game.Name}: {ex.GetType().Name} {ex.Message}");
                Edit(game, g => g.Failed = true);
                return SaveOutcome.Failed;
            }
            finally
            {
                UnderWay.Remove(game.Key);
                Updated?.Invoke(game.Key);
            }
        }

        /// <summary>A game started outside Scarlett while its saves are copied cuts that off too.</summary>
        private static Timer WatchForStart(Game game, CancellationTokenSource cut) => new(_ =>
        {
            try { if (GameSession.IsRunning(game)) cut.Cancel(); }
            catch (Exception ex) { DebugLogger.Log($"[Saves] watch: {ex.Message}"); }
        }, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));

        private static async Task<SaveOutcome> CopyAsync(Game game, bool evenOlder, CancellationToken ct)
        {
            var (source, unsure) = await SourceAsync(game, ct);
            if (source == null) return unsure;
            string folder = FolderOf(game, Folder);
            var preview = await BackupRunAsync(source, folder, preview: true, CopiesToKeep, ct);
            var newest = (await CopiesInAsync(game, folder, ct)).FirstOrDefault(c => c.Title == source.Title)?.When;
            switch (SaveBackupRules.Look(preview, newest, Written))
            {
                case SaveLook.Unknown: return SaveOutcome.NoMatch;
                case SaveLook.Nothing: return SaveOutcome.Nothing;
                case SaveLook.Same: return SaveOutcome.Same;
                case SaveLook.Older when !evenOlder: return SaveOutcome.Older;
            }
            if (Unreadable(preview)) return SaveOutcome.Failed;
            NoteFolder();
            var made = await MakeCopyAsync(game, source, folder, CopiesToKeep, ct);
            return made.Failed || made.Nothing ? SaveOutcome.Failed : SaveOutcome.Done;
        }

        /// <summary>
        /// Puts a copy back in place of the saves there are now. In this order, and nothing is written over until the first
        /// two are done: what the copy would replace is listed, the saves there are now are copied to a place of their own,
        /// and that copy is held against the list. Files the copy doesn't have are left where they are.
        /// </summary>
        public static async Task<SaveOutcome> RestoreAsync(Game game, SaveCopy copy)
        {
            if (!On || UnderWay.ContainsKey(game.Key) || !RestoringNow.Add(game.Key)) return SaveOutcome.Failed;
            try
            {
                if (await IsRunningAsync(game)) return SaveOutcome.Running;
                var outcome = await Task.Run(() => PutBackAsync(game, copy));
                DebugLogger.Log($"[Saves] {game.Name}: the copy of {copy.When:u} put back: {outcome}");
                // The saves are the copy's now, and the ones before are kept: nothing is left to back up.
                if (outcome == SaveOutcome.Done) Edit(game, g => (g.Played, g.Failed) = (null, false));
                return outcome;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Saves] {game.Name}: not put back: {ex.GetType().Name} {ex.Message}");
                return SaveOutcome.Failed;
            }
            finally
            {
                RestoringNow.Remove(game.Key);
                Updated?.Invoke(game.Key);
            }
        }

        private static async Task<SaveOutcome> PutBackAsync(Game game, SaveCopy copy)
        {
            var source = Entry(game).SourceOf(copy.Title, GameFolder(game));
            var list = await RestoreRunAsync(source, copy, preview: true);
            if (list.Nothing) return SaveOutcome.Failed;

            string before = Path.Combine(FolderOf(game, Folder), SaveBackupRules.BeforeRestoring);
            int keep = SaveBackupRules.KeptBeforeRestoring(copy.BeforeRestoring);
            SaveRun? kept;
            try
            {
                if (Unreadable(await BackupRunAsync(source, before, preview: true, keep, CancellationToken.None)))
                    return SaveOutcome.NotKept;
                NoteFolder();
                kept = await MakeCopyAsync(game, source, before, keep, CancellationToken.None);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Saves] the saves there are now couldn't be copied: {ex.Message}");
                return SaveOutcome.NotKept;
            }
            if (kept.Failed) return SaveOutcome.NotKept;
            if (SaveBackupRules.NotKept(list, kept.Nothing ? null : kept, File.Exists) is { Count: > 0 } missing)
            {
                DebugLogger.Log($"[Saves] {missing.Count} saves the restore writes over aren't in the copy made first, such as {missing[0]}");
                return SaveOutcome.NotKept;
            }
            if (await IsRunningAsync(game)) return SaveOutcome.Running;
            var done = await RestoreRunAsync(source, copy, preview: false);
            return done.Failed || done.Nothing ? SaveOutcome.Failed : SaveOutcome.Done;
        }

        /// <summary>
        /// Whether a save can't be read now, as when a program holds it: looked at before a copy is begun, as Ludusavi's first
        /// copy of a game is made all the same, with an empty file in that save's place.
        /// </summary>
        private static bool Unreadable(SaveRun run)
        {
            foreach (var file in run.Present)
            {
                try { using var open = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    DebugLogger.Log($"[Saves] {file.Path} can't be read: {ex.Message}");
                    return true;
                }
            }
            return false;
        }

        /// <summary>Makes a copy. One that isn't whole, as a save couldn't be read after all, is noted and never offered.</summary>
        private static async Task<SaveRun> MakeCopyAsync(Game game, SaveSource source, string folder, int copies, CancellationToken ct)
        {
            var there = (await CopiesInAsync(game, folder, ct)).Select(c => c.Id).ToHashSet();
            var run = await BackupRunAsync(source, folder, preview: false, copies, ct);
            if (run.Failed)
                foreach (var part in (await CopiesInAsync(game, folder, ct)).Where(c => c.Title == source.Title && !there.Contains(c.Id)))
                    Edit(game, g => g.Incomplete.Add(SaveBackupGame.CopyName(part.Title, part.Id)));
            return run;
        }

        private static async Task<SaveRun> BackupRunAsync(SaveSource source, string folder, bool preview, int copies, CancellationToken ct) =>
            await ReadAsync(source, [.. Quietly, "backup", preview ? "--preview" : "--force", "--api", "--no-cloud-sync", "--path", folder,
                "--format", "zip", "--full-limit", copies.ToString(), "--differential-limit", "0", "--", source.Title], ct);

        private static async Task<SaveRun> RestoreRunAsync(SaveSource source, SaveCopy copy, bool preview) =>
            await ReadAsync(source, [.. Quietly, "restore", preview ? "--preview" : "--force", "--api", "--no-cloud-sync", "--path", copy.Folder,
                "--backup", copy.Id, "--", source.Title], CancellationToken.None);

        /// <summary>Never a question on a console nobody sees, and never the list again: that is downloaded once a day (<see cref="ListAsync"/>).</summary>
        private static readonly string[] Quietly = ["--no-manifest-update", "--no-interactive"];

        private static async Task<SaveRun> ReadAsync(SaveSource source, string[] arguments, CancellationToken ct)
        {
            var (code, answer, error) = await Ludusavi.RunAsync(source, arguments, ct);
            var run = LudusaviOutput.ReadRun(answer) ?? throw new InvalidOperationException($"Ludusavi ended with {code}: {error}");
            // Exit code 1 goes with what the answer already says; anything it doesn't say counts as failed.
            return code != 0 && run.Known ? run with { Failed = true } : run;
        }

        private static DateTimeOffset? Written(string path)
        {
            try { return File.Exists(path) ? new DateTimeOffset(File.GetLastWriteTimeUtc(path)) : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DateTimeOffset.MaxValue; } // there, and not known to be older
        }

        // ── What the pages show ────────────────────────────────────────

        /// <summary>A game's copies, the newest first, in every folder copies were put in; those made before a restore too.</summary>
        public static Task<List<SaveCopy>> CopiesAsync(Game game) => Task.Run(async () =>
        {
            List<string> folders;
            lock (Gate) folders = State.Folders.Append(Folder).Reverse().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var copies = new List<SaveCopy>();
            foreach (var folder in folders.Select(f => FolderOf(game, f)))
            {
                copies.AddRange(await CopiesInAsync(game, folder, CancellationToken.None));
                copies.AddRange((await CopiesInAsync(game, Path.Combine(folder, SaveBackupRules.BeforeRestoring), CancellationToken.None))
                    .Select(c => c with { BeforeRestoring = true }));
            }
            return copies.OrderByDescending(c => c.When).ToList();
        });

        private static async Task<List<SaveCopy>> CopiesInAsync(Game game, string folder, CancellationToken ct)
        {
            if (!Directory.Exists(folder)) return [];
            // Without a name it lists every game it finds copies of there: also what was backed up under another choice.
            var (code, answer, error) = await Ludusavi.RunAsync(SaveSource.Own(folder), [.. Quietly, "backups", "--api", "--path", folder], ct);
            var found = LudusaviOutput.ReadCopies(answer) ?? throw new InvalidOperationException($"Ludusavi ended with {code}: {error}");
            var entry = Entry(game);
            return found.Where(c => entry.IsWhole(c.Title, c.Id)).Select(c => new SaveCopy(c.Title, c.Id, c.When, folder, false)).ToList();
        }

        /// <summary>What would be copied now, for the page; null when which game it is isn't settled.</summary>
        public static Task<CurrentSaves?> CurrentAsync(Game game) => Task.Run(async () =>
        {
            var (source, _) = await SourceAsync(game, CancellationToken.None);
            if (source == null) return null;
            var run = await BackupRunAsync(source, FolderOf(game, Folder), preview: true, CopiesToKeep, CancellationToken.None);
            var present = run.Present.ToList();
            var written = present.Select(f => Written(f.Path)).Where(w => w != null && w != DateTimeOffset.MaxValue).DefaultIfEmpty(null).Max();
            return (CurrentSaves?)new CurrentSaves(present.Count + run.Registry.Count(r => r.Change != "Removed"), run.Bytes, written, run.Known);
        });

        /// <summary>What a game is matched with: its name in the list, or the folder the player picked.</summary>
        public static (string? Title, string? OwnFolder, bool Failed) Chosen(Game game)
        {
            lock (Gate) return State.Games.TryGetValue(game.Key, out var g) ? (g.Title, g.OwnFolder, g.Failed) : (null, null, false);
        }

        /// <summary>The player says which game of the list it is, or where its saves are.</summary>
        public static void Choose(Game game, string? title, string? ownFolder)
        {
            DebugLogger.Log($"[Saves] {game.Name} is {(ownFolder != null ? "backed up from a folder of its own" : title)}, by choice");
            Edit(game, g => g.Choose(title, ownFolder));
            Updated?.Invoke(game.Key);
            Played(game); // its saves are looked at as after a session: soon, and not while it is open
            Look();
        }

        /// <summary>Whether a folder can be backed up as a game's saves: of its own, and apart from the copies.</summary>
        public static bool CanBeSaves(string folder) =>
            Path.TrimEndingDirectorySeparator(folder).Length > 3 && !GameIdentity.IsShared(folder) && SaveBackupRules.Apart(folder, Folder);

        /// <summary>Whether copies can go to a folder: none of the save folders the player picked is in it, or around it.</summary>
        public static bool CanHoldCopies(string folder)
        {
            lock (Gate) return State.Games.Values.All(g => g.OwnFolder is not { } saves || SaveBackupRules.Apart(saves, folder));
        }

        /// <summary>The games in the list like <paramref name="name"/>, for the player to pick from.</summary>
        public static Task<SaveMatch> SearchAsync(string name) => Task.Run(async () =>
        {
            await ListAsync(CancellationToken.None);
            return ReadList(name);
        });

        // ── Which game it is ───────────────────────────────────────────

        private static async Task<(SaveSource? Source, SaveOutcome Unsure)> SourceAsync(Game game, CancellationToken ct)
        {
            var entry = Entry(game);
            if (entry.OwnFolder == null) await ListAsync(ct);
            if (entry.Source(GameFolder(game)) is { } chosen) return (chosen, default);
            var match = await SteamTitleAsync(game, ct) is { } steam ? new SaveMatch(steam, []) : ReadList(game.Name);
            DebugLogger.Log($"[Saves] {game.Name} in Ludusavi's list: {match.Sure ?? $"not sure, {match.Likely.Count} like it"}");
            if (match.Sure == null) return (null, match.Likely.Count > 0 ? SaveOutcome.NotSure : SaveOutcome.NoMatch);
            Edit(game, g => g.Title = match.Sure);
            return (SaveSource.Listed(match.Sure, GameFolder(game)), default);
        }

        /// <summary>A Steam shortcut added by hand names its game by Steam's own number: no doubt there.</summary>
        private static async Task<string?> SteamTitleAsync(Game game, CancellationToken ct)
        {
            if (LaunchIdentity.SteamAppId(game) is not { } app) return null;
            var (_, answer, _) = await Ludusavi.RunAsync(null, [.. Quietly, "find", "--api", "--steam-id", app], ct);
            return LudusaviOutput.ReadFound(answer);
        }

        private static SaveMatch ReadList(string name)
        {
            using var list = new StreamReader(new FileStream(Ludusavi.ListFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return SaveTitles.Find(SaveTitles.Read(list), name);
        }

        private static readonly SemaphoreSlim ListLock = new(1, 1);

        /// <summary>
        /// Downloads the list of games when it is a day old. It is fetched whole, so nothing about the player's games is
        /// sent. Offline the one on the disk does; only without any does this throw.
        /// </summary>
        private static async Task ListAsync(CancellationToken ct)
        {
            await ListLock.WaitAsync(ct);
            try
            {
                bool there = File.Exists(Ludusavi.ListFile);
                DateTimeOffset? At(long? unix) => unix is long at ? DateTimeOffset.FromUnixTimeSeconds(at) : null;
                bool old;
                lock (Gate) old = SaveBackupRules.ListIsOld(there ? At(State.ListAt) : null, At(State.ListFailedAt), DateTimeOffset.UtcNow);
                if (!old) return;
                var (code, _, error) = await Ludusavi.RunAsync(null, ["--no-interactive", "manifest", "update"], ct);
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                bool got = code == 0 && File.Exists(Ludusavi.ListFile);
                lock (Gate)
                {
                    if (got) State.ListAt = now;
                    // The one on the disk counts as asked for at some time, so a failure waits its hour.
                    else { State.ListFailedAt = now; State.ListAt ??= 0; }
                    Save();
                }
                DebugLogger.Log(got ? "[Saves] Ludusavi's list is up to date" : $"[Saves] Ludusavi's list couldn't be downloaded: {error}");
                if (!got && !there) throw new IOException("Ludusavi's list couldn't be downloaded");
            }
            finally { ListLock.Release(); }
        }

        /// <summary>The folder a game is installed in, for saves kept there; null when it isn't known.</summary>
        internal static string? GameFolder(Game game)
        {
            string? program = game.LaunchKind == LaunchKind.Exe ? game.LaunchTarget : null;
            if (program != null && LaunchIdentity.IsShortcut(program)) program = GameIdentity.ResolveShortcut(program);
            string? installed = game.InstallDir ?? (LaunchIdentity.SteamAppId(game) != null ? GameIdentity.Folder(game) : null);
            return SaveGameFolder.Find(installed, program, game.RunsAs, game.WorkingDir, GameIdentity.IsShared, GameFolderScan.IsGamePartName, Directory.Exists);
        }

        // ── What is kept ───────────────────────────────────────────────

        private static SaveBackupState State => _state ??=
            SafeFile.Read(StatePath, text => JsonSerializer.Deserialize(text, ScarlettJsonContext.Default.SaveBackupState)) ?? new SaveBackupState();

        private static void Save() => SafeFile.Write(StatePath, JsonSerializer.Serialize(State, ScarlettJsonContext.Default.SaveBackupState));

        private static SaveBackupGame Entry(Game game)
        {
            lock (Gate) return State.For(game.Key, game.Name, key => LibraryService.Games.Concat(LibraryService.Apps).Any(g => g.Key == key));
        }

        private static void Edit(Game game, Action<SaveBackupGame> edit)
        {
            lock (Gate)
            {
                edit(Entry(game));
                Save();
            }
        }

        private static string FolderOf(Game game, string folder) => Path.Combine(folder, Entry(game).Folder);

        /// <summary>Copies go to the present folder: noted, so they stay in the list when another is chosen.</summary>
        private static void NoteFolder()
        {
            lock (Gate)
            {
                State.Use(Folder);
                Save();
            }
        }
    }
}
