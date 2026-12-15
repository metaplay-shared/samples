using Metaplay.Core;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// A client action on a trade by one of its traders (<see cref="TradeRules"/>).
    /// This is just a small helper for calling <see cref="IWorldModelClientListener.OnTradeActionRefused"/> on the client.
    /// </summary>
    public abstract class WorldTradeAction : WorldClientAction
    {
        /// <summary>Runs the action, and tells the model's client listener if it is refused.</summary>
        protected sealed override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = ExecuteTradeAction(model, character, commit);
            if (commit && !result.IsSuccess)
                model.ClientListener.OnTradeActionRefused(PlayerId, this, result);
            return result;
        }

        protected abstract MetaActionResult ExecuteTradeAction(WorldModel model, WorldCharacter character, bool commit);
    }

    /// <summary>
    /// The sender proposes a trade to <see cref="PartnerId"/>.
    /// Both must be in the world and not away, within trading reach of each other, and in no trade already
    /// (<see cref="TradeRules.CheckProposal"/>).
    /// The partner then accepts or declines (<see cref="WorldRespondToTrade"/>), and the proposer can cancel the proposal meanwhile
    /// (<see cref="WorldCancelTrade"/>).
    /// </summary>
    [ModelAction(ActionCodes.WorldProposeTrade)]
    public class WorldProposeTrade : WorldTradeAction
    {
        public EntityId PartnerId { get; private set; }

        WorldProposeTrade() { }

        public WorldProposeTrade(EntityId partnerId)
        {
            PartnerId = partnerId;
        }

        protected override MetaActionResult ExecuteTradeAction(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaTime         now   = model.CurrentTime;
            MetaActionResult check = TradeRules.CheckProposal(model, PlayerId, PartnerId, now);
            if (!check.IsSuccess)
                return check;

            if (commit)
            {
                TradeSide proposer = new TradeSide(PlayerId, character.DisplayName);
                TradeSide partner  = new TradeSide(PartnerId, model.Characters[PartnerId].DisplayName);
                Trade     trade    = new Trade(model.Trades.NextId++, proposer, partner, now);
                model.Trades.ById.Add(trade.Id, trade);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// The player whom a trade was proposed to accepts or declines it.
    /// Accepting starts the negotiation at revision 1, with no goods on either side yet; declining ends the trade.
    /// </summary>
    [ModelAction(ActionCodes.WorldRespondToTrade)]
    public class WorldRespondToTrade : WorldTradeAction
    {
        public int  TradeId { get; private set; }
        public bool Accept  { get; private set; }

        WorldRespondToTrade() { }

        public WorldRespondToTrade(int tradeId, bool accept)
        {
            TradeId = tradeId;
            Accept  = accept;
        }

        protected override MetaActionResult ExecuteTradeAction(WorldModel model, WorldCharacter character, bool commit)
        {
            Trade trade = model.Trades.ById.GetValueOrDefault(TradeId);
            if (trade == null)
                return TradeResults.NoSuchTrade;
            if (trade.Partner.PlayerId != PlayerId || trade.Phase != TradePhase.Proposed)
                return TradeResults.NotProposedToYou;

            if (commit)
            {
                if (Accept)
                {
                    trade.Phase     = TradePhase.Negotiating;
                    trade.Revision  = 1;
                    trade.ChangedAt = model.CurrentTime;
                }
                else
                    TradeRules.End(model, trade, TradeEndReason.Declined, PlayerId);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Sets all of the sender's goods in a trade under negotiation: the items that they put in from their inventory in
    /// custody (<see cref="CustodyRules"/>).
    /// The new goods replace what the sender had put in before.
    /// <para>
    /// The action checks that the goods are well-formed (<see cref="ItemBundle.IsValidAsTradeGoods"/>), and, where this copy can see
    /// the sender's belongings in custody, that the inventory has them.
    /// The inventory may change after that, so the trade resolution checks again.
    /// Goods that are the same as the current ones are refused, so that they don't make a new revision.
    /// </para>
    /// <para>
    /// A change makes a new revision, so neither side's confirmation counts any more, and the client keeps Confirm disabled for a moment
    /// after it (<see cref="GlobalConfig.TradeConfirmDelay"/>).
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldSetTradeGoods)]
    public class WorldSetTradeGoods : WorldTradeAction
    {
        public int        TradeId { get; private set; }
        public ItemBundle Goods   { get; private set; }

        WorldSetTradeGoods() { }

        public WorldSetTradeGoods(int tradeId, ItemBundle goods)
        {
            TradeId = tradeId;
            Goods   = goods;
        }

        protected override MetaActionResult ExecuteTradeAction(WorldModel model, WorldCharacter character, bool commit)
        {
            Trade trade = model.Trades.ById.GetValueOrDefault(TradeId);
            if (trade == null)
                return TradeResults.NoSuchTrade;
            TradeSide side = trade.TryGetSideOf(PlayerId);
            if (side == null)
                return TradeResults.NotYourTrade;
            if (trade.Phase != TradePhase.Negotiating)
                return TradeResults.NotNegotiating;
            if (Goods == null || !Goods.IsValidAsTradeGoods(model.SharedConfig))
                return TradeResults.InvalidGoods;
            if (Goods.HasSameItems(side.Goods))
                return TradeResults.GoodsUnchanged;
            // The custody is null only on another player's client, which can't see the trader's belongings.
            // That client runs this action only once the server has allowed it, so it skips this check.
            BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
            if (custody != null && !custody.Belongings.Inventory.HasAll(Goods))
                return ActionResults.NotEnoughItems;

            if (commit)
            {
                side.Goods      = Goods;
                trade.Revision += 1;
                trade.ChangedAt = model.CurrentTime;
                trade.ChangedBy = PlayerId;
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// The sender confirms a trade under negotiation, as it was at <see cref="Revision"/>: the revision that the sender's client showed.
    /// The action is refused if the trade has changed since (<see cref="TradeResults.TradeChanged"/>), so a confirmation is always for
    /// exactly the goods that the player saw.
    /// It is also refused if both sides' goods are empty.
    /// <para>
    /// If the other side has already confirmed the same revision, this confirmation resolves the trade, in this action.
    /// Either the goods change hands (<see cref="TradeRules.Complete"/>), or nothing does and the trade fails.
    /// Only the server can decide whether the trade succeeds or fails, because only the server sees both players' inventories.
    /// <see cref="AugmentOnServer"/> makes this decision and fills in <see cref="Completes"/> and some other members,
    /// which are then read on the clients.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldConfirmTrade)]
    public class WorldConfirmTrade : WorldTradeAction, IBelongingsInCustodyAction
    {
        public int      TradeId   { get; private set; }
        public int      Revision  { get; private set; }

        /// <summary>Whether the trade completes, if this confirmation resolves it. The server fills this in.</summary>
        public bool     Completes { get; private set; }

        /// <summary>
        /// The trader that the trade failed for, if this confirmation resolves the trade and the trade fails. The server fills this in.
        /// </summary>
        public EntityId FailedBy  { get; private set; }

        /// <summary>
        /// The other trader, whose belongings in custody a resolution changes too. The server fills this in.
        /// This exists only for <see cref="IBelongingsInCustodyAction"/>.
        /// </summary>
        public EntityId OtherId   { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody()
        {
            yield return PlayerId;
            if (OtherId != EntityId.None)
                yield return OtherId;
        }

        WorldConfirmTrade() { }

        public WorldConfirmTrade(int tradeId, int revision)
        {
            TradeId  = tradeId;
            Revision = revision;
        }

        /// <summary>
        /// If this confirmation resolves the trade, decides whether the trade completes, from the inventories in custody as they are now.
        /// This runs on the server just before the action executes, against the same model state.
        /// </summary>
        protected override void AugmentOnServer(WorldModel model, WorldCharacter character)
        {
            Completes = false;
            FailedBy  = EntityId.None;
            OtherId   = EntityId.None;
            if (ExecuteTradeAction(model, character, commit: false).IsSuccess)
            {
                Trade trade = model.Trades.ById.GetValueOrDefault(TradeId);
                if (trade.HasConfirmed(trade.TryGetOtherSideOf(PlayerId)))
                {
                    OtherId   = trade.TryGetOtherSideOf(PlayerId).PlayerId;
                    Completes = TradeRules.DecideResolution(model, trade, out EntityId failedBy);
                    FailedBy  = failedBy;
                }
            }
        }

        protected override MetaActionResult ExecuteTradeAction(WorldModel model, WorldCharacter character, bool commit)
        {
            Trade trade = model.Trades.ById.GetValueOrDefault(TradeId);
            if (trade == null)
                return TradeResults.NoSuchTrade;
            TradeSide side = trade.TryGetSideOf(PlayerId);
            if (side == null)
                return TradeResults.NotYourTrade;
            if (trade.Phase != TradePhase.Negotiating)
                return TradeResults.NotNegotiating;
            if (Revision != trade.Revision)
                return TradeResults.TradeChanged;
            if (trade.HasConfirmed(side))
                return TradeResults.AlreadyConfirmed;
            if (trade.Proposer.Goods.Items.Count == 0 && trade.Partner.Goods.Items.Count == 0)
                return TradeResults.NothingToTrade;

            if (commit)
            {
                side.ConfirmedRevision = Revision;
                if (trade.HasConfirmed(trade.TryGetOtherSideOf(PlayerId)))
                {
                    if (Completes)
                        TradeRules.Complete(model, trade);
                    else
                        TradeRules.End(model, trade, TradeEndReason.Failed, FailedBy);
                }
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// The sender cancels their trade, whether it is still a proposal or under negotiation.
    /// When the partner cancels a proposal, that counts as declining it.
    /// A cancel sent after the trade resolved finds no trade, and is refused.
    /// </summary>
    [ModelAction(ActionCodes.WorldCancelTrade)]
    public class WorldCancelTrade : WorldTradeAction
    {
        public int TradeId { get; private set; }

        WorldCancelTrade() { }

        public WorldCancelTrade(int tradeId)
        {
            TradeId = tradeId;
        }

        protected override MetaActionResult ExecuteTradeAction(WorldModel model, WorldCharacter character, bool commit)
        {
            Trade trade = model.Trades.ById.GetValueOrDefault(TradeId);
            if (trade == null)
                return TradeResults.NoSuchTrade;
            if (!trade.Involves(PlayerId))
                return TradeResults.NotYourTrade;

            if (commit)
            {
                TradeEndReason reason = trade.Phase == TradePhase.Proposed && trade.Partner.PlayerId == PlayerId ? TradeEndReason.Declined : TradeEndReason.Cancelled;
                TradeRules.End(model, trade, reason, PlayerId);
            }
            return MetaActionResult.Success;
        }
    }
}
