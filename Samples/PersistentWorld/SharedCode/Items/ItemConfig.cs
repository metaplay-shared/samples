using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Forms;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// The id of an item type, as written in the <c>Items</c> sheet.
    /// The id is permanent, because saved state stores it, for example in inventories, outfits, ground items and crops: an item type
    /// can be renamed or given a new icon, but its id can never change.
    /// </summary>
    /// <remarks>
    /// Uses <see cref="MetaFormConfigLibraryItemReference"/> to ensure that LiveOps Dashboard's generated forms
    /// populate <see cref="ItemTypeId"/>-typed dropdowns (such as in player mail attachments) based on the <see cref="SharedGameConfig.Items"/>
    /// library (which is the one with <see cref="ItemInfo"/> as its value type).
    /// This is relevant because we have multiple libraries with the same key type <see cref="ItemTypeId"/> (e.g. <see cref="SharedGameConfig.Crops"/>).
    /// </remarks>
    [MetaSerializable]
    [MetaFormConfigLibraryItemReference(typeof(ItemInfo))]
    public class ItemTypeId : StringId<ItemTypeId> { }

    /// <summary>
    /// One item type, a row of the <c>Items</c> sheet.
    /// <para>
    /// What an item can be used for comes from the rest of the config, not from its category:
    /// <list type="bullet">
    /// <item>An item type with a <see cref="ClothingSlot"/> is clothing, which a player can wear.</item>
    /// <item>An item type that has a row in the <c>Crops</c> sheet is a seed, which a player can plant.</item>
    /// <item>The coin and the shovel are the item types that the <c>Global</c> sheet names (<see cref="SharedGameConfig.CoinType"/>,
    /// <see cref="SharedGameConfig.ShovelType"/>).
    /// The coin is an item like any other: it is held, dropped, picked up and traded as one.</item>
    /// </list>
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class ItemInfo : IGameConfigData<ItemTypeId>
    {
        [MetaMember(1)] public ItemTypeId Id          { get; private set; }

        /// <summary>The item type's name, as players see it ("Carrot seeds").</summary>
        [MetaMember(2)] public string     DisplayName { get; private set; }

        /// <summary>
        /// The category that players see the item type under, one of the <c>ItemCategories</c> sheet's, such as <c>seeds</c>.
        /// The inventory shows the category's name in the item's details, and the merchant lists its items in groups by category.
        /// Every item type has one.
        /// </summary>
        [MetaMember(9)] public MetaConfigId<ItemCategoryInfo> Category { get; private set; }

        /// <summary>
        /// What the client draws for the item when it has no <see cref="IconArt"/>: a short string, usually one emoji (🥕).
        /// It is also the fallback where the art can't be drawn, such as in the LiveOps Dashboard.
        /// It can have at most <see cref="SharedGameConfig.MaxItemIconLength"/> characters.
        /// </summary>
        [MetaMember(4)] public string     Icon        { get; private set; }

        /// <summary>
        /// The slot that the item is worn in, one of the <c>ClothingSlots</c> sheet's, or null for an item type that isn't worn.
        /// An item type with a slot is clothing: a player can wear it, and the starter kit can dress a new player in it.
        /// </summary>
        [MetaMember(5)] public MetaConfigId<ClothingSlotInfo> ClothingSlot { get; private set; }

        /// <summary>
        /// The art that a character wearing the item is drawn with: the garment's id in the art pack, such as <c>straw-hat</c>.
        /// The pack's assets are named <c>&lt;ClothingArt&gt;.&lt;direction&gt;</c> (<c>GameAssets/Clearing/manifest.json</c>).
        /// An item type with a <see cref="ClothingSlot"/> must have it, and one without may not (<see cref="ClothingRules.ValidateItems"/>).
        /// </summary>
        [MetaMember(6)] public string     ClothingArt { get; private set; }

        /// <summary>
        /// The item's icon in the art pack, or empty for none.
        /// For example, <c>straw-hat</c> means the pack's <c>icon.straw-hat</c>, which the client draws from
        /// <c>icons/straw-hat.webp</c>, both in the page and on the map.
        /// Where this is set, the client draws it in place of <see cref="Icon"/>.
        /// Any item type may have one; the unit tests check that the pack has it.
        /// </summary>
        [MetaMember(7)] public string     IconArt     { get; private set; }

        public ItemTypeId ConfigKey => Id;

        ItemInfo() { }

        public ItemInfo(ItemTypeId id, string displayName, ItemCategoryId category, string icon, ClothingSlotId clothingSlot = null, string clothingArt = null, string iconArt = null)
        {
            Id           = id;
            DisplayName  = displayName;
            Category     = MetaConfigId<ItemCategoryInfo>.FromKey(category);
            Icon         = icon;
            ClothingSlot = clothingSlot == null ? null : MetaConfigId<ClothingSlotInfo>.FromKey(clothingSlot);
            ClothingArt  = clothingArt;
            IconArt      = iconArt;
        }
    }

    /// <summary>
    /// One item type in the "starter kit" that a new player starts with: a row of the <c>StarterKit</c> sheet.
    /// The kit's coins are a row like any other, of the coin's item type.
    /// <para>
    /// The row's item type is both a reference to the <c>Items</c> sheet, which the config build checks, and the library's key, so there
    /// is one row per type.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class StarterKitItem : IGameConfigData<ItemTypeId>
    {
        /// <summary>The item type, from the <c>Items</c> sheet.</summary>
        [MetaMember(1)] public MetaConfigId<ItemInfo> Item  { get; private set; }

        /// <summary>How many items of this type a new player gets; at least 1.</summary>
        [MetaMember(2)] public int                    Count { get; private set; }

        /// <summary>
        /// For clothing: whether a new player starts out wearing one of these items.
        /// If so, one goes into its slot, and the rest of <see cref="Count"/> into the inventory.
        /// At most one row per slot can be worn (<see cref="ClothingRules.ValidateStarterKit"/>).
        /// </summary>
        [MetaMember(3)] public bool                   Wear  { get; private set; }

        /// <summary>The id of the row's item type, <see cref="Item"/>.</summary>
        public ItemTypeId ConfigKey => (ItemTypeId)Item.KeyObject;

        StarterKitItem() { }

        public StarterKitItem(ItemTypeId item, int count, bool wear = false)
        {
            Item  = MetaConfigId<ItemInfo>.FromKey(item);
            Count = count;
            Wear  = wear;
        }
    }
}
