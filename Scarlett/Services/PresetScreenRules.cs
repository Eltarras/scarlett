using Scarlett.Models;

namespace Scarlett.Services
{
    /// <summary>
    /// Which refresh rate the built-in screen has while a game's preset is in force: the game's while the game can be
    /// seen, the normal one while Scarlett's Home covers it. Everything else in the preset stays in force either way.
    ///
    /// Seen on the Legion Go 2 (2026-12-28, build 0.2.8.96, one run of Forza Horizon 6 with a 30 Hz preset): put back to
    /// 144 Hz straight from the game, twice, the screen really ran at 144 again. With Home shown at the game's 30 Hz
    /// for two minutes first, it stayed at 30 scans a second though Windows had 144 Hz set, and neither minimising the
    /// window, writing the refresh rate again nor restarting Scarlett changed that. So Home isn't left at the game's
    /// rate. Free of WinUI and Windows so it can be tested on its own.
    /// </summary>
    internal static class PresetScreenRules
    {
        /// <summary>
        /// Who is in front has to stay this long before the rate follows, so passing through a screen changes nothing.
        /// Short: the two good returns above were written within about a second of the game leaving the front.
        /// </summary>
        internal const int SettleMs = 150;
        /// <summary>
        /// The same for the game coming back in front. Longer: on the way Home, Game Bar can hand the focus to the game for
        /// a moment before Scarlett takes it back (HomeHoldRules.RetakeEveryMs).
        /// </summary>
        internal const int SettleToGameMs = 400;

        /// <summary>
        /// Whether Scarlett's Home covers the running game. Only two things decide it: Scarlett's main window in front
        /// (it does), and a running game's window in front (it doesn't). Anything else (Quick access or the sidebar over
        /// the game, Game Bar, Task View, another program, no window for a moment) leaves it as it <paramref name="was"/>.
        /// </summary>
        /// <param name="menuOverGame">The in-game menu is open over the game: in Scarlett's own window too, it shows the game behind it.</param>
        /// <param name="gameStarting">A game is on its way to the screen: its rate is set ahead of it, as before.</param>
        /// <param name="builtIn">Scarlett is on the device's own screen. A TV or monitor can go black for seconds at a
        /// change of mode, so there who is in front changes nothing: a game started there keeps its preset's rate until the
        /// preset ends, as before, and docking on Home doesn't put the game's rate on the TV.</param>
        internal static bool Covered(bool was, HomeFront front, bool menuOverGame, bool gameStarting, bool builtIn)
        {
            if (gameStarting) return false;
            if (!builtIn) return was;
            return front switch
            {
                HomeFront.Game => false,
                HomeFront.Scarlett when !menuOverGame => true,
                _ => was,
            };
        }

        /// <summary>The settings to write for a preset's <paramref name="target"/>: with Home over the game, the normal refresh rate in it.</summary>
        internal static PresetValues Shown(PresetValues target, PresetValues normal, bool covered)
        {
            if (!covered || normal.RefreshRate == null) return target;
            var shown = target.Copy();
            shown.RefreshRate = normal.RefreshRate;
            return shown;
        }

        /// <summary>
        /// The refresh rate to write when only what covers the game changed, or null for none: the device has it already,
        /// or one of the two can't be read.
        /// </summary>
        /// <param name="preset">The preset's own rate, null when it holds none (the normal one applies).</param>
        /// <param name="live">What the device has.</param>
        internal static int? RateToWrite(int? preset, int? normal, int? live, bool covered)
        {
            int? rate = covered ? normal : preset ?? normal;
            return rate is > 0 && live is > 0 && rate != live ? rate : null;
        }

        /// <summary>
        /// Whether a refresh-rate-only change may be written. The game back in front with a resolution of its own on the
        /// screen (exclusive full screen: <paramref name="current"/> isn't the <paramref name="saved"/> one Windows keeps)
        /// owns the mode, so it is left alone. For Home the saved resolution is the right one either way.
        /// </summary>
        internal static bool MayWriteRate((int W, int H) saved, (int W, int H) current, bool covered) =>
            covered || current == saved || current.W <= 0;

        /// <summary>
        /// A switch as PresetWriteQueue tells it from another: the same preset with Home over the game and without is two
        /// targets, so the newest of them is what the device ends on. A game's key never holds the mark.
        /// </summary>
        internal static string? QueueKey(string? want, bool covered) => want != null && covered ? want + "\n(covered)" : want;

        /// <summary>The screen doesn't run at the rate that is set: more than a tenth apart (59.94 for 60 is the same). Unknown (0) is not off.</summary>
        internal static bool RateIsOff(double set, double real) => set > 0 && real > 0 && System.Math.Abs(set - real) > set * 0.1;

        /// <summary>
        /// The screen stayed behind when the rate went up: it still runs at the rate it had <paramref name="before"/> the
        /// change. Any other rate below the one set is Windows' own doing (its dynamic refresh rate), so it isn't stuck.
        /// </summary>
        internal static bool StayedBehind(double before, double set, double real) =>
            before < set && RateIsOff(set, real) && before > 0 && !RateIsOff(before, real);

        /// <summary>
        /// Whether a screen that stayed behind may be freed now, by another resolution for a moment (<see cref="StepAside"/>):
        /// only with Scarlett's own window in front, on the device's own screen, and nothing else going on that the picture
        /// or a game would suffer from.
        /// </summary>
        internal static bool MayFree(bool scarlettInFront, bool menuOverGame, bool gameStarting, bool switchBusy, bool builtIn,
            bool sleepIdle, bool desktopMode) =>
            scarlettInFront && builtIn && sleepIdle && !menuOverGame && !gameStarting && !switchBusy && !desktopMode;

        /// <summary>
        /// The resolution to step to and back from: the largest other one no bigger than <paramref name="now"/> either way,
        /// at the same refresh rate, so the picture changes as little as it can. On the Legion Go 2 (2026-12-29, build
        /// 0.2.8.97, Forza Horizon 6 at 30 and 60 Hz) 1920 × 1080 at 144 Hz and straight back freed the screen 7 times
        /// of 7, in about 0.4 s. Setting the rate again, FreeSync off and on, and another window over Scarlett's did not.
        /// </summary>
        internal static (int W, int H)? StepAside(System.Collections.Generic.IEnumerable<(int W, int H, int Hz)> modes, (int W, int H, int Hz) now)
        {
            (int W, int H)? best = null;
            foreach (var (w, h, hz) in modes)
            {
                if (hz != now.Hz || w > now.W || h > now.H || (w, h) == (now.W, now.H)) continue;
                if (best is not { } b || (long)w * h > (long)b.W * b.H) best = (w, h);
            }
            return best;
        }
    }
}
