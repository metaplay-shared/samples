namespace Game.Logic
{
    /// <summary>
    /// The registry of this game's <c>[MetaMessage]</c> type codes. The SDK reserves no message code range for games
    /// and fails server startup on a duplicate code, so the game allocates blocks of 100 from 30000 up, above the
    /// SDK's own codes. Every code is listed here, even when its type is declared in the server, so this file alone
    /// shows whether a code is free.
    /// </summary>
    public static class MessageCodes
    {
        // 30000-30099: matchmaking, between client and server. Types in SharedCode/Matchmaking/MatchmakingMessages.cs.
        public const int MatchmakingEnterRequest    = 30000;
        public const int MatchmakingStartNowRequest = 30001;
        public const int MatchLeaveRequest          = 30002;
        public const int MatchmakingCancelRequest   = 30003;
        public const int MatchmakingStatusUpdate    = 30004;
        public const int MatchmakingSearchEnded     = 30005;

        // 30100-30199: matchmaking, server internal. Types in Backend/Server/Matchmaking/MatchmakingMessages.cs.
        public const int PlayerSeatOfferMessage     = 30100;
        public const int MatchmakerEnqueueMessage   = 30101;
        public const int MatchmakerCancelMessage    = 30102;
        public const int MatchmakerStartNowMessage  = 30103;
        public const int PlayerMatchEndedMessage    = 30104;
    }
}
