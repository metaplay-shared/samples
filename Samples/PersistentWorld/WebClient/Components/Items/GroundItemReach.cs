using Metaplay.Core.Math;
using WebClient.Components.Map;

namespace WebClient.Components.Items;

/// <summary>
/// Decides which ground items the player can reach: those on the tile their character stands on, or on one of the eight tiles
/// around it.
/// The client uses this only to decide what to offer; the world applies its own rules when asked.
/// </summary>
public static class GroundItemReach
{
    /// <summary>
    /// Returns whether <paramref name="tile"/> is the player's tile or one of the eight around it.
    /// If the player has no tile (<paramref name="localTile"/> is null), nothing is in reach.
    /// </summary>
    public static bool IsWithinReach(IntVector2? localTile, IntVector2 tile) =>
        localTile is IntVector2 local && Math.Abs(tile.X - local.X) <= 1 && Math.Abs(tile.Y - local.Y) <= 1;

    /// <summary>
    /// Returns the stacks that the player may pick up from where they stand, nearest first: those on the player's own tile, then
    /// on the four tiles beside it, then on the four corners.
    /// Stacks at the same distance are sorted by id, so that the order is stable.
    /// </summary>
    public static List<HudGroundItem> PickableInReach(IReadOnlyList<HudGroundItem> items, IntVector2? localTile)
    {
        List<HudGroundItem> pickable = new List<HudGroundItem>();
        if (localTile is not IntVector2 local)
            return pickable;
        foreach (HudGroundItem item in items)
        {
            if (item.IsAllowedToPickUp && IsWithinReach(local, item.Tile))
                pickable.Add(item);
        }
        pickable.Sort((a, b) =>
        {
            int byDistance = DistanceRank(a, local).CompareTo(DistanceRank(b, local));
            return byDistance != 0 ? byDistance : string.CompareOrdinal(a.Id, b.Id);
        });
        return pickable;
    }

    /// <summary>
    /// Returns the stacks as the map draws them.
    /// The stacks that the player may pick up from where they stand are highlighted, and those on
    /// <paramref name="standingTile"/> are drawn beside the player's character.
    /// <paramref name="standingTile"/> is the player's tile while the character stands still on it, and null while the
    /// character walks, so that stacks don't jump aside and back as the character walks over them.
    /// </summary>
    public static List<MapGroundItem> ToMap(IReadOnlyList<HudGroundItem> items, IntVector2? localTile, IntVector2? standingTile)
    {
        List<MapGroundItem> onMap = new List<MapGroundItem>(items.Count);
        foreach (HudGroundItem item in items)
        {
            bool beside = standingTile == item.Tile;
            onMap.Add(new MapGroundItem(item.Id, item.Tile.X, item.Tile.Y, item.Icon, item.Count, item.IsAllowedToPickUp && IsWithinReach(localTile, item.Tile), beside));
        }
        return onMap;
    }

    /// <summary>Returns 0 for a stack on the player's tile, 1 for one beside it, and 2 for one on a corner.</summary>
    static int DistanceRank(HudGroundItem item, IntVector2 local) => Math.Abs(item.Tile.X - local.X) + Math.Abs(item.Tile.Y - local.Y);
}
