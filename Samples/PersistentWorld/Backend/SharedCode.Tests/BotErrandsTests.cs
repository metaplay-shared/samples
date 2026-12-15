using Game.BotClient;
using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the bots' "errands": what a wandering bot does now and then besides walking around, i.e. trading, farming, visiting
    /// the merchant, chatting and hunting treasure (<see cref="BotErrand"/>).
    /// The test project compiles in the bot client's files for them (<c>Backend/BotClient/BotErrands.cs</c> and
    /// <c>BotErrandRunner.cs</c>).
    /// <para>
    /// Most tests are of the errands' decisions (<see cref="BotErrands"/>):
    /// <list type="bullet">
    /// <item>what a bot keeps to go on farming, and what it sells, buys and trades;</item>
    /// <item>what it does next in a trade, and which bot it trades with;</item>
    /// <item>which allotment it buys, and where it stands to farm;</item>
    /// <item>whether it hunts a treasure, and where it digs;</item>
    /// <item>what it says in the chat, which players are bots, and when its errands come due.</item>
    /// </list>
    /// The rest run the errands through the errand runner (<see cref="BotErrandRunner"/>) on the test's own world: trades to the end,
    /// between two bots and between a bot and a player, and treasure searches.
    /// </para>
    /// <para>
    /// The tests use the shipped config, and its layouts unless a test draws its own map.
    /// </para>
    /// </summary>
    [TestFixture]
    public class BotErrandsTests
    {
        // Alice, Bob and Dave are bots: their ids are in the range that the SDK reserves for bots (BotErrands.BotIdLimit).
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 21);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 22);
        static readonly EntityId Dave  = EntityId.Create(EntityKindCore.Player, 23);

        /// <summary>Carol is a player: her id is above the bots' range.</summary>
        static readonly EntityId Carol = EntityId.Create(EntityKindCore.Player, BotErrands.BotIdLimit + 5);

        static SharedGameConfig Config => TestModels.Config;
        static ItemTypeId Coin    => TestModels.Coin;
        static ItemTypeId Seed    => TestModels.BuyableSeed;
        static ItemTypeId Produce => TestModels.SellableProduce;
        static ItemTypeId Garment => TestModels.Garment;
        static int AllotmentPrice => Config.Global.AllotmentPrice;

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        static Inventory InventoryWith(params (ItemTypeId Type, int Count)[] items)
        {
            Inventory inventory = new Inventory();
            foreach ((ItemTypeId type, int count) in items)
                inventory.Add(type, count);
            return inventory;
        }

        static IntVector2 V(int x, int y) => new IntVector2(x, y);

        // --- What a bot keeps, sells, buys and trades ---

        [Test]
        public void Spare_KeepsSeedsOfEachKind_AndTheCoinsFarmingNeeds_AndNothingElse()
        {
            Inventory inventory = InventoryWith((Coin, AllotmentPrice + 7), (Seed, BotErrands.SeedsKeptOfEach + 2), (TestModels.OtherSeed, 1), (Produce, 4), (Garment, 1));

            Inventory withoutAllotment = BotErrands.Spare(inventory, Config, ownsAllotmentHere: false);
            Assert.That(withoutAllotment.Items.GetValueOrDefault(Coin), Is.EqualTo(7), "an allotment's price kept, to buy one");
            Assert.That(withoutAllotment.Items.GetValueOrDefault(Seed), Is.EqualTo(2), "a few of each kind of seed kept");
            Assert.That(withoutAllotment.Items.GetValueOrDefault(TestModels.OtherSeed), Is.EqualTo(0));
            Assert.That(withoutAllotment.Items.GetValueOrDefault(Produce), Is.EqualTo(4));
            Assert.That(withoutAllotment.Items.GetValueOrDefault(Garment), Is.EqualTo(1));

            Inventory withAllotment = BotErrands.Spare(inventory, Config, ownsAllotmentHere: true);
            Assert.That(withAllotment.Items.GetValueOrDefault(Coin), Is.EqualTo(AllotmentPrice + 7 - BotErrands.CoinsKeptWithAllotment), "with an allotment, only the coins for seeds kept");
        }

        [Test]
        public void Sale_IsOfWhatTheMerchantBuys_OfWhatIsSpare_BeyondWhatIsKeptForTrades()
        {
            Inventory spare = BotErrands.Spare(InventoryWith((Coin, 100), (Seed, BotErrands.SeedsKeptOfEach), (Produce, 5)), Config, ownsAllotmentHere: true);
            Assert.That(BotErrands.TryChooseSale(spare, Config, out ItemTypeId type, out int count), Is.True);
            Assert.That((type, count), Is.EqualTo((Produce, 5 - BotErrands.KeptForTrades)), "the produce beyond what is kept for trades; coins the merchant doesn't buy, and the seeds are kept");

            Inventory forTrades = BotErrands.Spare(InventoryWith((Produce, BotErrands.KeptForTrades)), Config, ownsAllotmentHere: true);
            Assert.That(BotErrands.TryChooseSale(forTrades, Config, out _, out _), Is.False, "what is kept for trades isn't sold");

            Inventory onlyKept = BotErrands.Spare(InventoryWith((Coin, BotErrands.CoinsKeptWithAllotment), (Seed, BotErrands.SeedsKeptOfEach)), Config, ownsAllotmentHere: true);
            Assert.That(BotErrands.TryChooseSale(onlyKept, Config, out _, out _), Is.False);
        }

        /// <summary>
        /// A bot that sells everything it is willing to sell, again and again, never sells what it needs to farm.
        /// Whatever it held, the seeds and coins it keeps are still there afterwards, so it can always plant, or buy an allotment and
        /// seeds.
        /// </summary>
        [Test]
        public void SellingAllItWould_NeverLeavesABot_WithoutWhatItNeedsToFarm()
        {
            RandomPCG        rnd   = RandomPCG.CreateFromSeed(7);
            List<ItemTypeId> types = Config.Items.Keys.ToList();
            for (int round = 0; round < 200; round++)
            {
                Inventory inventory = new Inventory();
                foreach (ItemTypeId type in types)
                {
                    if (rnd.NextDouble() < 0.5)
                        inventory.Add(type, rnd.NextIntMinMax(1, 30));
                }
                bool      ownsAllotmentHere = rnd.NextDouble() < 0.5;
                Inventory before       = MetaSerialization.CloneTagged(inventory, MetaSerializationFlags.IncludeAll, TestModels.LatestLogicVersion, Config);

                for (int sale = 0; sale < types.Count + 1 && BotErrands.TryChooseSale(BotErrands.Spare(inventory, Config, ownsAllotmentHere), Config, out ItemTypeId sold, out int count); sale++)
                {
                    Assert.That(Config.MerchantPrices[sold].SellPrice, Is.Not.Null, "only what the merchant buys");
                    Assert.That(inventory.Has(sold, count), Is.True, "only what it holds");
                    inventory.Remove(sold, count);
                }

                Assert.That(BotErrands.TryChooseSale(BotErrands.Spare(inventory, Config, ownsAllotmentHere), Config, out _, out _), Is.False, "everything it would sell is sold");
                foreach (ItemTypeId seed in TestModels.SeedTypes)
                    Assert.That(inventory.Items.GetValueOrDefault(seed), Is.GreaterThanOrEqualTo(Math.Min(before.Items.GetValueOrDefault(seed), BotErrands.SeedsKeptOfEach)), $"its {seed} kept");
                Assert.That(inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(before.Items.GetValueOrDefault(Coin)), "the coins kept (the merchant doesn't buy them)");
            }
        }

        [Test]
        public void SeedPurchase_IsMadeWithAnAllotment_WhenShortOfSeeds_AndWithinTheCoins()
        {
            RandomPCG rnd = RandomPCG.CreateFromSeed(1);
            Inventory shortOfSeeds = InventoryWith((Coin, 100), (Seed, BotErrands.SeedsToBuyBelow - 1));

            Assert.That(BotErrands.TryChooseSeedPurchase(shortOfSeeds, Config, ownsAllotmentHere: false, rnd, out _, out _), Is.False, "no allotment, no seeds wanted");
            Assert.That(BotErrands.TryChooseSeedPurchase(InventoryWith((Coin, 100), (Seed, BotErrands.SeedsToBuyBelow)), Config, ownsAllotmentHere: true, rnd, out _, out _), Is.False, "seeds enough");

            Assert.That(BotErrands.TryChooseSeedPurchase(shortOfSeeds, Config, ownsAllotmentHere: true, rnd, out ItemTypeId seed, out int count), Is.True);
            Assert.That(Config.Crops.GetValueOrDefault(seed), Is.Not.Null, "a seed, which has a crop");
            Assert.That(count, Is.InRange(1, BotErrands.SeedsBought));

            int cheapest = TestModels.SeedTypes.Select(item => Config.MerchantPrices[item].BuyPrice).Where(price => price != null).Min().Value;
            Assert.That(BotErrands.TryChooseSeedPurchase(InventoryWith((Coin, cheapest - 1)), Config, ownsAllotmentHere: true, rnd, out _, out _), Is.False, "nothing it can pay for");
            Assert.That(BotErrands.TryChooseSeedPurchase(InventoryWith((Coin, cheapest)), Config, ownsAllotmentHere: true, rnd, out ItemTypeId one, out int oneCount), Is.True);
            Assert.That(oneCount * Config.MerchantPrices[one].BuyPrice.Value, Is.LessThanOrEqualTo(cheapest), "no more than its coins pay for");
        }

        [Test]
        public void Goods_AreSomeOfOneSpareType_OrNothing()
        {
            RandomPCG rnd   = RandomPCG.CreateFromSeed(3);
            Inventory spare = InventoryWith((Produce, 2), (Garment, 10));
            for (int round = 0; round < 50; round++)
            {
                ItemBundle goods = BotErrands.ChooseGoods(spare, rnd);
                Assert.That(goods.Items, Has.Count.EqualTo(1));
                (ItemTypeId type, int count) = goods.Items.Single();
                Assert.That(count, Is.InRange(1, Math.Min(BotErrands.MaxGoodsCount, spare.Items.GetValueOrDefault(type))));
            }
            Assert.That(BotErrands.ChooseGoods(new Inventory(), rnd).Items, Is.Empty);
        }

        // --- Trades ---

        /// <summary>
        /// Creates a world that <paramref name="first"/> and <paramref name="second"/> have arrived in, both on the spawn point.
        /// The world has the belongings of each of them in custody, with the items in <paramref name="inventory"/> in each inventory.
        /// </summary>
        static WorldModel WorldWith(EntityId first, EntityId second, params (ItemTypeId Type, int Count)[] inventory)
        {
            WorldModel world = TestModels.CreateWorld();
            Assert.That(TestModels.Execute(world, new WorldPlayerArrived(first, "First", new Outfit())), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(world, new WorldPlayerArrived(second, "Second", new Outfit())), Is.EqualTo(MetaActionResult.Success));
            TestModels.PutInCustody(world, first, inventory);
            TestModels.PutInCustody(world, second, inventory);
            return world;
        }

        static void Run(WorldModel world, EntityId sender, WorldClientAction action) => Assert.That(TestModels.ExecuteFrom(world, sender, action), Is.EqualTo(MetaActionResult.Success), action.GetType().Name);

        /// <summary>Advances the world by <paramref name="duration"/>, rounded up to a whole number of ticks.</summary>
        static void Advance(WorldModel world, TimeSpan duration)
        {
            long numTicks = (long)Math.Ceiling(duration.TotalMilliseconds * world.TicksPerSecond / 1000);
            for (long tick = 0; tick < numTicks; tick++)
                world.Tick(checksumCtx: null);
        }

        [Test]
        public void ATradeProposedToTheBot_IsAccepted_Once()
        {
            WorldModel world = WorldWith(Carol, Alice, (Coin, 50));
            Run(world, Carol, new WorldProposeTrade(Alice));
            Trade       trade  = world.Trades.TryGetTradeOf(Alice);
            TradeMemory memory = new TradeMemory(trade.Id);

            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, world.CurrentTime), Is.EqualTo(TradeMove.Accept), "a player's proposal, too");
            memory.Accepted = true;
            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, world.CurrentTime), Is.EqualTo(TradeMove.Wait));
        }

        [Test]
        public void ATradeTheBotProposed_IsCancelled_WhenLeftUnanswered()
        {
            WorldModel world = WorldWith(Alice, Bob, (Coin, 50));
            Run(world, Alice, new WorldProposeTrade(Bob));
            Trade       trade  = world.Trades.TryGetTradeOf(Alice);
            TradeMemory memory = new TradeMemory(trade.Id);
            MetaDuration timeout = MetaDuration.FromMilliseconds((long)BotErrands.ProposalTimeout.TotalMilliseconds);

            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, trade.ChangedAt + timeout - MetaDuration.FromMilliseconds(1)), Is.EqualTo(TradeMove.Wait));
            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, trade.ChangedAt + timeout), Is.EqualTo(TradeMove.Cancel));
            memory.Cancelled = true;
            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, trade.ChangedAt + timeout), Is.EqualTo(TradeMove.Wait), "cancelled once");
        }

        /// <summary>
        /// While the trade is under negotiation, the bot sets its goods once, and waits for the goods to reach the world.
        /// It confirms the trade once the "confirm delay" is over: the time after each change for which the web client holds the Confirm
        /// button off (<see cref="Trade.ConfirmableFrom"/>).
        /// When the other side changes its goods, the trade gets a new revision, and the bot confirms again.
        /// </summary>
        [Test]
        public void UnderNegotiation_TheBotSetsItsGoods_ThenConfirmsEachRevision_AfterTheConfirmDelay()
        {
            WorldModel world = WorldWith(Carol, Alice, (Coin, 50), (Produce, 5));
            Run(world, Carol, new WorldProposeTrade(Alice));
            Trade       trade  = world.Trades.TryGetTradeOf(Alice);
            TradeMemory memory = new TradeMemory(trade.Id) { Accepted = true };
            Run(world, Alice, new WorldRespondToTrade(trade.Id, accept: true));

            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, world.CurrentTime), Is.EqualTo(TradeMove.SetGoods));
            memory.GoodsSet      = true;
            memory.GoodsRevision = trade.Revision;
            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, world.CurrentTime), Is.EqualTo(TradeMove.Wait), "its goods are on their way");

            Run(world, Alice, new WorldSetTradeGoods(trade.Id, new ItemBundle(new MetaDictionary<ItemTypeId, int> { [Produce] = 2 })));
            MetaTime confirmable = trade.ConfirmableFrom(world.SharedConfig);
            if (world.SharedConfig.Global.TradeConfirmDelay > MetaDuration.Zero)
                Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, confirmable - MetaDuration.FromMilliseconds(1)), Is.EqualTo(TradeMove.Wait), "Confirm held off");
            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, confirmable), Is.EqualTo(TradeMove.Confirm));
            memory.ConfirmedRevision = trade.Revision;
            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, confirmable), Is.EqualTo(TradeMove.Wait), "its confirmation is on its way");

            TestModels.SetTime(world, confirmable);
            Run(world, Alice, new WorldConfirmTrade(trade.Id, trade.Revision));
            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, world.CurrentTime), Is.EqualTo(TradeMove.Wait), "confirmed");

            // The other side changes its goods, which makes a new revision. The bot confirms it again once the confirm delay is over.
            Run(world, Carol, new WorldSetTradeGoods(trade.Id, new ItemBundle(new MetaDictionary<ItemTypeId, int> { [Coin] = 3 })));
            Assert.That(trade.HasConfirmed(trade.TryGetSideOf(Alice)), Is.False);
            MetaTime confirmableAgain = trade.ConfirmableFrom(world.SharedConfig);
            if (world.SharedConfig.Global.TradeConfirmDelay > MetaDuration.Zero)
                Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, confirmableAgain - MetaDuration.FromMilliseconds(1)), Is.EqualTo(TradeMove.Wait));
            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, confirmableAgain), Is.EqualTo(TradeMove.Confirm));
        }

        [Test]
        public void UnderNegotiation_WithNoGoodsOnEitherSide_TheBotWaits_ThenCancels()
        {
            WorldModel world = WorldWith(Carol, Alice, (Coin, 5));
            Run(world, Carol, new WorldProposeTrade(Alice));
            Trade trade = world.Trades.TryGetTradeOf(Alice);
            Run(world, Alice, new WorldRespondToTrade(trade.Id, accept: true));
            TradeMemory  memory = new TradeMemory(trade.Id) { Accepted = true, GoodsSet = true };
            MetaDuration empty  = MetaDuration.FromMilliseconds((long)BotErrands.EmptyTradeTimeout.TotalMilliseconds);

            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, trade.ChangedAt + empty - MetaDuration.FromMilliseconds(1)), Is.EqualTo(TradeMove.Wait), "nothing to confirm yet");
            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, trade.ChangedAt + empty), Is.EqualTo(TradeMove.Cancel));
        }

        [Test]
        public void UnderNegotiation_ATradeThatStopsChanging_IsCancelled()
        {
            WorldModel world = WorldWith(Carol, Alice, (Coin, 5), (Produce, 3));
            Run(world, Carol, new WorldProposeTrade(Alice));
            Trade trade = world.Trades.TryGetTradeOf(Alice);
            Run(world, Alice, new WorldRespondToTrade(trade.Id, accept: true));
            Run(world, Alice, new WorldSetTradeGoods(trade.Id, new ItemBundle(new MetaDictionary<ItemTypeId, int> { [Produce] = 1 })));
            TestModels.SetTime(world, trade.ConfirmableFrom(world.SharedConfig));
            Run(world, Alice, new WorldConfirmTrade(trade.Id, trade.Revision));
            TradeMemory  memory = new TradeMemory(trade.Id) { Accepted = true, GoodsSet = true, ConfirmedRevision = trade.Revision };
            MetaDuration stall  = MetaDuration.FromMilliseconds((long)BotErrands.TradeStallTimeout.TotalMilliseconds);

            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, trade.ChangedAt + stall - MetaDuration.FromMilliseconds(1)), Is.EqualTo(TradeMove.Wait), "the player may still confirm");
            Assert.That(BotErrands.NextTradeMove(world, trade, Alice, memory, trade.ChangedAt + stall), Is.EqualTo(TradeMove.Cancel));
        }

        [Test]
        public void TradePartner_IsTheNearestBotStandingFree_WithinTheRadius()
        {
            WorldModel world = TestModels.CreateWorld();
            IntVector2 from  = world.Layout.Spawn;
            TestModels.StandAt(world, Alice, from);
            TestModels.StandAt(world, Carol, from + V(1, 0));  // Carol is a player, so never proposed to.
            TestModels.StandAt(world, Bob, from + V(3, 0));
            TestModels.StandAt(world, Dave, from + V(0, 5));
            MetaTime at = world.CurrentTime;

            Assert.That(BotErrands.ChooseTradePartner(world, Alice, from, BotErrands.TradeSeekRadius, at)?.PlayerId, Is.EqualTo(Bob), "the nearest bot");
            Assert.That(BotErrands.ChooseTradePartner(world, Alice, from, 2, at), Is.Null, "none within two steps but the player");

            world.Characters[Bob].IsAway = true;
            Assert.That(BotErrands.ChooseTradePartner(world, Alice, from, BotErrands.TradeSeekRadius, at)?.PlayerId, Is.EqualTo(Dave), "not one that is away");

            world.Trades.Cooldowns.Add(new TradeCooldown(Alice, Dave, at + MetaDuration.FromSeconds(5)));
            Assert.That(BotErrands.ChooseTradePartner(world, Alice, from, BotErrands.TradeSeekRadius, at), Is.Null, "not one it is held off proposing to");
        }

        /// <summary>
        /// Two bots run a trade to its end through their errand runners, on a world that runs their actions as soon as they send them.
        /// The test has Alice propose, and the runners do the rest: Bob accepts, and each bot puts in some of what it has spare and
        /// confirms once the confirm delay is over.
        /// Then the goods change hands.
        /// </summary>
        [Test]
        public void TwoBots_RunATradeToTheEnd_AndTheGoodsChangeHands()
        {
            (ItemTypeId, int)[] inventory = { (Coin, AllotmentPrice + 20), (Seed, BotErrands.SeedsKeptOfEach), (Produce, 6), (Garment, 2) };
            WorldModel world = WorldWith(Alice, Bob, inventory);
            Driven     alice = new Driven(world, Alice);
            Driven     bob   = new Driven(world, Bob);
            world.ClientListener = new Forwarder(alice, bob);

            Run(world, Alice, new WorldProposeTrade(Bob));
            Inventory aliceBefore = MetaSerialization.CloneTagged(world.Custody.ByPlayer[Alice].Belongings.Inventory, MetaSerializationFlags.IncludeAll, world.LogicVersion, world.GameConfig);
            Inventory bobBefore   = MetaSerialization.CloneTagged(world.Custody.ByPlayer[Bob].Belongings.Inventory, MetaSerializationFlags.IncludeAll, world.LogicVersion, world.GameConfig);

            RunUntilNoTrade(world, alice, bob);

            Assert.That(alice.Tallies.TradesCompleted + bob.Tallies.TradesCompleted, Is.EqualTo(2), $"completed for both: {alice.Tallies.ErrandsText()} / {bob.Tallies.ErrandsText()}");
            Assert.That(bob.Tallies.TradesAccepted, Is.EqualTo(1));
            Assert.That(alice.Tallies.TradesGivenUp + bob.Tallies.TradesGivenUp, Is.EqualTo(0));
            Assert.That(alice.Sent.OfType<WorldSetTradeGoods>().Count(), Is.EqualTo(1), "each sets its goods once");
            Assert.That(bob.Sent.OfType<WorldSetTradeGoods>().Count(), Is.EqualTo(1));

            ItemBundle aliceGave = alice.Sent.OfType<WorldSetTradeGoods>().Single().Goods;
            ItemBundle bobGave   = bob.Sent.OfType<WorldSetTradeGoods>().Single().Goods;
            Inventory  aliceNow  = world.Custody.ByPlayer[Alice].Belongings.Inventory;
            foreach (ItemTypeId type in Config.Items.Keys)
            {
                int expected = aliceBefore.Items.GetValueOrDefault(type) - aliceGave.Items.GetValueOrDefault(type) + bobGave.Items.GetValueOrDefault(type);
                Assert.That(aliceNow.Items.GetValueOrDefault(type), Is.EqualTo(expected), $"Alice's {type}");
            }
            Assert.That(world.Custody.ByPlayer[Bob].Belongings.Inventory.Items.GetValueOrDefault(Seed), Is.EqualTo(bobBefore.Items.GetValueOrDefault(Seed)), "the kept seeds stay");
        }

        /// <summary>
        /// A player trades with a bot.
        /// The bot accepts, sets its goods and confirms.
        /// The player then changes their goods, and the bot confirms the new revision too.
        /// When the player confirms, the trade completes.
        /// </summary>
        [Test]
        public void APlayerTradesWithABot_WhichConfirmsAgain_AfterThePlayerChangesTheirGoods()
        {
            WorldModel world = WorldWith(Carol, Alice, (Coin, AllotmentPrice + 20), (Produce, 6));
            Driven     alice = new Driven(world, Alice);
            world.ClientListener = new Forwarder(alice);

            Run(world, Carol, new WorldProposeTrade(Alice));
            Trade trade = world.Trades.TryGetTradeOf(Alice);
            RunUntil(world, () => trade.HasConfirmed(trade.TryGetSideOf(Alice)), alice);
            Assert.That(alice.Sent.OfType<WorldRespondToTrade>().Single().Accept, Is.True);

            Run(world, Carol, new WorldSetTradeGoods(trade.Id, new ItemBundle(new MetaDictionary<ItemTypeId, int> { [Coin] = 2 })));
            RunUntil(world, () => trade.HasConfirmed(trade.TryGetSideOf(Alice)), alice);
            Assert.That(alice.Sent.OfType<WorldConfirmTrade>().Select(confirm => confirm.Revision), Is.EqualTo(new[] { trade.Revision - 1, trade.Revision }), "confirmed each revision once");

            Run(world, Carol, new WorldConfirmTrade(trade.Id, trade.Revision));
            Assert.That(world.Trades.TryGetTradeOf(Alice), Is.Null);
            Assert.That(alice.Tallies.TradesCompleted, Is.EqualTo(1));
        }

        /// <summary>
        /// Ticks the bots and the world, one world tick (100 ms) at a time, until neither bot is in a trade.
        /// Fails the test if that takes more than a minute of world time.
        /// </summary>
        static void RunUntilNoTrade(WorldModel world, params Driven[] bots) => RunUntil(world, () => bots.All(bot => world.Trades.TryGetTradeOf(bot.PlayerId) == null), bots);

        static void RunUntil(WorldModel world, Func<bool> done, params Driven[] bots)
        {
            DateTime now = new DateTime(2026, 11, 19, 12, 0, 0, DateTimeKind.Utc);
            for (int step = 0; step < 600; step++)
            {
                foreach (Driven bot in bots)
                    bot.Tick(now);
                if (done())
                    return;
                Advance(world, TimeSpan.FromMilliseconds(100));
                now += TimeSpan.FromMilliseconds(100);
            }
            Assert.Fail("The bots didn't get there within a minute");
        }

        /// <summary>
        /// A bot's errand runner on the test's world.
        /// Each action that the bot sends runs on the world right away, as the server runs an action from the bot.
        /// </summary>
        sealed class Driven : IErrandBot
        {
            readonly WorldModel _world;
            readonly RandomPCG  _rnd = RandomPCG.CreateFromSeed(11);

            public EntityId              PlayerId { get; }
            public BotErrandRunner       Runner   { get; }
            public BotItemTallies        Tallies  { get; } = new BotItemTallies();
            public List<WorldClientAction> Sent   { get; } = new List<WorldClientAction>();

            public Driven(WorldModel world, EntityId playerId)
            {
                _world   = world;
                PlayerId = playerId;
                Runner   = new BotErrandRunner(this);
            }

            /// <summary>Ticks the runner without letting it start an errand, so that only the trade goes on.</summary>
            public void Tick(DateTime now)
            {
                CharacterPose pose = _world.GetPose(_world.Characters[PlayerId], _world.CurrentTime);
                Runner.Tick(now, _world, PlayerId, pose, movesRefused: 0, mayStart: false, dropsOnTheirWay: 0, pace: 1, Enum.GetValues<BotErrand>(), treasureHuntChance: 1, _rnd);
            }

            public void Move(IntVector2 destination) => Assert.Fail("No walking in a trade between characters side by side");

            public void Send(WorldClientAction action)
            {
                Sent.Add(action);
                TestModels.ExecuteFrom(_world, PlayerId, action);
            }

            public void SendChat(string text) { } // The trade tests ignore chat.

            public void Count(Action<BotItemTallies> change) => change(Tallies);
        }

        /// <summary>
        /// The world's client listener, which passes each bot's runner what the bot's world client would pass it:
        /// the answers to the bot's own actions, the end of the bot's own trades, and every dig in the world.
        /// </summary>
        sealed class Forwarder : IWorldModelClientListener
        {
            readonly List<(EntityId PlayerId, IWorldModelClientListener Runner)> _bots;

            public Forwarder(params Driven[] bots) => _bots = bots.Select(bot => (bot.PlayerId, (IWorldModelClientListener)bot.Runner)).ToList();

            public Forwarder(params Searcher[] bots) => _bots = bots.Select(bot => (bot.PlayerId, (IWorldModelClientListener)bot.Runner)).ToList();

            IWorldModelClientListener Of(EntityId playerId) => _bots.FirstOrDefault(bot => bot.PlayerId == playerId).Runner;

            public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }
            public void OnAllotmentBought(EntityId playerId, AllotmentId allotment) => Of(playerId)?.OnAllotmentBought(playerId, allotment);
            public void OnBuyRefused(EntityId playerId, AllotmentId allotment, MetaActionResult result) => Of(playerId)?.OnBuyRefused(playerId, allotment, result);
            public void OnPlanted(EntityId playerId, Crop crop) => Of(playerId)?.OnPlanted(playerId, crop);
            public void OnPlantRefused(EntityId playerId, ItemTypeId seed, IntVector2 tile, MetaActionResult result) => Of(playerId)?.OnPlantRefused(playerId, seed, tile, result);
            public void OnHarvested(EntityId playerId, Crop crop) => Of(playerId)?.OnHarvested(playerId, crop);
            public void OnHarvestRefused(EntityId playerId, IntVector2 tile, MetaActionResult result) => Of(playerId)?.OnHarvestRefused(playerId, tile, result);
            public void OnHandoutClaim(EntityId playerId, int coins, MetaActionResult result) => Of(playerId)?.OnHandoutClaim(playerId, coins, result);
            public void OnTradeActionRefused(EntityId playerId, WorldTradeAction action, MetaActionResult result) => Of(playerId)?.OnTradeActionRefused(playerId, action, result);
            public void OnSellToMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result) => Of(playerId)?.OnSellToMerchant(playerId, item, count, coins, result);
            public void OnBuyFromMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result) => Of(playerId)?.OnBuyFromMerchant(playerId, item, count, coins, result);
            public void OnChatRefused(EntityId playerId, string text, ChatRefusal refusal) => Of(playerId)?.OnChatRefused(playerId, text, refusal);
            public void OnDigRefused(EntityId playerId, MetaActionResult result) => Of(playerId)?.OnDigRefused(playerId, result);

            public void OnDug(EntityId playerId, IntVector2 tile, DigResult result, ItemBundle contents)
            {
                foreach ((EntityId _, IWorldModelClientListener runner) in _bots)
                    runner.OnDug(playerId, tile, result, contents);
            }

            public void OnTradeEnded(Trade trade, TradeEndReason reason, EntityId causedBy)
            {
                foreach ((EntityId playerId, IWorldModelClientListener runner) in _bots)
                {
                    if (trade.Involves(playerId))
                        runner.OnTradeEnded(trade, reason, causedBy);
                }
            }
        }

        // --- Allotments and farming ---

        [Test]
        public void AllotmentToBuy_IsTheNearestVacantOne_WhileTheBotHasNoneHere_AndCanPay_AndHalfAreVacant()
        {
            WorldModel          world     = TestModels.CreateWorld();
            BelongingsInCustody inCustody = TestModels.PutInCustody(world, Alice, (Coin, AllotmentPrice));
            IntVector2          from      = world.Layout.Spawn;

            Assert.That(BotErrands.TryChooseAllotmentToBuy(world, Alice, inCustody.Belongings, from, out AllotmentId allotment, out IntVector2 tile), Is.True);
            Assert.That(world.Layout.TryGetAllotmentAt(tile), Is.EqualTo(allotment));
            int steps = Math.Max(Math.Abs(tile.X - from.X), Math.Abs(tile.Y - from.Y));
            foreach (AllotmentId other in world.Layout.AllotmentIds)
            {
                int nearest = world.Layout.GetAllotmentTiles(other).Min(t => Math.Max(Math.Abs(t.X - from.X), Math.Abs(t.Y - from.Y)));
                Assert.That(nearest, Is.GreaterThanOrEqualTo(steps), $"allotment {other} is nearer");
            }

            inCustody.Belongings.Inventory.Remove(Coin, 1);
            Assert.That(BotErrands.TryChooseAllotmentToBuy(world, Alice, inCustody.Belongings, from, out _, out _), Is.False, "short of the price");
            inCustody.Belongings.Inventory.Add(Coin, 1);

            // Carol takes allotments until half or fewer are vacant. The bots leave those to players.
            List<AllotmentId> all = world.Layout.AllotmentIds.ToList();
            for (int ndx = 0; ndx < (all.Count + 1) / 2; ndx++)
                TestModels.GiveAllotment(world, Carol, all[ndx]);
            Assert.That(BotErrands.TryChooseAllotmentToBuy(world, Alice, inCustody.Belongings, from, out _, out _), Is.False, "half or fewer vacant");
            world.AllotmentOwners.Remove(all[0]);
            Assert.That(BotErrands.TryChooseAllotmentToBuy(world, Alice, inCustody.Belongings, from, out AllotmentId vacant, out _), Is.True);
            Assert.That(world.TryGetAllotmentOwner(vacant), Is.EqualTo(EntityId.None));

            TestModels.GiveAllotment(world, Alice, vacant);
            Assert.That(BotErrands.TryChooseAllotmentToBuy(world, Alice, inCustody.Belongings, from, out _, out _), Is.False, "it has one here");
        }

        [Test]
        public void FarmSpot_ReachesTheMostWork_OnTheBotsOwnAllotment()
        {
            WorldModel  world     = TestModels.CreateWorld();
            AllotmentId allotment = TestModels.Allotment(0);
            TestModels.PutInCustody(world, Alice, (Seed, 5));
            MetaTime at = world.CurrentTime;

            Assert.That(BotErrands.TryChooseFarmSpot(world, Alice, world.Layout.Spawn, plantsWanted: 4, at, out _), Is.False, "no allotment");

            TestModels.GiveAllotment(world, Alice, allotment);
            Assert.That(BotErrands.TryChooseFarmSpot(world, Alice, world.Layout.Spawn, plantsWanted: 0, at, out _), Is.False, "nothing ripe and nothing to plant");
            Assert.That(BotErrands.TryChooseFarmSpot(world, Alice, world.Layout.Spawn, plantsWanted: 4, at, out IntVector2 spot), Is.True);
            Assert.That(world.Layout.TryGetAllotmentAt(spot), Is.EqualTo(allotment));

            // With a ripe crop of its own and nothing to plant, the bot stands within reach of the crop.
            IntVector2 cropTile = world.Layout.GetAllotmentTiles(allotment).Last();
            world.Crops.Add(cropTile, Crop.Plant(Config.Crops[Seed], Config, cropTile, Alice, at - Config.Crops[Seed].GrowTime));
            Assert.That(BotErrands.TryChooseFarmSpot(world, Alice, world.Layout.Spawn, plantsWanted: 0, at, out IntVector2 toHarvest), Is.True);
            Assert.That(PositionRules.AreTilesAdjacent(toHarvest, cropTile), Is.True);
        }

        // --- Treasure ---

        static ItemTypeId Shovel => TestModels.Shovel;
        static int ShovelPrice => Config.MerchantPrices[Shovel].BuyPrice.Value;

        [Test]
        public void Spare_KeepsOneShovel_SoThatItIsNeverSoldTradedOrDropped()
        {
            Assert.That(BotErrands.KeptOf(Shovel, Config, ownsAllotmentHere: true), Is.EqualTo(BotErrands.ShovelsKept));
            Assert.That(BotErrands.Spare(InventoryWith((Shovel, 1), (Produce, 3)), Config, ownsAllotmentHere: true).Items.GetValueOrDefault(Shovel), Is.EqualTo(0), "the one it holds is kept");
            Assert.That(BotErrands.Spare(InventoryWith((Shovel, 3)), Config, ownsAllotmentHere: false).Items.GetValueOrDefault(Shovel), Is.EqualTo(3 - BotErrands.ShovelsKept), "only those beyond it are spare");

            RandomPCG rnd = RandomPCG.CreateFromSeed(4);
            Inventory spare = BotErrands.Spare(InventoryWith((Shovel, 1), (Produce, 5)), Config, ownsAllotmentHere: true);
            for (int round = 0; round < 30; round++)
                Assert.That(BotErrands.ChooseGoods(spare, rnd).Items.ContainsKey(Shovel), Is.False, "never put in a trade");
            Assert.That(BotErrands.TryChooseSale(spare, Config, out ItemTypeId sold, out _) && sold == Shovel, Is.False, "never sold");
        }

        [Test]
        public void ShovelPurchase_IsMade_WithoutAShovel_FromTheCoinsSpare()
        {
            Assume.That(Config.MerchantPrices[Shovel].BuyPrice, Is.Not.Null, "the merchant sells shovels");
            foreach (bool ownsAllotmentHere in new[] { false, true })
            {
                int kept = BotErrands.KeptOf(Coin, Config, ownsAllotmentHere);
                Assert.That(BotErrands.TryChooseShovelPurchase(InventoryWith((Coin, kept + ShovelPrice - 1)), Config, ownsAllotmentHere, out _), Is.False, $"the coins it keeps aren't spent on one (owns an allotment: {ownsAllotmentHere})");
                Assert.That(BotErrands.TryChooseShovelPurchase(InventoryWith((Coin, kept + ShovelPrice)), Config, ownsAllotmentHere, out ItemTypeId shovel), Is.True, $"owns an allotment: {ownsAllotmentHere}");
                Assert.That(shovel, Is.EqualTo(Shovel));
                Assert.That(BotErrands.TryChooseShovelPurchase(InventoryWith((Coin, kept + ShovelPrice), (Shovel, 1)), Config, ownsAllotmentHere, out _), Is.False, "it has one");
            }
        }

        [Test]
        public void AShovelToBuy_IsMerchantBusiness()
        {
            WorldModel world = TestModels.CreateWorld();
            TestModels.StandAt(world, Alice, world.Layout.Spawn);
            RandomPCG rnd = RandomPCG.CreateFromSeed(2);

            // Alice has no allotment, nothing to sell, and too many coins to claim the handout, so only the shovel takes her to the
            // merchant.
            BelongingsInCustody inCustody = TestModels.PutInCustody(world, Alice, (Coin, AllotmentPrice + ShovelPrice));
            Assume.That(Config.Global.MerchantHandoutMaxCoins, Is.LessThan(AllotmentPrice + ShovelPrice));
            Assert.That(BotErrands.HasMerchantBusiness(world, Alice, inCustody.Belongings, rnd), Is.True);

            inCustody.Belongings.Inventory.Add(Shovel, 1);
            Assert.That(BotErrands.HasMerchantBusiness(world, Alice, inCustody.Belongings, rnd), Is.False, "it has one");
        }

        /// <summary>
        /// Returns a map of the tests' own, 12 × 7 tiles, for the tests of the labels that a bot sees.
        /// It has water, two boulders and a big tree (props with hints), a path, the spawn point, an allotment and the merchant, placed so
        /// that some grass tiles are next to more than one of them.
        /// The tests name its tiles as <c>(x, y)</c>, where x is the column and y the row in the rows below.
        /// </summary>
        static MapLayoutInfo HintMap()
        {
            string[][] rows =
            {
                new[] { "#", "#", "#",         "#", "#",   "#", "#", "#",         "#", "#",          "#", "#" },
                new[] { "#", "S", ".",         "~", ".",   ".", ".", ".",         ".", "#:big-tree", "#", "#" },
                new[] { "#", ".", ".",         ".", ".",   ".", ".", ".",         ".", "#",          "#", "#" },
                new[] { "#", ".", "#:boulder", ".", ".",   "_", ".", "#:boulder", ".", ".",          ".", "#" },
                new[] { "#", "T", "T",         ".", "A:a", ".", ".", ".",         ".", ".",          ".", "#" },
                new[] { "#", "T", "T",         ".", ".",   ".", ".", ".",         ".", ".",          ".", "#" },
                new[] { "#", "#", "#",         "#", "#",   "#", "#", "#",         "#", "#",          "#", "#" },
            };
            List<string>  errors = new List<string>();
            MapLayoutInfo layout = MapLayoutParser.TryParse(MapLayoutId.FromString("Hints"), rows.Select(row => (IReadOnlyList<string>)row).ToList(), errors);
            Assert.That(errors, Is.Empty);
            return layout;
        }

        /// <summary>
        /// A bot labels "plain grass" (grass other than the spawn point) by its eight neighbours, by the same rule as
        /// <c>tools/mark-treasure-tiles.py</c>: water comes first, then the first prop with a hint, reading the 3 × 3 square around the
        /// tile row by row.
        /// The spawn point, a path, an allotment, water, and grass with only obstacles that no prop covers beside it get no label.
        /// </summary>
        [Test]
        public void SeenLabels_PutWaterFirst_ThenTheFirstHintedProp()
        {
            MapLayoutInfo layout = HintMap();
            Assume.That(Config.Props.GetValueOrDefault(PropId.FromString("big-tree"))?.Hint, Is.Not.Null, "the big tree has a hint");
            Assume.That(Config.Props.GetValueOrDefault(PropId.FromString("boulder"))?.Hint, Is.Not.Null, "the boulder has a hint");
            TreasureHintId tree    = Config.Props[PropId.FromString("big-tree")].Hint.GetItem(Config).Label;
            TreasureHintId boulder = Config.Props[PropId.FromString("boulder")].Hint.GetItem(Config).Label;
            Dictionary<IntVector2, TreasureHintId> propHints = BotErrands.PropHintsOf(layout, Config);
            Assert.That(propHints.Keys, Is.EquivalentTo(new[] { V(9, 1), V(10, 1), V(9, 2), V(10, 2), V(2, 3), V(7, 3) }), "the tree's footprint and the boulders");

            TreasureHintId LabelOf(IntVector2 tile) => BotErrands.TryGetSeenLabel(layout, propHints, tile);
            Assert.That(LabelOf(V(2, 1)), Is.EqualTo(BotErrands.PondLabel), "by the water");
            Assert.That(LabelOf(V(3, 2)), Is.EqualTo(BotErrands.PondLabel), "by the water and a boulder: water first");
            Assert.That(LabelOf(V(1, 2)), Is.EqualTo(boulder), "by a boulder");
            Assert.That(LabelOf(V(8, 1)), Is.EqualTo(tree), "by the tree");
            Assert.That(LabelOf(V(8, 2)), Is.EqualTo(tree), "by the tree and a boulder: the tree comes first in reading order");
            Assert.That(LabelOf(V(6, 3)), Is.EqualTo(boulder));
            Assert.That(LabelOf(V(10, 5)), Is.Null, "only obstacles that no prop covers beside it");
            Assert.That(LabelOf(V(1, 1)), Is.Null, "the spawn point");
            Assert.That(LabelOf(V(5, 3)), Is.Null, "a path");
            Assert.That(LabelOf(V(4, 4)), Is.Null, "an allotment");
            Assert.That(LabelOf(V(3, 1)), Is.Null, "water");
        }

        [Test]
        public void SearchTiles_AreThePlainGrassOfTheRegion_TheHintedOnesApart()
        {
            MapLayoutInfo layout = HintMap();
            BotErrands.SearchTilesOf(layout, Config, TreasureRegion.NorthWest, BotErrands.PondLabel, out List<IntVector2> hinted, out List<IntVector2> others);
            Assert.That(hinted, Is.EqualTo(new[] { V(2, 1), V(2, 2), V(3, 2) }), "by the water, in reading order");
            Assert.That(others, Is.EqualTo(new[] { V(1, 2) }), "the rest of the north-west's plain grass, not the spawn point or the water");

            BotErrands.SearchTilesOf(layout, Config, TreasureRegion.NorthWest, TreasureHintId.FromString("no-such-label"), out List<IntVector2> none, out List<IntVector2> all);
            Assert.That(none, Is.Empty, "a label the rule never gives points nowhere");
            Assert.That(all, Is.EqualTo(new[] { V(2, 1), V(1, 2), V(2, 2), V(3, 2) }), "so every plain grass tile of the region is searched");

            TreasureHintId boulder = Config.Props[PropId.FromString("boulder")].Hint.GetItem(Config).Label;
            foreach (TreasureRegion region in Enum.GetValues<TreasureRegion>())
            {
                BotErrands.SearchTilesOf(layout, Config, region, boulder, out List<IntVector2> byBoulder, out List<IntVector2> rest);
                Assert.That(byBoulder.Concat(rest).All(tile => layout.TreasureRegionOf(tile) == region && BotErrands.IsPlainGrass(layout, tile)), Is.True, $"{region}");
            }
        }

        /// <summary>
        /// On every shipped layout, the tiles that a bot thinks a hint points to, in each region, are exactly the layout's treasure tiles
        /// of that label in that region.
        /// The bot works them out from what a client has: here, a copy of the layout without the server-only
        /// <see cref="MapLayoutInfo.TreasureSpots"/> that they are compared with.
        /// </summary>
        [Test]
        public void OnEveryShippedLayout_TheTilesAHintPointsTo_AreItsTreasureTilesOfThatLabel()
        {
            foreach (MapLayoutInfo layout in Config.MapLayouts.Values)
            {
                // The layout as a client has it, with everything except the server-only treasure tiles.
                MapLayoutInfo clientLayout = new MapLayoutInfo(layout.Id, layout.Width, layout.Height, layout.Tiles, layout.TileAllotments,
                    layout.Merchant, layout.Spawn, treasureSpots: null, layout.Props);
                foreach (TreasureRegion region in Enum.GetValues<TreasureRegion>())
                {
                    foreach (TreasureHintId label in Config.TreasureHints.Keys)
                    {
                        BotErrands.SearchTilesOf(clientLayout, Config, region, label, out List<IntVector2> hinted, out _);
                        List<IntVector2> spots = layout.TreasureSpots.Where(spot => TestModels.HintOf(spot) == label && layout.TreasureRegionOf(spot.Tile) == region).Select(spot => spot.Tile).ToList();
                        Assert.That(hinted, Is.EqualTo(spots), $"{label} in the {region} of {layout.Id}");
                    }
                }
            }
        }

        [Test]
        public void ASearch_LeavesOutRuledOutAndUnreachedTiles_ThenFallsBackToTheRest()
        {
            TreasureSearch search = new TreasureSearch(treasureId: 3, hinted: new[] { V(1, 1), V(2, 1) }, others: new[] { V(9, 9) });
            RandomPCG      rnd    = RandomPCG.CreateFromSeed(6);

            search.RuleOut(V(1, 1));
            for (int round = 0; round < 10; round++)
            {
                Assert.That(search.TryChooseTile(V(0, 0), rnd, out IntVector2 tile), Is.True);
                Assert.That(tile, Is.EqualTo(V(2, 1)), "the hinted tile not dug yet");
            }

            search.MarkUnreached(V(2, 1));
            Assert.That(search.TryChooseTile(V(0, 0), rnd, out IntVector2 fallback), Is.True);
            Assert.That(fallback, Is.EqualTo(V(9, 9)), "every hinted tile out: the rest of the region");

            search.RuleOut(V(9, 9));
            Assert.That(search.TryChooseTile(V(0, 0), rnd, out _), Is.False, "nothing left to dig");
        }

        [Test]
        public void TheTileToDig_IsOneOfTheFewNearest_AtRandom()
        {
            List<IntVector2> tiles = new List<IntVector2> { V(10, 0), V(1, 0), V(0, 7), V(2, 2), V(3, 0), V(0, 20) };
            List<IntVector2> nearest = new List<IntVector2> { V(1, 0), V(2, 2), V(3, 0) };
            Assume.That(BotErrands.DigTileChoices, Is.EqualTo(nearest.Count));
            RandomPCG           rnd    = RandomPCG.CreateFromSeed(8);
            HashSet<IntVector2> chosen = new HashSet<IntVector2>();
            for (int round = 0; round < 60; round++)
                chosen.Add(BotErrands.ChooseDigTile(tiles, V(0, 0), rnd));
            Assert.That(chosen, Is.EquivalentTo(nearest), "each of the nearest now and then, and nothing further");
            Assert.That(BotErrands.ChooseDigTile(new[] { V(5, 5) }, V(0, 0), rnd), Is.EqualTo(V(5, 5)));
        }

        /// <summary>
        /// A bot decides to hunt a treasure with the chance it is given.
        /// A bot that hunts it gets a random "search delay" in <see cref="BotErrands.TreasureSearchDelay"/>, which is how long after the
        /// burial it waits before it starts searching.
        /// It also speaks of the treasure with the chance <see cref="BotErrands.TreasureChatChance"/>; a bot that doesn't hunt the treasure
        /// never speaks of it.
        /// Over many draws from a seeded random number generator, the fractions are near the chances, and the search delays spread evenly
        /// over the range.
        /// </summary>
        [Test]
        public void ATreasureDecision_HuntsWithTheChanceGiven_WithASearchDelayInTheRange_AndSpeaksOfItSometimes()
        {
            (TimeSpan min, TimeSpan max) = BotErrands.TreasureSearchDelay;
            RandomPCG rnd       = RandomPCG.CreateFromSeed(14);
            const int Draws     = 10_000;
            const double Chance = 0.3;
            int      hunts     = 0;
            int      speaks    = 0;
            TimeSpan earliest  = TimeSpan.MaxValue;
            TimeSpan latest    = TimeSpan.Zero;
            double   totalSecs = 0;
            for (int draw = 0; draw < Draws; draw++)
            {
                TreasureDecision decision = BotErrands.DecideOnTreasure(treasureId: 7, Chance, rnd);
                Assert.That(decision.TreasureId, Is.EqualTo(7));
                Assert.That(decision.HasSetOut, Is.False);
                if (!decision.Hunts)
                {
                    Assert.That(decision.SaysLine, Is.False, "only a bot that hunts a treasure speaks of it");
                    continue;
                }
                hunts++;
                speaks += decision.SaysLine ? 1 : 0;
                Assert.That(decision.SearchDelay, Is.InRange(min, max));
                earliest   = decision.SearchDelay < earliest ? decision.SearchDelay : earliest;
                latest     = decision.SearchDelay > latest ? decision.SearchDelay : latest;
                totalSecs += decision.SearchDelay.TotalSeconds;
            }

            Assert.That(hunts / (double)Draws, Is.EqualTo(Chance).Within(0.02), "the bots that hunt it");
            Assert.That(speaks / (double)hunts, Is.EqualTo(BotErrands.TreasureChatChance).Within(0.03), "of those, the bots that speak of it");
            double span = (max - min).TotalSeconds;
            Assert.That(earliest.TotalSeconds, Is.LessThan(min.TotalSeconds + span * 0.05), "spread over the range");
            Assert.That(latest.TotalSeconds, Is.GreaterThan(max.TotalSeconds - span * 0.05), "spread over the range");
            Assert.That(totalSecs / hunts, Is.EqualTo(min.TotalSeconds + span / 2).Within(span * 0.05), "evenly");

            for (int draw = 0; draw < 100; draw++)
            {
                Assert.That(BotErrands.DecideOnTreasure(treasureId: 7, huntChance: 1, rnd).Hunts, Is.True, "every bot, at 1");
                Assert.That(BotErrands.DecideOnTreasure(treasureId: 7, huntChance: 0, rnd).Hunts, Is.False, "none, at 0");
            }
        }

        [Test]
        public void ABot_StartsSearching_ItsSearchDelayAfterTheBurial_DividedByThePace_ForATreasureItHunts_WithAShovel()
        {
            WorldModel          world     = TestModels.CreateWorld();
            BelongingsInCustody inCustody = TestModels.PutInCustody(world, Alice);
            IntVector2          tile      = world.Layout.TreasureSpots[0].Tile;
            TestModels.Execute(world, new WorldBuryTreasure(new TreasureBurial(tile, TestModels.HintOf(world.Layout.TreasureSpots[0]), world.Layout.TreasureRegionOf(tile), new ItemBundle(new MetaDictionary<ItemTypeId, int> { [Coin] = 1 }))));
            BuriedTreasure treasure = world.Treasure.Buried;

            TimeSpan         searchDelay = TimeSpan.FromMilliseconds(13_500);
            TreasureDecision hunts       = new TreasureDecision(treasure.Id, hunts: true, searchDelay, saysLine: false);
            Assert.That(BotErrands.SearchFrom(treasure, searchDelay, pace: 1), Is.EqualTo(treasure.BuriedAt + MetaDuration.FromMilliseconds(13_500)));
            Assert.That(BotErrands.SearchFrom(treasure, searchDelay, pace: 4), Is.EqualTo(treasure.BuriedAt + MetaDuration.FromMilliseconds(13_500 / 4)));

            MetaTime from = BotErrands.SearchFrom(treasure, searchDelay, pace: 1);
            Assert.That(BotErrands.MaySearch(world, hunts, inCustody.Belongings, from, pace: 1), Is.False, "no shovel");
            inCustody.Belongings.Inventory.Add(Shovel, 1);
            Assert.That(BotErrands.MaySearch(world, hunts, inCustody.Belongings, from - MetaDuration.FromMilliseconds(1), pace: 1), Is.False, "the search delay");
            Assert.That(BotErrands.MaySearch(world, hunts, inCustody.Belongings, from, pace: 1), Is.True);

            MetaTime later = from + MetaDuration.FromMinutes(10);
            TreasureDecision doesntHunt = new TreasureDecision(treasure.Id, hunts: false, TimeSpan.Zero, saysLine: false);
            Assert.That(BotErrands.MaySearch(world, doesntHunt, inCustody.Belongings, later, pace: 1), Is.False, "a treasure it doesn't hunt");
            TreasureDecision another = new TreasureDecision(treasure.Id + 1, hunts: true, searchDelay, saysLine: false);
            Assert.That(BotErrands.MaySearch(world, another, inCustody.Belongings, later, pace: 1), Is.False, "decided on another treasure");

            TestModels.Execute(world, new WorldRemoveTreasure());
            Assert.That(BotErrands.MaySearch(world, hunts, inCustody.Belongings, later, pace: 1), Is.False, "no treasure");
        }

        [Test]
        public void TreasureLines_AreMessagesTheChatTakes_WithEveryHint()
        {
            int maxLength = Config.Global.ChatMaxMessageLength;
            foreach (string line in BotErrands.TreasureLines)
                Assert.That(ChatText.Check(line, maxLength), Is.EqualTo(ChatRefusal.None), line);
            string longest = new string('x', TreasureConfigValidation.MaxHintTextLength);
            foreach (string template in BotErrands.TreasureLinesWithHint)
            {
                Assert.That(template, Does.Contain("{0}"), "says the hint");
                foreach (string hint in Config.TreasureHints.Values.Select(hint => hint.Text).Append(longest))
                {
                    string line = string.Format(System.Globalization.CultureInfo.InvariantCulture, template, hint);
                    Assert.That(ChatText.Check(line, maxLength), Is.EqualTo(ChatRefusal.None), line);
                }
            }
            Assert.That(BotErrands.TreasureLines.Intersect(BotErrands.ChatLines), Is.Empty, "kept apart from the other lines");
        }

        [Test]
        public void ATreasureLine_SaysTheHint_OrAFixedLine_WhenTheHintWouldntDo()
        {
            RandomPCG rnd  = RandomPCG.CreateFromSeed(12);
            string    hint = Config.TreasureHints.Values.First().Text;
            for (int round = 0; round < 20; round++)
            {
                Assert.That(BotErrands.ChooseTreasureLine(hint, Config.Global.ChatMaxMessageLength, rnd), Does.Contain(hint));
                Assert.That(BotErrands.TreasureLines, Does.Contain(BotErrands.ChooseTreasureLine(null, Config.Global.ChatMaxMessageLength, rnd)), "no hint text");
                Assert.That(BotErrands.TreasureLines, Does.Contain(BotErrands.ChooseTreasureLine(hint, maxLength: 10, rnd)), "too long with it");
            }
        }

        /// <summary>
        /// A bot with a shovel finds a treasure buried near it, through its errand runner on the test's world.
        /// It digs only tiles of the hint's region, each of them once, and none of its digs is refused, for the dig cooldown or otherwise.
        /// The search ends when the bot finds the treasure, and no new search starts while no treasure waits.
        /// </summary>
        [Test]
        public void ABotWithAShovel_FindsATreasure_WhereTheHintPoints()
        {
            WorldModel world = TestModels.CreateWorld();
            Searcher   alice = new Searcher(world, Alice, seed: 1);
            world.ClientListener = new Forwarder(alice);
            TestModels.StandAt(world, Alice, world.Layout.Spawn);
            TestModels.PutInCustody(world, Alice, (Shovel, 1), (Coin, 3));
            TreasureBurial burial = TreasureRules.TryChooseBurial(world, RandomPCG.CreateFromSeed(1), near: world.Layout.Spawn + V(3, 3));
            Assert.That(TestModels.Execute(world, new WorldBuryTreasure(burial)), Is.EqualTo(MetaActionResult.Success));

            RunSearchers(world, () => world.Treasure.Buried == null, TimeSpan.FromMinutes(3), alice);

            Assert.That(alice.Tallies.TreasuresFound, Is.EqualTo(1), alice.Tallies.ErrandsText());
            Assert.That(alice.Tallies.DigsRefused, Is.EqualTo(0), alice.Tallies.ErrandsText());
            Assert.That(alice.Dug.Last(), Is.EqualTo(burial.Tile));
            Assert.That(alice.Dug, Is.Unique, "each tile dug once");
            Assert.That(alice.Dug.All(tile => world.Layout.TreasureRegionOf(tile) == burial.Region), Is.True, "in the hint's region");
            Assert.That(world.Custody.ByPlayer[Alice].Belongings.Inventory.Items.GetValueOrDefault(Shovel), Is.EqualTo(1), "the shovel kept");

            int digs = alice.Dug.Count;
            RunSearchers(world, () => false, TimeSpan.FromSeconds(30), false, alice);
            Assert.That(alice.Dug, Has.Count.EqualTo(digs), "no digging while no treasure waits");
        }

        /// <summary>
        /// Two bots search for one treasure, which is on a tile that nobody can dig, so the search goes on.
        /// Each bot hears of the other's digs, as every client does, and skips the tiles that the other has dug, so no tile is dug twice.
        /// </summary>
        [Test]
        public void TwoBots_LearnFromEachOthersDigs()
        {
            WorldModel world = WorldWithAnUnfindableTreasure();
            Searcher   alice = new Searcher(world, Alice, seed: 2);
            Searcher   bob   = new Searcher(world, Bob, seed: 3);
            world.ClientListener = new Forwarder(alice, bob);
            foreach (EntityId bot in new[] { Alice, Bob })
            {
                TestModels.StandAt(world, bot, world.Layout.Spawn);
                TestModels.PutInCustody(world, bot, (Shovel, 1), (Coin, 3));
            }

            RunSearchers(world, () => alice.Dug.Count + bob.Dug.Count >= 3 * BotErrands.DigsPerSearch, TimeSpan.FromMinutes(5), alice, bob);
            Assert.That(alice.Dug, Is.Not.Empty);
            Assert.That(bob.Dug, Is.Not.Empty);
            Assert.That(alice.Dug.Concat(bob.Dug), Is.Unique, "no tile dug twice");
        }

        /// <summary>
        /// A bot decides once per treasure whether it hunts it.
        /// It keeps to that decision when its errands start afresh, as they do when the bot comes back into the world, whatever the hunt
        /// chance has become since:
        /// <list type="bullet">
        /// <item>A bot that doesn't hunt the treasure never digs for it, although it buys a shovel and keeps it.</item>
        /// <item>A bot that hunts the treasure goes on digging.</item>
        /// </list>
        /// A new treasure is decided on afresh, with the hunt chance as it is then.
        /// </summary>
        [Test]
        public void ABot_DecidesOncePerTreasure_WhetherItHuntsIt_AndKeepsToItWhenItStartsAfresh()
        {
            Assume.That(Config.MerchantPrices[Shovel].BuyPrice, Is.Not.Null, "the merchant sells shovels");
            WorldModel world = WorldWithAnUnfindableTreasure();
            Searcher   alice = new Searcher(world, Alice, seed: 5) { HuntChance = 0 };
            world.ClientListener = new Forwarder(alice);
            TestModels.StandAt(world, Alice, world.Layout.Spawn);
            // Alice owns an allotment here, so she keeps only the coins for seeds, and spends the rest on a shovel.
            TestModels.PutInCustody(world, Alice, (Coin, BotErrands.KeptOf(Coin, Config, ownsAllotmentHere: true) + ShovelPrice));
            TestModels.GiveAllotment(world, Alice, TestModels.Allotment(world, 1));

            RunSearchers(world, () => alice.Tallies.ShovelsBought > 0, TimeSpan.FromMinutes(3), alice);
            RunSearchers(world, () => false, TimeSpan.FromMinutes(1), false, alice);
            Assert.That(alice.Dug, Is.Empty, "a treasure it doesn't hunt");
            alice.Runner.Stop();
            alice.HuntChance = 1;
            RunSearchers(world, () => false, TimeSpan.FromMinutes(2), false, alice);
            Assert.That(alice.Dug, Is.Empty, "still a treasure it doesn't hunt");
            Assert.That(world.Custody.ByPlayer[Alice].Belongings.Inventory.Items.GetValueOrDefault(Shovel), Is.EqualTo(1), "the shovel kept");

            // A new treasure is decided on with the hunt chance as it is now.
            Assert.That(TestModels.Execute(world, new WorldRemoveTreasure()), Is.EqualTo(MetaActionResult.Success));
            BuryAnUnfindableTreasure(world);
            RunSearchers(world, () => alice.Dug.Count > 0, TimeSpan.FromMinutes(3), alice);
            alice.Runner.Stop();
            alice.HuntChance = 0;
            int digs = alice.Dug.Count;
            RunSearchers(world, () => alice.Dug.Count > digs + BotErrands.DigsPerSearch, TimeSpan.FromMinutes(5), alice);
        }

        /// <summary>
        /// Each bot says at most one line about a treasure, when it first sets out after it.
        /// That holds however many times the bot searches for the treasure, and also after its errands start afresh, as they do when the
        /// bot comes back into the world.
        /// Some bots say a line, and some don't.
        /// </summary>
        [Test]
        public void ABot_SaysAtMostOneLine_PerTreasure()
        {
            HashSet<string> treasureLines = new HashSet<string>(BotErrands.TreasureLines);
            foreach (string template in BotErrands.TreasureLinesWithHint)
            {
                foreach (TreasureHintInfo hint in Config.TreasureHints.Values)
                    treasureLines.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, hint.Text));
            }

            int said = 0;
            const int NumBots = 20;
            for (int bot = 0; bot < NumBots; bot++)
            {
                WorldModel world = WorldWithAnUnfindableTreasure();
                Searcher   alice = new Searcher(world, Alice, seed: (ulong)(100 + bot));
                world.ClientListener = new Forwarder(alice);
                TestModels.StandAt(world, Alice, world.Layout.Spawn);
                TestModels.PutInCustody(world, Alice, (Shovel, 1), (Coin, 3));

                RunSearchers(world, () => alice.Tallies.Digs > 2 * BotErrands.DigsPerSearch, TimeSpan.FromMinutes(5), alice);
                alice.Runner.Stop();
                long before = alice.Tallies.Digs;
                RunSearchers(world, () => alice.Tallies.Digs > before + BotErrands.DigsPerSearch, TimeSpan.FromMinutes(5), alice);

                int lines = alice.Said.Count(treasureLines.Contains);
                Assert.That(lines, Is.LessThanOrEqualTo(1), $"bot {bot}: {string.Join(" / ", alice.Said)}");
                said += lines;
            }
            Assert.That(said, Is.InRange(1, NumBots - 1), "some bots speak of it, and some don't");
        }

        /// <summary>Creates a world with a treasure that nobody can find (<see cref="BuryAnUnfindableTreasure"/>).</summary>
        static WorldModel WorldWithAnUnfindableTreasure()
        {
            WorldModel world = TestModels.CreateWorld();
            BuryAnUnfindableTreasure(world);
            return world;
        }

        /// <summary>
        /// Buries a treasure on the world's first allotment, where nobody can dig, with a hint that points to the allotment's region.
        /// So a search for it goes on and on.
        /// </summary>
        static void BuryAnUnfindableTreasure(WorldModel world)
        {
            IntVector2     tile   = TestModels.AllotmentTile(world, TestModels.Allotment(0));
            TreasureRegion region = world.Layout.TreasureRegionOf(tile);
            TreasureSpot   spot   = world.Layout.TreasureSpots.First(candidate => world.Layout.TreasureRegionOf(candidate.Tile) == region);
            Assert.That(TestModels.Execute(world, new WorldBuryTreasure(new TreasureBurial(tile, TestModels.HintOf(spot), region, new ItemBundle(new MetaDictionary<ItemTypeId, int> { [Coin] = 1 })))), Is.EqualTo(MetaActionResult.Success));
        }

        /// <summary>The same, failing the test if it isn't done within <paramref name="limit"/>.</summary>
        static void RunSearchers(WorldModel world, Func<bool> done, TimeSpan limit, params Searcher[] bots) => RunSearchers(world, done, limit, true, bots);

        /// <summary>
        /// Ticks the bots and the world, one world tick (100 ms) at a time, until <paramref name="done"/> returns true, for at most
        /// <paramref name="limit"/> of world time.
        /// Fails the test if it isn't done by then, unless <paramref name="failAtTheEnd"/> is false.
        /// </summary>
        static void RunSearchers(WorldModel world, Func<bool> done, TimeSpan limit, bool failAtTheEnd, params Searcher[] bots)
        {
            for (TimeSpan elapsed = TimeSpan.Zero; elapsed < limit; elapsed += TimeSpan.FromMilliseconds(100))
            {
                foreach (Searcher bot in bots)
                    bot.Tick();
                if (done())
                    return;
                Advance(world, TimeSpan.FromMilliseconds(100));
                foreach (Searcher bot in bots)
                    bot.Now += TimeSpan.FromMilliseconds(100);
            }
            if (failAtTheEnd)
                Assert.Fail($"Not done within {limit}: {string.Join(" / ", bots.Select(bot => bot.Tallies.ErrandsText()))}");
        }

        /// <summary>
        /// A bot's errand runner on the test's world, running at <see cref="Pace"/>, which walks and digs there.
        /// Each move and action that the bot sends runs on the world right away, as the server runs an action from the bot.
        /// It counts the moves that the world refuses, as the bot's world client does, and records the actions it sent, the tiles it dug
        /// and the lines it said.
        /// It runs every errand and hunts every treasure, unless the test sets <see cref="Errands"/> or <see cref="HuntChance"/>
        /// otherwise.
        /// </summary>
        sealed class Searcher : IErrandBot
        {
            /// <summary>The errand pace: ten times the usual rates, so that a search comes due within seconds.</summary>
            public const double Pace = 10;

            readonly WorldModel _world;
            readonly RandomPCG  _rnd;
            int _movesRefused;

            public EntityId                       PlayerId   { get; }
            public BotErrandRunner                Runner     { get; }
            public BotItemTallies                 Tallies    { get; } = new BotItemTallies();
            public List<WorldClientAction>        Sent       { get; } = new List<WorldClientAction>();
            public List<IntVector2>               Dug        { get; } = new List<IntVector2>();
            public List<string>                   Said       { get; } = new List<string>();
            public DateTime                       Now        { get; set; } = new DateTime(2026, 11, 19, 12, 0, 0, DateTimeKind.Utc);
            public IReadOnlyCollection<BotErrand> Errands    { get; set; } = Enum.GetValues<BotErrand>();
            public double                         HuntChance { get; set; } = 1;

            public Searcher(WorldModel world, EntityId playerId, ulong seed)
            {
                _world   = world;
                _rnd     = RandomPCG.CreateFromSeed(seed);
                PlayerId = playerId;
                Runner   = new BotErrandRunner(this);
            }

            public void Tick()
            {
                CharacterPose pose = _world.GetPose(_world.Characters[PlayerId], _world.CurrentTime);
                Runner.Tick(Now, _world, PlayerId, pose, _movesRefused, mayStart: true, dropsOnTheirWay: 0, Pace, Errands, HuntChance, _rnd);
            }

            public void Move(IntVector2 destination)
            {
                if (TestModels.ExecuteFrom(_world, PlayerId, new WorldMoveCharacter(destination)) != MetaActionResult.Success)
                    _movesRefused++;
            }

            /// <summary>Posts the message as the world does with a chat filter that allows everything.</summary>
            public void SendChat(string text)
            {
                Said.Add(text);
                TestModels.Execute(_world, new WorldPostChatMessage(PlayerId, text));
            }

            public void Send(WorldClientAction action)
            {
                Sent.Add(action);
                IntVector2       tile   = _world.GetPose(_world.Characters[PlayerId], _world.CurrentTime).Tile;
                MetaActionResult result = TestModels.ExecuteFrom(_world, PlayerId, action);
                if (action is WorldDig && result.IsSuccess)
                    Dug.Add(tile);
            }

            public void Count(Action<BotItemTallies> change) => change(Tallies);
        }

        [Test]
        public void TileNearMerchant_IsBesideIt_AndWalkable()
        {
            MapLayoutInfo layout = TestModels.ShippedLayout;
            RandomPCG     rnd    = RandomPCG.CreateFromSeed(5);
            for (int round = 0; round < 30; round++)
            {
                Assert.That(BotErrands.TryChooseTileNearMerchant(layout, rnd, out IntVector2 tile), Is.True);
                Assert.That(layout.IsNearMerchant(tile) && layout.IsWalkable(tile), Is.True, $"{tile}");
            }
        }

        // --- Chat, ids, rates ---

        [Test]
        public void ChatLines_AreMessagesTheChatTakes()
        {
            foreach (string line in BotErrands.ChatLines)
                Assert.That(ChatText.Check(line, Config.Global.ChatMaxMessageLength), Is.EqualTo(ChatRefusal.None), line);
        }

        [Test]
        public void Bots_AreTheIdsTheSdkKeepsForThem()
        {
            Assert.That(BotErrands.IsBot(Alice), Is.True);
            Assert.That(BotErrands.IsBot(Carol), Is.False);
            Assert.That(BotErrands.IsBot(TestModels.WorldId), Is.False);
        }

        [Test]
        public void DueTimes_AreWithinTheInterval_DividedByThePace()
        {
            RandomPCG rnd = RandomPCG.CreateFromSeed(9);
            DateTime  now = new DateTime(2026, 11, 19, 12, 0, 0, DateTimeKind.Utc);
            foreach (BotErrand errand in Enum.GetValues<BotErrand>())
            {
                (TimeSpan min, TimeSpan max) = BotErrands.IntervalOf(errand);
                foreach (double pace in new[] { 1.0, 4.0 })
                {
                    for (int round = 0; round < 20; round++)
                    {
                        Assert.That(BotErrands.NextDue(now, (min, max), pace, rnd) - now, Is.InRange(min / pace, max / pace), $"{errand} at {pace}");
                        Assert.That(BotErrands.FirstDue(errand, now, pace, rnd) - now, Is.LessThanOrEqualTo(max / pace), $"{errand} first");
                    }
                }
            }
        }

        // --- Which errands a bot runs ---

        /// <summary>
        /// A bot runs only the errands that it is given (<c>BotBehaviour:Errands</c>), and takes up a change of them while it runs.
        /// Alice and Bob stand side by side, each with something spare to trade and so few coins that the merchant's handout is there for
        /// them.
        /// <list type="bullet">
        /// <item>Given only the chat, Alice says lines and does nothing else: she doesn't go to the merchant for the handout, and doesn't
        /// propose a trade to Bob.</item>
        /// <item>Given only trading instead, she proposes a trade to Bob, which completes, and she says nothing more.</item>
        /// </list>
        /// Bob is given no errands at all, so he never starts anything, but he still accepts the trade that Alice proposes.
        /// </summary>
        [Test]
        public void ABot_RunsOnlyTheErrandsItIsGiven_AndTakesUpAChangeOfThem()
        {
            WorldModel world = TestModels.CreateWorld();
            Searcher   alice = new Searcher(world, Alice, seed: 7) { Errands = new[] { BotErrand.Chat } };
            Searcher   bob   = new Searcher(world, Bob, seed: 8) { Errands = Array.Empty<BotErrand>() };
            world.ClientListener = new Forwarder(alice, bob);
            IntVector2 spawn = world.Layout.Spawn;
            TestModels.StandAt(world, Alice, spawn);
            TestModels.StandAt(world, Bob, spawn + V(1, 0));
            foreach (EntityId bot in new[] { Alice, Bob })
                TestModels.PutInCustody(world, bot, (Coin, 1), (Produce, 6));
            Assume.That(BotErrands.IsHandoutThere(world, Alice), Is.True, "the handout is there for Alice");

            RunSearchers(world, () => false, TimeSpan.FromMinutes(3), false, alice, bob);
            Assert.That(alice.Said, Is.Not.Empty, "Alice chats");
            Assert.That(alice.Sent, Is.Empty, "and sends no action");
            Assert.That(world.GetPose(world.Characters[Alice], world.CurrentTime).Tile, Is.EqualTo(spawn), "nor goes anywhere");
            Assert.That(bob.Said.Concat(bob.Sent.Select(action => action.GetType().Name)), Is.Empty, "Bob does nothing");

            alice.Errands = new[] { BotErrand.Trade };
            int said = alice.Said.Count;
            RunSearchers(world, () => alice.Tallies.TradesCompleted > 0, TimeSpan.FromMinutes(1), alice, bob);
            Assert.That(alice.Sent.OfType<WorldProposeTrade>().Count(), Is.EqualTo(1), "Alice proposes");
            Assert.That(alice.Sent, Is.All.InstanceOf<WorldTradeAction>(), "and only trades");
            Assert.That(alice.Said, Has.Count.EqualTo(said), "and says nothing more");
            Assert.That(bob.Tallies.TradesAccepted, Is.EqualTo(1), "Bob accepts");
            Assert.That(bob.Tallies.TradesCompleted, Is.EqualTo(1));
        }
    }
}
