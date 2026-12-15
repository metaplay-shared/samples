using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Math;
using System;
using System.Collections.Generic;
using static System.FormattableString;

namespace Game.Logic
{
    /// <summary>
    /// The game config's build-time validation: the content rules that the config build checks (<see cref="BuildTimeValidate"/>), and
    /// the bounds they check against.
    /// </summary>
    public partial class SharedGameConfig
    {
        /// <summary>
        /// Runs the content rules the build must prove, reporting each failure against the sheet and row that
        /// caused it. An error here stops the archive from being written.
        /// <para>
        /// <b>This is where a new feature plugs in.</b> A check belongs here wherever the failure it catches
        /// would otherwise show up as a valid-looking screen — an empty library that reads as a feature
        /// switched off, a price nothing can afford. Those are the failures nothing at run time reports.
        /// </para>
        /// <para>
        /// A reference from one config item to another is a <c>MetaConfigId</c>, and the SDK checks that each names an item that the config
        /// has before this runs, so no check here looks for that.
        /// A library keyed by another library's id, such as <see cref="Crops"/>, has its key member as a <c>MetaConfigId</c> for the same
        /// reason.
        /// </para>
        /// <para>
        /// Messages go to the SDK's <see cref="GameConfigValidationResult"/>, which carries the sheet, the row
        /// and the member into the build report the LiveOps Dashboard renders. Note that the SDK treats those
        /// messages as a report rather than a failure: the build succeeds and hands back an archive with the
        /// error inside it, so refusing to write it is the build tool's own gate
        /// (<c>tools/GameConfigGen</c>).
        /// </para>
        /// </summary>
        public override void BuildTimeValidate(GameConfigValidationResult validationResult)
        {
            base.BuildTimeValidate(validationResult);

            RequireAtLeastOne(validationResult, nameof(GlobalConfig.MaxPlayersPerWorld), Global.MaxPlayersPerWorld,
                "a world could never admit anyone");
            RequireAtLeastOne(validationResult, nameof(GlobalConfig.MaxAllotmentsPerPlayerPerWorld), Global.MaxAllotmentsPerPlayerPerWorld,
                "no player could own an allotment in any world");
            RequireAtLeastOne(validationResult, nameof(GlobalConfig.MaxAllotmentsPerPlayer), Global.MaxAllotmentsPerPlayer,
                "no player could own an allotment at all");

            if (Global.MaxAllotmentsPerPlayerPerWorld > Global.MaxAllotmentsPerPlayer)
            {
                validationResult.Error("Global", nameof(GlobalConfig.MaxAllotmentsPerPlayerPerWorld),
                    $"MaxAllotmentsPerPlayerPerWorld is {Global.MaxAllotmentsPerPlayerPerWorld}, more than the game-wide MaxAllotmentsPerPlayer "
                    + $"({Global.MaxAllotmentsPerPlayer}), so the per-world limit could never be reached.",
                    columnHint: "Value");
            }

            if (Global.WalkingSpeed < MinWalkingSpeed || Global.WalkingSpeed > MaxWalkingSpeed)
            {
                validationResult.Error("Global", nameof(GlobalConfig.WalkingSpeed),
                    Invariant($"WalkingSpeed is {Global.WalkingSpeed} tiles per second; it must be from {MinWalkingSpeed} to {MaxWalkingSpeed}."),
                    columnHint: "Value");
            }

            ValidateMapLayouts(validationResult);
            PropRules.Validate(this, validationResult);
            ValidateWorldNames(validationResult);
            ValidateItemCategories(validationResult);
            ValidateItems(validationResult);
            ClothingRules.ValidateSlots(this, validationResult);
            ClothingRules.ValidateItems(this, validationResult);
            ValidateStarterKit(validationResult);
            ClothingRules.ValidateStarterKit(this, validationResult);
            ValidateCrops(validationResult);
            MerchantPricesValidation.Validate(this, validationResult);
            TreasureConfigValidation.Validate(this, validationResult);

            if (Global.GroundItemLifetime < MetaDuration.Minute || Global.GroundItemLifetime > MaxGroundItemLifetime)
            {
                validationResult.Error("Global", nameof(GlobalConfig.GroundItemLifetime),
                    $"GroundItemLifetime is {Global.GroundItemLifetime}; it must be from 1m to {MaxGroundItemLifetime}.",
                    columnHint: "Value");
            }
            RequireAtLeastOne(validationResult, nameof(GlobalConfig.MaxGroundItemsPerWorld), Global.MaxGroundItemsPerWorld,
                "nothing could ever be dropped");

            ValidateAllotmentPrices(validationResult);
            ChatConfigValidation.Validate(this, validationResult);

            if (Global.TradeConfirmDelay < MetaDuration.Zero || Global.TradeConfirmDelay > MaxTradeConfirmDelay)
            {
                validationResult.Error("Global", nameof(GlobalConfig.TradeConfirmDelay),
                    $"TradeConfirmDelay is {Global.TradeConfirmDelay}; it must be from 0s to {MaxTradeConfirmDelay}.",
                    columnHint: "Value");
            }
            if (Global.TradeProposalCooldown < MetaDuration.Zero || Global.TradeProposalCooldown > MaxTradeProposalCooldown)
            {
                validationResult.Error("Global", nameof(GlobalConfig.TradeProposalCooldown),
                    $"TradeProposalCooldown is {Global.TradeProposalCooldown}; it must be from 0s to {MaxTradeProposalCooldown}.",
                    columnHint: "Value");
            }
            if (Global.TradeGoodsMaxItemTypes < 1 || Global.TradeGoodsMaxItemTypes > MaxTradeGoodsMaxItemTypes)
            {
                validationResult.Error("Global", nameof(GlobalConfig.TradeGoodsMaxItemTypes),
                    Invariant($"TradeGoodsMaxItemTypes is {Global.TradeGoodsMaxItemTypes}; it must be from 1 to {MaxTradeGoodsMaxItemTypes}."),
                    columnHint: "Value");
            }
        }

