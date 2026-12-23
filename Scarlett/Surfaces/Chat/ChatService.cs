using System.Collections.Generic;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>What Scarlett can do with a service's messages, so the page offers only that.</summary>
    /// <param name="Read">Conversations can be read here. Otherwise nothing is asked of the service.</param>
    /// <param name="Send">Messages can be sent from Scarlett. Otherwise the page offers the service's own chat.</param>
    /// <param name="History">Messages from before Scarlett started can be read.</param>
    /// <param name="Unread">The service says what is unread.</param>
    /// <param name="MaxLength">The longest message it takes.</param>
    internal sealed record ChatAbilities(bool Read, bool Send, bool History, bool Unread, int MaxLength);

    /// <summary>How a send ended, as far as the service said.</summary>
    internal enum ChatSend
    {
        /// <summary>Not taken: the player decides whether to try again. Never retried by itself.</summary>
        Failed,
        /// <summary>The service gave the message an id. It counts as delivered once the conversation lists it.</summary>
        Accepted,
        /// <summary>It went out and no clear answer came back (the connection dropped, or a success without an id): it may have arrived, so only the conversation says.</summary>
        Unanswered,
    }

    /// <summary>
    /// One service's messages with friends: Xbox (XboxChat), Steam (SteamChat); Epic to follow. One conversation per
    /// friend and service: the same person on two services isn't merged. Message text is never logged or written to disk,
    /// nothing is marked read on the service, and a message is only ever sent on the player's press.
    /// </summary>
    internal interface IChatService
    {
        FriendService Service { get; }
        ChatAbilities Can { get; }

        /// <summary>The player is signed in, as far as is known without asking the service.</summary>
        bool SignedIn { get; }

        /// <summary>Whether the player is signed in isn't known yet: not the same as signed out.</summary>
        bool SignInUnreadable => false;

        /// <summary>The player's own id on the service; null while signed out.</summary>
        string? Me { get; }

        /// <summary>The service's own chat with a friend as a web page, for a service Scarlett can't send on; null when there is none.</summary>
        string? WebChat(string friendId) => null;

        /// <summary>The newest conversations. Null while signed out. Throws when the service can't be reached or refuses.</summary>
        Task<IReadOnlyList<ChatConversation>?> InboxAsync();

        /// <summary>A page of a conversation: the newest (null) or the one before a continuation. Null while signed out. Throws as above.</summary>
        Task<ChatPage?> ConversationAsync(string friendId, string? continuation);

        /// <summary>Sends a text message, once. Never throws.</summary>
        Task<ChatSend> SendAsync(string friendId, string text);
    }
}
