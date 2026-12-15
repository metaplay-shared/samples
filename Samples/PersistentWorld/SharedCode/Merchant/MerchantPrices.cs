using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Model;
using System;
using static System.FormattableString;

namespace Game.Logic
{
    /// <summary>
    /// The merchant's prices for one item type: a row of the <c>MerchantPrices</c> sheet, keyed by the item type.
    /// The prices are named from the player's point of view:
    /// <list type="bullet">
    /// <item><see cref="BuyPrice"/>: the merchant <b>always sells</b> an item type that has one, and the player pays this, in coins, for
    /// each item. The supply is unlimited, so there is no stock of it.</item>
    /// <item><see cref="SellPrice"/>: the merchant buys an item type that has one, and the player gets this, in coins, for each
    /// item.</item>
    /// <item><see cref="SecondHandPrice"/>: if the row also has this, what the merchant buys goes into the world's stock
    /// (<see cref="MerchantStock"/>), and the player pays this, in coins, for each item bought "second-hand" from there.</item>
    /// </list>
    /// A blank cell leaves the price null, which means that the merchant doesn't trade the item type in that way.
    /// <para>
    /// The build checks that everything but the coin is bought (for less than it is sold for), and that only what is bought and not
    /// always sold is sold second-hand (<see cref="MerchantPricesValidation"/>).
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class MerchantPriceInfo : IGameConfigData<ItemTypeId>
    {
        /// <summary>
        /// The item type, from the <c>Items</c> sheet.
        /// Its id is also the library's key (<see cref="ConfigKey"/>), so there is one row per type.
        /// </summary>
        [MetaMember(1)] public MetaConfigId<ItemInfo> Item      { get; private set; }

        /// <summary>What the player pays the merchant for one item, in coins, or null if the merchant doesn't sell it.</summary>
        [MetaMember(2)] public int?                   BuyPrice  { get; private set; }

        /// <summary>What the merchant pays the player for one item, in coins, or null if the merchant doesn't buy it.</summary>
        [MetaMember(3)] public int?                   SellPrice { get; private set; }

        /// <summary>
        /// What the player pays for one item bought second-hand, from the merchant's stock, in coins, or null if what the merchant buys
        /// of this type isn't stocked.
        /// The build allows it only on a row with a <see cref="SellPrice"/> and no <see cref="BuyPrice"/>, and no lower than the
        /// <see cref="SellPrice"/>.
        /// </summary>
        [MetaMember(4)] public int?                   SecondHandPrice { get; private set; }

        /// <summary>The id of the row's item type, <see cref="Item"/>.</summary>
        public ItemTypeId ConfigKey => (ItemTypeId)Item.KeyObject;

        MerchantPriceInfo() { }

        public MerchantPriceInfo(ItemTypeId item, int? buyPrice, int? sellPrice, int? secondHandPrice = null)
        {
            Item            = MetaConfigId<ItemInfo>.FromKey(item);
            BuyPrice        = buyPrice;
            SellPrice       = sellPrice;
            SecondHandPrice = secondHandPrice;
        }
    }

    /// <summary>The build's checks of the merchant's prices and of the handout's and the stock's values in <c>Global.csv</c>.</summary>
    public static class MerchantPricesValidation
    {
        /// <summary>The most that one item can cost or sell for. This guards against a typo in a price.</summary>
        public const int MaxPrice = 1_000_000;

        /// <summary>The most coins a handout can give. This guards against a typo.</summary>
        public const int MaxHandoutCoins = 10_000;

        /// <summary>The shortest wait allowed between two handouts: an hour.</summary>
        public static readonly MetaDuration MinHandoutCooldown = MetaDuration.Hour;

        /// <summary>The longest a player can be made to wait between two handouts: 30 days.</summary>
        public static readonly MetaDuration MaxHandoutCooldown = MetaDuration.FromDays(30);

        /// <summary>The highest value allowed for <see cref="GlobalConfig.MerchantStockMax"/>. This guards against a typo.</summary>
        public const int MaxStockMax = 10_000;

