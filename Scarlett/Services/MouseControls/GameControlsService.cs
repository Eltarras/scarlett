using Scarlett.Models;
using Scarlett.Services.FrameLimiter;
using Scarlett.Services.Library;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Services.MouseControls
{
    /// <summary>
    /// Who has the controller in each game of the library, as saved: the game itself, Scarlett's Mouse controls or a layout
    /// picked in Steam (one <see cref="GameControls"/> per game). Also what a game's Mouse controls are, and whether a game
    /// may have them at all (<see cref="Check"/>, worked out off the UI thread and kept for the run). The rules are in
    /// <see cref="GameControlsRules"/>, the layouts in <see cref="MouseLayouts"/>; DesktopControlsService runs them.
    /// Every list and entry in the settings is replaced, never changed in place, since other threads read them. Changes
    /// come from the UI thread.
    /// </summary>
    internal static class GameControlsService
    {
        /// <summary>What was found out about a game: whether Mouse controls may run in it and what Steam says about controllers.</summary>
        internal sealed record GameCheck(int Pid, MouseControlsAllowed Allowed, ControllerSupport Support);

        private static readonly ConcurrentDictionary<string, GameCheck> Checks = new();
        /// <summary>The same by process: a game and its launcher take turns in front, and each is looked at once.</summary>
        private static readonly ConcurrentDictionary<(string Key, int Pid), GameCheck> RunChecks = new();
        private static readonly ConcurrentDictionary<(string Key, int Pid), Task<GameCheck>> Running = new();

        /// <summary>A game's check finished (its key). Raised on any thread.</summary>
        internal static event Action<string>? Checked;

        // ------------------------------------------------------------------ the choice

        public static GameControls Chosen(string gameKey)
        {
            var data = SettingsStore.Data;
            if (DesktopControls.OnInGame(data.DesktopControls ?? new DesktopControlsSettings(), gameKey)) return GameControls.Mouse;
            return data.SteamLayoutGames?.Contains(gameKey) == true ? GameControls.SteamLayout : GameControls.Own;
        }

        /// <summary>The choice as it works now: Mouse controls in a game found to have anti-cheat leave it its own controls.</summary>
        public static GameControls InUse(Game game) =>
            GameControlsRules.InUse(Chosen(game.Key), Known(game.Key)?.Allowed ?? MouseControlsAllowed.Yes, StartedBySteam(game));

        public static void Choose(Game game, GameControls choice)
        {
            var data = SettingsStore.Data;
            data.DesktopControls = DesktopMap.WithGame(data.DesktopControls ?? new DesktopControlsSettings(), game.Key, choice == GameControls.Mouse);
            data.SteamLayoutGames = With(data.SteamLayoutGames, game.Key, choice == GameControls.SteamLayout);
            if (choice == GameControls.Mouse && Saved(game.Key) == null) Put(game.Key, new GameMouseControls { Layout = FirstLayout(game) });
            SettingsStore.Save();
            DebugLogger.Log($"[Controls] {game.Name}: {choice}{(choice == GameControls.Mouse ? ", " + MouseLayouts.Get(Saved(game.Key)?.Layout).Id : "")}");
        }

        /// <summary>The layout Mouse controls start with: one made for games, or the Desktop map for a browser or player added to the Games tab.</summary>
        private static string FirstLayout(Game game) =>
            GameIdentity.Programs(game).Any(p => DesktopControls.DesktopPrograms.Contains(DesktopMap.AppName(p) ?? "")) ? MouseLayouts.SameAsDesktop : MouseLayouts.CityBuilder;

        /// <summary>The toggle for desktop controls turned them on in a game: a Steam layout is no longer the choice. The caller saves.</summary>
        public static void LeaveSteamLayout(string gameKey) =>
            SettingsStore.Data.SteamLayoutGames = With(SettingsStore.Data.SteamLayoutGames, gameKey, on: false);

        private static List<string> With(List<string>? list, string key, bool on)
        {
            var copy = (list ?? new()).Where(k => k != key).ToList();
            if (on) copy.Add(key);
            return copy;
        }

        /// <summary>Esc is no pause in this game (GameControlsRules.KeepsEscBack): the in-game menu and Quick Resume don't press it. Any thread.</summary>
        public static bool KeepsEscBack(string gameKey) =>
            GameControlsRules.KeepsEscBack(
                Known(gameKey)?.Allowed == MouseControlsAllowed.AntiCheat ? GameControls.Own : Chosen(gameKey), Saved(gameKey)?.Layout);

        // ------------------------------------------------------------------ a game's Mouse controls

        /// <summary>What is saved for a game; null: nothing, which runs as the Desktop map.</summary>
        public static GameMouseControls? Saved(string gameKey) =>
            SettingsStore.Data.GameMouseControls?.TryGetValue(gameKey, out var own) == true ? own : null;

        /// <summary>Puts a changed copy of a game's Mouse controls in place and saves. The change returns a new instance.</summary>
        public static void Change(string gameKey, Func<GameMouseControls, GameMouseControls> change)
        {
            Put(gameKey, change(Saved(gameKey) ?? new GameMouseControls()));
            SettingsStore.Save();
        }

        private static void Put(string gameKey, GameMouseControls controls) =>
            SettingsStore.Data.GameMouseControls = new Dictionary<string, GameMouseControls>(SettingsStore.Data.GameMouseControls ?? new()) { [gameKey] = controls };

        private static (string Key, GameMouseControls? Game, DesktopControlsSettings Desktop, DesktopControlsSettings Settings)? _resolved;

        /// <summary>
        /// The settings the output runs on in a game. The same object until something they are made from changes: the output
        /// tells a change of settings from a change of window by it. UI thread.
        /// </summary>
        public static DesktopControlsSettings Resolved(string gameKey, DesktopControlsSettings desktop)
        {
            var game = Saved(gameKey);
            if (_resolved is { } kept && kept.Key == gameKey && ReferenceEquals(kept.Game, game) && ReferenceEquals(kept.Desktop, desktop)) return kept.Settings;
            var settings = MouseLayouts.Resolve(game, desktop);
            _resolved = (gameKey, game, desktop, settings);
            return settings;
        }

        // ------------------------------------------------------------------ Steam

        /// <summary>The Steam app that starts the game, or null when Steam doesn't start it (Steam Input doesn't reach it then).</summary>
        public static string? SteamApp(Game game) =>
            game.Source == GameSource.Steam && game.SourceId.Length > 0 ? game.SourceId : LaunchIdentity.SteamAppId(game);

        public static bool StartedBySteam(Game game) => SteamApp(game) != null;

        // ------------------------------------------------------------------ may they run

        /// <summary>What is known about a game already, or null.</summary>
        public static GameCheck? Known(string gameKey) => Checks.TryGetValue(gameKey, out var check) ? check : null;

        /// <summary>
        /// What is known about the game as this process runs, or null while it is being found out (<see cref="Checked"/> says
        /// when): every start is looked at again, since an update can bring anti-cheat.
        /// </summary>
        public static GameCheck? KnownRunning(Game game, int pid)
        {
            if (RunChecks.TryGetValue((game.Key, pid), out var known)) return known;
            _ = Check(game, pid);
            return null;
        }

        /// <summary>
        /// Looks at the game's folder, its programs, Steam's record of it and, while it runs (<paramref name="pid"/>), the
        /// programs running. Off the UI thread: the folder and Steam's file take a moment the first time.
        /// </summary>
        public static Task<GameCheck> Check(Game game, int pid = 0)
        {
            var known = pid == 0 ? Known(game.Key) : RunChecks.GetValueOrDefault((game.Key, pid));
            if (known != null) return Task.FromResult(known);
            return Running.GetOrAdd((game.Key, pid), key => Task.Run(() =>
            {
                try
                {
                    var check = Look(game, pid);
                    Checks[game.Key] = check;
                    if (pid > 0) RunChecks[(game.Key, pid)] = check;
                    return check;
                }
                finally
                {
                    Running.TryRemove(key, out _);
                    Checked?.Invoke(game.Key);
                }
            }));
        }

        private static GameCheck Look(Game game, int pid)
        {
            var steam = SteamControls.Unknown;
            var allowed = MouseControlsAllowed.Unchecked;
            try
            {
                if (SteamApp(game) is { } app && GameDisplayName.Apps()?.TryGetValue(app, out var record) == true) steam = record.Controls;
                string? folder = GameIdentity.Folder(game);
                var programs = GameIdentity.Programs(game).ToList<string?>();
                if (ProgramOf(pid) is { } running) programs.Add(running);
                if (programs.Count == 0) programs.Add(null);
                var facts = new AntiCheatFacts
                {
                    Source = game.Source == GameSource.Manual && StartedBySteam(game) ? GameSource.Steam : game.Source,
                    SourceId = SteamApp(game) ?? game.SourceId, Folder = folder, 
                    // As it starts, afresh: the usual look is kept for the run, and Scarlett can run for days through an update.
                    Files = pid > 0 && !string.IsNullOrWhiteSpace(folder) ? AntiCheatCheck.ScanUncached(folder) : AntiCheatCheck.ScanFolder(folder),
                    // Only while it runs: another game's anti-cheat says nothing about this one.
                    Processes = pid <= 0 ? Array.Empty<string>()
                        : LaunchMonitor.RunningProcesses().Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                };
                allowed = MouseControlsAllowed.Yes;
                foreach (var program in programs)
                {
                    var verdict = GameControlsRules.ForMouse(facts with { Program = program }, steam.Vac);
                    if (verdict > allowed) allowed = verdict;
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Controls] {game.Name} can't be checked for anti-cheat: {ex.Message}"); }
            DebugLogger.Log($"[Controls] {game.Name}{(pid > 0 ? " (running)" : "")}: Mouse controls {allowed}, controller support {steam.Support}{(steam.Vac ? ", VAC" : "")}");
            return new GameCheck(pid, allowed, steam.Support);
        }

        private static string? ProgramOf(int pid)
        {
            if (pid <= 0) return null;
            try
            {
                using var process = Process.GetProcessById(pid);
                return process.ProcessName + ".exe";
            }
            catch { return null; }
        }

        // ------------------------------------------------------------------ the offer

        /// <summary>
        /// Whether to offer Mouse controls for a game that is starting (once per game: <see cref="Offered"/>). Never for one
        /// something was chosen for, or whose controller map was changed: that player has it working.
        /// </summary>
        public static async Task<bool> ShouldOffer(Game game)
        {
            bool Asked() => SettingsStore.Data.MouseControlsOffered?.Contains(game.Key) == true;
            bool HasChoice() => Chosen(game.Key) != GameControls.Own || Saved(game.Key) != null || ControllerMap.HasOwnMap(game);
            if (game.IsApp || !StartedBySteam(game) || Asked() || HasChoice()) return false;
            var check = await Check(game);
            return GameControlsRules.ShouldOffer(check.Support, HasChoice(), Asked(), check.Allowed);
        }

        /// <summary>The offer was on screen: not again for this game.</summary>
        public static void Offered(Game game)
        {
            SettingsStore.Data.MouseControlsOffered = With(SettingsStore.Data.MouseControlsOffered, game.Key, on: true);
            SettingsStore.Save();
        }
    }
}
