using Game.Logic;

namespace WebClient.Components.Items;

/// <summary>
/// How an item is drawn: its icon in the clearing art pack when it has one (<see cref="Art"/>, from the Items sheet's
/// <c>IconArt</c>), and otherwise its <see cref="Emoji"/>, a short text.
/// <see cref="ItemIcon"/> draws it in the page, and the map's renderer draws it on the map (<see cref="Map.MapGroundItem.Icon"/>).
/// </summary>
/// <param name="Emoji">The item's text icon (<see cref="ItemInfo.Icon"/>), drawn when the item has no art.</param>
/// <param name="Art">
/// The name of the item's icon in the art pack, or null for none.
/// For example, <c>straw-hat</c> names the pack's asset <c>icon.straw-hat</c>, which the page loads from
/// <c>icons/straw-hat.webp</c>.
/// </param>
public readonly record struct ItemIconRef(string Emoji, string? Art = null)
{
    /// <summary>The icon for an item type that the config doesn't have.</summary>
    public static readonly ItemIconRef Unknown = new ItemIconRef("❔");

    /// <summary>Returns how the item type <paramref name="info"/> is drawn, or <see cref="Unknown"/> if it is null.</summary>
    public static ItemIconRef Of(ItemInfo? info) =>
        info == null ? Unknown : new ItemIconRef(info.Icon ?? "", string.IsNullOrEmpty(info.IconArt) ? null : info.IconArt);

    /// <summary>Returns the URL that the page loads the icon art <paramref name="art"/> from, relative to the page's base.</summary>
    public static string ArtUrl(string art) => $"Assets/Art/Clearing/icons/{art}.webp";
}
