using Metaplay.Core;

namespace Game.Logic
{
    /// <summary>
    /// Registry for game-specific <see cref="EntityKind"/> values. The game-specific range is [100, 300).
    /// </summary>
    [EntityKindRegistry(100, 300)]
    public static class EntityKindGame
    {
        /// <summary>One co-op battle (a Labor), hosted by a multiplayer entity.</summary>
        public static readonly EntityKind Battle = EntityKind.FromValue(100);

        /// <summary>The single matchmaking queue that pairs players into battles.</summary>
        public static readonly EntityKind Matchmaker = EntityKind.FromValue(101);

        /// <summary>The single Sea Chart: every online player and running battle, shown to all clients.</summary>
        public static readonly EntityKind SeaChart = EntityKind.FromValue(102);

        /// <summary>The single service that deletes expired guest handover codes (Backend/Server/GuestHandover).</summary>
        public static readonly EntityKind GuestHandoverSweeper = EntityKind.FromValue(103);
    }
}
