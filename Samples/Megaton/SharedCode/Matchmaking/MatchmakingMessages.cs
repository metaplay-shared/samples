using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// Whether the player is queued for a match, as the player actor reports it in <see cref="MatchmakingStatusUpdate"/>.
    /// It is a message rather than player model state because being queued lasts only for the session.
    /// </summary>
    [MetaSerializable]
    public enum MatchmakingStatus
    {
        /// <summary>The player is not in the queue. A client also uses this value for a player in a match.</summary>
        NotQueued = 0,

        /// <summary>The player is in the queue. The match reaches the client as an entity association.</summary>
        Queued = 1,

        /// <summary>Play was refused: the player is in a match.</summary>
        Unavailable = 2,
    }

    /// <summary>
    /// Client to server: put the player in the matchmaking queue. The server answers with a
    /// <see cref="MatchmakingStatusUpdate"/>. A repeated request while queued is answered without queueing again.
    /// </summary>
    [MetaMessage(MessageCodes.MatchmakingEnterRequest, MessageDirection.ClientToServer), MessageRoutingRuleOwnedPlayer]
    public class MatchmakingEnterRequest : MetaMessage
    {
        public MatchmakingEnterRequest() { }
    }

    /// <summary>
    /// Client to server: leave the matchmaking queue. The server answers with a <see cref="MatchmakingStatusUpdate"/>.
    /// </summary>
    [MetaMessage(MessageCodes.MatchmakingCancelRequest, MessageDirection.ClientToServer), MessageRoutingRuleOwnedPlayer]
    public class MatchmakingCancelRequest : MetaMessage
    {
        public MatchmakingCancelRequest() { }
    }

    /// <summary>
    /// Client to server: form a match now instead of waiting for more players, with CPU nations in the empty seats.
    /// The request takes effect only while the player is queued, and the match it forms always seats that player.
    /// The server sends no answer.
    /// </summary>
    [MetaMessage(MessageCodes.MatchmakingStartNowRequest, MessageDirection.ClientToServer), MessageRoutingRuleOwnedPlayer]
    public class MatchmakingStartNowRequest : MetaMessage
    {
        public MatchmakingStartNowRequest() { }
    }

    /// <summary>
    /// Server to client: the player's matchmaking status, in answer to a <see cref="MatchmakingEnterRequest"/> or a
    /// <see cref="MatchmakingCancelRequest"/>. Every such request gets exactly one answer, in the order the requests
    /// were sent. Clients track the answers with <see cref="MatchmakingRequestState"/>.
    /// </summary>
    [MetaMessage(MessageCodes.MatchmakingStatusUpdate, MessageDirection.ServerToClient)]
    public class MatchmakingStatusUpdate : MetaMessage
    {
        public MatchmakingStatus Status { get; private set; }

        /// <summary>
        /// With <see cref="MatchmakingStatus.Queued"/>: the longest the player still waits before a match forms. Zero
        /// with the other statuses. The value is a duration, which the client counts down from the arrival of the
        /// message, so the client's clock does not have to agree with the server's.
        /// </summary>
        public MetaDuration StartsWithin { get; private set; }

        MatchmakingStatusUpdate() { }
        public MatchmakingStatusUpdate(MatchmakingStatus status, MetaDuration startsWithin)
        {
            Status       = status;
            StartsWithin = startsWithin;
        }
    }

    /// <summary>
    /// Server to client: the server ended the player's search without a request from the client. Either no match
    /// came before the search timeout, or the player could not take the seat a match offered. It is not an answer to
    /// any request.
    /// </summary>
    [MetaMessage(MessageCodes.MatchmakingSearchEnded, MessageDirection.ServerToClient)]
    public class MatchmakingSearchEnded : MetaMessage
    {
        public MatchmakingSearchEnded() { }
    }

    /// <summary>Client to server: leave the current match and return to the menu.</summary>
    [MetaMessage(MessageCodes.MatchLeaveRequest, MessageDirection.ClientToServer), MessageRoutingRuleOwnedPlayer]
    public class MatchLeaveRequest : MetaMessage
    {
        public MatchLeaveRequest() { }
    }
}
