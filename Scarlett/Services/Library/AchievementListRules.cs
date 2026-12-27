using System;

namespace Scarlett.Services.Library
{
    /// <summary>Why a game shows no achievements: the list is on its way, nobody is signed in to its store, it couldn't be read, or there are none.</summary>
    internal enum AchievementListState { None, Loading, SignedOut, Failed }

    /// <summary>
    /// The rules for a store's achievement list that has to be fetched (Epic's, Xbox's), free of the network so they can
    /// be tested: what to say while there is none, and how long an answer is kept.
    /// </summary>
    internal static class AchievementListRules
    {
        /// <summary>What an empty list means. Signed out comes first: whatever is being read then can't bring a list.</summary>
        public static AchievementListState StateOf(bool signedIn, bool loading, bool failed) =>
            !signedIn ? AchievementListState.SignedOut
            : loading ? AchievementListState.Loading
            : failed ? AchievementListState.Failed
            : AchievementListState.None;

        /// <summary>
        /// Whether a store has said the game has no achievements: signed in, its last answer came through and was empty.
        /// Signed out, not asked yet or a failed read isn't that. An answer being asked for again still counts.
        /// </summary>
        public static bool KnownNone(bool signedIn, bool answered, bool failed, int count) => signedIn && answered && !failed && count == 0;

        /// <summary>How long an answer is kept before the store is asked again: a failure (offline) only a minute, so trying again soon works.</summary>
        public static TimeSpan KeepFor(bool failed) => failed ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(10);
    }
}
