using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;

namespace Scarlett.Surfaces
{
    /// <summary>What there is to say while there is nobody to list, and what the button under it does (null: no button).</summary>
    /// <param name="Accounts">The button opens Settings → Accounts; otherwise it asks the services again.</param>
    internal readonly record struct FriendsNobody(string? Title, string Text, string? Button, bool Accounts);

    /// <summary>The Friends page's words, the same in full screen (FriendsSurface) and in Scarlett's window (WindowPage.Friends).</summary>
    internal static class FriendsWords
    {
        public static string Title(FriendSection section) => L10n.Get(section switch
        {
            FriendSection.NewMessages => "NewMessages",
            FriendSection.Playing => "PlayingNow",
            FriendSection.Online => "Online",
            FriendSection.Offline => "Offline",
            _ => "StatusUnknown",
        });

        /// <summary>"3 playing · 5 online"; empty with neither.</summary>
        public static string Counts(int playing, int online)
        {
            var counts = new List<string>();
            if (playing > 0) counts.Add(L10n.Format("FriendsPlayingCount", playing));
            if (online > 0) counts.Add(L10n.Format("FriendsOnlineCount", online));
            return string.Join(" · ", counts);
        }

        /// <summary>What a friend is doing, as short as their row in the list needs it.</summary>
        public static string Status(Person p)
        {
            if (p.Game != null) return L10n.Format("Playing0", p.Game);
            if (p.Online) return L10n.Get("Online");
            if (p.LastGame != null) return p.LastSeen is DateTimeOffset s ? $"{p.LastGame} · {RelativeTime.AgoLower(s)}" : L10n.Format("LastPlayed0", p.LastGame);
            return p.LastSeen is DateTimeOffset seen ? L10n.Format("LastOnline0", RelativeTime.AgoLower(seen)) : L10n.Get(p.StatusKnown ? "Offline" : "StatusUnknown");
        }

        /// <summary>What the picked friend is doing, where there is room to say it in full.</summary>
        public static string Doing(Person p) => p.Game == null && p.LastGame != null && !p.Online
            ? p.LastSeen is DateTimeOffset s ? L10n.Format("LastPlayed0On1", p.LastGame, RelativeTime.AgoLower(s)) : L10n.Format("LastPlayed0", p.LastGame)
            : Status(p);

        /// <summary>A friend's second line in the list: their new message, or what they are doing.</summary>
        public static string Row(Person p, ChatPeek? peek) => peek is { Unread: true }
            ? peek.Text is { Length: > 0 } text ? ChatText.Preview(text) : L10n.Get("ChatNewMessage") : Status(p);

        /// <summary>What the line over the list says, what it means, and what its button does; empty with nothing to say.</summary>
        public static (string Title, string Short, string Body, string Button) Notice(IReadOnlyDictionary<FriendService, FriendServiceState> states)
        {
            if (FriendsStatus.Notice(states) is not var (state, services)) return ("", "", "", "");
            string names = string.Join(", ", services);
            return state == FriendServiceState.SignInLost
                ? (L10n.Format("FriendsSignInAgain", names), L10n.Get("FriendsSignInEnded"), L10n.Format("FriendsSignInAgainBody", names), L10n.Get("FriendsOpenAccounts"))
                : (L10n.Format("FriendsNotRead", names), L10n.Get("FriendsTryingAgain"), L10n.Get("FriendsNotReadBody"), L10n.Get("TryAgain"));
        }

        /// <param name="signInTo">The service filtered to, while it isn't signed in to.</param>
        public static FriendsNobody Nobody(FriendsFeed feed, FriendService? signInTo)
        {
            // Nobody listed, and whether there is an Xbox sign-in isn't known yet: not the page that asks to sign in.
            bool notKnown = !feed.AnyLinked && FriendsStatus.Notice(feed.States) == null && FriendsStatus.With(feed.States, FriendServiceState.NotKnown).Count > 0;
            if (!feed.Loaded || notKnown) return new(null, L10n.Get("CheckingYourFriends"), null, false);
            if (signInTo is FriendService signIn)
                return new(L10n.Get(signIn switch { FriendService.Steam => "SignInToSteam", FriendService.Epic => "SignInToEpic", _ => "SignInToXbox" }),
                    L10n.Format("FriendsSignInToBody", signIn), L10n.Get("FriendsOpenAccounts"), true);
            // Missing friends come before "no friends": a service that answered with nobody doesn't speak for the others.
            var again = Notice(feed.States);
            return FriendsStatus.Notice(feed.States)?.State switch
            {
                FriendServiceState.SignInLost => new(again.Title, again.Body, again.Button, true),
                FriendServiceState.Failed => new(L10n.Get("FriendsUnreachableTitle"), L10n.Get("FriendsNotReadBody"), L10n.Get("TryAgain"), false),
                _ when feed.AnyLinked => new(L10n.Get("NoFriendsToShowYet"), L10n.Get("FriendsNoneBody"), L10n.Get("TryAgain"), false),
                _ => new(L10n.Get("FriendsSignInTitle"), L10n.Get("FriendsSignInBody"), L10n.Get("FriendsOpenAccounts"), true),
            };
        }
    }
}