        /// <summary>
        /// The longest Confirm delay allowed after a trader's goods change (<see cref="GlobalConfig.TradeConfirmDelay"/>): 10 seconds.
        /// </summary>
        public static readonly MetaDuration MaxTradeConfirmDelay = MetaDuration.FromSeconds(10);

        /// <summary>The longest trade proposal cooldown allowed (<see cref="GlobalConfig.TradeProposalCooldown"/>): 5 minutes.</summary>
        public static readonly MetaDuration MaxTradeProposalCooldown = MetaDuration.FromMinutes(5);

        /// <summary>
        /// The highest value allowed for <see cref="GlobalConfig.TradeGoodsMaxItemTypes"/>: 100.
        /// This guards against a typo, and keeps a trade small in the world's state.
        /// </summary>
        public const int MaxTradeGoodsMaxItemTypes = 100;

        /// <summary>The most an allotment can cost. This guards against a typo in the price.</summary>
        public const int MaxAllotmentPrice = 1_000_000;

        void ValidateAllotmentPrices(GameConfigValidationResult validationResult)
        {
            if (Global.AllotmentPrice < 1 || Global.AllotmentPrice > MaxAllotmentPrice)
            {
                validationResult.Error("Global", nameof(GlobalConfig.AllotmentPrice),
                    Invariant($"AllotmentPrice is {Global.AllotmentPrice}; it must be from 1 to {MaxAllotmentPrice}."),
                    columnHint: "Value");
            }
            if (Global.AllotmentSalePrice < 1)
            {
                validationResult.Error("Global", nameof(GlobalConfig.AllotmentSalePrice),
                    Invariant($"AllotmentSalePrice is {Global.AllotmentSalePrice}, so selling an allotment would pay nothing. It must be at least 1."),
                    columnHint: "Value");
            }
            else if (Global.AllotmentSalePrice >= Global.AllotmentPrice)
            {
                validationResult.Error("Global", nameof(GlobalConfig.AllotmentSalePrice),
                    Invariant($"AllotmentSalePrice is {Global.AllotmentSalePrice}, not less than AllotmentPrice ({Global.AllotmentPrice}), ")
                    + "so buying and selling an allotment again and again would make coins.",
                    columnHint: "Value");
            }
        }

        /// <summary>
        /// The longest lifetime allowed for an item on open ground (<see cref="GlobalConfig.GroundItemLifetime"/>): a week.
        /// A longer lifetime would let a busy map fill up for good.
        /// </summary>
        public static readonly MetaDuration MaxGroundItemLifetime = MetaDuration.FromDays(7);

        /// <summary>The most characters an item's icon can have: an emoji or two, including the joiners and modifiers some are built with.</summary>
        public const int MaxItemIconLength = 16;

        /// <summary>
        /// The most characters an item category's name can have (<see cref="ItemCategoryInfo.DisplayName"/>).
        /// The merchant's sheet shows the name as a heading above the category's items, which must fit on one line on a phone.
        /// </summary>
        public const int MaxItemCategoryNameLength = 24;

