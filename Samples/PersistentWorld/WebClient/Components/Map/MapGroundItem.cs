using Metaplay.Core.Math;
using WebClient.Components.Items;

namespace WebClient.Components.Map;

/// <summary>
/// One stack of items lying on the ground, for <see cref="WorldMapView"/> to draw.
/// The map draws the stack and reports taps on it; what may be done with it is decided outside the map.
/// </summary>
/// <param name="Id">
/// The stack's id, which stays the same for as long as the stack lies there. A tap on the stack is reported with it.
/// </param>
/// <param name="X">The x coordinate of the tile the stack lies on.</param>
/// <param name="Y">The y coordinate of the tile the stack lies on.</param>
/// <param name="Icon">
/// What to draw: the item's icon from the art pack, or its emoji where it has none (the renderer's <c>itemIcon</c>).
/// </param>
/// <param name="Count">How many items are in the stack. A badge shows the count when there is more than one.</param>
/// <param name="IsHighlighted">
/// Whether the player may pick up the stack from where they stand. A highlighted stack is drawn with a highlight.
/// </param>
/// <param name="IsBesideLocalCharacter">
/// Whether the stack lies on the tile that the player's own character stands still on.
/// If so, the stack is drawn at the front of the tile, beside the character, rather than in the middle, where the character
/// would hide it. Every stack on that tile gets the same.
/// </param>
public sealed record MapGroundItem(string Id, int X, int Y, ItemIconRef Icon, int Count, bool IsHighlighted = false, bool IsBesideLocalCharacter = false);

/// <summary>A tap on a ground item: the stack under the tap, and the tile it lies on.</summary>
public readonly record struct MapGroundItemTap(string Id, IntVector2 Tile);
