namespace Game.Server.AdminApi
{
    /// <summary>
    /// The <c>[MetaSerializableDerived]</c> codes of the game's own audit log events.
    /// The SDK's own events use codes below 10000.
    /// </summary>
    public static class GameAuditLogEventCodes
    {
        public const int WorldCreated = 10_000;

        // Buried treasure.
        public const int WorldTreasureBuried          = 10_001;
        public const int WorldTreasureRemoved         = 10_002;
        public const int WorldTreasureIntervalChanged = 10_003;

        // Custody.
        public const int PlayerReleasedFromCustody = 10_005;

        // Renaming a world.
        public const int WorldRenamed = 10_006;
    }
}