        /// <summary>The most items of one type that a starter kit can hold. This guards against a typo in the count.</summary>
        public const int MaxStarterKitCount = 1000;

        void ValidateItemCategories(GameConfigValidationResult validationResult)
        {
            foreach ((ItemCategoryId id, ItemCategoryInfo category) in ItemCategories)
            {
                if (string.IsNullOrWhiteSpace(category.DisplayName))
                    validationResult.Error("ItemCategories", id.ToString(), $"The item category '{id}' has no DisplayName.", columnHint: nameof(ItemCategoryInfo.DisplayName));
                else if (category.DisplayName.Length > MaxItemCategoryNameLength)
                    validationResult.Error("ItemCategories", id.ToString(), Invariant($"The DisplayName of item category '{id}' is {category.DisplayName.Length} characters; it can have at most {MaxItemCategoryNameLength}."), columnHint: nameof(ItemCategoryInfo.DisplayName));
            }
        }

        void ValidateItems(GameConfigValidationResult validationResult)
        {
            if (Items.Count == 0)
                validationResult.Error("Items", "", "There are no item types, so players could own nothing.");

            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach ((ItemTypeId id, ItemInfo item) in Items)
            {
                if (string.IsNullOrWhiteSpace(item.DisplayName))
                    validationResult.Error("Items", id.ToString(), $"Item type '{id}' has no DisplayName.", columnHint: nameof(ItemInfo.DisplayName));
                else if (!names.Add(item.DisplayName.Trim()))
                    validationResult.Error("Items", id.ToString(), $"The DisplayName '{item.DisplayName}' of item type '{id}' is another item type's too.", columnHint: nameof(ItemInfo.DisplayName));

                if (string.IsNullOrWhiteSpace(item.Icon))
                    validationResult.Error("Items", id.ToString(), $"Item type '{id}' has no Icon, so the client would have nothing to draw.", columnHint: nameof(ItemInfo.Icon));
                else if (item.Icon.Length > MaxItemIconLength)
                    validationResult.Error("Items", id.ToString(), Invariant($"The Icon of item type '{id}' is {item.Icon.Length} characters; it can have at most {MaxItemIconLength}."), columnHint: nameof(ItemInfo.Icon));

                if (item.Category == null)
                    validationResult.Error("Items", id.ToString(), $"Item type '{id}' has no Category; every item type needs one, for the inventory and the merchant to show it under.", columnHint: nameof(ItemInfo.Category));

                if (!string.IsNullOrEmpty(item.IconArt) && (item.IconArt.Length > ClothingRules.MaxArtLength || !ClothingRules.IsArtId(item.IconArt)))
                    validationResult.Error("Items", id.ToString(), $"The IconArt '{item.IconArt}' of item type '{id}' isn't an art pack id: lower-case letters, digits and dashes.", columnHint: nameof(ItemInfo.IconArt));
            }

            if (Global.CoinItem == null)
                validationResult.Error("Global", nameof(GlobalConfig.CoinItem), "There is no CoinItem, so there would be no coins.", columnHint: "Value");
        }

        void ValidateStarterKit(GameConfigValidationResult validationResult)
        {
            foreach ((ItemTypeId id, StarterKitItem kitItem) in StarterKit)
            {
                if (kitItem.Count < 1 || kitItem.Count > MaxStarterKitCount)
                    validationResult.Error("StarterKit", id.ToString(), Invariant($"The starter kit has {kitItem.Count} of '{id}'; it must be from 1 to {MaxStarterKitCount}."), columnHint: nameof(StarterKitItem.Count));
            }
        }

        /// <summary>The longest a crop can take to ripen: 30 days. This guards against a typo in the grow time.</summary>
        public static readonly MetaDuration MaxCropGrowTime = MetaDuration.FromDays(30);

        /// <summary>The most produce one harvest can give. This guards against a typo in the count.</summary>
        public const int MaxCropProduceCount = 100;

        /// <summary>
        /// The most growing stages a crop can have (<see cref="GlobalConfig.CropGrowingStages"/>): 8.
        /// This guards against a typo.
        /// It is also the most that the web client can draw: it draws a crop that has no art with one more pair of leaves in each
        /// stage, each pair smaller than the one below, and a ninth pair would be too small to see.
        /// </summary>
        public const int MaxCropGrowingStages = 8;

