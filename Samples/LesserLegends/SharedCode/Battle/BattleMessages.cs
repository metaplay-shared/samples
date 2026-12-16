using Metaplay.Core;
using Metaplay.Core.Message;

namespace Game.Logic
{
    /// <summary>
    /// A seat's intent, sent on the battle's entity channel. <see cref="Seat"/> says which of the sender's seats it is
    /// for, since a player in a solo battle holds both. <see cref="RequestId"/> comes back on a refusal.
    /// </summary>
    [MetaMessage(MessageCodes.BattleIntentMessage, MessageDirection.ClientToServer), MessageRoutingRuleEntityChannel]
    public class BattleIntentMessage : MetaMessage
    {
        public BattleIntent Intent    { get; private set; }
        public int          RequestId { get; private set; }
        public int          Seat      { get; private set; }

        BattleIntentMessage() { }

        public BattleIntentMessage(BattleIntent intent, int requestId, int seat)
        {
            Intent    = intent;
            RequestId = requestId;
            Seat      = seat;
        }
    }

    /// <summary>The host turned an intent down. An accepted intent has no reply: it arrives as an action.</summary>
    [MetaMessage(MessageCodes.BattleIntentRefused, MessageDirection.ServerToClient)]
    public class BattleIntentRefused : MetaMessage
    {
        public int           RequestId { get; private set; }
        public BattleRefusal Reason    { get; private set; }

        BattleIntentRefused() { }

        public BattleIntentRefused(int requestId, BattleRefusal reason)
        {
            RequestId = requestId;
            Reason    = reason;
        }
    }

    /// <summary>The player is leaving the battle for good. The sidekick policy takes the seat.</summary>
    [MetaMessage(MessageCodes.BattleLeaveRequest, MessageDirection.ClientToServer), MessageRoutingRuleEntityChannel]
    public class BattleLeaveRequest : MetaMessage
    {
        public BattleLeaveRequest() { }
    }

    /// <summary>
    /// The player is done looking at a battle: take it off this session. Sent to the player's own account,
    /// which holds the association. A battle that is still running keeps the player's seat, and asking for a
    /// battle again returns them to it.
    /// </summary>
    [MetaMessage(MessageCodes.BattleDismissRequest, MessageDirection.ClientToServer), MessageRoutingRuleOwnedPlayer]
    public class BattleDismissRequest : MetaMessage
    {
        public BattleDismissRequest() { }
    }
}
