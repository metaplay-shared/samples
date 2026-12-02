using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using Metaplay.Core.Message;

namespace Game.Server
{
    /// <summary>
    /// Cast from the player's actor to the matchmaker: the player wants a match. A player who is already queued keeps
    /// the place they have.
    /// </summary>
    [MetaMessage(MessageCodes.MatchmakerEnqueueMessage, MessageDirection.ServerInternal)]
    public class MatchmakerEnqueueMessage : MetaMessage
    {
        public string PlayerName { get; private set; }

        MatchmakerEnqueueMessage() { }
        public MatchmakerEnqueueMessage(string playerName) { PlayerName = playerName; }
    }

    /// <summary>
    /// Cast from the player's actor to the matchmaker: the player's search ended without a match. Does nothing if the
    /// player is not queued.
    /// </summary>
    [MetaMessage(MessageCodes.MatchmakerCancelMessage, MessageDirection.ServerInternal)]
    public class MatchmakerCancelMessage : MetaMessage
    {
        public MatchmakerCancelMessage() { }
    }

    /// <summary>
    /// Cast from the player's actor to the matchmaker: the player pressed Start now, so form a match at once that
    /// seats this player. Does nothing if the player is not queued.
    /// </summary>
    [MetaMessage(MessageCodes.MatchmakerStartNowMessage, MessageDirection.ServerInternal)]
    public class MatchmakerStartNowMessage : MetaMessage
    {
        public MatchmakerStartNowMessage() { }
    }

    /// <summary>
    /// Cast from the matchmaker to the player's actor: the player has a seat in this new match. The player's actor
    /// takes the seat or leaves it, and answers nobody: the match hands the nation to the player when their session
    /// joins, and the CPU plays it until then.
    /// </summary>
    [MetaMessage(MessageCodes.PlayerSeatOfferMessage, MessageDirection.ServerInternal)]
    public class PlayerSeatOfferMessage : MetaMessage
    {
        public EntityId MatchId { get; private set; }

        PlayerSeatOfferMessage() { }
        public PlayerSeatOfferMessage(EntityId matchId) { MatchId = matchId; }
    }

    /// <summary>
    /// The round of the sending match has ended (cast from the match actor to each of its players' actors). The player
    /// actor forgets the match, so a later session starts on the menu.
    /// </summary>
    [MetaMessage(MessageCodes.PlayerMatchEndedMessage, MessageDirection.ServerInternal)]
    public class PlayerMatchEndedMessage : MetaMessage
    {
        public PlayerMatchEndedMessage() { }
    }
}
