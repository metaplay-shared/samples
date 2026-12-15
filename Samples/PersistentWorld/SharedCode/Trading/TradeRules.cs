using Metaplay.Core;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>Why a trade action was refused. Descriptive names help diagnose failures in logs and the LiveOps Dashboard.</summary>
    public static class TradeResults
    {
        public static readonly MetaActionResult NotInWorld           = new MetaActionResult("TradeNotInWorld");
        public static readonly MetaActionResult CannotTradeWithSelf  = new MetaActionResult(nameof(CannotTradeWithSelf));
        public static readonly MetaActionResult PartnerNotHere       = new MetaActionResult("TradePartnerNotHere");
        public static readonly MetaActionResult PartnerAway          = new MetaActionResult("TradePartnerAway");
        public static readonly MetaActionResult YouAreAway           = new MetaActionResult("TradeYouAreAway");
        public static readonly MetaActionResult OutOfReach           = new MetaActionResult("TradeOutOfReach");
        public static readonly MetaActionResult AlreadyTrading       = new MetaActionResult("AlreadyTrading");
        public static readonly MetaActionResult PartnerBusy          = new MetaActionResult("TradePartnerBusy");
        public static readonly MetaActionResult NoSuchTrade          = new MetaActionResult("NoSuchTrade");
        public static readonly MetaActionResult NotYourTrade         = new MetaActionResult("NotYourTrade");
        public static readonly MetaActionResult NotProposedToYou     = new MetaActionResult("TradeNotProposedToYou");
        public static readonly MetaActionResult NotNegotiating       = new MetaActionResult("TradeNotNegotiating");
        public static readonly MetaActionResult InvalidGoods         = new MetaActionResult("TradeInvalidGoods");
        public static readonly MetaActionResult GoodsUnchanged       = new MetaActionResult("TradeGoodsUnchanged");
        public static readonly MetaActionResult TradeChanged         = new MetaActionResult(nameof(TradeChanged));
        public static readonly MetaActionResult ProposalTooSoon      = new MetaActionResult("TradeProposalTooSoon");
        public static readonly MetaActionResult AlreadyConfirmed     = new MetaActionResult("TradeAlreadyConfirmed");
        public static readonly MetaActionResult NothingToTrade       = new MetaActionResult("NothingToTrade");
    }

    /// <summary>
    /// The rules of trading between two players in a world.
    /// See also the actions in <c>TradeActions.cs</c> for the actions that use these rules.
    /// A trade is in the world's shared model (<see cref="WorldModel.Trades"/>), and goes through these phases (<see cref="TradePhase"/>):
    /// <list type="number">
    /// <item><b>Proposed</b>: a player proposes a trade to a player within trading reach (<see cref="WorldProposeTrade"/>), who accepts
    /// or declines (<see cref="WorldRespondToTrade"/>).
    /// A player is in at most one trade at a time, proposals included.</item>
    /// <item><b>Negotiating</b>: each side sets its "goods" (<see cref="WorldSetTradeGoods"/>), with items from its inventory (as stored in the world's custody).
    /// Only the server and the trader's own client can see the inventory.
    /// <list type="bullet">
    /// <item>Each side can "confirm", indicating they accept the current trade.
    /// A confirmation concerns a specific "revision" of the trade (<see cref="Trade.Revision"/>);
    /// the trade's revision is updated whenever either side's goods change.</item>
    /// <item>Additional client-only guard: after the revision changes, the client keeps the Confirm button disabled
    /// for safety duration of <see cref="GlobalConfig.TradeConfirmDelay"/>
    /// to avoid accidentally accepting goods that just changed.
    /// </item>
    /// </list>
    /// </item>
    /// <item><b>The resolution</b>: when both sides have confirmed the current revision, the trade is resolved
    /// (in the same action that the latest confirmation arrived in).
    /// <list type="bullet">
    /// <item>The completion of the trade is instantaneous within the world; it modifies only world state,
    /// including both players' inventories. See <see cref="Complete"/>.</item>
    /// <item>It's possible for trade to fail in case a player no longer has all of their goods
    /// or has no room in the inventory to take the other side's goods. This is technically possible,
    /// but should be rare, because the client UI does not permit doing most other operations
    /// while the trading UI is open.</item>
    /// <item>In either case, completion or failure, the trade is all-or-nothing:
    /// either all of the goods are exchanged between the players,
    /// or none of them are.</item>
    /// </list>
    /// </item>
    /// </list>
    /// <para>
    /// A trade ends as soon as a trader leaves the world (<see cref="WorldPlayerLeft"/>) or goes away (<see cref="WorldPlayerAway"/>).
    /// So both traders of a trade are always in the world, and not away.
    /// </para>
    /// <para>
    /// A trade also ends if the two characters are no longer within trading reach (<see cref="PositionRules.IsWithinTradingReach"/>).
    /// This is handled in <see cref="OnTick"/>; the character positions depend on world time, which is advanced on tick.
    /// </para>
    /// <para>
    /// Trades aren't saved (<see cref="WorldTrades.ById"/> is transient), because a world restored from the database has nobody in it.
    /// </para>
    /// <para>
    /// When a proposal is declined, or a trade is cancelled, the proposer can't propose to the same player again for
    /// <see cref="GlobalConfig.TradeProposalCooldown"/> (<see cref="WorldTrades.Cooldowns"/>).
    /// </para>
    /// </summary>
    public static class TradeRules
    {
        /// <summary>
        /// Checks whether <paramref name="proposerId"/> can propose a trade to <paramref name="partnerId"/> now.
        /// Returns the reason if not, or success.
        /// Both must be in the world and not away, within trading reach of each other, and in no trade already, and the proposer's
        /// cooldown for this partner, if any, must be over.
        /// </summary>
        public static MetaActionResult CheckProposal(WorldModel world, EntityId proposerId, EntityId partnerId, MetaTime at)
        {
            WorldCharacter proposer = world.Characters.GetValueOrDefault(proposerId);
            if (proposer == null)
                return TradeResults.NotInWorld;
            if (partnerId == proposerId)
                return TradeResults.CannotTradeWithSelf;
            WorldCharacter partner = world.Characters.GetValueOrDefault(partnerId);
            if (partner == null)
                return TradeResults.PartnerNotHere;
            if (proposer.IsAway)
                return TradeResults.YouAreAway;
            if (partner.IsAway)
                return TradeResults.PartnerAway;
            if (world.Trades.TryGetTradeOf(proposerId) != null)
                return TradeResults.AlreadyTrading;
            if (world.Trades.TryGetTradeOf(partnerId) != null)
                return TradeResults.PartnerBusy;
            if (!PositionRules.IsWithinTradingReach(world, proposer, partner, at))
                return TradeResults.OutOfReach;
            if (world.Trades.IsInCooldown(proposerId, partnerId, at))
                return TradeResults.ProposalTooSoon;
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Ends the trade that <paramref name="playerId"/> is in, if any, for a reason caused by that player.
        /// </summary>
        public static void EndTradeOf(WorldModel world, EntityId playerId, TradeEndReason reason)
        {
            Trade trade = world.Trades.TryGetTradeOf(playerId);
            if (trade != null)
                End(world, trade, reason, playerId);
        }

        /// <summary>
        /// Runs on the world's tick (<see cref="WorldModel.OnTick"/>).
        /// Removes the proposal cooldowns that are over, and ends each trade whose traders are no longer within trading reach of each
        /// other.
        /// </summary>
        public static void OnTick(WorldModel world)
        {
            if (world.Trades.ById.Count == 0 && world.Trades.Cooldowns.Count == 0)
                return;

            MetaTime now = world.CurrentTime;

            // Prune expired cooldowns.
            world.Trades.Cooldowns.RemoveAll(cooldown => now >= cooldown.Until);

            // End trades where the players have walked too far from each other.
            List<(Trade Trade, EntityId CausedBy)> endedTrades = null;
            foreach (Trade trade in world.Trades.ById.Values)
            {
                WorldCharacter proposer = world.Characters[trade.Proposer.PlayerId];
                WorldCharacter partner  = world.Characters[trade.Partner.PlayerId];
                if (PositionRules.IsWithinTradingReach(world, proposer, partner, now))
                    continue;

                // The trader to blame is the one who is walking, if only one of them is.
                bool     proposerWalking = world.GetPose(proposer, now).IsMoving;
                bool     partnerWalking  = world.GetPose(partner, now).IsMoving;
                EntityId causedBy        = proposerWalking == partnerWalking ? EntityId.None
                                         : proposerWalking                    ? trade.Proposer.PlayerId
                                         :                                      trade.Partner.PlayerId;
                (endedTrades ??= new()).Add((trade, causedBy));
            }
            if (endedTrades != null)
            {
                foreach ((Trade trade, EntityId causedBy) in endedTrades)
                    End(world, trade, TradeEndReason.WalkedAway, causedBy);
            }
        }

        /// <summary>
        /// Returns whether <paramref name="trade"/> completes successfully if it is resolved now.
        /// This depends on the traders' current inventory states, which may have changed during the trade (unlikely but possible).
        /// If the trade fails, <paramref name="failedBy"/> is set to (one of) the trader(s) who cannot fulfill the trade.
        /// <para>
        /// This is used only on the server (<see cref="WorldConfirmTrade.AugmentOnServer"/>),
        /// as only the server can see both players' inventories.
        /// </para>
        /// </summary>
        public static bool DecideResolution(WorldModel world, Trade trade, out EntityId failedBy)
        {
            foreach ((TradeSide side, TradeSide other) in new[] { (trade.Proposer, trade.Partner), (trade.Partner, trade.Proposer) })
            {
                // Note: during a trade, both players' custody state is guaranteed to be present in the world.
                // So we don't need to guard against custody being null.
                BelongingsInCustody custody = world.Custody.ByPlayer.GetValueOrDefault(side.PlayerId);
                if (!custody.Belongings.Inventory.HasAll(side.Goods) || !FitsAfterSwap(custody.Belongings.Inventory, side.Goods, other.Goods))
                {
                    failedBy = side.PlayerId;
                    return false;
                }
            }
            failedBy = EntityId.None;
            return true;
        }

        /// <summary>
        /// Returns whether <paramref name="inventory"/> has room for <paramref name="take"/> once <paramref name="give"/> has been removed from it.
        /// </summary>
        static bool FitsAfterSwap(Inventory inventory, ItemBundle give, ItemBundle take)
        {
            foreach ((ItemTypeId type, int count) in take.Items)
            {
                long after = (long)inventory.Items.GetValueOrDefault(type) - give.Items.GetValueOrDefault(type) + count;
                if (after > Inventory.MaxCount)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Resolves the trade by completing it: each side's goods leave its trader's inventory in custody and go into the other's, and
        /// the trade ends.
        /// Call this only if <see cref="DecideResolution"/> determined success (returned true).
        /// </summary>
        public static void Complete(WorldModel world, Trade trade)
        {
            foreach ((TradeSide side, TradeSide other) in new[] { (trade.Proposer, trade.Partner), (trade.Partner, trade.Proposer) })
            {
                BelongingsInCustody custody = world.Custody.ByPlayer.GetValueOrDefault(side.PlayerId);
                // The custody is null on the other trader's client and on every other player's: only the server's copy and this
                // trader's own client can see this trader's belongings in custody.
                if (custody != null)
                {
                    custody.Belongings.Inventory.RemoveAll(side.Goods);
                    foreach ((ItemTypeId type, int count) in other.Goods.Items)
                        custody.Belongings.Inventory.AddUpToMax(type, count);
                }
            }
            End(world, trade, TradeEndReason.Completed, EntityId.None);
        }

        /// <summary>
        /// Removes the trade from the world. On the client, this reports via the client listener why it ended.
        /// If the trade was declined or cancelled, this triggers a cooldown to avoid proposal spam.
        /// </summary>
        public static void End(WorldModel world, Trade trade, TradeEndReason reason, EntityId causedBy)
        {
            world.Trades.ById.Remove(trade.Id);
            MetaDuration cooldown = world.SharedConfig.Global.TradeProposalCooldown;
            if ((reason == TradeEndReason.Declined || reason == TradeEndReason.Cancelled) && cooldown > MetaDuration.Zero)
            {
                EntityId proposerId = trade.Proposer.PlayerId;
                EntityId partnerId  = trade.Partner.PlayerId;
                world.Trades.Cooldowns.RemoveAll(existing => existing.ProposerId == proposerId && existing.PartnerId == partnerId);
                world.Trades.Cooldowns.Add(new TradeCooldown(proposerId, partnerId, world.CurrentTime + cooldown));
            }
            world.ClientListener.OnTradeEnded(trade, reason, causedBy);
        }
    }
}
