using System.Threading;
using System.Threading.Tasks;
using Scarlett.Models;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// The frame rate limit, per game. The AMD driver has one limit for everything (<see cref="AmdGraphics"/>), so
    /// Scarlett keeps the choices itself and writes the one that applies whenever the running game changes, the way the
    /// power limit follows the game: a game with Game profile on keeps its own limit, every other game and everything
    /// outside games gets the default. Until a limit is chosen in Scarlett nothing is written, so a limit set in AMD's
    /// own software stays; after that Scarlett's choice is written over it at the next change of game.
    /// </summary>
    internal static class FrameLimit
    {
        private static readonly object Gate = new();
        private static int _wanted;
        private static bool _started;

        public static void Start()
        {
            if (_started) return;
            _started = true;
            PowerService.Changed += ApplySoon;
            PowerService.ControlChanged += _ => ApplySoon();
            ApplySoon(); // a limit left in the driver by a game that was running when Scarlett last closed
        }

        /// <summary>The running game whose profile the limit belongs to, or null: the default applies.</summary>
        private static Game? ProfileGame() =>
            PowerService.Supported && PowerService.ScarlettControl && PowerService.ForegroundGame is Game g && PowerService.HasProfile(g) ? g : null;

        private static int? GameLimit(Game? g) => g != null && SettingsStore.Data.GameFrameLimit.TryGetValue(g.Key, out int fps) ? fps : null;

        private static int? Target() => FrameRateLimits.Target(GameLimit(ProfileGame()), SettingsStore.Data.DefaultFrameLimit);

        private static int Of(AmdGraphics.FrameRate driver) => driver.On ? driver.Fps : 0;

        /// <summary>The default limit (0 = off): what the driver has until one is chosen in Scarlett.</summary>
        public static int Default(AmdGraphics.FrameRate driver) => SettingsStore.Data.DefaultFrameLimit ?? Of(driver);

        /// <summary>
        /// A limit chosen by the player (0 = off): for the running game when its Game profile is on, otherwise (or with
        /// <paramref name="asDefault"/>, as the menu over Home asks) as the default. Returns what to tell the player when
        /// the driver has no frame rate limit, or null.
        /// </summary>
        public static string? Set(int fps, bool asDefault = false)
        {
            var driver = AmdGraphics.Read().FrameLimit;
            if (!driver.Supported) return AmdGraphics.SetFrameLimit(fps > 0, fps > 0 ? fps : null);
            var d = SettingsStore.Data;
            var game = asDefault ? null : ProfileGame();
            d.DefaultFrameLimit = FrameRateLimits.DefaultAfter(d.DefaultFrameLimit, Of(driver), fps, game != null);
            if (game != null) d.GameFrameLimit[game.Key] = fps;
            SettingsStore.Save();
            DebugLogger.Log($"[FrameLimit] {game?.Name ?? "default"}: {(fps > 0 ? fps + " FPS" : "off")}");
            return Apply();
        }

        /// <summary>Game profile was turned off for a game: its limit goes with it. The caller saves and applies.</summary>
        public static void Forget(Game g) => SettingsStore.Data.GameFrameLimit.Remove(g.Key);

        /// <summary>Writes the limit that applies now, and waits for it: after a change the player made, so what is shown next is true.</summary>
        public static string? Apply()
        {
            if (Target() is not int target) return null;
            Volatile.Write(ref _wanted, target);
            lock (Gate) return Write(target);
        }

        /// <summary>The same off the calling thread, for a change of game: the last limit asked for is the one left in the driver.</summary>
        private static void ApplySoon()
        {
            if (Target() is not int target) return;
            Volatile.Write(ref _wanted, target);
            Task.Run(() => { lock (Gate) Write(Volatile.Read(ref _wanted)); });
        }

        private static string? Write(int target)
        {
            var driver = AmdGraphics.Read().FrameLimit;
            if (!driver.Supported || Of(driver) == target) return null;
            DebugLogger.Log($"[FrameLimit] {(target > 0 ? target + " FPS" : "off")} (was {(driver.On ? driver.Fps + " FPS" : "off")})");
            return AmdGraphics.SetFrameLimit(target > 0, target > 0 ? target : null);
        }
    }
}
