using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// The id of an item category, as written in the <c>ItemCategories</c> sheet, such as <c>seeds</c>.
    /// An item type names its category by this id, in the <c>Items</c> sheet's <c>Category</c> column.
    /// </summary>
    [MetaSerializable]
    public class ItemCategoryId : StringId<ItemCategoryId> { }

    /// <summary>
    /// An item category, such as "Seeds" or "Money": a row of the <c>ItemCategories</c> sheet.
    /// Every item type is in one category (<see cref="ItemInfo.Category"/>), which players see it under: the inventory shows the
    /// category's name in the item's details, and the merchant lists its items in groups by category, each headed by the category's
    /// name.
    /// The sheet's row order is the order of the merchant's groups.
    /// A category is only a label: it changes nothing about what an item of the type can do.
    /// </summary>
    [MetaSerializable]
    public class ItemCategoryInfo : IGameConfigData<ItemCategoryId>
    {
        [MetaMember(1)] public ItemCategoryId Id          { get; private set; }

        /// <summary>
        /// The category's name, as players see it ("Seeds").
        /// It can have at most <see cref="SharedGameConfig.MaxItemCategoryNameLength"/> characters.
        /// </summary>
        [MetaMember(2)] public string         DisplayName { get; private set; }

        public ItemCategoryId ConfigKey => Id;

        ItemCategoryInfo() { }

        public ItemCategoryInfo(ItemCategoryId id, string displayName)
        {
            Id          = id;
            DisplayName = displayName;
        }
    }
}
