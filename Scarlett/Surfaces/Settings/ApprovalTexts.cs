using Scarlett.Services;
using Scarlett.Services.Sleep;
using System;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// What else an administrator approval gives, said where it is asked for without a list of its own (<see cref="ApprovalList"/>).
    /// Each adds a sentence to the text a row or page has already.
    /// </summary>
    internal static class ApprovalTexts
    {
        /// <summary>The Legion Go's control page after an update: its one prompt also gives the access (FeatureSteps.Legion.cs), so it says so.</summary>
        public static string WithControl(string text) => Join(text, L10n.Get(Asks(() => PowerButtonAccessService.GrantWanted) ? "ApprovalAlsoAccess" : "ApprovalAlsoFrameCounter"));

        /// <summary>The frame counter's set-up: on some handhelds it also gives the power button's part.</summary>
        public static string WithFrameCounter(string text) =>
            Asks(() => PowerButtonAccessService.GrantWanted) ? Join(text, L10n.Get("ApprovalAlsoPowerButton")) : text;

        private static bool Asks(Func<bool> question)
        {
            try { return question(); }
            catch (Exception ex) { DebugLogger.Log("[Admin] couldn't tell what an approval carries: " + ex.Message); return false; }
        }

        /// <summary>Two sentences, one after the other: no space after a full-width full stop (Chinese).</summary>
        internal static string Join(string first, string second) => first.Length == 0 ? second : first + (first.EndsWith('。') ? "" : " ") + second;
    }
}
