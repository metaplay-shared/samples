namespace WebClient.Components.Map;

/// <summary>
/// A speech bubble for <see cref="WorldMapView"/> to draw over a character, above the character's name tag.
/// </summary>
/// <param name="CharacterId">
/// The <see cref="MapCharacter.Id"/> of the character the bubble is over. A bubble over a character that isn't on the map isn't
/// drawn.
/// </param>
/// <param name="Order">
/// Which bubble is drawn on top where bubbles overlap: the one with the higher order, such as a newer message.
/// </param>
/// <param name="Text">What the bubble says. The map shortens it to fit, with an ellipsis.</param>
public sealed record MapChatBubble(string CharacterId, int Order, string Text);
