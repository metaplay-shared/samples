using Metaplay.Core;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// A player buys a vacant allotment of the world for <see cref="GlobalConfig.AllotmentPrice"/>.
    /// They pay with coins from their belongings, which the world has in custody while they are in it
    /// (<see cref="CustodyRules"/>).
    /// <para>
    /// The whole purchase is decided (<see cref="AllotmentRules.WhyNotBuy"/>) and done in this one action, on the world's timeline:
    /// <list type="bullet">
    /// <item>the coins leave the player's inventory in custody;</item>
    /// <item>the allotment is added to the player's belongings in custody;</item>
    /// <item>the world records the player as the allotment's owner.</item>
    /// </list>
    /// So when two players buy the same allotment, the first purchase to reach the world gets it, and the other is refused.
    /// </para>
    /// <para>
    /// Stacks that expired on the allotment while it was vacant are removed before it gets an owner
    /// (<see cref="AllotmentRules.RemoveExpiredStacksBeforePurchase"/>).
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldBuyAllotment)]
    public class WorldBuyAllotment : WorldClientAction, IBelongingsInCustodyAction
    {
        /// <summary>The allotment to buy. It is the only thing the client sends.</summary>
        public AllotmentId Allotment { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        WorldBuyAllotment() { }

        public WorldBuyAllotment(AllotmentId allotment)
        {
            Allotment = allotment;
        }

        /// <summary>Runs the purchase, and tells the model's client listener how it went: bought, or refused and why.</summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = Buy(model, character, commit);
            if (commit)
            {
                if (result.IsSuccess)
                    model.ClientListener.OnAllotmentBought(PlayerId, Allotment);
                else
                    model.ClientListener.OnBuyRefused(PlayerId, Allotment, result);
            }
            return result;
        }

        MetaActionResult Buy(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult check = AllotmentRules.WhyNotBuy(model, PlayerId, Allotment, model.CurrentTime);
            if (!check.IsSuccess)
                return check;

            if (commit)
            {
                MetaTime            now   = model.CurrentTime;
                // On another player's client, the custody is null, and only the visible part changes: the allotment's owner, and the
                // expired stacks on it.
                BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
                if (custody != null)
                {
                    custody.Belongings.Inventory.Remove(model.SharedConfig.CoinType.Id, model.SharedConfig.Global.AllotmentPrice);
                    custody.Belongings.Allotments.Add(new OwnedAllotment(model.EntityId, Allotment));
                }
                AllotmentRules.RemoveExpiredStacksBeforePurchase(model, Allotment, now);
                model.AllotmentOwners[Allotment] = new AllotmentOwnership(PlayerId, character.DisplayName, now);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// A player sells an allotment they own back to the world for <see cref="GlobalConfig.AllotmentSalePrice"/>.
    /// The player must be in the world, anywhere in it, and the world must have their belongings in custody.
    /// <para>
    /// In this one action:
    /// <list type="bullet">
    /// <item>the allotment becomes vacant, and is removed from the player's belongings in custody;</item>
    /// <item>the coins join the player's inventory in custody, up to <see cref="Inventory.MaxCount"/>; any that don't fit are lost;</item>
    /// <item>what lies on the allotment stays, and counts as open ground from now on, and the crops on it are lost
    /// (<see cref="AllotmentRules.OnSoldGround"/>).</item>
    /// </list>
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldSellAllotment)]
    public class WorldSellAllotment : WorldClientAction, IBelongingsInCustodyAction
    {
        /// <summary>The allotment to sell. It is the only thing the client sends.</summary>
        public AllotmentId Allotment { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        WorldSellAllotment() { }

        public WorldSellAllotment(AllotmentId allotment)
        {
            Allotment = allotment;
        }

        /// <summary>Runs the sale, and tells the model's client listener how it went: sold, or refused and why.</summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = Sell(model, commit);
            if (commit)
            {
                if (result.IsSuccess)
                    model.ClientListener.OnAllotmentSold(PlayerId, Allotment, model.SharedConfig.Global.AllotmentSalePrice);
                else
                    model.ClientListener.OnSaleRefused(PlayerId, Allotment, result);
            }
            return result;
        }

        MetaActionResult Sell(WorldModel model, bool commit)
        {
            if (Allotment == null || model.TryGetAllotmentOwner(Allotment) != PlayerId)
                return ActionResults.NotYourAllotment;

            if (commit)
            {
                model.AllotmentOwners.Remove(Allotment);
                AllotmentRules.OnSoldGround(model, Allotment, model.CurrentTime);
                // On another player's client, the custody is null, and only the visible part changes: the allotment loses its owner and
                // its crops, and the stacks on it start expiring as on open ground.
                BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
                if (custody != null)
                {
                    custody.Belongings.Allotments.Remove(new OwnedAllotment(model.EntityId, Allotment));
                    custody.Belongings.Inventory.AddUpToMax(model.SharedConfig.CoinType.Id, model.SharedConfig.Global.AllotmentSalePrice);
                }
            }
            return MetaActionResult.Success;
        }
    }
}
