using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>
    /// What stands under the questions before "Switch to desktop mode" and "Close Scarlett", in the menu and in Settings: the
    /// texts' keys, in order. Free of Windows calls so they can be tested. Quick access's rows show no descriptions, so
    /// these questions are the only place there that says it.
    /// </summary>
    internal static class DesktopQuestions
    {
        /// <summary>
        /// Switch to desktop mode: over a game (<paramref name="overGame"/>; {0} is its name) that it keeps running, and always
        /// that Scarlett does, and where to close it.
        /// </summary>
        public static IReadOnlyList<string> Switch(bool overGame) =>
            overGame ? ["DesktopModeKeepsGameRunning0", "DesktopModeWhereToClose"] : ["DesktopModeWhereToClose"];

        /// <summary>
        /// Close Scarlett: what stops working, and with games in Quick Resume (<paramref name="suspendedGames"/>) that they wait
        /// for the next start. Frozen games outlive Scarlett, but nothing else can wake them, and they don't outlive a restart.
        /// Last, beside the answer that changes it: that Armoury Crate stays off (<paramref name="appStaysOff"/>).
        /// </summary>
        public static IReadOnlyList<string> Close(bool suspendedGames, bool appStaysOff = false)
        {
            var texts = new List<string> { "CloseScarlettDescription" };
            if (suspendedGames) texts.Add("CloseScarlettSuspendedGames");
            if (appStaysOff) texts.Add("ArmouryCrateStaysOffWhenClosed");
            return texts;
        }
    }
}
