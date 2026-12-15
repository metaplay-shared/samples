using Game.Logic;
using Metaplay.Core;
using WebClient.Components.Map;
using WebClient.Services;

namespace WebClient.Components.Chat;

/// <summary>
/// The speech bubbles that the world view gives the map (<see cref="ChatBubbles"/>).
/// Each sender's newest message shows over their character for a few seconds after it was sent
/// (<see cref="ClientTimings.ChatBubbleShownFor"/>).
/// <para>
/// The world view, and this with it, is created on each entry into a world.
/// So the messages that are already in the chat at the first update, when the player has just entered the world, don't show.
/// </para>
/// <para>
/// The list is a new one only when what it shows has changed, because that is how the map tells that it has changed.
/// </para>
/// </summary>
public sealed class MapChatBubbles
{
    /// <summary>
    /// The id of the newest message at the first update. Only the messages after it show.
    /// It is null before the first update.
    /// </summary>
    int? _shownAfterId;
    IReadOnlyList<MapChatBubble> _shown = Array.Empty<MapChatBubble>();

    /// <summary>Returns the bubbles to draw in <paramref name="world"/> at the drawing time <paramref name="at"/>.</summary>
    public IReadOnlyList<MapChatBubble> Update(WorldModel world, MetaTime at)
    {
        _shownAfterId ??= world.Chat.LatestMessageId;

        List<ChatBubble> bubbles = ChatBubbles.At(world.Chat, _shownAfterId.Value, at, ClientTimings.ChatBubbleShownFor);
        if (Shows(bubbles))
            return _shown;

        List<MapChatBubble> next = new List<MapChatBubble>(bubbles.Count);
        foreach (ChatBubble bubble in bubbles)
            next.Add(new MapChatBubble(bubble.Sender.ToString(), bubble.MessageId, bubble.Text));
        _shown = next;
        return _shown;
    }

    /// <summary>
    /// Returns whether <see cref="_shown"/> already shows <paramref name="bubbles"/>: the same messages, in the same order.
    /// </summary>
    bool Shows(List<ChatBubble> bubbles)
    {
        if (bubbles.Count != _shown.Count)
            return false;
        for (int i = 0; i < bubbles.Count; i++)
        {
            if (bubbles[i].MessageId != _shown[i].Order)
                return false;
        }
        return true;
    }
}
