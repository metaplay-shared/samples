using Metaplay.Core;

namespace Game.Logic
{
    /// <summary>
    /// Registry for game-specific <see cref="EntityKind"/> values. The game-specific range is [100, 300).
    /// </summary>
    [EntityKindRegistry(100, 300)]
    public static class EntityKindGame
    {
        /// <summary>A world: a persistent shared place, which is a persisted multiplayer entity (<see cref="WorldModel"/>).</summary>
        public static readonly EntityKind World = EntityKind.FromValue(100);
    }
}
