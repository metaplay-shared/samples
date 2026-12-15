using Metaplay.Core;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// The sender sells <see cref="Count"/> items of <see cref="Item"/> from its inventory in custody to the merchant, for coins
    /// (<see cref="MerchantRules.WhyNotSell"/>).
    /// If the merchant has a second-hand price for the item, the items also go into the merchant's stock, for other players to buy
    /// second-hand.
    /// </summary>
    [ModelAction(ActionCodes.WorldSellToMerchant)]
    public class WorldSellToMerchant : WorldClientAction, IBelongingsInCustodyAction
    {
        /// <summary>The item type sold.</summary>
        public ItemTypeId Item  { get; private set; }
        public int        Count { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        WorldSellToMerchant() { }

        public WorldSellToMerchant(ItemTypeId item, int count)
        {
            Item  = item;
            Count = count;
        }

        /// <summary>Runs the sale, and tells the model's client listener the result, whether the sale ran or was refused.</summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = Sell(model, commit, out int coins);
            if (commit)
                model.ClientListener.OnSellToMerchant(PlayerId, Item, Count, coins, result);
            return result;
        }

        MetaActionResult Sell(WorldModel model, bool commit, out int coins)
        {
            MetaActionResult check = MerchantRules.WhyNotSell(model, PlayerId, Item, Count, out coins);
            if (!check.IsSuccess)
                return check;

            if (commit)
            {
                SharedGameConfig config = model.SharedConfig;

                // On another player's client, the custody is null, and only the visible part changes: the merchant's stock.
                BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
                if (custody != null)
                {
                    custody.Belongings.Inventory.Remove(Item, Count);
                    custody.Belongings.Inventory.Add(config.CoinType.Id, coins);
                }

                // The stock holds at most MerchantStockMax of the item type. What doesn't fit isn't stocked, but the merchant still pays
                // for it.
                if (config.MerchantPrices[Item].SecondHandPrice != null)
                    model.MerchantStock.AddUpTo(Item, Count, config.Global.MerchantStockMax);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// The sender buys <see cref="Count"/> items of <see cref="Item"/>, which the merchant always sells, for coins from its inventory in
    /// custody (<see cref="MerchantRules.WhyNotBuy"/>).
    /// </summary>
    [ModelAction(ActionCodes.WorldBuyFromMerchant)]
    public class WorldBuyFromMerchant : WorldClientAction, IBelongingsInCustodyAction
    {
        /// <summary>The item type bought.</summary>
        public ItemTypeId Item  { get; private set; }
        public int        Count { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        WorldBuyFromMerchant() { }

        public WorldBuyFromMerchant(ItemTypeId item, int count)
        {
            Item  = item;
            Count = count;
        }

        /// <summary>Runs the purchase, and tells the model's client listener the result, whether the purchase ran or was refused.</summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = Buy(model, commit, out int coins);
            if (commit)
                model.ClientListener.OnBuyFromMerchant(PlayerId, Item, Count, coins, result);
            return result;
        }

        MetaActionResult Buy(WorldModel model, bool commit, out int coins)
        {
            MetaActionResult check = MerchantRules.WhyNotBuy(model, PlayerId, Item, Count, out coins);
            if (!check.IsSuccess)
                return check;

            if (commit)
            {
                // On another player's client, the custody is null, and the purchase changes nothing there.
                BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
                if (custody != null)
                {
                    custody.Belongings.Inventory.Remove(model.SharedConfig.CoinType.Id, coins);
                    custody.Belongings.Inventory.Add(Item, Count);
                }
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// The sender buys <see cref="Count"/> items of <see cref="Item"/> second-hand, from the merchant's stock, for coins from its
    /// inventory in custody (<see cref="MerchantRules.WhyNotBuySecondHand"/>).
    /// The items are what other players have sold to the merchant, and they leave the stock.
    /// </summary>
    [ModelAction(ActionCodes.WorldBuySecondHandFromMerchant)]
    public class WorldBuySecondHandFromMerchant : WorldClientAction, IBelongingsInCustodyAction
    {
        /// <summary>The item type bought.</summary>
        public ItemTypeId Item  { get; private set; }
        public int        Count { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        WorldBuySecondHandFromMerchant() { }

        public WorldBuySecondHandFromMerchant(ItemTypeId item, int count)
        {
            Item  = item;
            Count = count;
        }

        /// <summary>Runs the purchase, and tells the model's client listener the result, whether the purchase ran or was refused.</summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = BuySecondHand(model, commit, out int coins);
            if (commit)
                model.ClientListener.OnBuySecondHandFromMerchant(PlayerId, Item, Count, coins, result);
            return result;
        }

        MetaActionResult BuySecondHand(WorldModel model, bool commit, out int coins)
        {
            MetaActionResult check = MerchantRules.WhyNotBuySecondHand(model, PlayerId, Item, Count, out coins);
            if (!check.IsSuccess)
                return check;

            if (commit)
            {
                // On another player's client, the custody is null, and only the visible part changes: the merchant's stock.
                BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
                if (custody != null)
                {
                    custody.Belongings.Inventory.Remove(model.SharedConfig.CoinType.Id, coins);
                    custody.Belongings.Inventory.Add(Item, Count);
                }
                model.MerchantStock.TryRemove(Item, Count);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// The sender claims the merchant's handout, from beside the merchant (<see cref="MerchantRules.WhyNotClaimHandout"/>).
    /// In this one action, the handout's coins go into the sender's inventory in custody, and the time of the claim is recorded in the
    /// belongings in custody, because the wait before the next handout counts from it (<see cref="Belongings.HandoutClaimedAt"/>).
    /// The server fills in the sender.
    /// </summary>
    [ModelAction(ActionCodes.WorldClaimHandoutFromMerchant)]
    public class WorldClaimHandoutFromMerchant : WorldClientAction, IBelongingsInCustodyAction
    {
        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        public WorldClaimHandoutFromMerchant() { }

        /// <summary>Runs the claim, and tells the model's client listener the result, whether the claim ran or was refused.</summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = Claim(model, commit);
            if (commit)
                model.ClientListener.OnHandoutClaim(PlayerId, result.IsSuccess ? model.SharedConfig.Global.MerchantHandoutCoins : 0, result);
            return result;
        }

        MetaActionResult Claim(WorldModel model, bool commit)
        {
            MetaActionResult check = MerchantRules.WhyNotClaimHandout(model, PlayerId);
            if (!check.IsSuccess)
                return check;

            if (commit)
            {
                // On another player's client, the custody is null, and the claim changes nothing there.
                BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
                if (custody != null)
                {
                    custody.Belongings.HandoutClaimedAt = model.CurrentTime;
                    custody.Belongings.Inventory.Add(model.SharedConfig.CoinType.Id, model.SharedConfig.Global.MerchantHandoutCoins);
                }
            }
            return MetaActionResult.Success;
        }
    }
}
