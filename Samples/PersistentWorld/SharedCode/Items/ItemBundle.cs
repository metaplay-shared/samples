using Metaplay.Core;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// A set of items that move together, such as a trader's goods or a treasure's contents.
    /// Every count is positive, and a bundle with no items is empty.
    /// A bundle never changes once built: it keeps its own copy of the items it is built with, and gives them out read-only.
    /// So an action, a trade and a treasure can share one bundle without copying it.
    /// <para>
    /// An <see cref="Inventory"/> also counts items by type, but the two are used differently.
    /// A bundle is a fixed set of items that an action, a trade or a treasure carries.
    /// An inventory is what a player holds. Actions change it, so it has the rules for changing it, such as the most items of one type
    /// it can hold (<see cref="Inventory.MaxCount"/>).
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class ItemBundle
    {
        /// <summary>How many items of each type the bundle has, read-only. Each count is at least 1.</summary>
        public IReadOnlyDictionary<ItemTypeId, int> Items => _items;

        [MetaMember(1)] MetaDictionary<ItemTypeId, int> _items = new MetaDictionary<ItemTypeId, int>();

        ItemBundle() { }

        /// <summary>Builds a bundle of a copy of <paramref name="items"/>, so that changing them afterwards doesn't change the bundle.</summary>
        public ItemBundle(IEnumerable<KeyValuePair<ItemTypeId, int>> items)
        {
            _items = items != null ? new MetaDictionary<ItemTypeId, int>(items) : new MetaDictionary<ItemTypeId, int>();
        }

        /// <summary>
        /// Returns whether the bundle could be a trader's goods: it is either empty, or every count is from 1 to
        /// <see cref="Inventory.MaxCount"/>, the config has every item type, and there are at most
        /// <see cref="GlobalConfig.TradeGoodsMaxItemTypes"/> types.
        /// </summary>
        public bool IsValidAsTradeGoods(SharedGameConfig config)
        {
            if (Items == null)
                return false;
            if (Items.Count == 0)
                return true;
            if (Items.Count > config.Global.TradeGoodsMaxItemTypes)
                return false;
            foreach ((ItemTypeId type, int count) in Items)
            {
                if (type == null || count < 1 || count > Inventory.MaxCount || !config.Items.ContainsKey(type))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Returns whether this bundle and <paramref name="other"/> have the same items in the same counts, in whatever order.
        /// </summary>
        public bool HasSameItems(ItemBundle other)
        {
            if (Items.Count != other.Items.Count)
                return false;
            foreach ((ItemTypeId type, int count) in Items)
            {
                if (!other.Items.TryGetValue(type, out int otherCount) || otherCount != count)
                    return false;
            }
            return true;
        }

        public override string ToString()
        {
            List<string> parts = new List<string>();
            foreach ((ItemTypeId type, int count) in Items)
                parts.Add(FormattableString.Invariant($"{count} x {type}"));
            return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
        }
    }
}
