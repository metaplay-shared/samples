using Game.Logic;
using Metaplay.Core.Model;

namespace WebClient.Components.Wardrobe;

/// <summary>
/// The player-facing text about what the character wears, which the wardrobe (<see cref="WardrobePanel"/>) shows in the wardrobe sheet
/// in a world and on the home screen.
/// The slots' names, and what an empty slot shows, are in the config (<see cref="ClothingSlotInfo"/>).
/// </summary>
public static class OutfitTexts
{
    /// <summary>
    /// Returns the label that screen readers read for the picture of the character, which names the garments worn
    /// (<paramref name="wornNames"/>, from head to feet).
    /// </summary>
    public static string PreviewLabel(IReadOnlyList<string> wornNames) =>
        wornNames.Count == 0 ? "Your character, in the plain gown" : $"Your character, wearing {string.Join(", ", wornNames)}";

    /// <summary>Returns the note that says why a change of clothes was refused, with the reason in <paramref name="result"/>.</summary>
    public static string RefusedNote(MetaActionResult result) =>
        result == ActionResults.InventoryFull          ? "Your inventory has no room for it"
        : result == ActionResults.NotEnoughItems       ? "You don't have that any more"
        : result == AppearanceResults.AlreadyWearing   ? "You're already wearing that"
        : result == AppearanceResults.NothingWorn      ? "You aren't wearing anything there"
        : result == ActionResults.BelongingsAway       ? "Your things are still on their way"
        : "You can't wear that";
}
