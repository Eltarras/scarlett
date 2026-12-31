using Scarlett.Services;
using Scarlett.Services.Sleep;
using System;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// What else an administrator approval gives, said where it is asked for: some prompts carry more than the thing they
    /// are named after. Each adds a sentence to the text a row or page has already.
    /// </summary>
    internal static class ApprovalTexts
    {
        /// <summary>Scarlett taking control: the same script lets the account read what the frame counter and the power button need.</summary>
        public static string WithControl(string text) => Join(text, L10n.Get(Asks(() => PowerButtonAccessService.GrantWanted) ? "ApprovalAlsoAccess" : "ApprovalAlsoFrameCounter"));

        /// <summary>The frame counter's set-up: on some handhelds it also gives the power button's part, and the screen-off's.</summary>
        public static string WithFrameCounter(string text) =>
            Asks(() => PowerButtonAccessService.GrantWanted) ? WithSleep(Join(text, L10n.Get("ApprovalAlsoPowerButton"))) : text;

        /// <summary>Enhanced sleep's set-up: it also installs the screen-off's driver where that is wanted and not there.</summary>
        public static string WithSleep(string text) => Asks(() => PanelOffSetup.RidesAlong) ? Join(text, L10n.Get("ApprovalAlsoScreenOff")) : text;

        private static bool Asks(Func<bool> question)
        {
            try { return question(); }
            catch (Exception ex) { DebugLogger.Log("[Admin] couldn't tell what an approval carries: " + ex.Message); return false; }
        }

        /// <summary>Two sentences, one after the other: no space after a full-width full stop (Chinese).</summary>
        internal static string Join(string first, string second) => first.Length == 0 ? second : first + (first.EndsWith('。') ? "" : " ") + second;
    }
}
