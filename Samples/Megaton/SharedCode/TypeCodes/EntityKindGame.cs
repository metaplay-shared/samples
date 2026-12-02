using Metaplay.Core;

namespace Game.Logic
{
    /// <summary>
    /// Registry for game-specific <see cref="EntityKind"/> values. The game-specific range is [100, 300).
    /// </summary>
    [EntityKindRegistry(100, 300)]
    public static class EntityKindGame
    {
        /// <summary>
        /// The matchmaker: a singleton entity that holds the queue of players waiting for a match.
        /// </summary>
        public static readonly EntityKind Matchmaker = EntityKind.FromValue(100);

        /// <summary>
        /// A match of one round. The matchmaker creates it.
        /// </summary>
        public static readonly EntityKind Match = EntityKind.FromValue(101);

        /// <summary>
        /// A CPU nation in a match. The kind exists only for ids, which it keeps apart from player ids. It has no
        /// entity actor.
        /// </summary>
        public static readonly EntityKind CpuNation = EntityKind.FromValue(102);
    }
}
