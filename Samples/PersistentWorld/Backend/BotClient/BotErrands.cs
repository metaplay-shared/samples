using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Game.BotClient
{
    /// <summary>The errands a wandering bot runs now and then (<see cref="BotErrandRunner"/>).</summary>
    public enum BotErrand
    {
        /// <summary>Walk up to another bot and propose a trade to it.</summary>
        Trade,

        /// <summary>Buy an allotment in the world if the bot has none there, then harvest its ripe crops and plant seeds on it.</summary>
        Farm,

        /// <summary>
        /// Walk to the merchant, claim the handout if it is there, sell what is spare, buy a shovel if the bot has none, and buy seeds
        /// when short of them.
        /// </summary>
        Merchant,

        /// <summary>Say something in the world's chat, from a fixed list.</summary>
        Chat,

        /// <summary>
        /// While a treasure that the bot hunts (<see cref="TreasureDecision"/>) waits in the world, walk to the tiles that its hint
        /// points to and dig them, one at a time, with a shovel from the inventory (<see cref="TreasureSearch"/>).
        /// </summary>
        Treasure,
    }

    /// <summary>What a bot does next about the trade it is in (<see cref="BotErrands.NextTradeMove"/>).</summary>
    public enum TradeMove
    {
        /// <summary>Do nothing now: an answer is on its way, it is the other side's turn, or Confirm is still held off.</summary>
        Wait,

        /// <summary>Accept the trade proposed to it (<see cref="WorldRespondToTrade"/>).</summary>
        Accept,

        /// <summary>Put something in its goods (<see cref="WorldSetTradeGoods"/>), once per trade.</summary>
        SetGoods,

        /// <summary>Confirm the trade at its current revision (<see cref="WorldConfirmTrade"/>).</summary>
        Confirm,

        /// <summary>
        /// Cancel the trade (<see cref="WorldCancelTrade"/>), because a proposal has gone unanswered, or the trade has stalled.
        /// </summary>
        Cancel,
    }

    /// <summary>
    /// What a bot has sent about the trade it is in, so that it sends each step only once.
    /// It records whether the bot has accepted, whether it has set its goods, the revision it last confirmed, and whether it has
    /// cancelled.
    /// A trade's "revision" (<see cref="Trade.Revision"/>) goes up by one on each change to either side's goods.
    /// </summary>
    public sealed class TradeMemory
    {
        public int  TradeId           { get; }
        public bool Accepted          { get; set; }
        public bool GoodsSet          { get; set; }

        /// <summary>
        /// The trade's revision when the bot's goods were sent, or 0 if it sent none or the world refused them.
        /// While the trade is still at this revision, the bot takes its goods to be on their way: the goods landing moves the trade to a
        /// new revision.
        /// </summary>
        public int  GoodsRevision     { get; set; }

        /// <summary>The revision that the bot's last confirmation was sent for, or 0.</summary>
        public int  ConfirmedRevision { get; set; }

        public bool Cancelled         { get; set; }

        public TradeMemory(int tradeId)
        {
            TradeId = tradeId;
        }
    }

    /// <summary>
    /// What a bot knows of the treasure waiting in its world (<see cref="BuriedTreasure"/>), as a player who heard the hint and watched
    /// the others dig would know it:
    /// <list type="bullet">
    /// <item>the "plain grass" tiles of the hint's region that the hint's label points to (<see cref="BotErrands.SearchTilesOf"/>);
    /// plain grass is grass that isn't the spawn point (<see cref="BotErrands.IsPlainGrass"/>);</item>
    /// <item>the rest of the region's plain grass;</item>
    /// <item>the tiles that anyone has dug with nothing found (<see cref="WorldDig"/> tells every client);</item>
    /// <item>the tiles that the bot set off to and didn't reach.</item>
    /// </list>
    /// It is made only from what every client sees, never from the server-only <see cref="MapLayoutInfo.TreasureSpots"/>.
    /// There is one per treasure, and the bot starts a new one when the treasure changes.
    /// </summary>
    public sealed class TreasureSearch
    {
        /// <summary>The treasure searched for (<see cref="BuriedTreasure.Id"/>).</summary>
        public int TreasureId { get; }

        /// <summary>The tiles that the hint points to, in reading order.</summary>
        public IReadOnlyList<IntVector2> Hinted { get; }

        /// <summary>
        /// The rest of the region's plain grass, in reading order.
        /// The bot digs these only once every tile that the hint points to is ruled out or unreached.
        /// </summary>
        public IReadOnlyList<IntVector2> Others { get; }

        readonly HashSet<IntVector2> _ruledOut  = new HashSet<IntVector2>();
        readonly HashSet<IntVector2> _unreached = new HashSet<IntVector2>();

        public TreasureSearch(int treasureId, IReadOnlyList<IntVector2> hinted, IReadOnlyList<IntVector2> others)
        {
            TreasureId = treasureId;
            Hinted     = hinted;
            Others     = others;
        }

        /// <summary>
        /// Creates the search for <paramref name="treasure"/> in <paramref name="world"/>, from the treasure's hint label and
        /// region.
        /// </summary>
        public static TreasureSearch For(WorldModel world, BuriedTreasure treasure)
        {
            BotErrands.SearchTilesOf(world.Layout, world.SharedConfig, treasure.Region, treasure.HintLabel, out List<IntVector2> hinted, out List<IntVector2> others);
            return new TreasureSearch(treasure.Id, hinted, others);
        }

        /// <summary>Records that <paramref name="tile"/> was dug, and nothing was there.</summary>
        public void RuleOut(IntVector2 tile) => _ruledOut.Add(tile);

        public bool IsRuledOut(IntVector2 tile) => _ruledOut.Contains(tile);

        /// <summary>
        /// Records that the bot set off to <paramref name="tile"/> and didn't get there, so that it doesn't try that tile again.
        /// </summary>
        public void MarkUnreached(IntVector2 tile) => _unreached.Add(tile);

        /// <summary>
        /// Chooses the tile to dig next, for a bot standing on <paramref name="from"/>.
        /// It chooses one near the bot (<see cref="BotErrands.ChooseDigTile"/>) from the tiles that the hint points to and that are
        /// neither ruled out nor unreached.
        /// If there are none, it chooses from the region's other plain grass in the same way.
        /// Returns false if every tile of the region is ruled out or unreached.
        /// </summary>
        public bool TryChooseTile(IntVector2 from, RandomPCG rnd, out IntVector2 tile)
        {
            List<IntVector2> open = StillOpen(Hinted);
            if (open.Count == 0)
                open = StillOpen(Others);
            tile = open.Count == 0 ? default : BotErrands.ChooseDigTile(open, from, rnd);
            return open.Count > 0;
        }

        List<IntVector2> StillOpen(IReadOnlyList<IntVector2> tiles)
        {
            List<IntVector2> open = new List<IntVector2>();
            foreach (IntVector2 tile in tiles)
            {
                if (!_ruledOut.Contains(tile) && !_unreached.Contains(tile))
                    open.Add(tile);
            }
            return open;
        }
    }

    /// <summary>
    /// What a bot has decided about one treasure (<see cref="BuriedTreasure"/>).
    /// The decision is drawn at random once, when the bot first sees the treasure (<see cref="BotErrands.DecideOnTreasure"/>):
    /// whether the bot hunts the treasure at all, how long after the burial it starts if it does, and whether it says a line about the
    /// treasure as it first sets out after it.
    /// It also records whether the bot has set out yet.
    /// The bot keeps the decision when it leaves the world and comes back, so that the treasure there isn't new to it again.
    /// </summary>
    public sealed class TreasureDecision
    {
        /// <summary>The treasure decided on (<see cref="BuriedTreasure.Id"/>).</summary>
        public int TreasureId { get; }

        /// <summary>Whether the bot hunts the treasure. A bot that doesn't hunt it never searches for it.</summary>
        public bool Hunts { get; }

        /// <summary>
        /// The bot's "search delay": how long after the burial it waits before it starts searching, before the pace divides it
        /// (<see cref="BotErrands.SearchFrom"/>).
        /// It is zero if the bot doesn't hunt the treasure.
        /// </summary>
        public TimeSpan SearchDelay { get; }

        /// <summary>
        /// Whether the bot says a line about the treasure (<see cref="BotErrands.ChooseTreasureLine"/>) as it first sets out after
        /// it.
        /// </summary>
        public bool SaysLine { get; }

        /// <summary>
        /// Whether the bot has set out after the treasure yet.
        /// The line, if any, is said only the first time it sets out.
        /// </summary>
        public bool HasSetOut { get; set; }

        public TreasureDecision(int treasureId, bool hunts, TimeSpan searchDelay, bool saysLine)
        {
            TreasureId  = treasureId;
            Hunts       = hunts;
            SearchDelay = searchDelay;
            SaysLine    = saysLine;
        }
    }

    /// <summary>
    /// The decisions of a bot's errands (<see cref="BotErrand"/>) that depend only on their inputs, kept apart from
    /// <see cref="BotErrandRunner"/> so that they can be unit-tested.
    /// <c>Backend/SharedCode.Tests</c> compiles this file in for that.
    /// The decisions are:
    /// <list type="bullet">
    /// <item>how often each errand comes due;</item>
    /// <item>what the bot keeps so that it can go on farming and digging;</item>
    /// <item>what it sells, buys and trades;</item>
    /// <item>which bot it proposes a trade to, and what it does next in a trade;</item>
    /// <item>which allotment it buys, and where it stands to farm;</item>
    /// <item>whether and when it hunts a treasure, and where it digs for it;</item>
    /// <item>what it says in the chat.</item>
    /// </list>
    /// <para>
    /// <b>Rates.</b> The rates here are for <c>BotBehaviour:ErrandPace</c> 1.
    /// The pace divides the intervals and each bot's search delay for a treasure, but the timeouts don't change with it.
    /// For example, in a local run with 20 bots in one world on the game's own timings, these rates gave, in the first six minutes:
    /// <list type="bullet">
    /// <item>a completed trade every 30 seconds or so, once the bots had harvested something to trade;</item>
    /// <item>a bot at its allotment every few seconds;</item>
    /// <item>a bot at the merchant every 20 seconds or so;</item>
    /// <item>a line of chat every 20 seconds.</item>
    /// </list>
    /// With a treasure buried every two or three minutes, 17 of the bots had a shovel within ten minutes.
    /// In two runs with every bot hunting every treasure from 10 seconds after its burial, the bots found all nine treasures, between
    /// 12 seconds and just under two minutes after each burial.
    /// </para>
    /// <para>
    /// <b>Treasure.</b> A bot looks for treasure the way an attentive player would, from what every client sees: the hint's label and
    /// region, the map's tiles and props, and every dig in the world, which every client hears about.
    /// It works out which tiles the hint points to by the same rule that <c>tools/mark-treasure-tiles.py</c> marks the layouts with
    /// (<see cref="TryGetSeenLabel"/>).
    /// So on a layout marked by that rule, the tiles it finds are exactly the layout's treasure tiles of that label.
    /// It never reads the server-only <see cref="MapLayoutInfo.TreasureSpots"/>.
    /// </para>
    /// </summary>
    public static class BotErrands
    {
        /// <summary>How long between one bot's trade proposals.</summary>
        public static readonly (TimeSpan Min, TimeSpan Max) TradeInterval  = (TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(5));

        /// <summary>How long between one bot's visits to its allotment.</summary>
        public static readonly (TimeSpan Min, TimeSpan Max) FarmInterval   = (TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(3));

        /// <summary>
        /// How long between one bot's visits to the merchant.
        /// A visit also comes due as soon as the handout is there for the bot.
        /// </summary>
        public static readonly (TimeSpan Min, TimeSpan Max) MerchantInterval = (TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5));

        /// <summary>How long between one bot's chat lines.</summary>
        public static readonly (TimeSpan Min, TimeSpan Max) ChatInterval   = (TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(8));

        /// <summary>How long after one search for the treasure ends the bot's next search comes due, if the treasure still waits.</summary>
        public static readonly (TimeSpan Min, TimeSpan Max) TreasureInterval = (TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(3));

        /// <summary>
        /// The range of the bots' search delay: how long a bot that hunts a treasure waits after the burial
        /// (<see cref="BuriedTreasure.BuriedAt"/>, in the world's time) before it starts searching for it.
        /// The pace divides the delay.
        /// Each bot draws a random time in this range for each treasure (<see cref="DecideOnTreasure"/>).
        /// The range is short, because the sample is shown with bots in its worlds, and wide enough that the bots don't all set out
        /// together.
        /// </summary>
        public static readonly (TimeSpan Min, TimeSpan Max) TreasureSearchDelay = (TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20));

        /// <summary>The most tiles a bot digs, or sets off to dig, on one search for the treasure.</summary>
        public const int DigsPerSearch = 8;

        /// <summary>
        /// How many of the nearest tiles a bot chooses its next tile to dig from, at random, so that bots side by side spread out.
        /// </summary>
        public const int DigTileChoices = 3;

        /// <summary>
        /// The probability that a bot that hunts a treasure says a line about it (<see cref="ChooseTreasureLine"/>) as it first sets out
        /// after it.
        /// </summary>
        public const double TreasureChatChance = 0.2;

        /// <summary>How many shovels (<see cref="GlobalConfig.ShovelItem"/>) a bot keeps, to dig with.</summary>
        public const int ShovelsKept = 1;

        /// <summary>
        /// The label that <see cref="TryGetSeenLabel"/> gives to grass next to water, as <c>tools/mark-treasure-tiles.py</c> marks it.
        /// </summary>
        public static readonly TreasureHintId PondLabel = TreasureHintId.FromString("pond");

        /// <summary>
        /// When a bot's first visit to its allotment comes due, after it enters a world.
        /// </summary>
        public static readonly (TimeSpan Min, TimeSpan Max) FirstFarm      = (TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30));

        /// <summary>
        /// The shortest time between two visits to the merchant that the handout makes due.
        /// If the bot can't reach the merchant, this keeps it from trying again on every tick.
        /// </summary>
        public static readonly TimeSpan HandoutVisitSpacing = TimeSpan.FromMinutes(1);

        /// <summary>The longest an errand's walk lasts before the bot gives up on the errand.</summary>
        public static readonly TimeSpan WalkTimeout = TimeSpan.FromSeconds(45);

        /// <summary>
        /// How long a bot that has set off waits for its move to take effect, while its character still stands short of where it is going.
        /// A move takes effect only once it reaches the world's timeline.
        /// After this time, a character standing still has got as far as it will.
        /// </summary>
        public static readonly TimeSpan WalkStartGrace = TimeSpan.FromSeconds(3);

        /// <summary>How long a bot leaves a trade it proposed unanswered before it cancels it.</summary>
        public static readonly TimeSpan ProposalTimeout = TimeSpan.FromSeconds(15);

        /// <summary>
        /// How long a bot stays in a trade under negotiation that hasn't changed (<see cref="Trade.ChangedAt"/>) before it cancels
        /// it.
        /// </summary>
        public static readonly TimeSpan TradeStallTimeout = TimeSpan.FromSeconds(45);

        /// <summary>How long a bot stays in a trade under negotiation in which neither side has any goods before it cancels it.</summary>
        public static readonly TimeSpan EmptyTradeTimeout = TimeSpan.FromSeconds(15);

        /// <summary>
        /// How far from where it stands, in steps, a bot looks for another bot to trade with.
        /// A diagonal step counts as one.
        /// </summary>
        public const int TradeSeekRadius = 12;

        /// <summary>
        /// How soon a bot that has something to trade, but found no bot to trade with, looks again, divided by the pace.
        /// This is instead of waiting for its next trade interval.
        /// </summary>
        public static readonly TimeSpan TradePartnerRetry = TimeSpan.FromSeconds(30);

        /// <summary>
        /// How many times a bot walks up to the bot it means to trade with, if that bot keeps walking away, before it gives up.
        /// </summary>
        public const int MaxTradeApproaches = 3;

        /// <summary>The most seeds a bot plants on one visit to its allotment.</summary>
        public const int PlantsPerVisit = 4;

        /// <summary>
        /// How many seeds of each type a bot keeps.
        /// It gives away (drops, trades or sells) only what it holds beyond this.
        /// </summary>
        public const int SeedsKeptOfEach = 3;

        /// <summary>A bot with an allotment in the world buys seeds at the merchant when it holds fewer than this in all.</summary>
        public const int SeedsToBuyBelow = 3;

        /// <summary>The most seeds a bot buys at once.</summary>
        public const int SeedsBought = 3;

        /// <summary>
        /// How many coins a bot with an allotment in the world keeps, for seeds.
        /// Without an allotment, it keeps an allotment's price instead, to buy one.
        /// </summary>
        public const int CoinsKeptWithAllotment = 10;

        /// <summary>The most of one item type that a bot puts in its goods in a trade.</summary>
        public const int MaxGoodsCount = 3;

        /// <summary>How many of each spare item type a bot keeps back from the merchant, to trade.</summary>
        public const int KeptForTrades = 2;

        /// <summary>The most sales to the merchant on one visit.</summary>
        public const int MaxSalesPerVisit = 6;

        /// <summary>
        /// Player ids below this belong to bots: the SDK reserves the lowest 2^32 ids for bot accounts, and gives players other ids
        /// (<c>Authenticator.NumReservedBotIds</c> on the server).
        /// A bot proposes trades only to bots.
        /// </summary>
        public const ulong BotIdLimit = 1UL << 32;

        /// <summary>
        /// The lines a bot says in the chat, one of them at random.
        /// Each is a message that the chat accepts as it is (<see cref="ChatText.Check"/>).
        /// </summary>
        public static readonly string[] ChatLines =
        {
            "Lovely day in the clearing!",
            "Hello, neighbours!",
            "My carrots are coming along nicely.",
            "Anyone selling pumpkins?",
            "The merchant drives a hard bargain.",
            "Who wants to trade?",
            "Nice hat!",
            "Off to see to my tomatoes.",
            "Has anyone found the treasure yet?",
            "Pink flowers everywhere!",
            "What a harvest!",
            "Mind the pond, it's deep.",
        };

        /// <summary>
        /// The lines a bot may say as it first sets out after a treasure, one of them at random (<see cref="ChooseTreasureLine"/>).
        /// <c>{0}</c> stands for the hint's text (<see cref="TreasureHintInfo.Text"/>), such as "by the water".
        /// </summary>
        public static readonly string[] TreasureLinesWithHint =
        {
            "Treasure {0}? I'm on it!",
            "Off to dig {0}!",
            "A treasure {0}, they say. Shovel ready!",
            "Anyone else digging {0}?",
        };

        /// <summary>
        /// The lines a bot says instead of <see cref="TreasureLinesWithHint"/>, when a line with the hint's text wouldn't be a message that
        /// the chat accepts as it is.
        /// </summary>
        public static readonly string[] TreasureLines =
        {
            "Treasure! Where's my shovel?",
            "Off to dig for that treasure!",
            "That treasure is as good as mine.",
        };

        /// <summary>Returns whether <paramref name="playerId"/> is a bot's player (<see cref="BotIdLimit"/>).</summary>
        public static bool IsBot(EntityId playerId) => playerId.IsOfKind(EntityKindCore.Player) && playerId.Value < BotIdLimit;

        /// <summary>
        /// Returns when an errand with <paramref name="interval"/> next comes due after <paramref name="now"/>: after a random time in the
        /// interval, divided by <paramref name="pace"/>.
        /// For example, at pace 2, an interval of 1 to 3 minutes gives a wait of 30 to 90 seconds.
        /// </summary>
        public static DateTime NextDue(DateTime now, (TimeSpan Min, TimeSpan Max) interval, double pace, RandomPCG rnd)
            => now + Within(interval, rnd) / pace;

        /// <summary>Returns a random time in <paramref name="range"/>.</summary>
        static TimeSpan Within((TimeSpan Min, TimeSpan Max) range, RandomPCG rnd) => range.Min + (range.Max - range.Min) * rnd.NextDouble();

        /// <summary>
        /// Returns when <paramref name="errand"/> first comes due after the bot enters a world at <paramref name="now"/>, divided by the
        /// pace.
        /// The first visit to the allotment comes soon (<see cref="FirstFarm"/>).
        /// The other errands come due anywhere from a tenth of their longest interval to all of it, so that bots that arrive together
        /// don't run their errands together.
        /// </summary>
        public static DateTime FirstDue(BotErrand errand, DateTime now, double pace, RandomPCG rnd)
        {
            if (errand == BotErrand.Farm)
                return NextDue(now, FirstFarm, pace, rnd);
            TimeSpan longest = IntervalOf(errand).Max;
            return NextDue(now, (longest * 0.1, longest), pace, rnd);
        }

        /// <summary>Returns the interval between one bot's runs of <paramref name="errand"/>.</summary>
        public static (TimeSpan Min, TimeSpan Max) IntervalOf(BotErrand errand) => errand switch
        {
            BotErrand.Trade    => TradeInterval,
            BotErrand.Farm     => FarmInterval,
            BotErrand.Merchant => MerchantInterval,
            BotErrand.Treasure => TreasureInterval,
            _                  => ChatInterval,
        };

        /// <summary>
        /// Returns how many items of <paramref name="type"/> a bot keeps so that it can go on farming and digging:
        /// <list type="bullet">
        /// <item><see cref="SeedsKeptOfEach"/> of each seed, meaning each item type that has a crop;</item>
        /// <item><see cref="ShovelsKept"/> shovel;</item>
        /// <item>of coins, an allotment's price while the bot has no allotment in the world (<paramref name="ownsAllotmentHere"/>), so that
        /// it can buy one, and otherwise <see cref="CoinsKeptWithAllotment"/>, for seeds;</item>
        /// <item>none of anything else.</item>
        /// </list>
        /// </summary>
        public static int KeptOf(ItemTypeId type, SharedGameConfig config, bool ownsAllotmentHere)
        {
            if (type == config.CoinType.Id)
                return ownsAllotmentHere ? CoinsKeptWithAllotment : config.Global.AllotmentPrice;
            if (type == config.ShovelType.Id)
                return ShovelsKept;
            return config.Crops.ContainsKey(type) ? SeedsKeptOfEach : 0;
        }

        /// <summary>
        /// Returns the part of <paramref name="inventory"/> that a bot may give away (drop, trade, or sell to the
        /// merchant) without getting stuck: what it holds beyond what it keeps (<see cref="KeptOf"/>).
        /// </summary>
        public static Inventory Spare(Inventory inventory, SharedGameConfig config, bool ownsAllotmentHere)
        {
            Inventory spare = new Inventory();
            foreach ((ItemTypeId type, int count) in inventory.Items)
            {
                int beyond = count - KeptOf(type, config, ownsAllotmentHere);
                if (beyond > 0)
                    spare.Add(type, beyond);
            }
            return spare;
        }

        /// <summary>
        /// Chooses what a bot sells the merchant next, from <paramref name="spare"/> (<see cref="Spare"/>).
        /// It picks the first item type, in the config's order, that the merchant buys and that the bot has more than
        /// <see cref="KeptForTrades"/> of.
        /// It sells all it has beyond those, but no more than makes a payment of <see cref="Inventory.MaxCount"/> coins.
        /// Returns false if there is nothing to sell.
        /// </summary>
        public static bool TryChooseSale(Inventory spare, SharedGameConfig config, out ItemTypeId type, out int count)
        {
            foreach (ItemInfo item in config.Items.Values)
            {
                int beyond = spare.Items.GetValueOrDefault(item.Id) - KeptForTrades;
                if (beyond > 0 && config.MerchantPrices.TryGetValue(item.Id, out MerchantPriceInfo prices) && prices.SellPrice is int sellPrice)
                {
                    type  = item.Id;
                    count = (int)Math.Min(beyond, Inventory.MaxCount / sellPrice);
                    return true;
                }
            }
            type  = null;
            count = 0;
            return false;
        }

        /// <summary>
        /// Chooses the seeds that a bot buys from the merchant, given its <paramref name="inventory"/>.
        /// It buys only if it has an allotment in the world (<paramref name="ownsAllotmentHere"/>) and fewer than
        /// <see cref="SeedsToBuyBelow"/> seeds in all.
        /// It picks a random seed (an item type that has a crop) that the merchant sells and that the bot can pay for, and buys up to
        /// <see cref="SeedsBought"/> of it, as many as its coins pay for.
        /// Returns false if the bot needs no seeds, or can't pay for any.
        /// </summary>
        public static bool TryChooseSeedPurchase(Inventory inventory, SharedGameConfig config, bool ownsAllotmentHere, RandomPCG rnd, out ItemTypeId seed, out int count)
        {
            seed  = null;
            count = 0;
            if (!ownsAllotmentHere || SeedsHeld(inventory, config) >= SeedsToBuyBelow)
                return false;

            int                     coins      = inventory.Items.GetValueOrDefault(config.CoinType.Id);
            List<MerchantPriceInfo> affordable = new List<MerchantPriceInfo>();
            foreach (ItemInfo item in config.Items.Values)
            {
                if (config.Crops.ContainsKey(item.Id) && config.MerchantPrices.TryGetValue(item.Id, out MerchantPriceInfo prices)
                    && prices.BuyPrice is int buyPrice && buyPrice <= coins)
                {
                    affordable.Add(prices);
                }
            }
            if (affordable.Count == 0)
                return false;

            MerchantPriceInfo chosen = affordable[rnd.NextInt(affordable.Count)];
            seed  = chosen.ConfigKey;
            count = Math.Min(SeedsBought, coins / chosen.BuyPrice.Value);
            return true;
        }

        /// <summary>
        /// Chooses whether a bot buys a shovel (<see cref="GlobalConfig.ShovelItem"/>) from the merchant, given its
        /// <paramref name="inventory"/>.
        /// It buys one if it holds none, the merchant sells shovels, and its spare coins pay for one (<see cref="Spare"/>, which keeps
        /// the coins that farming needs).
        /// Returns false otherwise.
        /// </summary>
        public static bool TryChooseShovelPurchase(Inventory inventory, SharedGameConfig config, bool ownsAllotmentHere, out ItemTypeId shovel)
        {
            shovel = config.ShovelType.Id;
            // The config build gives every item type but the coin a row in the merchant's prices, so the shovel has one.
            return config.MerchantPrices[shovel].BuyPrice is int price && !inventory.Has(shovel, 1)
                && Spare(inventory, config, ownsAllotmentHere).Items.GetValueOrDefault(config.CoinType.Id) >= price;
        }

        /// <summary>Returns how many seeds, meaning items of the types that have a crop, <paramref name="inventory"/> holds in all.</summary>
        public static int SeedsHeld(Inventory inventory, SharedGameConfig config)
        {
            int seeds = 0;
            foreach ((ItemTypeId type, int count) in inventory.Items)
            {
                if (config.Crops.ContainsKey(type))
                    seeds += count;
            }
            return seeds;
        }

        /// <summary>
        /// Returns a seed from <paramref name="inventory"/> to plant: a random item type that the bot holds and that has a crop, or null
        /// if it holds none.
        /// </summary>
        public static ItemTypeId TryChooseSeedToPlant(Inventory inventory, SharedGameConfig config, RandomPCG rnd)
        {
            List<ItemTypeId> seeds = new List<ItemTypeId>();
            foreach ((ItemTypeId type, int count) in inventory.Items)
            {
                if (count > 0 && config.Crops.ContainsKey(type))
                    seeds.Add(type);
            }
            return seeds.Count == 0 ? null : seeds[rnd.NextInt(seeds.Count)];
        }

        /// <summary>
        /// Chooses a bot's goods in a trade, from <paramref name="spare"/> (<see cref="Spare"/>): a random item type, and from one to
        /// <see cref="MaxGoodsCount"/> of it, but no more than is spare.
        /// Returns no goods if nothing is spare.
        /// </summary>
        public static ItemBundle ChooseGoods(Inventory spare, RandomPCG rnd)
        {
            if (spare.Items.Count == 0)
                return new ItemBundle(new MetaDictionary<ItemTypeId, int>());
            List<ItemTypeId> types = new List<ItemTypeId>(spare.Items.Keys);
            ItemTypeId       type  = types[rnd.NextInt(types.Count)];
            int              count = rnd.NextIntMinMax(1, Math.Min(MaxGoodsCount, spare.Items.GetValueOrDefault(type)) + 1);
            return new ItemBundle(new MetaDictionary<ItemTypeId, int> { [type] = count });
        }

        /// <summary>
        /// Decides what a bot (<paramref name="playerId"/>) does next in <paramref name="trade"/>, at the world's time
        /// <paramref name="at"/>, given what it has sent so far (<paramref name="memory"/>):
        /// <list type="bullet">
        /// <item>It accepts every proposal made to it.</item>
        /// <item>It cancels a proposal of its own that is left unanswered for <see cref="ProposalTimeout"/>, a trade under negotiation
        /// that hasn't changed for <see cref="TradeStallTimeout"/>, and one in which neither side has any goods after
        /// <see cref="EmptyTradeTimeout"/>.</item>
        /// <item>It sets its goods once.</item>
        /// <item>It confirms the trade as it is now, once its goods have reached the world, once Confirm is no longer held off after the
        /// last change (<see cref="Trade.ConfirmableFrom"/>, as in the web client), and unless both sides' goods are empty.
        /// Every change to either side's goods makes a new revision, so the bot confirms again after each change.</item>
        /// <item>Otherwise it waits.</item>
        /// </list>
        /// </summary>
        public static TradeMove NextTradeMove(WorldModel world, Trade trade, EntityId playerId, TradeMemory memory, MetaTime at)
        {
            if (memory.Cancelled)
                return TradeMove.Wait;

            if (trade.Phase == TradePhase.Proposed)
            {
                if (trade.Partner.PlayerId == playerId)
                    return memory.Accepted ? TradeMove.Wait : TradeMove.Accept;
                return at >= trade.ChangedAt + MetaDuration.FromMilliseconds((long)ProposalTimeout.TotalMilliseconds) ? TradeMove.Cancel : TradeMove.Wait;
            }

            if (at >= trade.ChangedAt + MetaDuration.FromMilliseconds((long)TradeStallTimeout.TotalMilliseconds))
                return TradeMove.Cancel;
            if (!memory.GoodsSet)
                return TradeMove.SetGoods;
            if (memory.GoodsRevision != 0 && trade.Revision == memory.GoodsRevision)
                return TradeMove.Wait;

            TradeSide mine   = trade.TryGetSideOf(playerId);
            TradeSide theirs = trade.TryGetOtherSideOf(playerId);
            if (mine.Goods.Items.Count == 0 && theirs.Goods.Items.Count == 0)
                return at >= trade.ChangedAt + MetaDuration.FromMilliseconds((long)EmptyTradeTimeout.TotalMilliseconds) ? TradeMove.Cancel : TradeMove.Wait;
            if (trade.HasConfirmed(mine) || memory.ConfirmedRevision == trade.Revision)
                return TradeMove.Wait;
            if (at < trade.ConfirmableFrom(world.SharedConfig))
                return TradeMove.Wait;
            return TradeMove.Confirm;
        }

        /// <summary>
        /// Chooses the bot that a bot standing on <paramref name="from"/> proposes a trade to, or returns null if there is none.
        /// It is the nearest other bot within <paramref name="radius"/> steps (a diagonal step counts as one) that is standing still,
        /// isn't away and isn't in a trade, and that <paramref name="playerId"/> isn't on a proposal cooldown for
        /// (<see cref="WorldTrades.IsInCooldown"/>).
        /// A tie goes to the lowest player id.
        /// </summary>
        public static WorldCharacter ChooseTradePartner(WorldModel world, EntityId playerId, IntVector2 from, int radius, MetaTime at)
        {
            WorldCharacter best      = null;
            int            bestSteps = int.MaxValue;
            foreach (WorldCharacter other in world.Characters.Values)
            {
                if (!IsTradePartner(world, playerId, other, at))
                    continue;
                int steps = StepsBetween(from, world.GetPose(other, at).Tile);
                if (steps > radius)
                    continue;
                if (steps < bestSteps || (steps == bestSteps && other.PlayerId.CompareTo(best.PlayerId) < 0))
                {
                    best      = other;
                    bestSteps = steps;
                }
            }
            return best;
        }

        /// <summary>
        /// Returns whether <paramref name="playerId"/> would propose a trade to <paramref name="other"/> now, regardless of where the other
        /// stands.
        /// It would if the other is another bot that is standing still, not away and in no trade, and that <paramref name="playerId"/>
        /// isn't on a proposal cooldown for.
        /// </summary>
        public static bool IsTradePartner(WorldModel world, EntityId playerId, WorldCharacter other, MetaTime at)
            => other.PlayerId != playerId && IsBot(other.PlayerId) && !other.IsAway && world.Trades.TryGetTradeOf(other.PlayerId) == null
            && !world.GetPose(other, at).IsMoving && !world.Trades.IsInCooldown(playerId, other.PlayerId, at);

        /// <summary>
        /// Chooses the allotment that a bot with no allotment in the world buys, and the tile of it to walk to.
        /// It is the vacant allotment with a tile nearest to <paramref name="from"/>, in steps (a diagonal step counts as one); among
        /// equals, the first tile in reading order.
        /// The bot buys only if it owns none in this world, owns fewer than <see cref="GlobalConfig.MaxAllotmentsPerPlayer"/> in all,
        /// holds the price, and more than half of the world's allotments are vacant, so that the bots leave room for players.
        /// Returns false otherwise.
        /// </summary>
        public static bool TryChooseAllotmentToBuy(WorldModel world, EntityId playerId, Belongings inCustody, IntVector2 from, out AllotmentId allotment, out IntVector2 tile)
        {
            allotment = null;
            tile      = default;
            GlobalConfig global = world.SharedConfig.Global;
            if (world.OwnsAllotment(playerId) || inCustody.Allotments.Count >= global.MaxAllotmentsPerPlayer
                || !inCustody.Inventory.Has(world.SharedConfig.CoinType.Id, global.AllotmentPrice)
                || world.GetNumVacantAllotments() * 2 <= world.Layout.AllotmentCount)
                return false;

            MapLayoutInfo layout    = world.Layout;
            int           bestSteps = int.MaxValue;
            for (int y = 0; y < layout.Height; y++)
            {
                for (int x = 0; x < layout.Width; x++)
                {
                    IntVector2  candidate = new IntVector2(x, y);
                    AllotmentId here      = layout.TryGetAllotmentAt(candidate);
                    if (here == null || world.TryGetAllotmentOwner(here) != EntityId.None)
                        continue;
                    int steps = StepsBetween(from, candidate);
                    if (steps < bestSteps)
                    {
                        allotment = here;
                        tile      = candidate;
                        bestSteps = steps;
                    }
                }
            }
            return allotment != null;
        }

        /// <summary>
        /// Chooses where a bot stands to farm its allotments in the world: the tile of its own allotments from which it reaches the most
        /// work, and among equals, the one nearest to <paramref name="from"/>.
        /// The work is its ripe crops in reach, and the empty tiles in reach that it may plant on, counting at most
        /// <paramref name="plantsWanted"/> of those.
        /// Reach is a tile and the eight around it (<see cref="CropRules.IsWithinReach"/>).
        /// Returns false if there is nothing to do: no allotment, or nothing ripe and nothing to plant.
        /// </summary>
        public static bool TryChooseFarmSpot(WorldModel world, EntityId playerId, IntVector2 from, int plantsWanted, MetaTime at, out IntVector2 spot)
        {
            spot = default;
            MapLayoutInfo layout    = world.Layout;
            int           bestWork  = 0;
            int           bestSteps = int.MaxValue;
            for (int y = 0; y < layout.Height; y++)
            {
                for (int x = 0; x < layout.Width; x++)
                {
                    IntVector2 tile = new IntVector2(x, y);
                    if (world.TryGetOwnerOfAllotmentAt(tile) != playerId)
                        continue;
                    int work  = WorkInReach(world, playerId, tile, plantsWanted, at);
                    int steps = StepsBetween(from, tile);
                    if (work > bestWork || (work == bestWork && work > 0 && steps < bestSteps))
                    {
                        spot      = tile;
                        bestWork  = work;
                        bestSteps = steps;
                    }
                }
            }
            return bestWork > 0;
        }

        /// <summary>
        /// Returns how much work <paramref name="playerId"/> has in reach of <paramref name="tile"/>: its ripe crops, plus the empty tiles
        /// of its own allotments that it may plant on, counting at most <paramref name="plantsWanted"/> of those.
        /// </summary>
        static int WorkInReach(WorldModel world, EntityId playerId, IntVector2 tile, int plantsWanted, MetaTime at)
        {
            int ripe      = 0;
            int plantable = 0;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    IntVector2 near = tile + new IntVector2(dx, dy);
                    if (world.TryGetOwnerOfAllotmentAt(near) != playerId)
                        continue;
                    Crop crop = world.Crops.GetValueOrDefault(near);
                    if (crop == null)
                        plantable++;
                    else if (crop.IsRipe(at))
                        ripe++;
                }
            }
            return ripe + Math.Min(plantable, plantsWanted);
        }

        /// <summary>
        /// Chooses a tile to stand on at the merchant: a random walkable tile beside it (<see cref="MapLayoutInfo.IsNearMerchant"/>), so that
        /// the bots spread around the merchant.
        /// Returns false if the layout has none.
        /// </summary>
        public static bool TryChooseTileNearMerchant(MapLayoutInfo layout, RandomPCG rnd, out IntVector2 tile)
        {
            List<IntVector2> beside = new List<IntVector2>();
            for (int y = layout.Merchant.Y - 1; y <= layout.Merchant.Y + MapLayoutInfo.MerchantSize; y++)
            {
                for (int x = layout.Merchant.X - 1; x <= layout.Merchant.X + MapLayoutInfo.MerchantSize; x++)
                {
                    IntVector2 candidate = new IntVector2(x, y);
                    if (layout.IsWalkable(candidate))
                        beside.Add(candidate);
                }
            }
            tile = beside.Count == 0 ? default : beside[rnd.NextInt(beside.Count)];
            return beside.Count > 0;
        }

        /// <summary>
        /// Returns whether a bot (<paramref name="playerId"/>) has anything to do at the merchant:
        /// <list type="bullet">
        /// <item>the handout is there for it, wherever the bot stands (<see cref="IsHandoutThere"/>);</item>
        /// <item>it has something spare that the merchant buys;</item>
        /// <item>it wants a shovel and can pay for one (<see cref="TryChooseShovelPurchase"/>);</item>
        /// <item>or it wants seeds and can pay for them (<see cref="TryChooseSeedPurchase"/>).</item>
        /// </list>
        /// </summary>
        public static bool HasMerchantBusiness(WorldModel world, EntityId playerId, Belongings inCustody, RandomPCG rnd)
        {
            if (IsHandoutThere(world, playerId))
                return true;
            bool ownsAllotmentHere = world.OwnsAllotment(playerId);
            return TryChooseSale(Spare(inCustody.Inventory, world.SharedConfig, ownsAllotmentHere), world.SharedConfig, out _, out _)
                || TryChooseShovelPurchase(inCustody.Inventory, world.SharedConfig, ownsAllotmentHere, out _)
                || TryChooseSeedPurchase(inCustody.Inventory, world.SharedConfig, ownsAllotmentHere, rnd, out _, out _);
        }

        /// <summary>
        /// Returns whether the merchant's handout is there for <paramref name="playerId"/>, apart from the player not being at the
        /// merchant: <see cref="MerchantRules.WhyNotClaimHandout"/> finds nothing against the claim but the distance.
        /// </summary>
        public static bool IsHandoutThere(WorldModel world, EntityId playerId)
        {
            MetaActionResult handout = MerchantRules.WhyNotClaimHandout(world, playerId);
            return handout.IsSuccess || handout == MerchantResults.NotNearMerchant;
        }

        /// <summary>
        /// Draws what a bot decides about the treasure <paramref name="treasureId"/> as it first sees it.
        /// The bot hunts the treasure with the probability <paramref name="huntChance"/> (<c>BotBehaviour:TreasureHuntChance</c>).
        /// If it does, its search delay is a random time in <see cref="TreasureSearchDelay"/>, and it says a line as it first sets out
        /// with the probability <see cref="TreasureChatChance"/>.
        /// </summary>
        public static TreasureDecision DecideOnTreasure(int treasureId, double huntChance, RandomPCG rnd)
        {
            if (!(rnd.NextDouble() < huntChance))
                return new TreasureDecision(treasureId, hunts: false, TimeSpan.Zero, saysLine: false);
            TimeSpan searchDelay = Within(TreasureSearchDelay, rnd);
            return new TreasureDecision(treasureId, hunts: true, searchDelay, saysLine: rnd.NextDouble() < TreasureChatChance);
        }

        /// <summary>
        /// Returns when a bot starts searching for <paramref name="treasure"/>: its <paramref name="searchDelay"/>, divided by
        /// <paramref name="pace"/>, after the burial.
        /// </summary>
        public static MetaTime SearchFrom(BuriedTreasure treasure, TimeSpan searchDelay, double pace)
            => treasure.BuriedAt + MetaDuration.FromMilliseconds((long)(searchDelay.TotalMilliseconds / pace));

        /// <summary>
        /// Returns whether a bot may search for the treasure waiting in <paramref name="world"/>, at the world's time
        /// <paramref name="at"/>.
        /// It may if a treasure is waiting, the treasure is the one that <paramref name="decision"/> is about, the bot hunts it, its
        /// search delay is over (<see cref="SearchFrom"/>), and the bot's belongings (<paramref name="inCustody"/>) include a shovel.
        /// </summary>
        public static bool MaySearch(WorldModel world, TreasureDecision decision, Belongings inCustody, MetaTime at, double pace)
            => world.Treasure.Buried is BuriedTreasure treasure && treasure.Id == decision.TreasureId && decision.Hunts
            && at >= SearchFrom(treasure, decision.SearchDelay, pace) && inCustody.Inventory.Has(world.SharedConfig.ShovelType.Id, 1);

        /// <summary>
        /// Returns the hint of the prop covering each tile, for the props that <paramref name="layout"/> places and whose
        /// <see cref="PropInfo"/> has a hint (<see cref="PropInfo.Hint"/>), such as a boulder's "next to a rock".
        /// Every client has both the layout and the props config.
        /// </summary>
        public static Dictionary<IntVector2, TreasureHintId> PropHintsOf(MapLayoutInfo layout, SharedGameConfig config)
        {
            Dictionary<IntVector2, TreasureHintId> hints = new Dictionary<IntVector2, TreasureHintId>();
            foreach (PlacedProp placed in layout.Props)
            {
                PropInfo prop = placed.Prop.GetItem(config);
                if (prop.Hint == null)
                    continue;
                TreasureHintId hint = prop.Hint.GetItem(config).Label;
                for (int dy = 0; dy < prop.Height; dy++)
                {
                    for (int dx = 0; dx < prop.Width; dx++)
                        hints.TryAdd(placed.Tile + new IntVector2(dx, dy), hint);
                }
            }
            return hints;
        }

        /// <summary>
        /// Returns whether <paramref name="tile"/> is "plain grass": a <see cref="MapTile.Grass"/> tile that isn't the spawn point.
        /// Only plain grass can hide a treasure.
        /// </summary>
        public static bool IsPlainGrass(MapLayoutInfo layout, IntVector2 tile)
            => layout.IsWithinMap(tile) && layout.TileAt(tile) == MapTile.Grass && tile != layout.Spawn;

        /// <summary>
        /// Returns the hint label that a player looking at the map would give <paramref name="tile"/>, by the rule that
        /// <c>tools/mark-treasure-tiles.py</c> marks the layouts' treasure tiles with.
        /// For plain grass (<see cref="IsPlainGrass"/>), the label is the first of these that applies:
        /// <list type="number">
        /// <item><see cref="PondLabel"/>, if water is among its eight neighbours;</item>
        /// <item>the hint of the first hinted prop among them, reading the 3 × 3 square around the tile row by row
        /// (<paramref name="propHints"/>, from <see cref="PropHintsOf"/>).</item>
        /// </list>
        /// Returns null for any other tile, and for plain grass with neither of these around it.
        /// </summary>
        public static TreasureHintId TryGetSeenLabel(MapLayoutInfo layout, IReadOnlyDictionary<IntVector2, TreasureHintId> propHints, IntVector2 tile)
        {
            if (!IsPlainGrass(layout, tile))
                return null;
            bool           water    = false;
            TreasureHintId propHint = null;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    IntVector2 next = tile + new IntVector2(dx, dy);
                    if ((dx == 0 && dy == 0) || !layout.IsWithinMap(next))
                        continue;
                    water |= layout.TileAt(next) == MapTile.Water;
                    if (propHints.TryGetValue(next, out TreasureHintId hint))
                        propHint ??= hint;
                }
            }
            return water ? PondLabel : propHint;
        }

        /// <summary>
        /// Splits the plain grass of <paramref name="region"/> (<see cref="MapLayoutInfo.TreasureRegionOf"/>, <see cref="IsPlainGrass"/>) into two
        /// lists, each in reading order: <paramref name="hinted"/>, the tiles that a hint labelled <paramref name="label"/> points to
        /// (<see cref="TryGetSeenLabel"/>), and <paramref name="others"/>, the rest.
        /// For a label that the rule never gives, every tile is in <paramref name="others"/>.
        /// </summary>
        public static void SearchTilesOf(MapLayoutInfo layout, SharedGameConfig config, TreasureRegion region, TreasureHintId label, out List<IntVector2> hinted, out List<IntVector2> others)
        {
            Dictionary<IntVector2, TreasureHintId> propHints = PropHintsOf(layout, config);
            hinted = new List<IntVector2>();
            others = new List<IntVector2>();
            for (int y = 0; y < layout.Height; y++)
            {
                for (int x = 0; x < layout.Width; x++)
                {
                    IntVector2 tile = new IntVector2(x, y);
                    if (!IsPlainGrass(layout, tile) || layout.TreasureRegionOf(tile) != region)
                        continue;
                    if (label != null && TryGetSeenLabel(layout, propHints, tile) == label)
                        hinted.Add(tile);
                    else
                        others.Add(tile);
                }
            }
        }

        /// <summary>
        /// Chooses the tile of <paramref name="tiles"/> that a bot standing on <paramref name="from"/> digs next: one of the
        /// <see cref="DigTileChoices"/> nearest tiles, at random.
        /// Distance is in steps, where a diagonal step counts as one, and among equals, the earlier tile in <paramref name="tiles"/>
        /// counts as nearer.
        /// <paramref name="tiles"/> must not be empty.
        /// </summary>
        public static IntVector2 ChooseDigTile(IReadOnlyList<IntVector2> tiles, IntVector2 from, RandomPCG rnd)
        {
            List<(int Steps, int Index)> nearest = new List<(int, int)>();
            for (int ndx = 0; ndx < tiles.Count; ndx++)
                nearest.Add((StepsBetween(from, tiles[ndx]), ndx));
            nearest.Sort();
            return tiles[nearest[rnd.NextInt(Math.Min(DigTileChoices, nearest.Count))].Index];
        }

        /// <summary>
        /// Chooses a line to say as a bot sets out after a treasure whose hint reads <paramref name="hintText"/>, which is null if the
        /// config has no text for the hint.
        /// The line is one of <see cref="TreasureLinesWithHint"/> with the hint's text, at random, if that makes a message that the chat
        /// accepts as it is (<see cref="ChatText.Check"/>, at most <paramref name="maxLength"/> long).
        /// Otherwise it is one of <see cref="TreasureLines"/>.
        /// </summary>
        public static string ChooseTreasureLine(string hintText, int maxLength, RandomPCG rnd)
        {
            if (!string.IsNullOrEmpty(hintText))
            {
                string line = string.Format(CultureInfo.InvariantCulture, TreasureLinesWithHint[rnd.NextInt(TreasureLinesWithHint.Length)], hintText);
                if (ChatText.Check(line, maxLength) == ChatRefusal.None)
                    return line;
            }
            return TreasureLines[rnd.NextInt(TreasureLines.Length)];
        }

        /// <summary>Returns a random line to say in the chat, from <see cref="ChatLines"/>.</summary>
        public static string ChooseChatLine(RandomPCG rnd) => ChatLines[rnd.NextInt(ChatLines.Length)];

        /// <summary>Returns how many steps apart two tiles are, where a diagonal step counts as one.</summary>
        static int StepsBetween(IntVector2 a, IntVector2 b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }
}
