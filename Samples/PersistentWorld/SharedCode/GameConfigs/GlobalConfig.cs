using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Math;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// Global game configuration values (singleton settings, not item libraries). Built from
    /// <c>GameConfigSource/Global.csv</c>, which is written as <c>Member,Value</c> rows rather than as a table.
    /// <para>
    /// A value belongs here when a designer could reasonably want it different and there is exactly one of it;
    /// anything with an id per row belongs in a library.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class GlobalConfig : GameConfigKeyValue<GlobalConfig>
    {
        /// <summary>
        /// The most players that can be in one world at once, allotment owners and visitors together.
        /// The world always keeps room within this limit for every allotment owner, so the limit must be at least the number of
        /// allotments in each map layout.
        /// </summary>
        [MetaMember(1)] public int MaxPlayersPerWorld = 50;

        /// <summary>
        /// The most allotments one player can own in a single world.
        /// </summary>
        [MetaMember(2)] public int MaxAllotmentsPerPlayerPerWorld = 1;

        /// <summary>
        /// The most allotments one player can own across all worlds.
        /// </summary>
        [MetaMember(3)] public int MaxAllotmentsPerPlayer = 5;

        /// <summary>
        /// How fast characters walk, in tiles per second along a row or column. A diagonal step takes about 1.4
        /// times as long (<see cref="WalkTiming"/>).
        /// </summary>
        [MetaMember(4)] public F64 WalkingSpeed = F64.FromInt(4);

        /// <summary>
        /// How long an item stack dropped on open ground lies there before it disappears.
        /// Items on an owned allotment never disappear; a vacant allotment counts as open ground.
        /// </summary>
        [MetaMember(6)] public MetaDuration GroundItemLifetime = MetaDuration.FromMinutes(30);

        /// <summary>
        /// The most item stacks that can lie on the ground in one world at once.
        /// A drop beyond this is refused, and the items stay in the player's inventory.
        /// The limit bounds the size of the world's state, which every client in the world keeps a copy of.
        /// </summary>
        [MetaMember(7)] public int MaxGroundItemsPerWorld = 300;

        /// <summary>What a vacant allotment costs, in coins. The same for every allotment, whatever its size.</summary>
        [MetaMember(8)] public int AllotmentPrice = 15;

        /// <summary>
        /// What an owner gets back, in coins, for selling their allotment to the world. Lower than <see cref="AllotmentPrice"/>,
        /// so that buying and selling again is never a way to make coins.
        /// </summary>
        [MetaMember(9)] public int AllotmentSalePrice = 10;

        /// <summary>
        /// The coin: the item type that the merchant pays and takes, and that an allotment costs.
        /// Code reads it as <see cref="SharedGameConfig.CoinType"/>.
        /// </summary>
        [MetaMember(10)] public MetaConfigId<ItemInfo> CoinItem = MetaConfigId<ItemInfo>.FromKey(ItemTypeId.FromString("coin"));

        // Chat.

        /// <summary>
        /// The longest a chat message can be, in characters as .NET counts them (<c>string.Length</c>), so an emoji counts as two or
        /// more.
        /// </summary>
        [MetaMember(20)] public int ChatMaxMessageLength = 150;

        /// <summary>
        /// How many of its most recent chat messages a world keeps.
        /// These are what a player who arrives sees.
        /// Older messages are dropped as new ones come in, and every client in the world keeps a copy of the ones kept.
        /// </summary>
        [MetaMember(21)] public int ChatRecentMessages = 30;

        /// <summary>
        /// How many chat messages per minute one player can keep sending, over time (the refill rate of the token bucket in
        /// <see cref="ChatRateLimit"/>).
        /// </summary>
        [MetaMember(22)] public int ChatMessagesPerMinute = 15;

        /// <summary>
        /// How many chat messages a player can send in a quick burst, after sending none for a while (the token bucket's size).
        /// </summary>
        [MetaMember(23)] public int ChatBurst = 5;

        // Trading.

        /// <summary>
        /// How long the client keeps a trade's Confirm button disabled after either side changes their goods.
        /// This is so that a tap meant for the old goods doesn't confirm the new ones.
        /// Only the client keeps to it; the world accepts a confirmation of the current revision at any time.
        /// Zero turns it off.
        /// </summary>
        [MetaMember(30)] public MetaDuration TradeConfirmDelay = MetaDuration.FromMilliseconds(1500);

        /// <summary>
        /// How long a player must wait before proposing a trade to the same player again, after their proposal was declined or the
        /// trade was cancelled.
        /// This keeps a player from answering a refusal by proposing again and again.
        /// Zero turns it off.
        /// </summary>
        [MetaMember(31)] public MetaDuration TradeProposalCooldown = MetaDuration.FromSeconds(10);

        /// <summary>
        /// How many item types a trader's "goods" can hold, meaning the items that one side puts into a trade.
        /// This bounds the size of a trade in the world's state, which every client in the world keeps a copy of.
        /// </summary>
        [MetaMember(32)] public int TradeGoodsMaxItemTypes = 16;

        // The merchant. Its prices are in the MerchantPrices sheet.

        /// <summary>
        /// How many coins the merchant's "handout" gives: a small gift of coins, once per <see cref="MerchantHandoutCooldown"/>, to a
        /// player who has almost none (<see cref="MerchantRules.WhyNotClaimHandout"/>).
        /// </summary>
        [MetaMember(40)] public int MerchantHandoutCoins = 20;

        /// <summary>
        /// What counts as "almost no coins" for the handout: a player who has at most this many coins may claim it, whatever else
        /// they have.
        /// It must be below <see cref="MerchantHandoutCoins"/>, so that a player who has just claimed a handout is no longer eligible.
        /// </summary>
        [MetaMember(41)] public int MerchantHandoutMaxCoins = 2;

        /// <summary>How long a player must wait after claiming a handout before they can claim another.</summary>
        [MetaMember(42)] public MetaDuration MerchantHandoutCooldown = MetaDuration.FromHours(24);

        // Farming. What each seed grows into is in the Crops sheet.

        /// <summary>
        /// How many stages a crop is drawn in while it grows, before it is ripe. It is the same for every crop.
        /// The crop's grow time is split into this many equal parts, one for each stage (<see cref="Crop.StageAt"/>).
        /// </summary>
        [MetaMember(50)] public int CropGrowingStages = 3;

        // Buried treasure. What a treasure holds is in the TreasureContents sheet, and the hints are in the TreasureHints sheet.

        /// <summary>
        /// The shortest time from a treasure being found or removed until the world buries the next one.
        /// The world buries the next one after a random time between this and this plus <see cref="TreasureBurialSpread"/>,
        /// and only while no treasure is waiting to be found.
        /// For testing, an operator can give a world an interval of its own in place of this one.
        /// <para>
        /// This is server-only, because only the server reads it (<see cref="TreasureRules.NextBurialDelay"/>).
        /// So this shouldn't be used in shared or client-only code. The client sees only the default value written here.
        /// </para>
        /// </summary>
        [MetaMember(60), ServerOnly] public MetaDuration TreasureBurialInterval = MetaDuration.FromMinutes(50);

        /// <summary>
        /// The most time added at random to <see cref="TreasureBurialInterval"/>. Zero makes the interval exact.
        /// <para>
        /// This is server-only, because only the server reads it (<see cref="TreasureRules.NextBurialDelay"/>).
        /// So this shouldn't be used in shared or client-only code. The client sees only the default value written here.
        /// </para>
        /// </summary>
        [MetaMember(61), ServerOnly] public MetaDuration TreasureBurialSpread = MetaDuration.FromMinutes(20);

        /// <summary>How long a player waits after one dig before the next (<see cref="WorldDig"/>).</summary>
        [MetaMember(62)] public MetaDuration TreasureDigCooldown = MetaDuration.FromSeconds(3);

        /// <summary>
        /// The item type a player must hold to dig. Digging doesn't use it up.
        /// Code reads it as <see cref="SharedGameConfig.ShovelType"/>.
        /// </summary>
        [MetaMember(63)] public MetaConfigId<ItemInfo> ShovelItem = MetaConfigId<ItemInfo>.FromKey(ItemTypeId.FromString("shovel"));

        // The merchant's stock. Which items it sells second-hand, and for how much, is the MerchantPrices sheet.

        /// <summary>
        /// The most items of one type that the merchant's stock in a world holds (<see cref="MerchantStock"/>).
        /// When the stock of a type is full, the merchant still buys more of it, but what doesn't fit isn't stocked.
        /// </summary>
        [MetaMember(70)] public int MerchantStockMax = 20;
    }
}
