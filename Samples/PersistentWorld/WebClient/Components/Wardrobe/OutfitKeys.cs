using Game.Logic;

namespace WebClient.Components.Wardrobe;

/// <summary>
/// Writes the art that a character is drawn with as an "outfit key", the form in which the client's scripts take it
/// (<c>js/outfit-key.js</c>): each slot where a garment is worn, as <c>slot=garment</c>, from head to feet, joined with <c>|</c>.
/// For example, <c>head=straw-hat|feet=rain-boots</c> is a character in the straw hat and the rain boots.
/// The slots and the garments are the art pack's ids, which are the config's slot ids and the garments' <see cref="ItemInfo.ClothingArt"/>.
/// The empty string is the plain base character.
/// </summary>
public static class OutfitKeys
{
    /// <summary>Returns the outfit key of <paramref name="outfit"/>, with the art that <paramref name="config"/> gives its garments.</summary>
    public static string Of(Outfit outfit, SharedGameConfig? config)
        => string.Join("|", outfit.GetArt(config).Select(worn => $"{worn.Slot}={worn.Art}"));
}
