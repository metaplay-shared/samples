using Game.Logic;
using Game.Server.Battle;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.Model;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.Server.Matchmaking
{
    /// <summary>
    /// A player's place in the queue: the seat they would take, frozen when they queued, and the lane they wait in
    /// (<see cref="MatchmakingEnterRequest.Lane"/>).
    /// </summary>
    [MetaSerializable]
    public class MatchmakingTicket
    {
        [MetaMember(1)] public BattleSeat Seat      { get; private set; }
        [MetaMember(3)] public MetaTime   ArrivedAt { get; private set; }
        [MetaMember(4)] public string     Lane      { get; private set; }

        MatchmakingTicket() { }

        public MatchmakingTicket(BattleSeat seat, MetaTime arrivedAt, string lane = null)
        {
            Seat      = seat;
            ArrivedAt = arrivedAt;
            Lane      = lane;
        }

        public EntityId PlayerId => Seat.PlayerId;
    }

    [MetaMessage(MessageCodes.MatchmakerEnterQueueMessage, MessageDirection.ServerInternal)]
    public class InternalMatchmakerEnqueue : MetaMessage
    {
        public MatchmakingTicket Ticket { get; private set; }

        InternalMatchmakerEnqueue() { }

        public InternalMatchmakerEnqueue(MatchmakingTicket ticket)
        {
            Ticket = ticket;
        }
    }

    [MetaMessage(MessageCodes.MatchmakerLeaveQueueMessage, MessageDirection.ServerInternal)]
    public class InternalMatchmakerCancel : MetaMessage
    {
        public EntityId PlayerId { get; private set; }

        InternalMatchmakerCancel() { }

        public InternalMatchmakerCancel(EntityId playerId)
        {
            PlayerId = playerId;
        }
    }

    /// <summary>A player asking the queue to form their battle with the sidekick now, without waiting out the fill wait.</summary>
    [MetaMessage(MessageCodes.MatchmakerStartNowMessage, MessageDirection.ServerInternal)]
    public class InternalMatchmakerStartNow : MetaMessage
    {
        public EntityId PlayerId { get; private set; }

        InternalMatchmakerStartNow() { }

        public InternalMatchmakerStartNow(EntityId playerId)
        {
            PlayerId = playerId;
        }
    }

    /// <summary>The queue telling a player how their search ended: with a battle, or without one.</summary>
    [MetaMessage(MessageCodes.MatchmakerSearchEnded, MessageDirection.ServerInternal)]
    public class InternalMatchmakerSearchEnded : MetaMessage
    {
        /// <summary>When the ticket of the search this answers arrived (<see cref="MatchmakingTicket.ArrivedAt"/>), which names the search.</summary>
        public MetaTime QueuedAt  { get; private set; }
        /// <summary>The battle the player has a seat in, or <see cref="EntityId.None"/>.</summary>
        public EntityId BattleId  { get; private set; }
        /// <summary>The search ended because the player cancelled it.</summary>
        public bool     Cancelled { get; private set; }

        InternalMatchmakerSearchEnded() { }

        public InternalMatchmakerSearchEnded(MetaTime queuedAt, EntityId battleId, bool cancelled)
        {
            QueuedAt  = queuedAt;
            BattleId  = battleId;
            Cancelled = cancelled;
        }
    }

    /// <summary>Building the seats of a battle and bringing the battle entity into being.</summary>
    public static class BattleMinting
    {
        const int Attempts = 4;

        /// <summary>How long each ask that sets a battle up may take. Callers of <see cref="MintAsync"/> ask with it.</summary>
        public static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(10);

        /// <summary>The longest <see cref="MintAsync"/> can take: every attempt asked, each until it times out.</summary>
        public static TimeSpan LongestMint => Attempts * AskTimeout;

        /// <summary>
        /// The seat of a CPU sidekick partnering a player: the first hero the player is not playing, at the
        /// player's level, with that hero's first cards and the Deeds a hero of that level holds by default.
        /// </summary>
        public static BattleSeat SidekickSeat(SharedGameConfig config, BattleSeat partner)
        {
            HeroInfo hero = config.Heroes[config.PartnerHeroFor(partner.Hero)];

            return new BattleSeat
            {
                PlayerId = EntityId.None,
                Name     = hero.Name,
                Kind     = SeatKind.Sidekick,
                Hero     = hero.Id,
                Level    = partner.Level,
                Deck     = config.StartingDeck(hero.Id),
                Deeds    = config.DefaultDeeds(hero.Id, partner.Level),
            };
        }

        /// <summary>
        /// Settle the island of a battle between two players before it is made: the player who waited first is joined
        /// at the island they wait at, so the one who joins takes that island as their own vote, if their hero's level
        /// opens it. A first player who asked for no island, or for one the joiner's level does not open, leaves the
        /// votes as they are.
        /// </summary>
        public static void JoinAtTheWaitersIsland(SharedGameConfig config, BattleSeat waiter, BattleSeat joiner)
        {
            if (waiter.IslandVote != null && config.Islands.TryGetValue(waiter.IslandVote, out IslandInfo island) && island.IsOpenAt(joiner.Level))
                joiner.IslandVote = waiter.IslandVote;
        }

        /// <summary>
        /// Create a battle entity with a fresh random id and set it up. Returns <see cref="EntityId.None"/>
        /// if it could not be done. An id that turns out to be taken is retried with another.
        /// </summary>
        public static async Task<EntityId> MintAsync(Func<EntityId, InternalEntitySetupRequest, Task> askAsync, BattleSetupParams setup, IMetaLogger log)
        {
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                EntityId battleId = EntityId.CreateRandom(EntityKindGame.Battle);
                try
                {
                    await askAsync(battleId, new InternalEntitySetupRequest(setup));
                    return battleId;
                }
                catch (InternalEntitySetupRefusal)
                {
                    log.Info("Battle id {BattleId} was taken; minting another", battleId);
                }
                catch (Exception ex)
                {
                    log.Warning("Setting up battle {BattleId} failed: {Error}", battleId, ex.Message);
                    return EntityId.None;
                }
            }
            return EntityId.None;
        }
    }
}
