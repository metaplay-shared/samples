using WebClient.Components.Items;

namespace WebClient.Components.Trading;

/// <summary>
/// One item type in one side's goods, as the trade sheet lists it: the item type's id, name and icon, and how many items of it
/// are in the goods.
/// </summary>
public sealed record TradeGoodsItem(string ItemId, string Name, ItemIconRef Icon, int Count);
