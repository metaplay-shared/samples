using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.BotClient
{
    /// <summary>
    /// What a <see cref="BotErrandRunner"/> has its bot do.
    /// The bot client sends the moves, actions and chat messages to the server.
    /// </summary>
    public interface IErrandBot
    {
        /// <summary>Sends the character to walk to <paramref name="destination"/> (<see cref="WorldMoveCharacter"/>).</summary>
        void Move(IntVector2 destination);

        /// <summary>Sends <paramref name="action"/> to the world, as the web client sends a player's actions.</summary>
        void Send(WorldClientAction action);

        /// <summary>Sends a chat message to the world, as the web client sends one (<see cref="WorldSendChat"/>).</summary>
        void SendChat(string text);

        /// <summary>Counts into the bot's tallies (<see cref="BotItemTallies.Count"/>).</summary>
        void Count(Action<BotItemTallies> change);
    }

    /// <summary>
    /// Runs a wandering bot's "errands" (<see cref="BotErrand"/>): trading, farming, visiting the merchant, chatting and digging for
    /// treasure, now and then between its walks.
    /// Each errand sends what the web client sends for it: world actions on the bot's belongings, which the world has in custody while
    /// the bot is in it (<see cref="CustodyRules"/>), or for the chat, a chat message (<see cref="WorldSendChat"/>).
    /// <list type="bullet">
    /// <item>The bot calls <see cref="Tick"/> on each tick.</item>
    /// <item>The bot's world client passes on what the world made of the bot's own actions, and every dig in the world, through the
    /// world model's client listener (<see cref="IWorldModelClientListener"/>).</item>
    /// <item>This class decides what to do, with <see cref="BotErrands"/>, and has the bot act through <see cref="IErrandBot"/>.</item>
    /// </list>
    /// <para>
    /// <b>Running an errand.</b> Each errand comes due at its own rate (<see cref="BotErrands"/>), divided by
    /// <c>BotBehaviour:ErrandPace</c>.
    /// Only the errands that <c>BotBehaviour:Errands</c> lists come due.
    /// An errand that comes due waits while another errand is under way, and while the bot walks to a stack or has a drop on its way
    /// (<c>mayStart</c>).
    /// The farm, merchant and trade errands walk the character to where it needs to be, and then send their actions one at a time,
    /// each after the world has answered the last one, by running it or refusing it.
    /// If a walk is refused, or isn't over within <see cref="BotErrands.WalkTimeout"/>, the errand ends.
    /// Chat needs no walk: a line that is due is said at once, within the chat's rate limit as the client keeps it
    /// (<see cref="ChatRateLimit"/>).
    /// While an errand or a trade controls the character (<see cref="HasTheCharacter"/>), the bot doesn't walk on its own.
    /// While either is under way, or an errand's action awaits its answer (<see cref="IsBusy"/>), the bot doesn't drop.
    /// </para>
    /// <para>
    /// <b>Treasure.</b> When the bot first sees a treasure in the world, it decides once (<see cref="BotErrands.DecideOnTreasure"/>):
    /// whether it hunts the treasure (<c>BotBehaviour:TreasureHuntChance</c>), its own "search delay", i.e. how long after the burial
    /// it waits before it starts searching, and whether it will mention the treasure in the chat.
    /// It keeps that decision for as long as it runs, across <see cref="Stop"/> and <see cref="Start"/>.
    /// It leaves alone a treasure that it doesn't hunt. For a treasure that it hunts:
    /// <list type="bullet">
    /// <item>Once its search delay is over (<see cref="BotErrands.SearchFrom"/>), and while the bot holds a shovel, the treasure errand
    /// comes due like the others, and again <see cref="BotErrands.TreasureInterval"/> after each search ends.</item>
    /// <item>A search walks to a tile that the hint points to (<see cref="TreasureSearch"/>), and digs it once the dig's cooldown
    /// allows.
    /// Then it goes on to the next tile, up to <see cref="BotErrands.DigsPerSearch"/> tiles, each after the last dig's answer.</item>
    /// <item>A tile that the bot doesn't reach is left out, and the search goes on to the next one.
    /// It does the same when someone else digs its tile first.</item>
    /// <item>The search ends early when the treasure is gone, because anyone found it or it was removed.</item>
    /// <item>Every dig that finds nothing, by anyone, rules its tile out for the bot.</item>
    /// <item>The first time the bot sets out after a treasure, it says so in the chat if it decided to
    /// (<see cref="BotErrands.TreasureChatChance"/>).</item>
    /// </list>
    /// The merchant errand buys the shovel (<see cref="BotErrands.TryChooseShovelPurchase"/>), whether or not the bot hunts the treasure
    /// that is waiting.
    /// </para>
    /// <para>
    /// <b>Trades.</b> The bot accepts every trade proposed to it, by a bot or a player, and abandons whatever errand it was on.
    /// It does so whether or not it runs the trade errand itself.
    /// In any trade, it sets its goods once, from what it has spare, and confirms each revision of the trade once Confirm is no longer
    /// held off (<see cref="BotErrands.NextTradeMove"/>).
    /// </para>
    /// </summary>
    public sealed class BotErrandRunner : IWorldModelClientListener
    {
        /// <summary>How far the errand under way has got.</summary>
        enum Stage
        {
            /// <summary>Walking to where the errand is done.</summary>
            Walking,

            /// <summary>At the place, sending the errand's actions.</summary>
            Working,
        }

        /// <summary>The errand action whose answer from the world the bot is waiting for.</summary>
        enum Awaited
        {
            None,
            Purchase,
            Planting,
            Harvest,
            Order,
            Handout,
            Proposal,
            Dig,
        }

        enum WalkState
        {
            Walking,
            Arrived,
            Failed,
        }

        /// <summary>The errands that walk the character somewhere; chat needs no walk.</summary>
        static readonly BotErrand[] WalkingErrands = { BotErrand.Farm, BotErrand.Merchant, BotErrand.Trade, BotErrand.Treasure };

        readonly IErrandBot _bot;

        /// <summary>The bot's player id, as the last tick gave it, so that the bot can tell its own digs from others'.</summary>
        EntityId _playerId;

        /// <summary>The world's shovel item (<see cref="GlobalConfig.ShovelItem"/>), to count the shovels bought.</summary>
        ItemTypeId _shovel;

        /// <summary>The pace that the due times were drawn at, or 0 while the errands are off (<see cref="Stop"/>).</summary>
        double _pace;

        /// <summary>When each errand next comes due.</summary>
        readonly Dictionary<BotErrand, DateTime> _due = new Dictionary<BotErrand, DateTime>();

        /// <summary>
        /// The earliest time that the handout can make a visit to the merchant due again
        /// (<see cref="BotErrands.HandoutVisitSpacing"/>).
        /// </summary>
        DateTime _handoutVisitNotBefore;

        /// <summary>The errand under way, or null.</summary>
        BotErrand? _errand;
        Stage      _stage;
        IntVector2 _walkTo;
        DateTime   _walkSentAt;
        int        _movesRefusedAtWalk;

        /// <summary>
        /// The errand's action that awaits the world's answer, if any.
        /// The world answers every action, so the errand waits however long the answer takes; <see cref="Stop"/>, as the bot enters a
        /// world, forgets an answer that its last world never sent.
        /// </summary>
        Awaited _awaited;

        /// <summary>
        /// The allotment that the farm errand is buying, when the bot has none in the world, and whether the purchase has been
        /// sent.
        /// </summary>
        AllotmentId _buying;
        bool        _purchaseSent;

        /// <summary>
        /// How many more seeds the farm errand may plant, and the tiles that it has planted on or harvested from on this visit.
        /// </summary>
        int _plantsLeft;
        readonly List<IntVector2>    _plantedTiles   = new List<IntVector2>();
        readonly HashSet<IntVector2> _harvestedTiles = new HashSet<IntVector2>();

        /// <summary>
        /// The merchant errand's progress: whether it has already considered the handout, the shovel and the seeds, and how many sales it
        /// has left.
        /// </summary>
        bool _handoutAsked;
        int  _salesLeft;
        bool _shovelAsked;
        bool _purchaseAsked;

        /// <summary>What the bot has decided about the treasure waiting in the world, or null when none waits.</summary>
        TreasureDecision _treasure;

        /// <summary>What the bot knows of the treasure waiting in the world, or null when none waits or the bot doesn't hunt it.</summary>
        TreasureSearch _search;

        /// <summary>
        /// The treasure errand's state: the treasure it searches for (<see cref="BuriedTreasure.Id"/>), the tile to dig, how many more
        /// tiles it may set off to, and whether the dig of the tile has been sent.
        /// </summary>
        int        _searchingFor;
        IntVector2 _digTile;
        int        _digsLeft;
        bool       _digSent;

        /// <summary>
        /// What the bot has decided about each treasure that it has seen, by world and treasure id (<see cref="BuriedTreasure.Id"/>).
        /// It is kept across <see cref="Stop"/> and <see cref="Start"/>, so that when the bot comes back into a world, the treasure there
        /// isn't new to it.
        /// </summary>
        readonly Dictionary<(EntityId World, int TreasureId), TreasureDecision> _treasureDecisions = new Dictionary<(EntityId, int), TreasureDecision>();

        /// <summary>
        /// The trade errand's state: the bot to propose to, how many times this bot has walked up to it, and whether it has proposed.
        /// </summary>
        EntityId _partner;
        int      _approaches;
        bool     _proposed;

        /// <summary>What the bot has sent about the trade it is in, or null when it is in none.</summary>
        TradeMemory _trade;

        /// <summary>
        /// The client's own chat rate limiter, as the web client keeps one.
        /// It is made from the world's config when the bot says its first line.
        /// </summary>
        TokenBucket _chatLimiter;

        /// <summary>The id of the newest chat message that the bot has counted.</summary>
        int _chatSeenId;

        public BotErrandRunner(IErrandBot bot)
        {
            _bot = bot;
        }

        /// <summary>Whether an errand or a trade controls the character. The bot doesn't walk on its own meanwhile.</summary>
        public bool HasTheCharacter => _errand.HasValue || _trade != null;

        /// <summary>
        /// Whether an errand or a trade is under way, or an errand's action awaits its answer.
        /// The bot doesn't drop meanwhile, so that its inventory stays as the errand saw it.
        /// </summary>
        public bool IsBusy => HasTheCharacter || _awaited != Awaited.None;

        /// <summary>
        /// Starts afresh in <paramref name="world"/>, as the bot enters it or the errands are turned on.
        /// Nothing is under way, each errand is first due as <see cref="BotErrands.FirstDue"/> says at <paramref name="pace"/>, and the
        /// chat messages already in the world aren't counted.
        /// </summary>
        public void Start(DateTime now, WorldModel world, double pace, RandomPCG rnd)
        {
            Stop();
            _pace = pace;
            foreach (BotErrand errand in Enum.GetValues<BotErrand>())
                _due[errand] = BotErrands.FirstDue(errand, now, pace, rnd);
            _handoutVisitNotBefore = now;
            _chatLimiter           = null;
            _chatSeenId            = world.Chat.LatestMessageId;
            _shovel                = world.SharedConfig.ShovelType.Id;
        }

        /// <summary>
        /// Abandons whatever is under way, and forgets what the bot knew of the world's treasure.
        /// This happens as the bot enters a world or switches activity there, or when the errands are turned off.
        /// What the bot decided about each treasure is kept.
        /// A trade that the bot is in is left to time out on the other side.
        /// </summary>
        public void Stop()
        {
            _pace     = 0;
            _errand   = null;
            _awaited  = Awaited.None;
            _trade    = null;
            _treasure = null;
            _search   = null;
            _digSent  = false;
        }

        /// <summary>
        /// Takes the errands' next step.
        /// <paramref name="world"/> is the bot's copy of the world, <paramref name="playerId"/> is the bot's player, and the bot's
        /// character stands as <paramref name="pose"/>.
        /// The character is in the world, so the bot's copy has the bot's belongings in custody.
        /// <paramref name="movesRefused"/> counts the bot's moves that the world has refused (<see cref="BotWorldClient.MovesRefused"/>),
        /// and <paramref name="dropsOnTheirWay"/> counts its drops not yet answered.
        /// <para>
        /// An errand that is due starts only if <paramref name="mayStart"/> is true.
        /// A change of <paramref name="pace"/> draws the due times afresh.
        /// Only the errands in <paramref name="errands"/> come due.
        /// When the list changes, an errand that is left out doesn't start again, but one that is under way goes on to its end.
        /// An errand that is put back in starts when its due time comes, at once if that has passed.
        /// The bot hunts a treasure that it sees for the first time with the probability <paramref name="treasureHuntChance"/>;
        /// a change of it leaves the treasures already decided on as they were.
        /// </para>
        /// </summary>
        public void Tick(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, int movesRefused, bool mayStart, int dropsOnTheirWay, double pace, IReadOnlyCollection<BotErrand> errands, double treasureHuntChance, RandomPCG rnd)
        {
            if (pace != _pace)
                Start(now, world, pace, rnd);

            _playerId = playerId;
            CountChat(world, playerId);
            UpdateTreasure(world, treasureHuntChance, rnd);
            BelongingsInCustody inCustody = world.Custody.ByPlayer.GetValueOrDefault(playerId);

            if (errands.Contains(BotErrand.Chat))
                TickChat(now, world, rnd);

            Trade trade = world.Trades.TryGetTradeOf(playerId);
            if (trade != null)
            {
                if (_trade == null || _trade.TradeId != trade.Id)
                {
                    _trade = new TradeMemory(trade.Id);
                    if (_errand != BotErrand.Trade)
                        _errand = null; // A trade proposed to the bot comes first, so the bot abandons any other errand.
                }
                if (_awaited == Awaited.Proposal)
                    _awaited = Awaited.None;
                TickTrade(world, playerId, trade, pose, inCustody, dropsOnTheirWay, rnd);
                return;
            }
            if (_trade != null)
            {
                // The trade has ended, and with it any trade errand.
                _trade = null;
                if (_errand == BotErrand.Trade)
                    _errand = null;
            }

            if (_errand == null)
            {
                if (mayStart)
                    TryStart(now, world, playerId, pose, inCustody, movesRefused, errands, rnd);
                return;
            }

            switch (_errand.Value)
            {
                case BotErrand.Trade:    TickTradeErrand(now, world, playerId, pose, movesRefused); break;
                case BotErrand.Farm:     TickFarm(now, world, playerId, pose, inCustody, movesRefused, rnd); break;
                case BotErrand.Merchant: TickMerchant(now, world, playerId, pose, inCustody, movesRefused, rnd); break;
                case BotErrand.Treasure: TickTreasure(now, world, playerId, pose, inCustody, movesRefused, rnd); break;
            }
        }

        /// <summary>
        /// Starts the walking errand in <paramref name="errands"/> that has been due the longest, if any is due.
        /// Whenever the handout is there for the bot, a visit to the merchant starts at once instead, at most every
        /// <see cref="BotErrands.HandoutVisitSpacing"/>, if the merchant errand is in <paramref name="errands"/>.
        /// </summary>
        void TryStart(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, BelongingsInCustody inCustody, int movesRefused, IReadOnlyCollection<BotErrand> errands, RandomPCG rnd)
        {
            BotErrand? due = null;
            if (errands.Contains(BotErrand.Merchant) && now >= _handoutVisitNotBefore && BotErrands.IsHandoutThere(world, playerId))
            {
                due                    = BotErrand.Merchant;
                _handoutVisitNotBefore = now + BotErrands.HandoutVisitSpacing;
            }
            else
            {
                foreach (BotErrand errand in WalkingErrands)
                {
                    if (!errands.Contains(errand))
                        continue;
                    // The treasure errand counts as due only while the bot may search: it hunts the treasure that is waiting, its
                    // search delay is over, and it has a shovel.
                    // Its due time stays as it was meanwhile, so once the bot may search, the errand starts at once if it has come due.
                    if (errand == BotErrand.Treasure && (_treasure == null || !BotErrands.MaySearch(world, _treasure, inCustody.Belongings, world.CurrentTime, _pace)))
                        continue;
                    if (now >= _due[errand] && (due == null || _due[errand] < _due[due.Value]))
                        due = errand;
                }
            }
            if (due == null)
                return;

            BotErrand starting = due.Value;
            // The next run is drawn as the errand starts, so an errand that finds nothing to do waits its interval, just like one that
            // did something.
            _due[starting] = BotErrands.NextDue(now, BotErrands.IntervalOf(starting), _pace, rnd);
            _errand        = starting;
            _stage         = Stage.Working;
            bool started = starting switch
            {
                BotErrand.Farm     => StartFarm(now, world, playerId, pose, inCustody, movesRefused),
                BotErrand.Merchant => StartMerchant(now, world, playerId, pose, inCustody, movesRefused, rnd),
                BotErrand.Treasure => StartTreasure(now, world, pose, movesRefused, rnd),
                _                  => StartTradeErrand(now, world, playerId, pose, inCustody, movesRefused),
            };
            if (!started)
                _errand = null;
        }

        void WalkTo(IntVector2 tile, DateTime now, CharacterPose pose, int movesRefused)
        {
            _walkTo             = tile;
            _walkSentAt         = now;
            _movesRefusedAtWalk = movesRefused;
            if (!pose.IsMoving && pose.Tile == tile)
            {
                _stage = Stage.Working;
                return;
            }
            _stage = Stage.Walking;
            _bot.Move(tile);
        }

        /// <summary>
        /// Returns how the errand's walk is going.
        /// It has arrived once the character stands on the tile.
        /// It has failed if the move was refused, if the walk has outlasted <see cref="BotErrands.WalkTimeout"/>, or if the character
        /// stands still elsewhere after <see cref="BotErrands.WalkStartGrace"/>.
        /// </summary>
        WalkState TickWalk(DateTime now, CharacterPose pose, int movesRefused)
        {
            if (movesRefused != _movesRefusedAtWalk)
                return WalkState.Failed;
            if (!pose.IsMoving && pose.Tile == _walkTo)
                return WalkState.Arrived;
            if (now - _walkSentAt > BotErrands.WalkTimeout || (!pose.IsMoving && now - _walkSentAt > BotErrands.WalkStartGrace))
                return WalkState.Failed;
            return WalkState.Walking;
        }

        /// <summary>
        /// Advances the errand's walk, if it is walking, and returns true once the errand is where it does its work.
        /// A failed walk ends the errand.
        /// </summary>
        bool IsThere(DateTime now, CharacterPose pose, int movesRefused)
        {
            if (_stage == Stage.Working)
                return !pose.IsMoving;
            switch (TickWalk(now, pose, movesRefused))
            {
                case WalkState.Arrived:
                    _stage = Stage.Working;
                    return true;
                case WalkState.Failed:
                    _bot.Count(tallies => tallies.ErrandWalksFailed++);
                    _errand = null;
                    return false;
                default:
                    return false;
            }
        }

        // --- Farming ---

        /// <summary>
        /// Walks to the allotment to buy (<see cref="BotErrands.TryChooseAllotmentToBuy"/>) if the bot has none in the world, and
        /// otherwise to the spot on its own allotments with the most work in reach (<see cref="BotErrands.TryChooseFarmSpot"/>).
        /// Returns false if there is neither.
        /// </summary>
        bool StartFarm(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, BelongingsInCustody inCustody, int movesRefused)
        {
            _buying       = null;
            _purchaseSent = false;
            _plantsLeft   = BotErrands.PlantsPerVisit;
            _plantedTiles.Clear();
            _harvestedTiles.Clear();

            if (!world.OwnsAllotment(playerId))
            {
                if (!BotErrands.TryChooseAllotmentToBuy(world, playerId, inCustody.Belongings, pose.Tile, out AllotmentId allotment, out IntVector2 tile))
                    return false;
                _buying = allotment;
                WalkTo(tile, now, pose, movesRefused);
                return true;
            }

            int plantsWanted = Math.Min(BotErrands.PlantsPerVisit, BotErrands.SeedsHeld(inCustody.Belongings.Inventory, world.SharedConfig));
            if (!BotErrands.TryChooseFarmSpot(world, playerId, pose.Tile, plantsWanted, world.CurrentTime, out IntVector2 spot))
                return false;
            WalkTo(spot, now, pose, movesRefused);
            return true;
        }

        /// <summary>
        /// Once there, buys the allotment if that is what the errand came for, then harvests the ripe crops in reach, then plants,
        /// one action at a time.
        /// </summary>
        void TickFarm(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, BelongingsInCustody inCustody, int movesRefused, RandomPCG rnd)
        {
            if (!IsThere(now, pose, movesRefused) || _awaited != Awaited.None)
                return;

            MetaTime at = world.CurrentTime;
            if (_buying != null && world.TryGetAllotmentOwner(_buying) != playerId)
            {
                if (_purchaseSent || !AllotmentRules.WhyNotBuy(world, playerId, _buying, at).IsSuccess)
                {
                    _errand = null; // Refused, or someone else got there first.
                    return;
                }
                _purchaseSent = true;
                _awaited = Awaited.Purchase;
                _bot.Send(new WorldBuyAllotment(_buying));
                return;
            }

            Crop ripe = CropRules.TryFindOwnCropInReach(world, playerId, pose.Tile, at, ripe: true);
            if (ripe != null && _harvestedTiles.Add(ripe.Tile))
            {
                _awaited = Awaited.Harvest;
                _bot.Send(new WorldHarvestCrop(ripe.Tile));
                return;
            }

            if (_plantsLeft > 0
                && BotErrands.TryChooseSeedToPlant(inCustody.Belongings.Inventory, world.SharedConfig, rnd) is ItemTypeId seed
                && CropRules.TryFindPlantTile(world, playerId, pose.Tile, _plantedTiles, out IntVector2 tile))
            {
                _plantsLeft--;
                _plantedTiles.Add(tile);
                _awaited = Awaited.Planting;
                _bot.Send(new WorldPlantSeed(seed, tile));
                return;
            }

            _errand = null;
        }

        // --- The merchant ---

        /// <summary>
        /// Walks to a tile beside the merchant, if the bot has business there (<see cref="BotErrands.HasMerchantBusiness"/>).
        /// </summary>
        bool StartMerchant(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, BelongingsInCustody inCustody, int movesRefused, RandomPCG rnd)
        {
            if (!BotErrands.HasMerchantBusiness(world, playerId, inCustody.Belongings, rnd))
                return false;
            _handoutAsked  = false;
            _salesLeft     = BotErrands.MaxSalesPerVisit;
            _shovelAsked   = false;
            _purchaseAsked = false;
            if (!pose.IsMoving && world.Layout.IsNearMerchant(pose.Tile))
                return true;
            if (!BotErrands.TryChooseTileNearMerchant(world.Layout, rnd, out IntVector2 tile))
                return false;
            WalkTo(tile, now, pose, movesRefused);
            return true;
        }

        /// <summary>
        /// Once there, claims the handout if it is there, sells what is spare, then buys a shovel if the bot has none and has the coins to
        /// spare, then buys seeds if it is short of them, one order at a time.
        /// </summary>
        void TickMerchant(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, BelongingsInCustody inCustody, int movesRefused, RandomPCG rnd)
        {
            if (!IsThere(now, pose, movesRefused) || _awaited != Awaited.None)
                return;

            if (!_handoutAsked)
            {
                _handoutAsked = true;
                if (MerchantRules.WhyNotClaimHandout(world, playerId).IsSuccess)
                {
                    _awaited = Awaited.Handout;
                    _bot.Send(new WorldClaimHandoutFromMerchant());
                    return;
                }
            }

            SharedGameConfig config            = world.SharedConfig;
            Inventory        inventory         = inCustody.Belongings.Inventory;
            bool             ownsAllotmentHere = world.OwnsAllotment(playerId);
            if (_salesLeft > 0 && BotErrands.TryChooseSale(BotErrands.Spare(inventory, config, ownsAllotmentHere), config, out ItemTypeId sold, out int soldCount))
            {
                _salesLeft--;
                if (MerchantRules.WhyNotSell(world, playerId, sold, soldCount, out _).IsSuccess)
                {
                    _awaited = Awaited.Order;
                    _bot.Send(new WorldSellToMerchant(sold, soldCount));
                }
                return;
            }

            if (!_shovelAsked)
            {
                _shovelAsked = true;
                if (BotErrands.TryChooseShovelPurchase(inventory, config, ownsAllotmentHere, out ItemTypeId shovel)
                    && MerchantRules.WhyNotBuy(world, playerId, shovel, 1, out _).IsSuccess)
                {
                    _awaited = Awaited.Order;
                    _bot.Send(new WorldBuyFromMerchant(shovel, 1));
                    return;
                }
            }

            if (!_purchaseAsked)
            {
                _purchaseAsked = true;
                if (BotErrands.TryChooseSeedPurchase(inventory, config, ownsAllotmentHere, rnd, out ItemTypeId seed, out int seedCount)
                    && MerchantRules.WhyNotBuy(world, playerId, seed, seedCount, out _).IsSuccess)
                {
                    _awaited = Awaited.Order;
                    _bot.Send(new WorldBuyFromMerchant(seed, seedCount));
                    return;
                }
            }

            _errand = null;
        }

        // --- Trading ---

        /// <summary>
        /// Walks up to a bot to trade with (<see cref="BotErrands.ChooseTradePartner"/>), if this bot has something spare to trade and
        /// there is such a bot.
        /// If there is no one to trade with, it looks again after <see cref="BotErrands.TradePartnerRetry"/>, divided by the pace.
        /// </summary>
        bool StartTradeErrand(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, BelongingsInCustody inCustody, int movesRefused)
        {
            if (BotErrands.Spare(inCustody.Belongings.Inventory, world.SharedConfig, world.OwnsAllotment(playerId)).Items.Count == 0)
                return false;
            WorldCharacter partner = BotErrands.ChooseTradePartner(world, playerId, pose.Tile, BotErrands.TradeSeekRadius, world.CurrentTime);
            if (partner == null)
            {
                _due[BotErrand.Trade] = now + BotErrands.TradePartnerRetry / _pace;
                return false;
            }
            _partner    = partner.PlayerId;
            _approaches = 1;
            _proposed   = false;
            IntVector2 there = world.GetPose(partner, world.CurrentTime).Tile;
            if (!pose.IsMoving && PositionRules.AreTilesAdjacent(pose.Tile, there))
                return true;
            WalkTo(there, now, pose, movesRefused);
            return true;
        }

        /// <summary>
        /// Proposes the trade once the bot stands within reach of its trade partner, as long as the partner is still one to trade with.
        /// If the partner is out of reach, the bot walks up to it again, up to <see cref="BotErrands.MaxTradeApproaches"/> times in all.
        /// Once the bot has proposed, the trade takes over when it shows up in the world, and a refused or unanswered proposal ends the
        /// errand.
        /// </summary>
        void TickTradeErrand(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, int movesRefused)
        {
            if (_proposed)
            {
                if (_awaited == Awaited.None)
                    _errand = null;
                return;
            }
            if (!IsThere(now, pose, movesRefused))
                return;

            MetaTime       at      = world.CurrentTime;
            WorldCharacter partner = world.Characters.GetValueOrDefault(_partner);
            if (partner == null || !BotErrands.IsTradePartner(world, playerId, partner, at))
            {
                _errand = null;
                return;
            }

            IntVector2 there = world.GetPose(partner, at).Tile;
            if (!PositionRules.AreTilesAdjacent(pose.Tile, there))
            {
                if (_approaches >= BotErrands.MaxTradeApproaches)
                    _errand = null;
                else
                {
                    _approaches++;
                    WalkTo(there, now, pose, movesRefused);
                }
                return;
            }

            if (!TradeRules.CheckProposal(world, playerId, _partner, at).IsSuccess)
            {
                _errand = null;
                return;
            }
            _proposed = true;
            _awaited = Awaited.Proposal;
            _bot.Count(tallies => tallies.TradesProposed++);
            _bot.Send(new WorldProposeTrade(_partner));
        }

        /// <summary>Takes the bot's next step in the trade it is in (<see cref="BotErrands.NextTradeMove"/>).</summary>
        void TickTrade(WorldModel world, EntityId playerId, Trade trade, CharacterPose pose, BelongingsInCustody inCustody, int dropsOnTheirWay, RandomPCG rnd)
        {
            switch (BotErrands.NextTradeMove(world, trade, playerId, _trade, world.CurrentTime))
            {
                case TradeMove.Accept:
                    _trade.Accepted = true;
                    if (pose.IsMoving)
                        _bot.Move(pose.StepTo); // Stop where the step ends, so as not to walk out of reach.
                    _bot.Count(tallies => tallies.TradesAccepted++);
                    _bot.Send(new WorldRespondToTrade(trade.Id, accept: true));
                    break;

                case TradeMove.SetGoods:
                    // Setting the goods waits until the inventory is settled, with no drop or errand action still on its way to change it.
                    if (dropsOnTheirWay > 0 || _awaited != Awaited.None)
                        break;
                    ItemBundle goods = BotErrands.ChooseGoods(BotErrands.Spare(inCustody.Belongings.Inventory, world.SharedConfig, world.OwnsAllotment(playerId)), rnd);
                    _trade.GoodsSet = true;
                    if (goods.Items.Count > 0)
                    {
                        _trade.GoodsRevision = trade.Revision;
                        _bot.Send(new WorldSetTradeGoods(trade.Id, goods));
                    }
                    break;

                case TradeMove.Confirm:
                    _trade.ConfirmedRevision = trade.Revision;
                    _bot.Send(new WorldConfirmTrade(trade.Id, trade.Revision));
                    break;

                case TradeMove.Cancel:
                    _trade.Cancelled = true;
                    _bot.Count(tallies => tallies.TradesGivenUp++);
                    _bot.Send(new WorldCancelTrade(trade.Id));
                    break;
            }
        }

        // --- Treasure ---

        /// <summary>
        /// Keeps what the bot knows of the world's treasure up to date.
        /// While no treasure waits, the bot knows nothing.
        /// For a new treasure, the bot takes its decision about it, which it makes now with <paramref name="huntChance"/> if this is the
        /// first time it sees the treasure (<see cref="BotErrands.DecideOnTreasure"/>).
        /// If it hunts the treasure, it starts a fresh search (<see cref="TreasureSearch.For"/>).
        /// When the treasure is found or removed, the search under way ends at the errand's next step.
        /// </summary>
        void UpdateTreasure(WorldModel world, double huntChance, RandomPCG rnd)
        {
            BuriedTreasure buried = world.Treasure.Buried;
            if (buried == null)
            {
                _treasure = null;
                _search   = null;
                return;
            }
            if (_treasure != null && _treasure.TreasureId == buried.Id)
                return;

            if (!_treasureDecisions.TryGetValue((world.EntityId, buried.Id), out TreasureDecision decision))
            {
                decision = BotErrands.DecideOnTreasure(buried.Id, huntChance, rnd);
                _treasureDecisions.Add((world.EntityId, buried.Id), decision);
            }
            _treasure = decision;
            _search   = decision.Hunts ? TreasureSearch.For(world, buried) : null;
        }

        /// <summary>
        /// Sets out to the first tile to dig (<see cref="TreasureSearch.TryChooseTile"/>).
        /// The first time for this treasure, the bot also says so in the chat if it decided to (<see cref="TreasureDecision.SaysLine"/>).
        /// Returns false if every tile of the hint's region is ruled out or unreached.
        /// </summary>
        bool StartTreasure(DateTime now, WorldModel world, CharacterPose pose, int movesRefused, RandomPCG rnd)
        {
            _searchingFor = _search.TreasureId;
            _digsLeft     = BotErrands.DigsPerSearch;
            _digSent      = false;
            if (!WalkToNextDigTile(now, pose, movesRefused, rnd))
                return false;
            if (!_treasure.HasSetOut)
            {
                _treasure.HasSetOut = true;
                if (_treasure.SaysLine)
                {
                    string hintText = world.SharedConfig.TreasureHints.GetValueOrDefault(world.Treasure.Buried.HintLabel)?.Text;
                    Say(world, BotErrands.ChooseTreasureLine(hintText, world.SharedConfig.Global.ChatMaxMessageLength, rnd));
                }
            }
            return true;
        }

        /// <summary>
        /// Walks to the next tile to dig, if the search has digs left and the region has a tile still open, and returns false otherwise.
        /// </summary>
        bool WalkToNextDigTile(DateTime now, CharacterPose pose, int movesRefused, RandomPCG rnd)
        {
            if (_digsLeft <= 0 || !_search.TryChooseTile(pose.Tile, rnd, out IntVector2 tile))
                return false;
            _digsLeft--;
            _digTile = tile;
            WalkTo(tile, now, pose, movesRefused);
            return true;
        }

        /// <summary>
        /// Takes the treasure search's next step: walks on to the tile to dig, or digs it, and then goes on to the next tile.
        /// The search ends when the treasure is gone, when no tile is left to try, or when the rules don't let the bot dig where it stands
        /// (<see cref="TreasureRules.CheckDigger"/>).
        /// </summary>
        void TickTreasure(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, BelongingsInCustody inCustody, int movesRefused, RandomPCG rnd)
        {
            if (_search == null || _search.TreasureId != _searchingFor)
            {
                EndTreasure(now, rnd); // The treasure was found, by this bot or anyone else, or removed.
                return;
            }

            if (_stage == Stage.Walking)
            {
                switch (TickWalk(now, pose, movesRefused))
                {
                    case WalkState.Walking:
                        // Someone else has dug this tile meanwhile, so go on to another one.
                        if (_search.IsRuledOut(_digTile) && !WalkToNextDigTile(now, pose, movesRefused, rnd))
                            EndTreasure(now, rnd);
                        return;
                    case WalkState.Failed:
                        _bot.Count(tallies => tallies.ErrandWalksFailed++);
                        _search.MarkUnreached(_digTile);
                        if (!WalkToNextDigTile(now, pose, movesRefused, rnd))
                            EndTreasure(now, rnd);
                        return;
                    default:
                        _stage = Stage.Working;
                        break;
                }
            }
            if (pose.IsMoving || _awaited != Awaited.None)
                return;

            // The dig is over, or someone else has dug the tile meanwhile, so the bot goes on to the next tile.
            if (_digSent || _search.IsRuledOut(_digTile))
            {
                _digSent = false;
                if (!WalkToNextDigTile(now, pose, movesRefused, rnd))
                    EndTreasure(now, rnd);
                return;
            }

            MetaTime at = world.CurrentTime;
            // The bot digs once the cooldown since its last dig is over, in the world's time.
            if (at < inCustody.Belongings.DigAvailableAt(world.SharedConfig))
                return;
            if (!TreasureRules.CheckDigger(world, playerId, at, out IntVector2 tile).IsSuccess || tile != _digTile)
            {
                EndTreasure(now, rnd);
                return;
            }
            _digSent = true;
            _awaited = Awaited.Dig;
            _bot.Send(new WorldDig());
        }

        /// <summary>
        /// Ends the search.
        /// The next search comes due a <see cref="BotErrands.TreasureInterval"/> from now, divided by the pace, if the treasure still
        /// waits then.
        /// </summary>
        void EndTreasure(DateTime now, RandomPCG rnd)
        {
            _errand  = null;
            _digSent = false;
            _due[BotErrand.Treasure] = BotErrands.NextDue(now, BotErrands.TreasureInterval, _pace, rnd);
        }

        // --- Chat ---

        /// <summary>
        /// Says a line in the chat if one is due, within the client's own chat rate limiter.
        /// A line that the limiter holds back is skipped.
        /// </summary>
        void TickChat(DateTime now, WorldModel world, RandomPCG rnd)
        {
            if (now < _due[BotErrand.Chat])
                return;
            _due[BotErrand.Chat] = BotErrands.NextDue(now, BotErrands.ChatInterval, _pace, rnd);
            Say(world, BotErrands.ChooseChatLine(rnd));
        }

        /// <summary>
        /// Says <paramref name="text"/> in the chat if the client's own chat rate limiter lets it, and otherwise skips it.
        /// </summary>
        void Say(WorldModel world, string text)
        {
            _chatLimiter ??= ChatRateLimit.FromConfig(world.SharedConfig, world.CurrentTime);
            if (_chatLimiter.TryTake(world.CurrentTime))
                _bot.SendChat(text);
        }

        /// <summary>
        /// Counts the chat messages that are new in the world since the last look: the bot's own as said, and other players' as heard.
        /// System lines aren't counted as heard.
        /// </summary>
        void CountChat(WorldModel world, EntityId playerId)
        {
            if (world.Chat.LatestMessageId <= _chatSeenId)
                return;
            int said  = 0;
            int heard = 0;
            foreach (WorldChatMessage message in world.Chat.Messages)
            {
                if (message.Id <= _chatSeenId)
                    continue;
                if (message.Sender == playerId)
                    said++;
                else if (!message.IsSystemLine)
                    heard++;
            }
            _chatSeenId = world.Chat.LatestMessageId;
            if (said + heard > 0)
                _bot.Count(tallies => { tallies.ChatSaid += said; tallies.ChatHeard += heard; });
        }

        // --- The world's answers to the bot's own actions (BotWorldClient passes on only those, and every dig) ---

        void Answered(Awaited what)
        {
            if (_awaited == what)
                _awaited = Awaited.None;
        }

        void Refused(MetaActionResult result) => _bot.Count(tallies => { tallies.ErrandActionsRefused++; BotItemTallies.AddReason(tallies.ErrandRefusals, result.ToString()); });

        void IWorldModelClientListener.OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }

        void IWorldModelClientListener.OnAllotmentBought(EntityId playerId, AllotmentId allotment)
        {
            Answered(Awaited.Purchase);
            _bot.Count(tallies => tallies.AllotmentsBought++);
        }

        void IWorldModelClientListener.OnBuyRefused(EntityId playerId, AllotmentId allotment, MetaActionResult result)
        {
            Answered(Awaited.Purchase);
            Refused(result);
        }

        void IWorldModelClientListener.OnPlanted(EntityId playerId, Crop crop)
        {
            Answered(Awaited.Planting);
            _bot.Count(tallies => tallies.Plantings++);
        }

        void IWorldModelClientListener.OnPlantRefused(EntityId playerId, ItemTypeId seed, IntVector2 tile, MetaActionResult result)
        {
            Answered(Awaited.Planting);
            Refused(result);
        }

        void IWorldModelClientListener.OnHarvested(EntityId playerId, Crop crop)
        {
            Answered(Awaited.Harvest);
            _bot.Count(tallies => tallies.Harvests++);
        }

        void IWorldModelClientListener.OnHarvestRefused(EntityId playerId, IntVector2 tile, MetaActionResult result)
        {
            Answered(Awaited.Harvest);
            Refused(result);
        }

        void IWorldModelClientListener.OnSellToMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result)
        {
            Answered(Awaited.Order);
            if (result.IsSuccess)
                _bot.Count(tallies => { tallies.Sales++; tallies.ItemsSold += count; });
            else
                Refused(result);
        }

        void IWorldModelClientListener.OnBuyFromMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result)
        {
            Answered(Awaited.Order);
            if (result.IsSuccess)
            {
                bool shovel = item == _shovel;
                _bot.Count(tallies => { tallies.Purchases++; tallies.ItemsBought += count; tallies.ShovelsBought += shovel ? count : 0; });
            }
            else
                Refused(result);
        }

        /// <summary>
        /// Called for every dig in the world, by anyone.
        /// A dig that turned up nothing rules its tile out of the bot's search.
        /// The bot's own dig is also the answer to its dig action, and is counted.
        /// </summary>
        void IWorldModelClientListener.OnDug(EntityId playerId, IntVector2 tile, DigResult result, ItemBundle contents)
        {
            if (result == DigResult.Nothing)
                _search?.RuleOut(tile);
            if (playerId != _playerId)
                return;
            Answered(Awaited.Dig);
            switch (result)
            {
                case DigResult.Nothing:
                    _bot.Count(tallies => tallies.Digs++);
                    break;
                case DigResult.Found:
                    _bot.Count(tallies => { tallies.Digs++; tallies.TreasuresFound++; });
                    break;
            }
        }

        void IWorldModelClientListener.OnDigRefused(EntityId playerId, MetaActionResult result)
        {
            Answered(Awaited.Dig);
            _bot.Count(tallies => { tallies.DigsRefused++; BotItemTallies.AddReason(tallies.DigRefusals, result.ToString()); });
        }

        void IWorldModelClientListener.OnHandoutClaim(EntityId playerId, int coins, MetaActionResult result)
        {
            Answered(Awaited.Handout);
            if (result.IsSuccess)
                _bot.Count(tallies => tallies.Handouts++);
            else
                Refused(result);
        }

        void IWorldModelClientListener.OnChatRefused(EntityId playerId, string text, ChatRefusal refusal)
            => _bot.Count(tallies => { tallies.ErrandActionsRefused++; BotItemTallies.AddReason(tallies.ErrandRefusals, $"Chat{refusal}"); });

        void IWorldModelClientListener.OnTradeActionRefused(EntityId playerId, WorldTradeAction action, MetaActionResult result)
        {
            if (action is WorldProposeTrade)
                Answered(Awaited.Proposal);
            else if (action is WorldSetTradeGoods && _trade != null)
                _trade.GoodsRevision = 0; // The trade goes on without it.
            Refused(result);
        }

        void IWorldModelClientListener.OnTradeEnded(Trade trade, TradeEndReason reason, EntityId causedBy)
        {
            // The bot's tick stops waiting for the answer to the bot's proposal once it sees the trade.
            // If the trade ends before the tick sees it, the end is the answer.
            Answered(Awaited.Proposal);
            if (reason == TradeEndReason.Completed)
                _bot.Count(tallies => tallies.TradesCompleted++);
            else
                _bot.Count(tallies => BotItemTallies.AddReason(tallies.TradeEndings, reason.ToString()));
        }
    }
}
