using Game.Logic;
using Metaplay.Core;

namespace WebClient.Components.Chat;

/// <summary>
/// Tracks which of the world's chat messages the player has seen, for the unread count on the Chat button.
/// <list type="bullet">
/// <item>The messages already in the chat when the player enters a world count as seen, because they are from before the
/// player arrived.</item>
/// <item>The player's own messages never count as unread.</item>
/// </list>
/// The chat panel has one marker for each entry into a world, because the world's view is built anew for each entry.
/// </summary>
public sealed class ChatReadMarker
{
    int _lastSeenId;

    /// <summary>
    /// Call this when the player enters the world whose chat is <paramref name="chat"/>.
    /// Every message in it so far counts as seen.
    /// </summary>
    public void OnEntered(WorldChat chat) => _lastSeenId = chat.LatestMessageId;

    /// <summary>Marks every message in <paramref name="chat"/> as seen, e.g. while the chat is open.</summary>
    public void MarkAllSeen(WorldChat chat)
    {
        if (chat.LatestMessageId > _lastSeenId)
            _lastSeenId = chat.LatestMessageId;
    }

    /// <summary>Returns how many messages in <paramref name="chat"/> the player hasn't seen, not counting their own.</summary>
    public int CountUnread(WorldChat chat, EntityId playerId)
    {
        int unread = 0;
        foreach (WorldChatMessage message in chat.Messages)
        {
            if (message.Id > _lastSeenId && message.Sender != playerId)
                unread++;
        }
        return unread;
    }
}
