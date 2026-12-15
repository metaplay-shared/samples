using Game.Logic;

namespace WebClient.Components.Items;

/// <summary>
/// Computes a hash of an inventory's item types and counts, which changes when they change.
/// A view compares it with the last one, to tell that what it built from the items needs building again.
/// Two different inventories can have the same signature, but only by a rare hash collision.
/// </summary>
public static class InventorySignature
{
    public static long Of(Inventory inventory)
    {
        long signature = inventory.Items.Count;
        foreach ((ItemTypeId type, int count) in inventory.Items)
            signature = signature * 31 + type.GetHashCode() * 17L + count;
        return signature;
    }
}
