using System;
using System.Collections.Generic;
using System.Text;

namespace Scarlett.Surfaces
{
    /// <summary>What a message holds besides text, as far as the service says: named on the page, not shown there.</summary>
    internal enum ChatExtra { None, Picture, Sticker, Clip, Voice, Game }

    /// <summary>
    /// One message in a conversation, as Scarlett shows it. Messages are only ever kept in memory while Scarlett runs.
    /// </summary>
    /// <param name="SenderId">The sender's id on the service (an Xbox XUID).</param>
    /// <param name="Text">The message's text parts; null when it has none.</param>
    /// <param name="HasOther">It also has parts that aren't text (a picture, a link card, a game clip): Scarlett can't show those yet.</param>
    /// <param name="Extra">What the first of those is, when it is known.</param>
    internal sealed record ChatMessage(string Id, string SenderId, DateTimeOffset At, string? Text, bool HasOther, ChatExtra Extra = ChatExtra.None)
    {
        public bool HasText => !string.IsNullOrEmpty(Text);
    }

    /// <summary>
    /// A one-to-one conversation with a friend, as the service's inbox lists it. The same for every service (IChatService).
    /// </summary>
    /// <param name="FriendId">The friend's id on the service (an Xbox XUID).</param>
    /// <param name="ServiceRead">The service says the conversation is read (used until it has been opened in Scarlett).</param>
    /// <param name="Last">Its newest message; null when there's none Scarlett can use (deleted, or not a message at all).</param>
    internal sealed record ChatConversation(FriendService Service, string FriendId, string Id, bool ServiceRead, bool Muted, ChatMessage? Last)
    {
        /// <summary>The same as the friend's <see cref="Person.Key"/>: "xbox:2533…".</summary>
        public string Key => Service.ToString().ToLowerInvariant() + ":" + FriendId;
    }

    /// <summary>A page of a conversation, oldest first, and where the older messages before it start (null: there are none).</summary>
    internal sealed record ChatPage(IReadOnlyList<ChatMessage> Messages, string? Continuation);

    internal static class ChatText
    {
        /// <summary>The longest message Xbox takes, and Scarlett's own limit where a service names no other (<see cref="ChatAbilities.MaxLength"/>).</summary>
        public const int MaxLength = 256;

        /// <summary>What's sent: trimmed, and cut at <paramref name="max"/> without splitting a character in two.</summary>
        public static string Clean(string? text, int max = MaxLength)
        {
            var s = (text ?? "").Trim();
            if (s.Length <= max) return s;
            int cut = max;
            if (char.IsHighSurrogate(s[cut - 1])) cut--;
            return s[..cut].TrimEnd();
        }

        /// <summary>
        /// Whether a message may be <paramref name="sent"/> in the service's own form: every word of it in the same order,
        /// with more between them (a link's address), or something else in place of a link's words.
        /// </summary>
        public static bool CouldBe(ChatMessage message, string sent)
        {
            if (message.Text == sent) return true;
            if (message.Text == null) return message.HasOther && sent.Contains("://", StringComparison.Ordinal);
            var words = message.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            int at = 0;
            foreach (var word in sent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                while (at < words.Length && words[at] != word) at++;
                if (at++ >= words.Length) return false;
            }
            return true;
        }

        /// <summary>A one-line preview for a toast or a pop-up: whitespace and line breaks folded, cut at about <paramref name="max"/> characters.</summary>
        public static string Preview(string? text, int max = 60)
        {
            var sb = new StringBuilder();
            bool space = false;
            foreach (char c in (text ?? "").Trim())
            {
                if (char.IsWhiteSpace(c)) { space = true; continue; }
                if (space && sb.Length > 0) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            if (sb.Length <= max) return sb.ToString();
            int cut = max;
            if (char.IsHighSurrogate(sb[cut - 1])) cut--;
            return sb.ToString(0, cut).TrimEnd() + "…";
        }
    }
}
