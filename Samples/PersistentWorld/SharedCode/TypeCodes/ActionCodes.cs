namespace Game.Logic
{
    /// <summary>
    /// Registry for the game's action codes, which the action classes of every model use.
    /// Action codes must be unique within the game.
    /// </summary>
    public static class ActionCodes
    {
        // Player actions.
        public const int PlayerCreateWorld      = 5001;
        public const int PlayerJoinWorld        = 5002;
        public const int PlayerLeaveWorld       = 5003;
        public const int PlayerRequestWorldList = 5004;
        public const int PlayerDevGrantItems    = 5008;

        // World actions.
        public const int WorldPlayerArrived            = 6001;
        public const int WorldPlayerLeft               = 6002;
        public const int WorldPlayerAway               = 6003;
        public const int WorldMoveCharacter            = 6004;
        public const int WorldDropItems                = 6005;
        public const int WorldPickUpItem               = 6006;
        public const int WorldRemoveExpiredGroundItems = 6009;
        public const int WorldSellAllotment            = 6010;
        public const int WorldHarvestCrop              = 6011;
        public const int WorldBuyAllotment             = 6012;
        public const int WorldPlantSeed                = 6013;

        // World chat.
        public const int WorldPostChatMessage          = 6102;
        public const int WorldChatRefused              = 6103;

        // Trading between players.
        public const int WorldProposeTrade   = 6200;
        public const int WorldRespondToTrade = 6201;
        public const int WorldSetTradeGoods  = 6202;
        public const int WorldConfirmTrade   = 6203;
        public const int WorldCancelTrade    = 6204;

        // The merchant.
        public const int WorldClaimHandoutFromMerchant  = 6301;
        public const int WorldSellToMerchant            = 6302;
        public const int WorldBuyFromMerchant           = 6303;
        public const int WorldBuySecondHandFromMerchant = 6304;

        // Appearance.
        public const int PlayerWearItem          = 5401;
        public const int PlayerTakeOffItem       = 5402;
        public const int WorldWearItem           = 6401;
        public const int WorldTakeOffItem        = 6402;

        // The operators' actions from the LiveOps Dashboard.
        public const int WorldRename           = 6500;

        // Buried treasure.
        public const int WorldBuryTreasure        = 6600;
        public const int WorldRemoveTreasure      = 6602;
        public const int WorldDig                 = 6604;

        // Custody.
        public const int PlayerCheckIn                     = 5800;
        public const int PlayerSetCustodyMirror            = 5802;
        public const int PlayerReleaseFromCustody          = 5803;
        public const int PlayerResolveCheckIn              = 5805;
        public const int PlayerAcceptCheckOut              = 5806;
        public const int WorldCheckOut                     = 6801;
        public const int WorldSetOwnBelongingsInCustody    = 6802;
        public const int WorldCheckOwnBelongingsInCustody  = 6803;
    }
}
