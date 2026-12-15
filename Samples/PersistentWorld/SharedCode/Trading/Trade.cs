using Metaplay.Core;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// The phase that a <see cref="Trade"/> is in. A trade that has ended is no longer in the world, so it has no phase.
    /// </summary>
    [MetaSerializable]
    public enum TradePhase
    {
        /// <summary>One player has proposed the trade, and the other hasn't answered yet.</summary>
        Proposed    = 1,

        /// <summary>
        /// The other player has accepted, and both are in the trade: each side puts in items, and confirms.
        /// When either side changes its goods, the trade's "revision" changes.
        /// When both sides have confirmed the latest revision, the trade is resolved (<see cref="TradeRules"/>).
        /// </summary>
        Negotiating = 2,
    }

    /// <summary>Why a trade ended. Clients hear it through <see cref="IWorldModelClientListener.OnTradeEnded"/>.</summary>
    [MetaSerializable]
    public enum TradeEndReason
    {
        /// <summary>Both confirmed the same revision, and the goods changed hands.</summary>
        Completed    = 1,

        /// <summary>The player who was proposed to declined.</summary>
        Declined     = 2,

        /// <summary>A trader cancelled it before it resolved.</summary>
        Cancelled    = 3,

        /// <summary>The traders were no longer within reach of each other before it resolved.</summary>
        WalkedAway   = 4,

        /// <summary>A trader left the world before it resolved.</summary>
        Left         = 5,

        /// <summary>A trader went away before it resolved: their connection was lost, or their app was paused.</summary>
        Disconnected = 6,

        /// <summary>
        /// Both confirmed, but the trade failed: a trader no longer had all of their goods, or had no room for the other's goods.
        /// Nothing changed hands.
        /// </summary>
        Failed       = 7,
    }

    /// <summary>One trader's side of a <see cref="Trade"/>: who, their goods, and which revision they confirmed.</summary>
    [MetaSerializable]
    public sealed class TradeSide
    {
        [MetaMember(1)] public EntityId   PlayerId          { get; private set; }

        /// <summary>The trader's name when the trade began, for showing it even after their character has gone.</summary>
        [MetaMember(2)] public string     Name              { get; private set; }

        /// <summary>
        /// The trader's "goods": what they're offering in the trade.
        /// </summary>
        [MetaMember(3)] public ItemBundle Goods             { get; set; }

        /// <summary>
        /// The revision of the trade that the trader confirmed, or 0 if they haven't.
        /// </summary>
        [MetaMember(4)] public int        ConfirmedRevision { get; set; }

        TradeSide() { }

        public TradeSide(EntityId playerId, string name)
        {
            PlayerId = playerId;
            Name     = name ?? string.Empty;
            Goods    = new ItemBundle(new MetaDictionary<ItemTypeId, int>());
        }
    }

    /// <summary>
    /// A trade between two players in a world, from the proposal to its resolution (<see cref="TradeRules"/>).
    /// It is in the world's shared model, so every client in the world has it, but only the two traders' clients show it.
    /// Only world actions and ticks change it.
    /// </summary>
    [MetaSerializable]
    public sealed class Trade
    {
        /// <summary>
        /// The trade's id in the world.
        /// A new trade always gets a new id (unique within the world),
        /// even if it's between the same two players as a previous one,
        /// so trade actions cannot be confused between an old vs new trade.
        /// </summary>
        [MetaMember(1)] public int        Id              { get; private set; }

        /// <summary>
        /// The player who proposed (initiated) the trade.
        /// </summary>
        [MetaMember(2)] public TradeSide  Proposer        { get; private set; }

        /// <summary>
        /// The player who was proposed to.
        /// </summary>
        [MetaMember(3)] public TradeSide  Partner         { get; private set; }

        [MetaMember(4)] public TradePhase Phase           { get; set; }

        /// <summary>
        /// The trade's version number: starts at 1 when the trade proposal is accepted,
        /// and is incremented when either player changes their goods.
        /// This is for ensuring that a player's confirmation of the trade
        /// is applied only for the trade contents the client saw at the time of confirmation.
        /// </summary>
        [MetaMember(5)] public int        Revision        { get; set; }

        /// <summary>
        /// When either side's goods last changed, or the partner accepted, in world time.
        /// Used for <see cref="ConfirmableFrom"/>.
        /// </summary>
        [MetaMember(6)] public MetaTime   ChangedAt       { get; set; }

        /// <summary>Who changed their goods last, or <see cref="EntityId.None"/> before anyone has.</summary>
        [MetaMember(7)] public EntityId   ChangedBy       { get; set; }

        Trade() { }

        public Trade(int id, TradeSide proposer, TradeSide partner, MetaTime proposedAt)
        {
            Id        = id;
            Proposer  = proposer ?? throw new ArgumentNullException(nameof(proposer));
            Partner   = partner ?? throw new ArgumentNullException(nameof(partner));
            Phase     = TradePhase.Proposed;
            ChangedAt = proposedAt;
            ChangedBy = EntityId.None;
        }

        /// <summary>Returns whether <paramref name="playerId"/> is one of the two traders.</summary>
        public bool Involves(EntityId playerId) => Proposer.PlayerId == playerId || Partner.PlayerId == playerId;

        /// <summary>Returns the side of <paramref name="playerId"/>, or null if the player isn't in the trade.</summary>
        public TradeSide TryGetSideOf(EntityId playerId) => Proposer.PlayerId == playerId ? Proposer : Partner.PlayerId == playerId ? Partner : null;

        /// <summary>Returns the other side from <paramref name="playerId"/>'s, or null if the player isn't in the trade.</summary>
        public TradeSide TryGetOtherSideOf(EntityId playerId) => Proposer.PlayerId == playerId ? Partner : Partner.PlayerId == playerId ? Proposer : null;

        /// <summary>Returns whether <paramref name="side"/>'s confirmation is for the trade as it is now.</summary>
        public bool HasConfirmed(TradeSide side) => side.ConfirmedRevision != 0 && side.ConfirmedRevision == Revision;

        /// <summary>
        /// Returns when the client enables the Confirm button on the trade:
        /// <see cref="GlobalConfig.TradeConfirmDelay"/> after the trade last changed.
        /// Only used on the client; the server doesn't enforce it.
        /// </summary>
        public MetaTime ConfirmableFrom(SharedGameConfig config) => ChangedAt + config.Global.TradeConfirmDelay;

        public override string ToString() => FormattableString.Invariant($"trade {Id} ({Phase}, revision {Revision}) {Proposer.PlayerId} [{Proposer.Goods}] / {Partner.PlayerId} [{Partner.Goods}]");
    }

    /// <summary>
    /// The trades in a world (<see cref="WorldModel.Trades"/>).
    /// Note that the ongoing trades themselves are not persisted (<see cref="ById"/> is transient).
    /// </summary>
    [MetaSerializable]
    public sealed class WorldTrades
    {
        /// <summary>
        /// The trades under way, by id, in the order they were proposed.
        /// <para>
        /// They are sent to clients but never saved, like the characters (<see cref="WorldModel.Characters"/>).
        /// Players' presence in the world doesn't survive the world entity shutting down and restarting
        /// (instead they do an automatic rejoin driven by the client)
        /// so it doesn't make sense to persist the trades either.
        /// </para>
        /// </summary>
        [MetaMember(1), Transient] public MetaDictionary<int, Trade> ById   { get; private set; } = new MetaDictionary<int, Trade>();

        /// <summary>
        /// The id that the next trade gets.
        /// Ids are never reused in a world.
        /// </summary>
        [MetaMember(2)] public int                        NextId { get; set; } = 1;

        /// <summary>
        /// Trade proposal cooldowns, preventing players from spamming proposals after trade is declined or cancelled.
        /// </summary>
        [MetaMember(3)] public List<TradeCooldown>        Cooldowns { get; private set; } = new List<TradeCooldown>();

        /// <summary>
        /// Returns the trade that <paramref name="playerId"/> is in, in any phase, or null. A player is in at most one at a time.
        /// </summary>
        public Trade TryGetTradeOf(EntityId playerId)
        {
            foreach (Trade trade in ById.Values)
            {
                if (trade.Involves(playerId))
                    return trade;
            }
            return null;
        }

        /// <summary>
        /// Whether <paramref name="proposerId"/> currently (at <paramref name="now"/>) cannot propose to <paramref name="partnerId"/>
        /// due to a cooldown (<see cref="Cooldowns"/>).
        /// </summary>
        public bool IsInCooldown(EntityId proposerId, EntityId partnerId, MetaTime now)
        {
            foreach (TradeCooldown cooldown in Cooldowns)
            {
                if (cooldown.ProposerId == proposerId && cooldown.PartnerId == partnerId && now < cooldown.Until)
                    return true;
            }
            return false;
        }
    }

    /// <summary>One entry of <see cref="WorldTrades.Cooldowns"/>: <see cref="ProposerId"/> may not propose to <see cref="PartnerId"/> before <see cref="Until"/>.</summary>
    [MetaSerializable]
    public sealed class TradeCooldown
    {
        [MetaMember(1)] public EntityId ProposerId { get; private set; }
        [MetaMember(2)] public EntityId PartnerId  { get; private set; }
        [MetaMember(3)] public MetaTime Until      { get; private set; }

        TradeCooldown() { }

        public TradeCooldown(EntityId proposerId, EntityId partnerId, MetaTime until)
        {
            ProposerId = proposerId;
            PartnerId  = partnerId;
            Until      = until;
        }
    }
}
