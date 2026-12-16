using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.Model;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System.Collections.Generic;

namespace Game.Server.Battle
{
    /// <summary>What a new battle is set up with: its two seats.</summary>
    [MetaSerializableDerived(200)]
    public class BattleSetupParams : IMultiplayerEntitySetupParams
    {
        [MetaMember(1)] public List<BattleSeat> Seats { get; private set; }

        BattleSetupParams() { }

        public BattleSetupParams(List<BattleSeat> seats)
        {
            Seats = seats;
        }
    }

    /// <summary>
    /// Asks a battle whether a player still has a seat in it. A battle that is gone, whose host starts again empty for
    /// the ask, refuses it with <see cref="InternalEntityAskNotSetUpRefusal"/> and stops.
    /// </summary>
    [MetaMessage(MessageCodes.BattleProbeRequest, MessageDirection.ServerInternal)]
    public class InternalBattleProbeRequest : EntityAskRequest<InternalBattleProbeResponse>
    {
        public EntityId PlayerId { get; private set; }

        InternalBattleProbeRequest() { }

        public InternalBattleProbeRequest(EntityId playerId)
        {
            PlayerId = playerId;
        }
    }

    [MetaMessage(MessageCodes.BattleProbeResponse, MessageDirection.ServerInternal)]
    public class InternalBattleProbeResponse : EntityAskResponse
    {
        /// <summary>The player has a seat in the battle and has not left it for good.</summary>
        public bool IsParticipant { get; private set; }

        InternalBattleProbeResponse() { }

        public InternalBattleProbeResponse(bool isParticipant)
        {
            IsParticipant = isParticipant;
        }
    }

    /// <summary>
    /// A player turning down a battle the queue formed for a search that had already ended, because the player was seated
    /// in another battle first. The battle gives the player's seats to the sidekick at once, instead of when the muster's
    /// deadline lapses.
    /// </summary>
    [MetaMessage(MessageCodes.BattleDeclined, MessageDirection.ServerInternal)]
    public class InternalBattleDeclined : MetaMessage
    {
        public EntityId PlayerId { get; private set; }

        InternalBattleDeclined() { }

        public InternalBattleDeclined(EntityId playerId)
        {
            PlayerId = playerId;
        }
    }

    /// <summary>A finished battle offering its result to the account of one of its seats.</summary>
    [MetaMessage(MessageCodes.BattleRecordResultRequest, MessageDirection.ServerInternal)]
    public class InternalBattleRecordResultRequest : EntityAskRequest<InternalBattleRecordResultResponse>
    {
        public EntityId     BattleId     { get; private set; }
        public HeroId       Hero         { get; private set; }
        public BattleResult Result       { get; private set; }
        public string       PartnerName  { get; private set; }
        public bool         WithSidekick { get; private set; }
        public CardId       TestDrive    { get; private set; }
        /// <summary>The player's other heroes in the battle, when they hold more than one seat. Empty otherwise.</summary>
        public List<HeroId> OtherHeroes  { get; private set; }

        InternalBattleRecordResultRequest() { }

        public InternalBattleRecordResultRequest(EntityId battleId, HeroId hero, BattleResult result, string partnerName, bool withSidekick, CardId testDrive, List<HeroId> otherHeroes)
        {
            OtherHeroes  = otherHeroes;
            BattleId     = battleId;
            Hero         = hero;
            Result       = result;
            PartnerName  = partnerName;
            WithSidekick = withSidekick;
            TestDrive    = testDrive;
        }
    }

    [MetaMessage(MessageCodes.BattleRecordResultResponse, MessageDirection.ServerInternal)]
    public class InternalBattleRecordResultResponse : EntityAskResponse
    {
        public InternalBattleRecordResultResponse() { }
    }
}
