using Metaplay.Core;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// The world that the player should automatically rejoin on its next session (<see cref="PlayerModel.WorldToRejoin"/>).
    /// </summary>
    [MetaSerializable]
    public class WorldToRejoin
    {
        [MetaMember(1)] public EntityId WorldId   { get; private set; }

        /// <summary>
        /// The world's name, as the world gave it in its join response; shown on the client when rejoining.
        /// May be stale if the world was renamed since the previous join.
        /// </summary>
        [MetaMember(2)] public string   WorldName { get; private set; }

        WorldToRejoin() { }

        public WorldToRejoin(EntityId worldId, string worldName)
        {
            WorldId   = worldId;
            WorldName = worldName;
        }

        public override string ToString() => $"{WorldName} ({WorldId})";
    }
}
