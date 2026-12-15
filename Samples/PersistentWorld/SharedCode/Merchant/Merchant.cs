using Metaplay.Core;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>Why an order to the merchant or a handout claim was refused. Descriptive names help diagnose failures in logs.</summary>
    public static class MerchantResults
    {
        public static readonly MetaActionResult NotSoldHere       = new MetaActionResult("MerchantNotSoldHere");
        public static readonly MetaActionResult NotBoughtHere     = new MetaActionResult("MerchantNotBoughtHere");
        public static readonly MetaActionResult NotSoldSecondHand = new MetaActionResult("MerchantNotSoldSecondHand");
        public static readonly MetaActionResult OrderTooLarge     = new MetaActionResult("MerchantOrderTooLarge");
        public static readonly MetaActionResult OutOfStock        = new MetaActionResult("MerchantOutOfStock");
        public static readonly MetaActionResult NotNearMerchant   = new MetaActionResult("NotNearMerchant");
        public static readonly MetaActionResult HandoutTooSoon    = new MetaActionResult("HandoutTooSoon");
        public static readonly MetaActionResult HandoutHasCoins   = new MetaActionResult("HandoutHasCoins");
    }

    /// <summary>
    /// The rules of "the merchant": a non-player character at a fixed place in every world.
    /// <list type="bullet">
    /// <item>The merchant sells and buys what the <c>MerchantPrices</c> sheet gives prices for, at those prices
    /// (<see cref="MerchantPriceInfo"/>). It buys everything but the coin.</item>
    /// <item>It has an unlimited supply of what it always sells (a row with a buy price), so it never runs out of that.</item>
    /// <item>What it buys, and has a second-hand price for, goes into the world's "stock" (<see cref="WorldModel.MerchantStock"/>), up
    /// to <see cref="GlobalConfig.MerchantStockMax"/> of each item type. Other players can buy it from there, "second-hand", until it
    /// runs out.</item>
    /// <item>It gives a player who has almost no coins a small "handout" of coins, once per
    /// <see cref="GlobalConfig.MerchantHandoutCooldown"/>.</item>
    /// </list>
    /// <para>
    /// Each order, and each handout claim, is one world action on the player's belongings, which the world has in custody while the
    /// player is in it (<see cref="CustodyRules"/>).
    /// An order moves the items and the coins between the player's inventory in custody and the merchant, and changes the stock, in one
    /// step. There is an action for each kind of order:
    /// <list type="bullet">
    /// <item><see cref="WorldSellToMerchant"/> sells items to the merchant; <see cref="WhyNotSell"/> decides whether it may.</item>
    /// <item><see cref="WorldBuyFromMerchant"/> buys what the merchant always sells; <see cref="WhyNotBuy"/> decides whether it
    /// may.</item>
    /// <item><see cref="WorldBuySecondHandFromMerchant"/> buys from the merchant's stock; <see cref="WhyNotBuySecondHand"/> decides
    /// whether it may.</item>
    /// </list>
    /// <see cref="WorldClaimHandoutFromMerchant"/> adds the handout's coins to the inventory in custody, and records the claim in the
    /// belongings in custody; <see cref="WhyNotClaimHandout"/> decides whether it may.
    /// Either way, the player's character must be beside the merchant (<see cref="PositionRules.IsNearMerchant"/>).
    /// </para>
    /// <para>
    /// The prices and the handout come from the world's config, which is also the config that the belongings in custody are kept under, and
    /// the client shows them from that same config.
    /// Orders run one at a time on the world's timeline, so when two players order the last items of a stock, the order that reaches
    /// the world first gets them.
    /// </para>
    /// </summary>
    public static class MerchantRules
    {
        /// <summary>
        /// Checks whether the player can sell <paramref name="count"/> items of <paramref name="item"/> to the merchant now
        /// (<see cref="WorldSellToMerchant"/>).
        /// Returns the reason if not, or success.
        /// It gives the sale's total in coins at the world's prices (<paramref name="coins"/>) as soon as the total is known, so a refusal
        /// by a later check carries it too; an earlier refusal gives 0.
        /// <para>
        /// For example, the merchant must buy the item, and the player must have the items they sell.
        /// </para>
        /// <para>
        /// Whether the character is beside the merchant is checked last, so that the client can ignore that one result and still get
        /// every other check.
        /// The client leaves the position to the world, because the world judges it at its own time, which runs a little ahead of what
        /// the client draws.
        /// </para>
        /// </summary>
        public static MetaActionResult WhyNotSell(WorldModel world, EntityId playerId, ItemTypeId item, int count, out int coins)
        {
            coins = 0;
            WorldCharacter character = world.Characters.GetValueOrDefault(playerId);
            if (character == null)
                return ActionResults.PlayerNotInWorld;

            // The merchant buys the item only if its row has a sell price. A null item has no row.
            if (!world.SharedConfig.MerchantPrices.TryGetValue(item, out MerchantPriceInfo prices) || prices.SellPrice is not int sellPrice)
                return MerchantResults.NotBoughtHere;
            if (count < 1)
                return ActionResults.InvalidItemCount;
            long total = (long)sellPrice * count;
            if (total > Inventory.MaxCount)
                return MerchantResults.OrderTooLarge;
            coins = (int)total;

            // The custody is null only on another player's client, which can't see the player's belongings.
            // That client runs only sales that the server has allowed, so it skips these checks.
            BelongingsInCustody custody = world.Custody.ByPlayer.GetValueOrDefault(playerId);
            if (custody != null)
            {
                if (!custody.Belongings.Inventory.Has(item, count))
                    return ActionResults.NotEnoughItems;
                if (!custody.Belongings.Inventory.CanAdd(world.SharedConfig.CoinType.Id, coins))
                    return ActionResults.InventoryFull;
            }

            if (!PositionRules.IsNearMerchant(world, character, world.CurrentTime))
                return MerchantResults.NotNearMerchant;
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Checks whether the player can buy <paramref name="count"/> items of <paramref name="item"/>, which the merchant always sells,
        /// now (<see cref="WorldBuyFromMerchant"/>).
        /// Returns the reason if not, or success, and gives the purchase's total in coins (<paramref name="coins"/>) as
        /// <see cref="WhyNotSell"/> does.
        /// <para>
        /// For example, the merchant must sell the item, and the player must have the coins.
        /// As in <see cref="WhyNotSell"/>, whether the character is beside the merchant is checked last.
        /// </para>
        /// </summary>
        public static MetaActionResult WhyNotBuy(WorldModel world, EntityId playerId, ItemTypeId item, int count, out int coins)
        {
            coins = 0;
            WorldCharacter character = world.Characters.GetValueOrDefault(playerId);
            if (character == null)
                return ActionResults.PlayerNotInWorld;

            // The merchant sells the item only if its row has a buy price. A null item has no row.
            if (!world.SharedConfig.MerchantPrices.TryGetValue(item, out MerchantPriceInfo prices) || prices.BuyPrice is not int buyPrice)
                return MerchantResults.NotSoldHere;
            if (count < 1)
                return ActionResults.InvalidItemCount;
            long total = (long)buyPrice * count;
            if (total > Inventory.MaxCount)
                return MerchantResults.OrderTooLarge;
            coins = (int)total;

            MetaActionResult buyer = CheckBuyer(world, playerId, item, count, coins);
            if (!buyer.IsSuccess)
                return buyer;

            if (!PositionRules.IsNearMerchant(world, character, world.CurrentTime))
                return MerchantResults.NotNearMerchant;
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Checks whether the player can buy <paramref name="count"/> items of <paramref name="item"/> second-hand, from the merchant's
        /// stock, now (<see cref="WorldBuySecondHandFromMerchant"/>).
        /// Returns the reason if not, or success, and gives the purchase's total in coins (<paramref name="coins"/>) as
        /// <see cref="WhyNotSell"/> does.
        /// <para>
        /// For example, the merchant must sell the item second-hand, the stock must have that many, and the player must have the coins.
        /// As in <see cref="WhyNotSell"/>, whether the character is beside the merchant is checked last.
        /// </para>
        /// </summary>
        public static MetaActionResult WhyNotBuySecondHand(WorldModel world, EntityId playerId, ItemTypeId item, int count, out int coins)
        {
            coins = 0;
            WorldCharacter character = world.Characters.GetValueOrDefault(playerId);
            if (character == null)
                return ActionResults.PlayerNotInWorld;

            // The merchant sells the item second-hand only if its row has a second-hand price. A null item has no row.
            if (!world.SharedConfig.MerchantPrices.TryGetValue(item, out MerchantPriceInfo prices) || prices.SecondHandPrice is not int secondHandPrice)
                return MerchantResults.NotSoldSecondHand;
            if (count < 1)
                return ActionResults.InvalidItemCount;
            long total = (long)secondHandPrice * count;
            if (total > Inventory.MaxCount)
                return MerchantResults.OrderTooLarge;
            coins = (int)total;

            if (world.MerchantStock.Counts.GetValueOrDefault(item) < count)
                return MerchantResults.OutOfStock;

            MetaActionResult buyer = CheckBuyer(world, playerId, item, count, coins);
            if (!buyer.IsSuccess)
                return buyer;

            if (!PositionRules.IsNearMerchant(world, character, world.CurrentTime))
                return MerchantResults.NotNearMerchant;
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Checks that the buyer in a purchase from the merchant has the <paramref name="coins"/> to pay, and that its inventory has room
        /// for the <paramref name="count"/> items of <paramref name="item"/> bought.
        /// Returns the reason if not, or success.
        /// </summary>
        static MetaActionResult CheckBuyer(WorldModel world, EntityId playerId, ItemTypeId item, int count, int coins)
        {
            // The custody is null only on another player's client, which can't see the player's belongings.
            // That client runs only purchases that the server has allowed, so it skips these checks.
            BelongingsInCustody custody = world.Custody.ByPlayer.GetValueOrDefault(playerId);
            if (custody == null)
                return MetaActionResult.Success;
            if (!custody.Belongings.Inventory.Has(world.SharedConfig.CoinType.Id, coins))
                return ActionResults.NotEnoughCoins;
            if (!custody.Belongings.Inventory.CanAdd(item, count))
                return ActionResults.InventoryFull;
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Checks whether the player can claim the merchant's handout now (<see cref="WorldClaimHandoutFromMerchant"/>).
        /// Returns the reason if not, or success.
        /// <para>
        /// The handout is for players who have run out of coins.
        /// For example, the player may have at most <see cref="GlobalConfig.MerchantHandoutMaxCoins"/> coins (only coins count, not what
        /// else they have), and may claim it only once per <see cref="GlobalConfig.MerchantHandoutCooldown"/> of world time.
        /// </para>
        /// <para>
        /// As in <see cref="WhyNotSell"/>, whether the character is beside the merchant is checked last.
        /// </para>
        /// </summary>
        public static MetaActionResult WhyNotClaimHandout(WorldModel world, EntityId playerId)
        {
            WorldCharacter character = world.Characters.GetValueOrDefault(playerId);
            if (character == null)
                return ActionResults.PlayerNotInWorld;
            MetaTime            now   = world.CurrentTime;
            // The custody is null only on another player's client, which can't see the player's belongings.
            // That client runs only claims that the server has allowed, so it skips these checks.
            BelongingsInCustody custody = world.Custody.ByPlayer.GetValueOrDefault(playerId);
            if (custody != null)
            {
                SharedGameConfig config = world.SharedConfig;
                if (now < custody.Belongings.HandoutAvailableAt(config))
                    return MerchantResults.HandoutTooSoon;
                if (custody.Belongings.Inventory.Items.GetValueOrDefault(config.CoinType.Id) > config.Global.MerchantHandoutMaxCoins)
                    return MerchantResults.HandoutHasCoins;
                if (!custody.Belongings.Inventory.CanAdd(config.CoinType.Id, config.Global.MerchantHandoutCoins))
                    return ActionResults.InventoryFull;
            }
            if (!PositionRules.IsNearMerchant(world, character, now))
                return MerchantResults.NotNearMerchant;
            return MetaActionResult.Success;
        }
    }
}
