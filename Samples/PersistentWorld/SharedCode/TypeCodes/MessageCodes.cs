namespace Game.Logic
{
    /// <summary>
    /// Registry of the game's <c>[MetaMessage]</c> type codes.
    /// The SDK reserves no range for games, and fails server startup on a duplicate code.
    /// Every allocated code is listed here, including those of the server-internal messages declared in the server assembly, so that
    /// this file alone shows whether a code is free.
    /// </summary>
    public static class MessageCodes
    {
        // ---- Worlds. ----

        public const int WorldJoinFailed                        = 30000;
        public const int InternalWorldJoinRequest               = 30001;
        public const int InternalWorldJoinResponse              = 30002;
        public const int WorldListAnswer                        = 30003;
        public const int InternalWorldDashboardRequest          = 30009;
        public const int InternalWorldDashboardResponse         = 30010;
        public const int InternalWorldDevCheckOutHoldRequest    = 30015;
        public const int InternalWorldDevCheckOutHoldResponse   = 30016;
        public const int InternalWorldDevRemoveRowRequest       = 30017;
        public const int InternalWorldDevRemoveRowResponse      = 30018;
        public const int InternalWorldDevCrashRequest           = 30019;
        public const int InternalWorldDevCrashResponse          = 30020;
        public const int InternalWorldDevRefuseCheckInsRequest  = 30023;
        public const int InternalWorldDevRefuseCheckInsResponse = 30024;
        public const int InternalWorldRenameRequest             = 30025;
        public const int InternalWorldRenameResponse            = 30026;
        public const int WorldSendChat                          = 30027;
        public const int InternalWorldConfigRestartKick         = 30028;

        // ---- Custody. ----

        public const int InternalCustodyMirror                    = 30500;
        public const int InternalPlayerReleaseFromCustodyRequest  = 30501;
        public const int InternalPlayerReleaseFromCustodyResponse = 30502;
        public const int InternalCheckInRequest                   = 30504;
        public const int InternalCheckInResponse                  = 30505;
        public const int InternalCheckOutRequest                  = 30506;
        public const int InternalCheckOutPoke                     = 30508;
        public const int InternalPlayerDevRefuseCheckOutsRequest  = 30510;
        public const int InternalPlayerDevRefuseCheckOutsResponse = 30511;
        public const int InternalPlayerDevCrashRequest            = 30512;
        public const int InternalPlayerDevCrashResponse           = 30513;

        // ---- Buried treasure. ----

        public const int InternalWorldTreasureStatusRequest      = 30801;
        public const int InternalWorldBuryTreasureRequest        = 30802;
        public const int InternalWorldRemoveTreasureRequest      = 30803;
        public const int InternalWorldSetTreasureIntervalRequest = 30804;
        public const int InternalWorldTreasureResponse           = 30805;
    }
}
