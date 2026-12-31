using Scarlett.Models;
using Scarlett.Services.Power;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// Which buttons Scarlett may write on which Ally's controller. The ROG Ally, ROG Ally X, ROG Xbox Ally and ROG Xbox
    /// Ally X: every button, with the triggers, sticks and vibration. The ROG Xbox Ally X20: M1 and M2 only, and only while
    /// the player turned that on, on the Experimental channel (Settings → Controller), since nobody at Scarlett has one to
    /// try. Pure: the tests check it.
    /// </summary>
    internal static class AllyRemapping
    {
        /// <summary>The models whose whole controller Scarlett writes. Never the X20.</summary>
        internal static bool WholeController(string? board) => board is "RC71L" or "RC72L" or "RC73X" or "RC73Y";

        /// <summary>The switch for M1 and M2 is there: an X20 on the Experimental channel.</summary>
        internal static bool X20Offered(string? board, UpdateChannel channel) =>
            board == AllyModel.XboxAllyX20Board && ExperimentalFeatures.IsOn(ExperimentalFeature.X20BackButtons, channel);

        /// <summary>Scarlett writes M1 and M2 on this X20: offered, and turned on (<paramref name="chosen"/>).</summary>
        internal static bool X20On(string? board, UpdateChannel channel, bool chosen) => chosen && X20Offered(board, channel);

        /// <summary>What this button sends is written to the controller here.</summary>
        internal static bool Remaps(string? board, UpdateChannel channel, bool chosen, GamepadInputId id) =>
            WholeController(board) || (id is GamepadInputId.BackLeft or GamepadInputId.BackRight && X20On(board, channel, chosen));
    }
}
