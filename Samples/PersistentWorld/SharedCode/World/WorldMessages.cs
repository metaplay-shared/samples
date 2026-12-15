using Metaplay.Core;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>Why a player could not create or join a world.</summary>
    [MetaSerializable]
    public enum WorldJoinFailure
    {
        /// <summary>No failure: the player was let in.</summary>
        None = 0,

        /// <summary>There is no world with the given id.</summary>
        NotFound = 1,

        /// <summary>The world could not be reached, or creating a new one failed. Trying again may work.</summary>
        Unavailable = 2,

        /// <summary>The world's visitor room is full, and the player owns no allotment there.</summary>
        Full = 3,

        /// <summary>
        /// Not all of the player's belongings are at "home", in the player's own model: a world has them in custody, or they are on their
        /// way into a world or back from one.
        /// A player can go into a world only when all of the player's belongings are at home (<see cref="PlayerJoinWorld"/>,
        /// <see cref="PlayerCustody.IsHome"/>).
        /// </summary>
        BelongingsAway = 4,

        /// <summary>
        /// The world refused the player's belongings because its game config doesn't have an item type that they hold
        /// (<see cref="CheckInOutcome.UnknownItems"/>).
        /// That means that the world's config is older than the active one, and the world restarts onto the active config shortly, so
        /// trying again in a moment works. Here we assume that a new config never removes items that an older config had.
        /// </summary>
        WorldUpdating  = 5,
    }

    /// <summary>
    /// Sent by the player's actor to the client when a create or a join that the client asked for didn't happen.
    /// A successful create or join needs no message, because the client sees the world arrive on its world slot.
    /// A create or join that the action itself refuses (<see cref="ActionResults.BelongingsAway"/>) never reaches the player's actor, and
    /// the client knows of the refusal from the action's result.
    /// </summary>
    [MetaMessage(MessageCodes.WorldJoinFailed, MessageDirection.ServerToClient)]
    public class WorldJoinFailed : MetaMessage
    {
        /// <summary>The world that couldn't be joined, or <see cref="EntityId.None"/> when creating a world failed.</summary>
        public EntityId         WorldId   { get; private set; }
        public WorldJoinFailure Reason    { get; private set; }

        /// <summary>The world's name, if the world answered; null if it doesn't exist or couldn't be reached.</summary>
        public string           WorldName { get; private set; }

        WorldJoinFailed() { }

        public WorldJoinFailed(EntityId worldId, WorldJoinFailure reason, string worldName)
        {
            WorldId   = worldId;
            Reason    = reason;
            WorldName = worldName;
        }
    }
}
