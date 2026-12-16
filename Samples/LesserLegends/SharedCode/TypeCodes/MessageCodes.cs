namespace Game.Logic
{
    /// <summary>
    /// Registry for game-specific message type codes. Codes must be unique within the game.
    /// </summary>
    public static class MessageCodes
    {
        // 30000-30099: battle, client-facing (SharedCode/Battle/BattleMessages.cs and BattleSignals.cs).
        public const int BattleIntentMessage  = 30000;
        public const int BattleIntentRefused  = 30001;
        public const int BattleLeaveRequest   = 30002;
        public const int BattleDismissRequest = 30003;
        public const int BattleSignalMessage  = 30004;
        public const int BattleSignalNotice   = 30005;

        // 30100-30199: matchmaking, client-facing (SharedCode/Matchmaking/MatchmakingMessages.cs).
        public const int MatchmakingEnterRequest  = 30100;
        public const int MatchmakingCancelRequest = 30101;
        public const int MatchmakingStatusUpdate  = 30102;
        public const int MatchmakingStartNowRequest = 30103;

        // 31000-31099: matchmaker, server-internal (Backend/Server/Matchmaking).
        public const int MatchmakerEnterQueueMessage = 31000;
        public const int MatchmakerLeaveQueueMessage = 31001;
        public const int MatchmakerSearchEnded       = 31004;
        public const int MatchmakerStartNowMessage   = 31005;

        // 31100-31199: battle, server-internal (Backend/Server/Battle).
        public const int BattleProbeRequest         = 31100;
        public const int BattleProbeResponse        = 31101;
        public const int BattleRecordResultRequest  = 31102;
        public const int BattleRecordResultResponse = 31103;
        public const int BattleDeclined             = 31104;

        // 31200-31299: Sea Chart, server-internal (Backend/Server/SeaChart).
        public const int SeaChartShipReport   = 31200;
        public const int SeaChartBattleReport = 31201;
    }
}
