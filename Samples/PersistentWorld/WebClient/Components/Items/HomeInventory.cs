using Game.Logic;

namespace WebClient.Components.Items;

/// <summary>One item type in the player's inventory at "home", as the home screen lists it (<see cref="HomeInventory"/>).</summary>
/// <param name="ItemId">The item type's id.</param>
/// <param name="Name">The item type's display name in the player's config, such as "Carrot seeds".</param>
/// <param name="Icon">How the item is drawn.</param>
/// <param name="Count">How many items of the type the player has at home.</param>
public sealed record HomeInventoryItem(string ItemId, string Name, ItemIconRef Icon, int Count);

/// <summary>
/// The list of the player's items at "home", meaning in <see cref="PlayerModel.Belongings"/>, which the home screen shows.
/// The items are in the order of the in-world inventory sheet (<see cref="InventoryOrder"/>): the coins first, and then the other
/// item types in the config's order.
/// <para>
/// <see cref="Update"/> compares the list with the inventory on every refresh, and builds a new list only when they differ, so an
/// unchanged inventory costs no allocations and no render.
/// </para>
/// </summary>
public sealed class HomeInventory
{
    /// <summary>The items to show, in order. This is a new list whenever what it shows has changed.</summary>
    public IReadOnlyList<HomeInventoryItem> Items { get; private set; } = Array.Empty<HomeInventoryItem>();

    /// <summary>The config's item types in the order that they are listed in, for the config in <see cref="_orderFrom"/>.</summary>
    ItemInfo[] _order = Array.Empty<ItemInfo>();
    SharedGameConfig? _orderFrom;

    /// <summary>
    /// Brings <see cref="Items"/> up to date with <paramref name="inventory"/>, with the names and icons that <paramref name="config"/>
    /// gives the item types.
    /// Returns whether <see cref="Items"/> changed.
    /// </summary>
    public bool Update(Inventory inventory, SharedGameConfig config)
    {
        if (ReferenceEquals(config, _orderFrom))
        {
            if (IsShown(inventory))
                return false;
        }
        else
        {
            // Another config can name, draw and order the item types differently, so the list is built again for it.
            _orderFrom = config;
            _order     = InventoryOrder.Of(config);
        }

        List<HomeInventoryItem> items = new List<HomeInventoryItem>();
        foreach (ItemInfo info in _order)
        {
            int count = inventory.Items.GetValueOrDefault(info.Id);
            if (count > 0)
                items.Add(new HomeInventoryItem(info.Id.Value, info.DisplayName, ItemIconRef.Of(info), count));
        }
        Items = items;
        return true;
    }

    /// <summary>
    /// Returns whether <see cref="Items"/> already shows <paramref name="inventory"/>: the same item types, in the same order, with the
    /// same counts.
    /// </summary>
    bool IsShown(Inventory inventory)
    {
        int shown = 0;
        foreach (ItemInfo info in _order)
        {
            int count = inventory.Items.GetValueOrDefault(info.Id);
            if (count > 0 && !IsShownAt(shown++, info.Id, count))
                return false;
        }
        return shown == Items.Count;
    }

    bool IsShownAt(int index, ItemTypeId type, int count) =>
        index < Items.Count && Items[index].ItemId == type.Value && Items[index].Count == count;
}
