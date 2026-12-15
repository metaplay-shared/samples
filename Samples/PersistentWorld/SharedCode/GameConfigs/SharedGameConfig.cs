using Metaplay.Core;
using Metaplay.Core.Config;

namespace Game.Logic
{
    /// <summary>
    /// Registry for all game configuration data. Should be used for the game's economy data, entity data (units,
    /// buildings, etc.), in-app definitions, localization metadata (which languages are supported), etc.
    /// <para>
    /// Every entry is built from the CSV sheet of the same name in <c>GameConfigSource/</c>, and that naming is
    /// the mechanism rather than a convention: the build asks its source for one sheet per declared entry, so
    /// adding an entry here means adding <c>GameConfigSource/&lt;EntryName&gt;.csv</c> beside it. Use
    /// <c>GameConfigLibrary&lt;TKey, TInfo&gt;</c> for item libraries and <c>GameConfigKeyValue</c> for
    /// single-instance tunables.
    /// </para>
    /// </summary>
    public partial class SharedGameConfig : SharedGameConfigBase
    {
        /// <summary>
        /// Global, singleton game configuration values (game-wide tunables).
        /// </summary>
        [GameConfigEntry("Global")]
        public GlobalConfig Global { get; private set; } = new GlobalConfig();

        /// <summary>
        /// The hand-made map layouts. A new world gets the layout that an operator chooses for it, or one of them at random.
        /// The sheet is written one cell per tile (<see cref="MapLayoutSourceItem"/>, <c>GameConfigSource/README.md</c>): one map row
        /// per sheet row, and one tile per column, with the tile columns headed <c>Rows[].Tiles[0]</c>, <c>Rows[].Tiles[1]</c> and so on.
        /// </summary>
        [GameConfigEntry("MapLayouts")]
        [GameConfigEntryTransform(typeof(MapLayoutSourceItem))]
        public GameConfigLibrary<MapLayoutId, MapLayoutInfo> MapLayouts { get; private set; } = GameConfigLibrary<MapLayoutId, MapLayoutInfo>.CreateEmpty();

        /// <summary>
        /// The "props": things that a layout draws as one sprite over several tiles, each with its art and footprint.
        /// They are keyed by the id that the layout's <c>#:&lt;id&gt;</c> tiles give (<see cref="MapLayoutInfo.Props"/>).
        /// </summary>
        [GameConfigEntry("Props")]
        public GameConfigLibrary<PropId, PropInfo> Props { get; private set; } = GameConfigLibrary<PropId, PropInfo>.CreateEmpty();

        /// <summary>The word parts new worlds are named from.</summary>
        [GameConfigEntry("WorldNames")]
        public WorldNamesConfig WorldNames { get; private set; } = new WorldNamesConfig();

        /// <summary>The clothing slots, where on the character a garment is worn, from head to feet (<see cref="ClothingSlotInfo"/>).</summary>
        [GameConfigEntry("ClothingSlots")]
        public GameConfigLibrary<ClothingSlotId, ClothingSlotInfo> ClothingSlots { get; private set; } = GameConfigLibrary<ClothingSlotId, ClothingSlotInfo>.CreateEmpty();

        /// <summary>
        /// The item categories that players see the item types under, each with its name (<see cref="ItemCategoryInfo"/>).
        /// The merchant lists its groups of items in the sheet's order.
        /// </summary>
        [GameConfigEntry("ItemCategories")]
        public GameConfigLibrary<ItemCategoryId, ItemCategoryInfo> ItemCategories { get; private set; } = GameConfigLibrary<ItemCategoryId, ItemCategoryInfo>.CreateEmpty();

        /// <summary>Every item type: coins, seeds, produce, clothes and tools, each with its name and icon, and each garment with its slot and art.</summary>
        [GameConfigEntry("Items")]
        public GameConfigLibrary<ItemTypeId, ItemInfo> Items { get; private set; } = GameConfigLibrary<ItemTypeId, ItemInfo>.CreateEmpty();

        /// <summary>The items in a new player's starter kit, one row per item type.</summary>
        [GameConfigEntry("StarterKit")]
        public GameConfigLibrary<ItemTypeId, StarterKitItem> StarterKit { get; private set; } = GameConfigLibrary<ItemTypeId, StarterKitItem>.CreateEmpty();

        /// <summary>What each seed grows into, keyed by the seed's item type: its grow time and its produce.</summary>
        [GameConfigEntry("Crops")]
        public GameConfigLibrary<ItemTypeId, CropInfo> Crops { get; private set; } = GameConfigLibrary<ItemTypeId, CropInfo>.CreateEmpty();

        /// <summary>What the merchant sells, buys and sells second-hand from its stock, and for how many coins, keyed by the item type (<see cref="MerchantPriceInfo"/>).</summary>
        [GameConfigEntry("MerchantPrices")]
        public GameConfigLibrary<ItemTypeId, MerchantPriceInfo> MerchantPrices { get; private set; } = GameConfigLibrary<ItemTypeId, MerchantPriceInfo>.CreateEmpty();

        /// <summary>
        /// The text of each treasure hint, keyed by the label that a layout's <c>D:&lt;label&gt;</c> tiles give
        /// (<see cref="MapLayoutInfo.TreasureSpots"/>).
        /// </summary>
        [GameConfigEntry("TreasureHints")]
        public GameConfigLibrary<TreasureHintId, TreasureHintInfo> TreasureHints { get; private set; } = GameConfigLibrary<TreasureHintId, TreasureHintInfo>.CreateEmpty();

        /// <summary>
        /// What a treasure holds. This is server-only, so a client's copy has no entries (<see cref="TreasureContentsConfig"/>).
        /// </summary>
        [GameConfigEntry("TreasureContents")]
        public TreasureContentsConfig TreasureContents { get; private set; } = new TreasureContentsConfig();

        /// <summary>The coin (<see cref="GlobalConfig.CoinItem"/>).</summary>
        public ItemInfo CoinType => Global.CoinItem.GetItem(this);

        /// <summary>The item type that a player digs with (<see cref="GlobalConfig.ShovelItem"/>).</summary>
        public ItemInfo ShovelType => Global.ShovelItem.GetItem(this);
    }
}