        public static void Validate(SharedGameConfig config, GameConfigValidationResult result)
        {
            ItemTypeId coin         = (ItemTypeId)config.Global.CoinItem?.KeyObject;
            int        cheapestSeed = int.MaxValue;
            foreach ((ItemTypeId id, MerchantPriceInfo price) in config.MerchantPrices)
            {
                if (price.BuyPrice == null && price.SellPrice == null)
                    result.Error("MerchantPrices", id.ToString(), $"The merchant neither sells nor buys '{id}'; give it a BuyPrice or a SellPrice, or remove the row.", columnHint: nameof(MerchantPriceInfo.BuyPrice));

                CheckPrice(result, id, nameof(MerchantPriceInfo.BuyPrice), price.BuyPrice);
                CheckPrice(result, id, nameof(MerchantPriceInfo.SellPrice), price.SellPrice);
                CheckPrice(result, id, nameof(MerchantPriceInfo.SecondHandPrice), price.SecondHandPrice);

                if (price.SellPrice != null && id == coin)
                    result.Error("MerchantPrices", id.ToString(), $"The merchant buys '{id}', the coin it pays in; remove its SellPrice.", columnHint: nameof(MerchantPriceInfo.SellPrice));

                if (price.BuyPrice is int buyPrice && price.SellPrice is int sellPrice && sellPrice >= buyPrice)
                    result.Error("MerchantPrices", id.ToString(), Invariant($"The merchant buys '{id}' back for {sellPrice}, not less than it sells it for ({buyPrice}), so buying and selling again would make coins."), columnHint: nameof(MerchantPriceInfo.SellPrice));

                if (price.SecondHandPrice != null && price.SellPrice == null)
                    result.Error("MerchantPrices", id.ToString(), $"The merchant sells '{id}' second-hand, but doesn't buy it; a SecondHandPrice needs a SellPrice.", columnHint: nameof(MerchantPriceInfo.SecondHandPrice));
                else if (price.SecondHandPrice != null && price.BuyPrice != null)
                    result.Error("MerchantPrices", id.ToString(), $"The merchant always sells '{id}' (it has a BuyPrice), so it keeps no second-hand stock of it; remove the SecondHandPrice.", columnHint: nameof(MerchantPriceInfo.SecondHandPrice));
                else if (price.SecondHandPrice is int secondHandPrice && price.SellPrice is int paid && secondHandPrice < paid)
                    result.Error("MerchantPrices", id.ToString(), Invariant($"The merchant sells '{id}' second-hand for {secondHandPrice}, less than it pays for it ({paid}), so selling and buying back would make coins."), columnHint: nameof(MerchantPriceInfo.SecondHandPrice));

                // A seed is an item type that has a crop.
                if (price.BuyPrice is int seedPrice && config.Crops.ContainsKey(id))
                    cheapestSeed = Math.Min(cheapestSeed, seedPrice);
            }

            // The merchant must buy every item but the coin, so that a player is never stuck with an item they can't sell.
            foreach (ItemInfo item in config.Items.Values)
            {
                if (item.Id == coin)
                    continue;
                if (!config.MerchantPrices.TryGetValue(item.Id, out MerchantPriceInfo price))
                    result.Error("MerchantPrices", item.Id.ToString(), $"The merchant has no price for '{item.Id}'; every item but the coin needs a row with a SellPrice.", columnHint: nameof(MerchantPriceInfo.SellPrice));
                else if (price.SellPrice == null)
                    result.Error("MerchantPrices", item.Id.ToString(), $"The merchant doesn't buy '{item.Id}'; every item but the coin needs a SellPrice.", columnHint: nameof(MerchantPriceInfo.SellPrice));
            }

            GlobalConfig global = config.Global;
            if (global.MerchantHandoutCoins < 1 || global.MerchantHandoutCoins > MaxHandoutCoins)
                result.Error("Global", nameof(GlobalConfig.MerchantHandoutCoins), Invariant($"MerchantHandoutCoins is {global.MerchantHandoutCoins}; it must be from 1 to {MaxHandoutCoins}."), columnHint: "Value");
            if (global.MerchantHandoutMaxCoins < 0 || global.MerchantHandoutMaxCoins >= global.MerchantHandoutCoins)
                result.Error("Global", nameof(GlobalConfig.MerchantHandoutMaxCoins),
                    Invariant($"MerchantHandoutMaxCoins is {global.MerchantHandoutMaxCoins}; it must be from 0 to less than MerchantHandoutCoins ({global.MerchantHandoutCoins}), so that the handout lifts a player out of being eligible."),
                    columnHint: "Value");
            if (global.MerchantHandoutCooldown < MinHandoutCooldown || global.MerchantHandoutCooldown > MaxHandoutCooldown)
                result.Error("Global", nameof(GlobalConfig.MerchantHandoutCooldown), $"MerchantHandoutCooldown is {global.MerchantHandoutCooldown}; it must be from {MinHandoutCooldown} to {MaxHandoutCooldown}.", columnHint: "Value");

            if (global.MerchantStockMax < 1 || global.MerchantStockMax > MaxStockMax)
                result.Error("Global", nameof(GlobalConfig.MerchantStockMax), Invariant($"MerchantStockMax is {global.MerchantStockMax}; it must be from 1 to {MaxStockMax}."), columnHint: "Value");

            if (cheapestSeed == int.MaxValue)
                result.Error("MerchantPrices", "", "The merchant sells no seeds, so nobody could start farming from the handout.");
            else if (global.MerchantHandoutCoins < cheapestSeed)
                result.Error("Global", nameof(GlobalConfig.MerchantHandoutCoins),
                    Invariant($"MerchantHandoutCoins is {global.MerchantHandoutCoins}, less than the cheapest seed ({cheapestSeed}), so the handout couldn't start anyone farming again."),
                    columnHint: "Value");

            if (cheapestSeed != int.MaxValue && global.MerchantHandoutMaxCoins >= cheapestSeed)
                result.Error("Global", nameof(GlobalConfig.MerchantHandoutMaxCoins),
                    Invariant($"MerchantHandoutMaxCoins is {global.MerchantHandoutMaxCoins}, not below the cheapest seed ({cheapestSeed}), so a player who can still buy a seed could claim the handout."),
                    columnHint: "Value");
        }

        /// <summary>Checks that a price, if the row gives one, is from 1 to <see cref="MaxPrice"/>.</summary>
        static void CheckPrice(GameConfigValidationResult result, ItemTypeId id, string member, int? price)
        {
            if (price is int given && (given < 1 || given > MaxPrice))
                result.Error("MerchantPrices", id.ToString(), Invariant($"The {member} of '{id}' is {given}; it must be from 1 to {MaxPrice}, or blank."), columnHint: member);
        }
    }
}
