using Game.Logic;

namespace WebClient.Components.Items;

/// <summary>
/// The order in which the player's items are listed: the coin (<see cref="SharedGameConfig.CoinType"/>) first, and then the other
/// item types in the config's order.
/// The in-world inventory sheet (<see cref="ItemsHud"/>), the trade sheet (<see cref="Trading.TradePanel"/>) and the home screen's list of
/// the player's things (<see cref="HomeInventory"/>) use it.
/// </summary>
public static class InventoryOrder
{
    /// <summary>Returns the item types of <paramref name="config"/> in the order that the player's items are listed in.</summary>
    public static ItemInfo[] Of(SharedGameConfig config) =>
        // OrderBy is stable, so the other types keep the config's order.
        config.Items.Values.OrderBy(info => info.Id == config.CoinType.Id ? 0 : 1).ToArray();
}
