using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// Game-specific <see cref="MetaActionResult"/> values. Descriptive names help diagnose failures in logs
    /// and the LiveOps Dashboard.
    /// </summary>
    public static class ActionResults
    {
        public static readonly MetaActionResult InvalidWorldId   = new MetaActionResult(nameof(InvalidWorldId));
        public static readonly MetaActionResult InvalidPlayerId  = new MetaActionResult(nameof(InvalidPlayerId));
        public static readonly MetaActionResult PlayerNotInWorld = new MetaActionResult(nameof(PlayerNotInWorld));
        public static readonly MetaActionResult PlayerAlreadyInWorld = new MetaActionResult(nameof(PlayerAlreadyInWorld));
        public static readonly MetaActionResult InvalidPlayerLimit = new MetaActionResult(nameof(InvalidPlayerLimit));
        public static readonly MetaActionResult InvalidWorldName   = new MetaActionResult(nameof(InvalidWorldName));

        // Why a move was refused.
        public static readonly MetaActionResult MoveDestinationOutsideMap    = new MetaActionResult(nameof(MoveDestinationOutsideMap));
        public static readonly MetaActionResult MoveDestinationBlocked       = new MetaActionResult(nameof(MoveDestinationBlocked));
        public static readonly MetaActionResult MoveDestinationUnreachable   = new MetaActionResult(nameof(MoveDestinationUnreachable));
        public static readonly MetaActionResult MoveDestinationTooFar        = new MetaActionResult(nameof(MoveDestinationTooFar));

        // Why a drop, a pick-up or a development grant was refused.
        public static readonly MetaActionResult UnknownItemType              = new MetaActionResult(nameof(UnknownItemType));
        public static readonly MetaActionResult InvalidItemCount             = new MetaActionResult(nameof(InvalidItemCount));
        public static readonly MetaActionResult NotEnoughItems               = new MetaActionResult(nameof(NotEnoughItems));
        public static readonly MetaActionResult GroundItemNotFound           = new MetaActionResult(nameof(GroundItemNotFound));
        public static readonly MetaActionResult GroundItemOutOfReach         = new MetaActionResult(nameof(GroundItemOutOfReach));
        public static readonly MetaActionResult GroundItemNotYours           = new MetaActionResult(nameof(GroundItemNotYours));
        public static readonly MetaActionResult InventoryFull                = new MetaActionResult(nameof(InventoryFull));
        public static readonly MetaActionResult NoRoomOnGround               = new MetaActionResult(nameof(NoRoomOnGround));

        // Why buying or selling an allotment was refused.
        public static readonly MetaActionResult InvalidAllotment             = new MetaActionResult(nameof(InvalidAllotment));
        public static readonly MetaActionResult NotEnoughCoins               = new MetaActionResult(nameof(NotEnoughCoins));
        public static readonly MetaActionResult AlreadyOwnsAllotmentHere     = new MetaActionResult(nameof(AlreadyOwnsAllotmentHere));
        public static readonly MetaActionResult TooManyAllotments            = new MetaActionResult(nameof(TooManyAllotments));
        public static readonly MetaActionResult NotYourAllotment             = new MetaActionResult(nameof(NotYourAllotment));
        public static readonly MetaActionResult AllotmentTaken               = new MetaActionResult(nameof(AllotmentTaken));
        public static readonly MetaActionResult AllotmentOutOfReach          = new MetaActionResult(nameof(AllotmentOutOfReach));

        // Why planting or harvesting was refused.
        public static readonly MetaActionResult UnknownSeed                  = new MetaActionResult(nameof(UnknownSeed));
        public static readonly MetaActionResult NoCropThere                  = new MetaActionResult(nameof(NoCropThere));
        public static readonly MetaActionResult CropNotRipe                  = new MetaActionResult(nameof(CropNotRipe));
        public static readonly MetaActionResult CropOutOfReach               = new MetaActionResult(nameof(CropOutOfReach));
        public static readonly MetaActionResult NotOnAllotment               = new MetaActionResult(nameof(NotOnAllotment));
        public static readonly MetaActionResult TileNotEmpty                 = new MetaActionResult(nameof(TileNotEmpty));

        // Why a dig, or an action on the treasure, was refused.
        public static readonly MetaActionResult NoShovel                     = new MetaActionResult(nameof(NoShovel));
        public static readonly MetaActionResult DigTooSoon                   = new MetaActionResult(nameof(DigTooSoon));
        public static readonly MetaActionResult CantDigHere                  = new MetaActionResult(nameof(CantDigHere));
        public static readonly MetaActionResult NoTreasure                   = new MetaActionResult(nameof(NoTreasure));
        public static readonly MetaActionResult TreasureAlreadyBuried        = new MetaActionResult(nameof(TreasureAlreadyBuried));
        public static readonly MetaActionResult InvalidTreasure              = new MetaActionResult(nameof(InvalidTreasure));

        // Custody's results:
        // - BelongingsNotInCustody: the world has no belongings of the player's to check out.
        // - BelongingsAway: the player tried to create or join a world, to check in, to change clothes at home, or to ask for the world
        //   list, while some of the player's belongings weren't at home.
        // - CustodyNotCurrent: a custody server action is for a stay of the belongings in a world that isn't the player's current
        //   one, e.g. because the action already ran once.
        // - CheckInNotPending: the world's answer is for a check-in that has already been settled.
        // - InvalidCustodyToken: a check-in has no custody token, or the token is another player's.
        public static readonly MetaActionResult BelongingsNotInCustody       = new MetaActionResult(nameof(BelongingsNotInCustody));
        public static readonly MetaActionResult BelongingsAway               = new MetaActionResult(nameof(BelongingsAway));
        public static readonly MetaActionResult CustodyNotCurrent            = new MetaActionResult(nameof(CustodyNotCurrent));
        public static readonly MetaActionResult CheckInNotPending            = new MetaActionResult(nameof(CheckInNotPending));
        public static readonly MetaActionResult InvalidCustodyToken          = new MetaActionResult(nameof(InvalidCustodyToken));
    }
}