        void ValidateCrops(GameConfigValidationResult validationResult)
        {
            if (Global.CropGrowingStages < 1 || Global.CropGrowingStages > MaxCropGrowingStages)
            {
                validationResult.Error("Global", nameof(GlobalConfig.CropGrowingStages),
                    Invariant($"CropGrowingStages is {Global.CropGrowingStages}; it must be from 1 to {MaxCropGrowingStages}."),
                    columnHint: "Value");
            }

            foreach ((ItemTypeId seed, CropInfo crop) in Crops)
            {
                if (crop.Produce == null)
                    validationResult.Error("Crops", seed.ToString(), $"The crop of '{seed}' has no Produce, so harvesting it would give nothing.", columnHint: nameof(CropInfo.Produce));

                if (crop.ProduceCount < 1 || crop.ProduceCount > MaxCropProduceCount)
                    validationResult.Error("Crops", seed.ToString(), Invariant($"The crop of '{seed}' gives {crop.ProduceCount}; it must give from 1 to {MaxCropProduceCount}."), columnHint: nameof(CropInfo.ProduceCount));
                if (crop.GrowTime < MetaDuration.Second || crop.GrowTime > MaxCropGrowTime)
                    validationResult.Error("Crops", seed.ToString(), $"The crop of '{seed}' grows in {crop.GrowTime}; it must be from 1s to {MaxCropGrowTime}.", columnHint: nameof(CropInfo.GrowTime));
            }
        }

        /// <summary>
        /// The slowest walking speed allowed, in tiles per second. Anything slower would make crossing a map take minutes.
        /// </summary>
        public static readonly F64 MinWalkingSpeed = F64.Ratio10(5);

        /// <summary>
        /// The fastest walking speed allowed, in tiles per second. Anything faster would skip over what a renderer draws between tiles.
        /// </summary>
        public static readonly F64 MaxWalkingSpeed = F64.FromInt(20);

        void ValidateMapLayouts(GameConfigValidationResult validationResult)
        {
            if (MapLayouts.Count == 0)
                validationResult.Error("MapLayouts", "", "There are no map layouts, so no world could be created.");

            foreach ((MapLayoutId layoutId, MapLayoutInfo layout) in MapLayouts)
            {
                if (layout.AllotmentCount > Global.MaxPlayersPerWorld)
                {
                    validationResult.Error("Global", nameof(GlobalConfig.MaxPlayersPerWorld),
                        Invariant($"MaxPlayersPerWorld is {Global.MaxPlayersPerWorld}, fewer than the {layout.AllotmentCount} allotments of map layout '{layoutId}', ")
                        + "so a world with every allotment owned could not hold all its owners.",
                        columnHint: "Value");
                }
            }
        }

        void ValidateWorldNames(GameConfigValidationResult validationResult)
        {
            ValidateNameParts(validationResult, nameof(WorldNamesConfig.Starts), WorldNames.Starts);
            ValidateNameParts(validationResult, nameof(WorldNamesConfig.Ends), WorldNames.Ends);

            // A world's name is stored in a column of limited length, so the longest name that the parts can make must fit in it.
            int longestName = LongestPart(WorldNames.Starts) + LongestPart(WorldNames.Ends);
            if (longestName > WorldNameGenerator.MaxNameLength)
            {
                validationResult.Error("WorldNames", nameof(WorldNamesConfig.Starts),
                    Invariant($"The longest start and the longest end make a name of up to {longestName} characters, ")
                    + Invariant($"more than the {WorldNameGenerator.MaxNameLength} a world's name can have."),
                    columnHint: "Value");
            }
        }

        static int LongestPart(List<string> parts)
        {
            int longest = 0;
            foreach (string part in parts ?? new List<string>())
                longest = Math.Max(longest, part?.Length ?? 0);
            return longest;
        }

        static void ValidateNameParts(GameConfigValidationResult validationResult, string member, List<string> parts)
        {
            if (parts == null || parts.Count == 0)
            {
                validationResult.Error("WorldNames", member, $"There are no {member} for world names, so no world could be named.", columnHint: "Value");
                return;
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in parts)
            {
                if (string.IsNullOrWhiteSpace(part))
                    validationResult.Error("WorldNames", member, $"{member} has an empty part.", columnHint: "Value");
                else if (part != part.Trim())
                    validationResult.Error("WorldNames", member, $"The part '{part}' in {member} starts or ends with a space.", columnHint: "Value");
                else if (!seen.Add(part))
                    validationResult.Error("WorldNames", member, $"The part '{part}' is in {member} more than once.", columnHint: "Value");
            }
        }

        static void RequireAtLeastOne(GameConfigValidationResult validationResult, string member, int value, string consequence)
        {
            if (value < 1)
                validationResult.Error("Global", member, $"{member} is {value}, so {consequence}. It must be at least 1.", columnHint: "Value");
        }
    }
}
