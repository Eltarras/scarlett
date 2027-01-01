using Scarlett.Models;
using Scarlett.Services;
using System;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// What the menu shows for the player's own Lossless Scaling, one wording for both places it is shown: the full menu's
    /// Lossless Scaling card (ShellPage.LosslessScaling.cs) and the card's Command Center tile (GameMenuSurface.LosslessTile.cs).
    /// </summary>
    internal static class LosslessMenuText
    {
        /// <summary>A frame generation choice: Off, the multiplier ("2×"), or Adaptive.</summary>
        public static string FrameGenLabel(int multiplier) =>
            multiplier == LosslessScalingRules.Adaptive ? L10n.Get("LosslessAdaptive") : multiplier > 0 ? $"{multiplier}×" : L10n.Get("Off");

        /// <summary>An LSFG version by its name ("LSFG 4").</summary>
        public static string LsfgLabel(int lsfg) => $"LSFG {lsfg}";

        /// <summary>
        /// A choice on the tile: with an LSFG version to tell apart, "LSFG 4 · 2×"; Off stays Off. Without one Adaptive has
        /// room for its target (0: left out): "Adaptive · 144".
        /// </summary>
        public static string FrameGenLabel(int multiplier, int? lsfg, int target = 0) =>
            multiplier > 0 && lsfg is int v ? $"{LsfgLabel(v)} · {FrameGenLabel(multiplier)}"
            : multiplier == LosslessScalingRules.Adaptive && target > 0 ? $"{FrameGenLabel(multiplier)} · {target}" : FrameGenLabel(multiplier);

        /// <summary>A target frame rate ("144 FPS").</summary>
        public static string TargetLabel(int target) => target > 0 ? L10n.Format("PowerWayFps0", target) : "—";

        /// <summary>
        /// What A does with nothing picked: anything on goes off, also what was set in Lossless Scaling itself; Off goes to 2×,
        /// or back to Adaptive where the game had that last and can have it now.
        /// </summary>
        public static int Toggled(Game game, IntPtr window, bool adaptive) =>
            LosslessScaling.SetInLossless(game, window) != null ? 0
            : LosslessScalingRules.ToggledFrameGen(ShownFrameGen(game, window), adaptive && LosslessScaling.HadAdaptive(game));

        /// <summary>The choice the row or tile stands on: the one Scarlett is switching to while it works, else what it has on for the game.</summary>
        public static int ShownFrameGen(Game game, IntPtr window) =>
            LosslessScaling.FrameGenStatusFor(game) is { Busy: true } busy ? busy.Target : LosslessScaling.ActiveFrameGen(game, window);

        /// <summary>
        /// The choice picked with ‹ ›, else the one Scarlett is switching to (shown as the value while it works), else how
        /// the last switch failed (for a minute), else what Scarlett has on for the game, or has Lossless Scaling doing with
        /// what was set in its own window ("2.5×").
        /// </summary>
        /// <param name="lsfg">The LSFG version to name with it, or null to leave it out (the card has a row of its own for it).</param>
        /// <param name="target">Adaptive's target to name where there is no version; 0: left out (the card has a row for it too).</param>
        public static string FrameGenValue(Game game, IntPtr window, int? pick, int? lsfg = null, int target = 0)
        {
            if (pick is int p) return FrameGenLabel(p, lsfg, target);
            var status = LosslessScaling.FrameGenStatusFor(game);
            if (status is { Busy: true }) return FrameGenLabel(status.Target, lsfg, target);
            int active = LosslessScaling.ActiveFrameGen(game, window);
            if (status != null)
                return status.Problem switch
                {
                    LosslessFrameGenProblem.CouldNotClose => L10n.Get("LosslessCouldNotClose"),
                    LosslessFrameGenProblem.SettingsUnchanged => L10n.Get("LosslessSettingsUnchanged"),
                    LosslessFrameGenProblem.DidNotStart => L10n.Get("LosslessDidNotStart"),
                    LosslessFrameGenProblem.NotInFront => L10n.Get("LosslessGameNotInFront"),
                    LosslessFrameGenProblem.NoShortcut => L10n.Get("LosslessCantPressShortcut"),
                    _ => FrameGenLabel(active, lsfg, target),
                };
            if (active == 0 && LosslessScaling.SetInLossless(game, window) is { } set)
            {
                string own = set.Adaptive ? L10n.Get("LosslessAdaptive") : $"{set.Multiplier}×";
                return lsfg is int v ? $"{LsfgLabel(v)} · {own}" : own;
            }
            return FrameGenLabel(active, lsfg, target);
        }

        /// <summary>What Scarlett last did for the game in front ("" for nothing yet): it can't see whether Lossless Scaling is scaling.</summary>
        public static string ScaleValue(Game game, IntPtr window)
        {
            var (outcome, toScale) = LosslessScaling.LastFor(game, window);
            return outcome switch
            {
                LosslessOutcome.Asked => L10n.Get(toScale ? "LosslessAskedToScale" : "LosslessAskedToStop"),
                LosslessOutcome.DidNotStart => L10n.Get("LosslessDidNotStart"),
                LosslessOutcome.NotInFront => L10n.Get("LosslessGameNotInFront"),
                LosslessOutcome.NoShortcut => L10n.Get("LosslessCantPressShortcut"),
                LosslessOutcome.AlreadyScaling => L10n.Get("LosslessLooksScaled"),
                _ => "",
            };
        }
    }
}
