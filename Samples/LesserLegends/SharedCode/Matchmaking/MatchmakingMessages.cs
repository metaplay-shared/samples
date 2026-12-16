using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.Model;

namespace Game.Logic
{
    [MetaSerializable]
    public enum MatchmakingState
    {
        /// <summary>Not looking for a battle.</summary>
        Idle      = 0,
        /// <summary>Waiting in the queue for a partner.</summary>
        Searching = 1,
        /// <summary>A battle was formed. The battle itself arrives through the account's battle pointer.</summary>
        Found     = 2,
        /// <summary>The request was turned down, the battle could not be set up, or the queue's answer was overdue.</summary>
        Failed    = 3,
    }

    /// <summary>
    /// Ask for a battle with the selected hero. With <see cref="Solo"/>, the second seat is the player's other hero
    /// and the battle starts at once; otherwise the player queues for a partner and falls back to the sidekick
    /// when nobody turns up. <see cref="Island"/> is the island this battle asks for, as when the player starts it
    /// from an island on the Sea Chart, or null for any island. <see cref="Lane"/> is the
    /// part of the co-op queue the search waits in: the queue pairs only searches of the same lane. Players leave it null,
    /// and all wait in one lane. The browser tests give each test a lane of its own (the page's <c>?lane=</c>), so tests
    /// that search at the same time are not paired with each other. The server honors it only where its
    /// <c>Matchmaking:AllowLanes</c> option is on, as the browser tests' server has it.
    /// </summary>
    [MetaMessage(MessageCodes.MatchmakingEnterRequest, MessageDirection.ClientToServer), MessageRoutingRuleOwnedPlayer]
    public class MatchmakingEnterRequest : MetaMessage
    {
        public bool     Solo   { get; private set; }
        public IslandId Island { get; private set; }
        public string   Lane   { get; private set; }

        MatchmakingEnterRequest() { }

        public MatchmakingEnterRequest(bool solo, IslandId island = null, string lane = null)
        {
            Solo   = solo;
            Island = island;
            Lane   = lane;
        }
    }

    /// <summary>Leave the queue. Has no effect once a battle has been formed.</summary>
    [MetaMessage(MessageCodes.MatchmakingCancelRequest, MessageDirection.ClientToServer), MessageRoutingRuleOwnedPlayer]
    public class MatchmakingCancelRequest : MetaMessage
    {
        public MatchmakingCancelRequest() { }
    }

    /// <summary>
    /// Stop waiting for a partner and start the battle now, with the CPU sidekick in the second seat. Has no effect once
    /// a battle has been formed: the answer is that battle.
    /// </summary>
    [MetaMessage(MessageCodes.MatchmakingStartNowRequest, MessageDirection.ClientToServer), MessageRoutingRuleOwnedPlayer]
    public class MatchmakingStartNowRequest : MetaMessage
    {
        public MatchmakingStartNowRequest() { }
    }

    /// <summary>Where the player's search stands. <see cref="WaitBound"/> is the longest the queue will hold them.</summary>
    [MetaMessage(MessageCodes.MatchmakingStatusUpdate, MessageDirection.ServerToClient)]
    public class MatchmakingStatusUpdate : MetaMessage
    {
        public MatchmakingState State     { get; private set; }
        public MetaDuration     WaitBound { get; private set; }

        MatchmakingStatusUpdate() { }

        public MatchmakingStatusUpdate(MatchmakingState state, MetaDuration waitBound)
        {
            State     = state;
            WaitBound = waitBound;
        }
    }
}
