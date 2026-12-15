using Game.Logic;
using Metaplay.Core;
using WebClient.Services;

namespace WebClient.Components.Chat;

/// <summary>A chat message shown as a speech bubble over its sender's character on the map.</summary>
public readonly record struct ChatBubble(EntityId Sender, int MessageId, string Text);

/// <summary>
/// Works out which chat messages show as "speech bubbles" over their senders' characters on the map.
/// Each sender's newest message shows for <see cref="ShownFor"/> after it was sent, and a newer message from the same sender
/// replaces it.
/// <para>
/// The bubbles are worked out from the world's chat (<see cref="WorldModel.Chat"/>) and the time alone, so they need no state
/// of their own.
/// Only messages with an id above <c>shownAfterId</c> show.
/// The client sets that to the newest message's id when the player enters the world, so that the messages already in the chat
/// then don't pop up as bubbles.
/// </para>
/// </summary>
public static class ChatBubbles
{
    /// <summary>
    /// How long a bubble stays up.
    /// It is long enough to read a two-line bubble while walking about, and short enough that a quiet world's map is soon clear
    /// again.
    /// It is a constant rather than game config, because it only affects how the client shows chat.
    /// </summary>
    public static readonly MetaDuration ShownFor = MetaDuration.FromSeconds(6);

    /// <summary>
    /// Returns the bubbles to show at <paramref name="at"/>, which is the world's drawing time (<see cref="WorldDrawingTime"/>).
    /// For each sender, this is their newest message with an id above <paramref name="shownAfterId"/>, if it was sent within
    /// <see cref="ShownFor"/> before <paramref name="at"/>.
    /// The bubbles are in message order, oldest first, so that when they are drawn in turn, the newest is on top.
    /// </summary>
    public static List<ChatBubble> At(WorldChat chat, int shownAfterId, MetaTime at) => At(chat, shownAfterId, at, ShownFor);

    /// <summary>
    /// The same as <see cref="At(WorldChat, int, MetaTime)"/>, but with each bubble up for <paramref name="shownFor"/>.
    /// The client uses this so that it can shorten the time for the E2E suite.
    /// </summary>
    public static List<ChatBubble> At(WorldChat chat, int shownAfterId, MetaTime at, MetaDuration shownFor)
    {
        List<ChatBubble> bubbles = new List<ChatBubble>();
        // Go through the messages newest first, so that each sender's newest message is the one found first.
        // The messages are in the order they were sent.
        // So once a message is too old to show, or its id isn't above shownAfterId, the same holds for every message before it,
        // and the search stops there.
        List<WorldChatMessage> messages = chat.Messages;
        HashSet<EntityId>?     seen     = null;
        for (int i = messages.Count - 1; i >= 0; i--)
        {
            WorldChatMessage message = messages[i];
            if (message.Id <= shownAfterId || message.SentAt + shownFor <= at)
                break;
            // A system line, which the world adds itself, has no character to show it over.
            if (message.IsSystemLine)
                continue;
            seen ??= new HashSet<EntityId>();
            if (!seen.Add(message.Sender))
                continue;
            if (message.SentAt <= at)
                bubbles.Add(new ChatBubble(message.Sender, message.Id, message.Text));
        }
        bubbles.Reverse();
        return bubbles;
    }
}
