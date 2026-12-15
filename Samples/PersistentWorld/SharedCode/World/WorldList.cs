using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>One world in the world list, as the client shows it.</summary>
    [MetaSerializable]
    public class WorldListEntry
    {
        [MetaMember(1)] public EntityId WorldId          { get; private set; }
        [MetaMember(2)] public string   Name             { get; private set; }

        /// <summary>
        /// How many players are in the world, as of its last save.
        /// This is approximate: a running world saves every half a minute or so, and also soon after players come and go.
        /// </summary>
        [MetaMember(3)] public int      PlayersOnline    { get; private set; }
        [MetaMember(4)] public int      PlayerLimit      { get; private set; }
        [MetaMember(5)] public int      VacantAllotments { get; private set; }
        [MetaMember(6)] public int      AllotmentCount   { get; private set; }

        /// <summary>Whether the player that the list is for owns an allotment in the world. Such a world is pinned to the top.</summary>
        [MetaMember(7)] public bool     OwnsAllotment    { get; private set; }

        /// <summary>
        /// Whether the world's visitor room is full, as of its last save.
        /// It is never true for an owner, who always gets in.
        /// The world checks for itself when someone joins, so this is only a guide.
        /// </summary>
        [MetaMember(8)] public bool     IsFull           { get; private set; }

        WorldListEntry() { }

        public WorldListEntry(EntityId worldId, string name, int playersOnline, int playerLimit, int vacantAllotments, int allotmentCount, bool ownsAllotment, bool isFull)
        {
            WorldId          = worldId;
            Name             = name;
            PlayersOnline    = playersOnline;
            PlayerLimit      = playerLimit;
            VacantAllotments = vacantAllotments;
            AllotmentCount   = allotmentCount;
            OwnsAllotment    = ownsAllotment;
            IsFull           = isFull;
        }
    }

    /// <summary>
    /// The world list, which the player's actor sends to the client when the client asks for it (<see cref="PlayerRequestWorldList"/>).
    /// The worlds are in list order.
    /// If the list couldn't be built, it is empty, and <see cref="IsAvailable"/> is false.
    /// </summary>
    [MetaMessage(MessageCodes.WorldListAnswer, MessageDirection.ServerToClient)]
    public class WorldListAnswer : MetaMessage
    {
        public bool                 IsAvailable { get; private set; }
        public List<WorldListEntry> Worlds      { get; private set; }

        WorldListAnswer() { }

        public WorldListAnswer(bool isAvailable, List<WorldListEntry> worlds)
        {
            IsAvailable = isAvailable;
            Worlds      = worlds;
        }
    }
}
