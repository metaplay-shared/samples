using Game.Logic;
using Metaplay.Core.Math;

namespace WebClient.Components.Items;

// The HUD's view of items, which the world view maps the models onto.
// The shared code also has a type for a ground stack (GroundItem), so the HUD's one has a Hud prefix, which lets a page use
// both without aliases.

/// <summary>
/// One stack in the player's inventory, as <see cref="ItemsHud"/> shows it.
/// It holds what the model says, independent of how the model stores it.
/// </summary>
/// <param name="ItemId">The item type's id, which a drop names.</param>
/// <param name="Name">The item type's display name, such as "Turnip seeds".</param>
/// <param name="Icon">How the item is drawn: its art, or its emoji (<see cref="ItemIconRef"/>).</param>
/// <param name="CategoryName">The name of the item type's category, such as "Seeds", which the inventory shows in the item's details.</param>
/// <param name="IsCoin">
/// Whether the item type is the coin (<see cref="SharedGameConfig.CoinType"/>).
/// The inventory doesn't select the coins when it opens, so that dropping money always takes a tap of its own.
/// </param>
/// <param name="HasCrop">Whether the item type has a crop, so that the inventory offers to plant it.</param>
/// <param name="Count">
/// How many the player holds now.
/// An entry can have none held while some are dropping or planting, and it is then shown as such.
/// </param>
/// <param name="Dropping">
/// How many of this item are on their way to the ground: the player has dropped them, so they are no longer held, but they
/// aren't on the map yet.
/// Zero when no drop is pending.
/// </param>
/// <param name="Planting">
/// How many of this seed are being planted: the planting has been sent to the world, which hasn't put the seeds in the ground
/// yet.
/// Zero when no planting is pending.
/// </param>
public sealed record InventoryItem(
    string   ItemId,
    string   Name,
    ItemIconRef Icon,
    string   CategoryName,
    bool     IsCoin,
    bool     HasCrop,
    int      Count,
    int      Dropping = 0,
    int      Planting = 0);

/// <summary>A stack of items lying on a tile of the world, as <see cref="ItemsHud"/> and the map show it.</summary>
/// <param name="Id">The stack's id, which stays the same for as long as the stack lies there. A pick-up names it.</param>
/// <param name="Tile">The tile the stack lies on.</param>
/// <param name="Name">The item type's display name, as on the "Pick up" button.</param>
/// <param name="Icon">How the item is drawn, as for <see cref="InventoryItem.Icon"/>.</param>
/// <param name="Count">How many items are in the stack.</param>
/// <param name="IsAllowedToPickUp">Whether the rules let the local player pick up the stack, wherever they stand.</param>
/// <param name="CannotPickUpReason">
/// Why the player may not pick up the stack, such as "This is on Mika's allotment", shown when they tap it from within reach.
/// Null when they may, or when there is nothing to say.
/// </param>
public sealed record HudGroundItem(
    string  Id,
    IntVector2 Tile,
    string  Name,
    ItemIconRef Icon,
    int     Count,
    bool    IsAllowedToPickUp,
    string? CannotPickUpReason = null);

/// <summary>A drop that the player asked for: this many items of this type, onto the tile they stand on.</summary>
public readonly record struct ItemDrop(string ItemId, int Count);
