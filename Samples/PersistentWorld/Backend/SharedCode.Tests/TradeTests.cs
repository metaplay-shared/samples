using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of trading between two players in a world (<see cref="TradeRules"/>).
    /// Each trader's goods come from their belongings, which the world has in custody while the player is in it
    /// (<see cref="CustodyRules"/>).
    /// The tests cover:
    /// <list type="bullet">
    /// <item>proposing a trade, and accepting or declining it;</item>
    /// <item>setting the goods, where every change makes a new "revision" of the trade;</item>
    /// <item>confirming, and cancelling;</item>
    /// <item>what ends a trade: leaving and losing the connection, at once, and walking out of reach, at a tick;</item>
    /// <item>a restored world having no trades;</item>
    /// <item>the resolution: the confirmation that makes both traders confirmed resolves the trade, in the same action.</item>
    /// </list>
    /// Only the server sees both traders' belongings in custody, so the server decides whether the trade completes or fails, and every copy
    /// of the world carries out that decision alike.
    /// </summary>
    [TestFixture]
    public class TradeTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 2);
        static readonly EntityId Carol = EntityId.Create(EntityKindCore.Player, 3);

        static ItemTypeId Coin    => TestModels.Coin;
        static ItemTypeId Seeds   => TestModels.Seed;
        static ItemTypeId Garment => TestModels.Garment;

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        static MetaDuration ConfirmDelay => TestModels.Config.Global.TradeConfirmDelay;
        static MetaDuration Cooldown     => TestModels.Config.Global.TradeProposalCooldown;

        /// <summary>
        /// Records what the world's client listener hears: the trades that ended, and the trade actions that were refused.
        /// </summary>
        sealed class Recorder : IWorldModelClientListener
        {
            public readonly List<(int TradeId, TradeEndReason Reason, EntityId CausedBy)> Ended   = new List<(int, TradeEndReason, EntityId)>();
            public readonly List<(EntityId PlayerId, MetaActionResult Result)>            Refused = new List<(EntityId, MetaActionResult)>();

            public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }
            public void OnTradeActionRefused(EntityId playerId, WorldTradeAction action, MetaActionResult result) => Refused.Add((playerId, result));
            public void OnTradeEnded(Trade trade, TradeEndReason reason, EntityId causedBy) => Ended.Add((trade.Id, reason, causedBy));
        }

        /// <summary>The inventory that each trader starts with.</summary>
        static readonly (ItemTypeId Type, int Count)[] StartingInventory = { (TestModels.Seed, 10), (TestModels.OtherSeed, 10), (TestModels.Garment, 3), (TestModels.Coin, 100) };

        /// <summary>
        /// Creates a world with Alice and Bob in it.
        /// They both arrive on the spawn point, so they are within trading reach of each other.
        /// The world has the belongings of each in custody, with the same inventory (<see cref="StartingInventory"/>).
        /// </summary>
        static WorldModel WorldWithAliceAndBob(out Recorder recorder)
        {
            WorldModel world = TestModels.CreateWorld();
            recorder = new Recorder();
            world.ClientListener = recorder;
            Assert.That(TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit())), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(world, new WorldPlayerArrived(Bob, "Bob", new Outfit())), Is.EqualTo(MetaActionResult.Success));
            TestModels.PutInCustody(world, Alice, StartingInventory);
            TestModels.PutInCustody(world, Bob, StartingInventory);
            Assert.That(PositionRules.IsWithinTradingReach(world, world.Characters[Alice], world.Characters[Bob], world.CurrentTime), Is.True);
            return world;
        }

        static MetaActionResult Run(WorldModel world, EntityId sender, WorldTradeAction action) => TestModels.Execute(world, action.WithIssuer(world, sender));

        /// <summary>
        /// Runs the world's ticks for <paramref name="duration"/>, rounded up to a whole number of ticks, as the server and the clients do.
        /// </summary>
        static void Advance(WorldModel world, MetaDuration duration)
        {
            int tickMs = 1000 / world.TicksPerSecond;
            long numTicks = (duration.Milliseconds + tickMs - 1) / tickMs;
            for (long tick = 0; tick < numTicks; tick++)
                world.Tick(checksumCtx: null);
        }

        static ItemBundle Goods(params (ItemTypeId Type, int Count)[] items)
        {
            MetaDictionary<ItemTypeId, int> dict = new MetaDictionary<ItemTypeId, int>();
            foreach ((ItemTypeId type, int count) in items)
                dict[type] = count;
            return new ItemBundle(dict);
        }

        /// <summary>
        /// Makes Alice propose a trade to Bob, and Bob accept it.
        /// Returns the trade, which is then being negotiated, at revision 1.
        /// </summary>
        static Trade Negotiating(WorldModel world)
        {
            Assert.That(Run(world, Alice, new WorldProposeTrade(Bob)), Is.EqualTo(MetaActionResult.Success));
            Trade trade = world.Trades.TryGetTradeOf(Alice);
            Assert.That(Run(world, Bob, new WorldRespondToTrade(trade.Id, accept: true)), Is.EqualTo(MetaActionResult.Success));
            return trade;
        }

        /// <summary>
        /// Makes Alice and Bob start a trade and set their goods, and Alice confirm it.
        /// Returns the trade, which waits for Bob's confirmation; that confirmation will resolve it.
        /// </summary>
        static Trade WaitingForBob(WorldModel world, ItemBundle aliceGives, ItemBundle bobGives)
        {
            Trade trade = Negotiating(world);
            if (aliceGives.Items.Count > 0)
                Assert.That(Run(world, Alice, new WorldSetTradeGoods(trade.Id, aliceGives)), Is.EqualTo(MetaActionResult.Success));
            if (bobGives.Items.Count > 0)
                Assert.That(Run(world, Bob, new WorldSetTradeGoods(trade.Id, bobGives)), Is.EqualTo(MetaActionResult.Success));
            Advance(world, ConfirmDelay);
            Assert.That(Run(world, Alice, new WorldConfirmTrade(trade.Id, trade.Revision)), Is.EqualTo(MetaActionResult.Success));
            return trade;
        }

        /// <summary>
        /// Makes Alice and Bob start a trade, set their goods and both confirm it, which resolves it.
        /// Returns the trade, which has ended, either completed or failed.
        /// </summary>
        static Trade Resolved(WorldModel world, ItemBundle aliceGives, ItemBundle bobGives)
        {
            Trade trade = WaitingForBob(world, aliceGives, bobGives);
            Assert.That(Run(world, Bob, new WorldConfirmTrade(trade.Id, trade.Revision)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Trades.ById.GetValueOrDefault(trade.Id), Is.Null, "the confirmation that makes both resolves it, in the same action");
            return trade;
        }

        // ---- Proposing and answering ----

        [Test]
        public void Proposing_ToAPlayerAlongside_MakesATradeWaitingForTheirAnswer()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Assert.That(Run(world, Alice, new WorldProposeTrade(Bob)), Is.EqualTo(MetaActionResult.Success));

            Trade trade = world.Trades.TryGetTradeOf(Bob);
            Assert.That(trade, Is.Not.Null);
            Assert.That(trade.Phase, Is.EqualTo(TradePhase.Proposed));
            Assert.That((trade.Proposer.PlayerId, trade.Partner.PlayerId), Is.EqualTo((Alice, Bob)));
            Assert.That((trade.Proposer.Name, trade.Partner.Name), Is.EqualTo(("Alice", "Bob")));
            Assert.That(trade.Proposer.Goods.Items.Count == 0 && trade.Partner.Goods.Items.Count == 0, Is.True);
        }

        [Test]
        public void Proposing_IsRefused_WhenEitherCantTrade()
        {
            WorldModel world = WorldWithAliceAndBob(out Recorder recorder);
            Assert.That(Run(world, Alice, new WorldProposeTrade(Alice)), Is.EqualTo(TradeResults.CannotTradeWithSelf));
            Assert.That(Run(world, Alice, new WorldProposeTrade(Carol)), Is.EqualTo(TradeResults.PartnerNotHere));

            TestModels.Execute(world, new WorldPlayerAway(Bob, isAway: true));
            Assert.That(Run(world, Alice, new WorldProposeTrade(Bob)), Is.EqualTo(TradeResults.PartnerAway));
            Assert.That(Run(world, Bob, new WorldProposeTrade(Alice)), Is.EqualTo(TradeResults.YouAreAway));
            TestModels.Execute(world, new WorldPlayerAway(Bob, isAway: false));

            Assert.That(world.Trades.ById.Count, Is.EqualTo(0));
            Assert.That(recorder.Refused.Select(r => r.PlayerId), Is.EqualTo(new[] { Alice, Alice, Alice, Bob }), "each refusal is heard, by its sender");
        }

        [Test]
        public void Proposing_IsRefused_OutOfReach()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            IntVector2 aliceTile = PositionRules.TileOf(world, world.Characters[Alice], world.CurrentTime);
            TestModels.StandAt(world, Bob, FindWalkableTileAway(world, aliceTile, 2));
            Assert.That(Run(world, Alice, new WorldProposeTrade(Bob)), Is.EqualTo(TradeResults.OutOfReach));
        }

        [Test]
        public void APlayer_IsInOneTradeAtATime()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            TestModels.Execute(world, new WorldPlayerArrived(Carol, "Carol", new Outfit()));
            TestModels.StandAt(world, Carol, PositionRules.TileOf(world, world.Characters[Alice], world.CurrentTime));

            Assert.That(Run(world, Alice, new WorldProposeTrade(Bob)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(Run(world, Alice, new WorldProposeTrade(Carol)), Is.EqualTo(TradeResults.AlreadyTrading), "a proposal counts");
            Assert.That(Run(world, Carol, new WorldProposeTrade(Bob)), Is.EqualTo(TradeResults.PartnerBusy));
            Assert.That(Run(world, Bob, new WorldProposeTrade(Alice)), Is.EqualTo(TradeResults.AlreadyTrading), "a player proposed to is in the trade too");
            Assert.That(world.Trades.ById.Count, Is.EqualTo(1));
        }

        [Test]
        public void Accepting_StartsTheNegotiationAtRevisionOne()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade trade = Negotiating(world);
            Assert.That(trade.Phase, Is.EqualTo(TradePhase.Negotiating));
            Assert.That(trade.Revision, Is.EqualTo(1));
            Assert.That(trade.ChangedAt, Is.EqualTo(world.CurrentTime));
        }

        [Test]
        public void Declining_EndsTheTrade()
        {
            WorldModel world = WorldWithAliceAndBob(out Recorder recorder);
            Run(world, Alice, new WorldProposeTrade(Bob));
            int tradeId = world.Trades.TryGetTradeOf(Bob).Id;

            Assert.That(Run(world, Alice, new WorldRespondToTrade(tradeId, accept: true)), Is.EqualTo(TradeResults.NotProposedToYou), "only the player proposed to answers");
            Assert.That(Run(world, Bob, new WorldRespondToTrade(tradeId, accept: false)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.Trades.ById.Count, Is.EqualTo(0));
            Assert.That(recorder.Ended.Single(), Is.EqualTo((tradeId, TradeEndReason.Declined, Bob)));
            Assert.That(Run(world, Bob, new WorldRespondToTrade(tradeId, accept: true)), Is.EqualTo(TradeResults.NoSuchTrade));
        }

        [Test]
        public void Answering_ATradeAlreadyAccepted_IsRefused()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade trade = Negotiating(world);
            Assert.That(Run(world, Bob, new WorldRespondToTrade(trade.Id, accept: false)), Is.EqualTo(TradeResults.NotProposedToYou));
            Assert.That(trade.Phase, Is.EqualTo(TradePhase.Negotiating));
        }

        [Test]
        public void TradeIds_AreNeverReused()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Run(world, Alice, new WorldProposeTrade(Bob));
            int first = world.Trades.TryGetTradeOf(Bob).Id;
            Run(world, Bob, new WorldRespondToTrade(first, accept: false));
            Advance(world, Cooldown);
            Assert.That(Run(world, Alice, new WorldProposeTrade(Bob)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Trades.TryGetTradeOf(Bob).Id, Is.GreaterThan(first));
        }

        [Test]
        public void AfterADecline_TheProposer_WaitsBeforeAskingTheSamePlayerAgain()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            TestModels.Execute(world, new WorldPlayerArrived(Carol, "Carol", new Outfit()));
            TestModels.StandAt(world, Carol, PositionRules.TileOf(world, world.Characters[Alice], world.CurrentTime));
            Assert.That(Cooldown, Is.GreaterThan(MetaDuration.Zero), "the shipped config has a cooldown");

            Run(world, Alice, new WorldProposeTrade(Bob));
            Run(world, Bob, new WorldRespondToTrade(world.Trades.TryGetTradeOf(Bob).Id, accept: false));
            Assert.That(Run(world, Alice, new WorldProposeTrade(Bob)), Is.EqualTo(TradeResults.ProposalTooSoon));
            Assert.That(world.Trades.Cooldowns.Count, Is.EqualTo(1));

            // The cooldown holds off only that proposer from that partner: Bob can still propose to Alice, and Alice to Carol.
            Assert.That(Run(world, Bob, new WorldProposeTrade(Alice)), Is.EqualTo(MetaActionResult.Success));
            Run(world, Bob, new WorldCancelTrade(world.Trades.TryGetTradeOf(Bob).Id));
            Assert.That(Run(world, Alice, new WorldProposeTrade(Carol)), Is.EqualTo(MetaActionResult.Success));
            Run(world, Alice, new WorldCancelTrade(world.Trades.TryGetTradeOf(Alice).Id));

            // Once the cooldown is over, a tick removes its entry, and Alice can propose to Bob again.
            Advance(world, Cooldown);
            Assert.That(world.Trades.Cooldowns.Any(c => c.ProposerId == Alice && c.PartnerId == Bob), Is.False, "pruned at a tick once over");
            Assert.That(Run(world, Alice, new WorldProposeTrade(Bob)), Is.EqualTo(MetaActionResult.Success));
        }

        [Test]
        public void ATradeCancelled_OrEndedByATick_HoldsOffTheProposer_OnlyIfCancelled()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade trade = Negotiating(world);
            Run(world, Bob, new WorldCancelTrade(trade.Id));
            Assert.That(Run(world, Alice, new WorldProposeTrade(Bob)), Is.EqualTo(TradeResults.ProposalTooSoon), "a cancelled negotiation counts");
            Advance(world, Cooldown);

            // A trade that ended because Bob lost his connection doesn't hold Alice off.
            Run(world, Alice, new WorldProposeTrade(Bob));
            TestModels.Execute(world, new WorldPlayerAway(Bob, isAway: true));
            world.Tick(checksumCtx: null);
            TestModels.Execute(world, new WorldPlayerAway(Bob, isAway: false));
            Assert.That(Run(world, Alice, new WorldProposeTrade(Bob)), Is.EqualTo(MetaActionResult.Success));
        }

        // ---- Goods and revisions ----

        [Test]
        public void ChangingTheGoods_MakesANewRevision()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade trade = Negotiating(world);
            Advance(world, MetaDuration.FromSeconds(1));

            Assert.That(Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 2), (Coin, 5)))), Is.EqualTo(MetaActionResult.Success));
            Assert.That(trade.Revision, Is.EqualTo(2));
            Assert.That(trade.ChangedBy, Is.EqualTo(Alice));
            Assert.That(trade.ChangedAt, Is.EqualTo(world.CurrentTime));
            Assert.That(trade.Proposer.Goods.HasSameItems(Goods((Coin, 5), (Seeds, 2))), Is.True);

            Assert.That(Run(world, Bob, new WorldSetTradeGoods(trade.Id, Goods((Garment, 1)))), Is.EqualTo(MetaActionResult.Success));
            Assert.That(trade.Revision, Is.EqualTo(3));
            Assert.That(trade.ChangedBy, Is.EqualTo(Bob));

            Assert.That(Run(world, Bob, new WorldSetTradeGoods(trade.Id, Goods())), Is.EqualTo(MetaActionResult.Success), "the goods can be taken back to nothing");
            Assert.That(trade.Partner.Goods.Items, Is.Empty);
            Assert.That(trade.Revision, Is.EqualTo(4));
        }

        [Test]
        public void GoodsTheSameAsThoseThere_AreRefused_AndMakeNoRevision()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade trade = Negotiating(world);
            Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 2))));
            Assert.That(Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 2)))), Is.EqualTo(TradeResults.GoodsUnchanged));
            Assert.That(trade.Revision, Is.EqualTo(2));
        }

        [Test]
        public void Goods_AreRefused_UnlessWellFormed()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade trade = Negotiating(world);
            Assert.That(Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((ItemTypeId.FromString("unicorn"), 1)))), Is.EqualTo(TradeResults.InvalidGoods));
            Assert.That(Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 0)))), Is.EqualTo(TradeResults.InvalidGoods));
            Assert.That(Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, -3)))), Is.EqualTo(TradeResults.InvalidGoods));
            Assert.That(Run(world, Alice, new WorldSetTradeGoods(trade.Id, null)), Is.EqualTo(TradeResults.InvalidGoods));
            Assert.That(trade.Revision, Is.EqualTo(1));
        }

        /// <summary>A trader's goods can hold at most as many item types as the config allows (<see cref="GlobalConfig.TradeGoodsMaxItemTypes"/>).</summary>
        [Test]
        public void Goods_AreInvalid_WithMoreItemTypesThanTheConfigAllows()
        {
            SharedGameConfig config = TestModels.ConfigWithGlobal(global => global.TradeGoodsMaxItemTypes = 2);
            Assert.That(Goods((Seeds, 1), (Garment, 1)).IsValidAsTradeGoods(config), Is.True);
            Assert.That(Goods((Seeds, 1), (Garment, 1), (Coin, 1)).IsValidAsTradeGoods(config), Is.False);
        }

        [Test]
        public void Goods_AreRefused_FromSomeoneOutsideTheTrade_OrBeforeItIsAccepted()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            TestModels.Execute(world, new WorldPlayerArrived(Carol, "Carol", new Outfit()));
            Run(world, Alice, new WorldProposeTrade(Bob));
            Trade trade = world.Trades.TryGetTradeOf(Bob);
            Assert.That(Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 1)))), Is.EqualTo(TradeResults.NotNegotiating));
            Run(world, Bob, new WorldRespondToTrade(trade.Id, accept: true));
            Assert.That(Run(world, Carol, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 1)))), Is.EqualTo(TradeResults.NotYourTrade));
            Assert.That(Run(world, Alice, new WorldSetTradeGoods(trade.Id + 1, Goods((Seeds, 1)))), Is.EqualTo(TradeResults.NoSuchTrade));
        }

        // ---- Confirming ----

        [Test]
        public void AConfirmation_AgainstAnOlderRevision_IsRefused_AndAskedFor_Again()
        {
            WorldModel world = WorldWithAliceAndBob(out Recorder recorder);
            Trade trade = Negotiating(world);
            Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 2))));
            Advance(world, ConfirmDelay);
            int seenByBob = trade.Revision;

            // Alice swaps her goods at the moment Bob taps Confirm on what he saw.
            Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 1))));
            Advance(world, ConfirmDelay);
            Assert.That(Run(world, Bob, new WorldConfirmTrade(trade.Id, seenByBob)), Is.EqualTo(TradeResults.TradeChanged));
            Assert.That(trade.Partner.ConfirmedRevision, Is.EqualTo(0));
            Assert.That(recorder.Refused.Last(), Is.EqualTo((Bob, TradeResults.TradeChanged)));

            Assert.That(Run(world, Bob, new WorldConfirmTrade(trade.Id, trade.Revision)), Is.EqualTo(MetaActionResult.Success), "confirming what is there now counts");
            Assert.That(trade.HasConfirmed(trade.Partner), Is.True);
        }

        [Test]
        public void ChangingTheGoods_AfterTheOtherConfirmed_CancelsTheirConfirmation()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade trade = Negotiating(world);
            Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 2))));
            Advance(world, ConfirmDelay);
            Assert.That(Run(world, Bob, new WorldConfirmTrade(trade.Id, trade.Revision)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(trade.HasConfirmed(trade.Partner), Is.True);

            Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 1))));
            Assert.That(trade.HasConfirmed(trade.Partner), Is.False, "Bob's confirmation was for the revision before");
            Assert.That(trade.Partner.ConfirmedRevision, Is.Not.EqualTo(0), "the client can tell he had confirmed, to say it needs doing again");

            // Alice's confirmation now doesn't resolve the trade, because Bob hasn't confirmed this revision.
            Advance(world, ConfirmDelay);
            Assert.That(Run(world, Alice, new WorldConfirmTrade(trade.Id, trade.Revision)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(trade.Phase, Is.EqualTo(TradePhase.Negotiating));
        }

        [Test]
        public void ChangingYourOwnGoods_CancelsYourOwnConfirmationToo()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade trade = Negotiating(world);
            Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 2))));
            Advance(world, ConfirmDelay);
            Run(world, Alice, new WorldConfirmTrade(trade.Id, trade.Revision));
            Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 3))));
            Assert.That(trade.HasConfirmed(trade.Proposer), Is.False);
        }

        [Test]
        public void Confirming_RightAfterAChange_IsAccepted_ThePauseIsTheClients()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade trade = Negotiating(world);
            Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 2))));
            Assert.That(world.CurrentTime, Is.LessThan(trade.ConfirmableFrom(world.SharedConfig)));
            Assert.That(Run(world, Bob, new WorldConfirmTrade(trade.Id, trade.Revision)), Is.EqualTo(MetaActionResult.Success));
        }

        [Test]
        public void Confirming_TwiceOrNothing_IsRefused()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade trade = Negotiating(world);
            Advance(world, ConfirmDelay);
            Assert.That(Run(world, Alice, new WorldConfirmTrade(trade.Id, trade.Revision)), Is.EqualTo(TradeResults.NothingToTrade));

            Run(world, Bob, new WorldSetTradeGoods(trade.Id, Goods((Garment, 1))));
            Advance(world, ConfirmDelay);
            Assert.That(Run(world, Alice, new WorldConfirmTrade(trade.Id, trade.Revision)), Is.EqualTo(MetaActionResult.Success), "a gift, with nothing in return, is a trade");
            Assert.That(Run(world, Alice, new WorldConfirmTrade(trade.Id, trade.Revision)), Is.EqualTo(TradeResults.AlreadyConfirmed));
        }

        [Test]
        public void BothConfirmingTheSameRevision_CompletesTheTrade_InTheSecondConfirmation_SwappingTheGoodsInTheInventories()
        {
            WorldModel world = WorldWithAliceAndBob(out Recorder recorder);
            Trade trade = Resolved(world, Goods((Seeds, 2), (Coin, 5)), Goods((Garment, 1)));

            Assert.That(recorder.Ended.Single(), Is.EqualTo((trade.Id, TradeEndReason.Completed, EntityId.None)));
            Assert.That((TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Coin), TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Garment)), Is.EqualTo((8, 95, 4)));
            Assert.That((TestModels.InCustodyOf(world, Bob).Belongings.Inventory.Items.GetValueOrDefault(Seeds), TestModels.InCustodyOf(world, Bob).Belongings.Inventory.Items.GetValueOrDefault(Coin), TestModels.InCustodyOf(world, Bob).Belongings.Inventory.Items.GetValueOrDefault(Garment)), Is.EqualTo((12, 105, 2)));
            Assert.That(world.CheckOuts, Is.Empty, "nothing crosses to the players: the world has both inventories in custody");

            Assert.That(Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 1)))), Is.EqualTo(TradeResults.NoSuchTrade));
            Assert.That(Run(world, Bob, new WorldConfirmTrade(trade.Id, trade.Revision)), Is.EqualTo(TradeResults.NoSuchTrade));
        }

        [Test]
        public void AGift_GoesToTheOtherSideOnly()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Resolved(world, Goods((Seeds, 2)), Goods());

            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(8));
            Assert.That(TestModels.InCustodyOf(world, Bob).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(12));
            Assert.That(TestModels.InCustodyOf(world, Bob).Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(100));
        }

        /// <summary>
        /// A trader's inventory can change between setting their goods and the resolution, e.g. when they drop items.
        /// The resolution checks the inventories again, and if a trader no longer has all of their goods, the trade fails and nothing
        /// changes hands.
        /// </summary>
        [Test]
        public void ATrade_Fails_AndExchangesNothing_WhenATraderNoLongerHasAllOfTheirGoods()
        {
            WorldModel world = WorldWithAliceAndBob(out Recorder recorder);
            Trade trade = WaitingForBob(world, Goods((Seeds, 2)), Goods((Garment, 1)));
            TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Remove(Seeds, 9);

            Assert.That(Run(world, Bob, new WorldConfirmTrade(trade.Id, trade.Revision)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(recorder.Ended.Single(), Is.EqualTo((trade.Id, TradeEndReason.Failed, Alice)));
            Assert.That((TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Garment)), Is.EqualTo((1, 3)));
            Assert.That((TestModels.InCustodyOf(world, Bob).Belongings.Inventory.Items.GetValueOrDefault(Seeds), TestModels.InCustodyOf(world, Bob).Belongings.Inventory.Items.GetValueOrDefault(Garment)), Is.EqualTo((10, 3)));
        }

        [Test]
        public void ATrade_Fails_WhenATraderHasNoRoomForTheOthersGoods()
        {
            WorldModel world = WorldWithAliceAndBob(out Recorder recorder);
            Trade trade = WaitingForBob(world, Goods((Seeds, 2)), Goods((Garment, 1)));
            TestModels.InCustodyOf(world, Bob).Belongings.Inventory.Add(Seeds, Inventory.MaxCount - 11);

            Run(world, Bob, new WorldConfirmTrade(trade.Id, trade.Revision));

            Assert.That(recorder.Ended.Single(), Is.EqualTo((trade.Id, TradeEndReason.Failed, Bob)));
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(10));
        }

        /// <summary>
        /// Only the server sees both traders' inventories, so the server decides the resolution when the confirmation reaches it, and
        /// the action carries that decision to the clients.
        /// Each trader's client sees only their own inventory, and another client sees neither, but they all follow the server's
        /// decision, and every copy of the world ends up the same.
        /// </summary>
        [Test]
        public void TheResolution_OnTheServer_BothTradersCopies_AndAnotherClients_Agrees()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            TestModels.Execute(world, new WorldPlayerArrived(Carol, "Carol", new Outfit()));
            WorldModel alices = TestModels.OwnerCopyOf(world, Alice);
            WorldModel bobs   = TestModels.OwnerCopyOf(world, Bob);
            WorldModel carols = TestModels.OwnerCopyOf(world, Carol);
            WorldModel[] copies = { alices, bobs, carols };

            void Everywhere(EntityId sender, WorldTradeAction action)
            {
                Assert.That(TestModels.ExecuteFrom(world, sender, action), Is.EqualTo(MetaActionResult.Success));
                WorldAction sent = TestModels.AsSent(action);
                foreach (WorldModel copy in copies)
                    Assert.That(TestModels.Execute(copy, sent), Is.EqualTo(MetaActionResult.Success));
            }
            void TickEverywhere(MetaDuration duration)
            {
                Advance(world, duration);
                foreach (WorldModel copy in copies)
                    Advance(copy, duration);
            }

            Everywhere(Alice, new WorldProposeTrade(Bob));
            int id = world.Trades.TryGetTradeOf(Alice).Id;
            Everywhere(Bob, new WorldRespondToTrade(id, accept: true));
            Everywhere(Alice, new WorldSetTradeGoods(id, Goods((Seeds, 2))));
            Everywhere(Bob, new WorldSetTradeGoods(id, Goods((Garment, 1), (Coin, 7))));
            TickEverywhere(ConfirmDelay);
            Everywhere(Alice, new WorldConfirmTrade(id, 3));
            Everywhere(Bob, new WorldConfirmTrade(id, 3));

            Assert.That(world.Trades.ById.Count, Is.EqualTo(0));
            foreach (WorldModel copy in copies)
            {
                Assert.That(copy.Trades.ById.Count, Is.EqualTo(0));
                Assert.That(TestModels.Checksummed(copy), Is.EqualTo(TestModels.Checksummed(world)));
            }
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(alices, Alice), MetaSerializationFlags.ComputeChecksum, alices.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(world, Alice), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(bobs, Bob), MetaSerializationFlags.ComputeChecksum, bobs.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(world, Bob), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(107));
            Assert.That(carols.Custody.ByPlayer.ContainsKey(Alice) || carols.Custody.ByPlayer.ContainsKey(Bob), Is.False);
        }

        /// <summary>
        /// A client that can't see the traders' inventories fails the trade because the server's decision says so, although the client
        /// couldn't have told on its own.
        /// </summary>
        [Test]
        public void AFailedTrade_IsCarriedToEveryCopy_ByTheServersAnswer()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade      trade = WaitingForBob(world, Goods((Seeds, 2)), Goods((Garment, 1)));
            TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Remove(Seeds, 10);
            WorldModel others = TestModels.ClientCopyOf(world);
            Recorder   heard  = new Recorder();
            others.ClientListener = heard;

            WorldConfirmTrade confirm = new WorldConfirmTrade(trade.Id, trade.Revision);
            Assert.That(TestModels.ExecuteFrom(world, Bob, confirm), Is.EqualTo(MetaActionResult.Success));
            Assert.That(confirm.Completes, Is.False);
            Assert.That(TestModels.Execute(others, TestModels.AsSent(confirm)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(heard.Ended.Single(), Is.EqualTo((trade.Id, TradeEndReason.Failed, Alice)));
            Assert.That(TestModels.Checksummed(others), Is.EqualTo(TestModels.Checksummed(world)));
        }

        // ---- Cancelling ----

        [Test]
        public void EitherTrader_CanCancel_BeforeTheTradeResolves()
        {
            WorldModel world = WorldWithAliceAndBob(out Recorder recorder);
            TestModels.Execute(world, new WorldPlayerArrived(Carol, "Carol", new Outfit()));
            Trade trade = Negotiating(world);
            Assert.That(Run(world, Carol, new WorldCancelTrade(trade.Id)), Is.EqualTo(TradeResults.NotYourTrade));
            Assert.That(Run(world, Bob, new WorldCancelTrade(trade.Id)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(recorder.Ended.Single(), Is.EqualTo((trade.Id, TradeEndReason.Cancelled, Bob)));

            Advance(world, Cooldown);
            Run(world, Alice, new WorldProposeTrade(Bob));
            Trade proposal = world.Trades.TryGetTradeOf(Bob);
            Assert.That(Run(world, Alice, new WorldCancelTrade(proposal.Id)), Is.EqualTo(MetaActionResult.Success), "the proposer can take a proposal back");
            Assert.That(recorder.Ended.Last(), Is.EqualTo((proposal.Id, TradeEndReason.Cancelled, Alice)));
        }

        [Test]
        public void ACancel_AfterTheTradeResolves_FindsNoTrade()
        {
            WorldModel world = WorldWithAliceAndBob(out Recorder recorder);
            Trade trade = Resolved(world, Goods((Seeds, 2)), Goods((Garment, 1)));

            // Both traders tap Cancel, and the taps arrive just after the trade resolves.
            // The trade is already done, and stays done.
            Assert.That(Run(world, Alice, new WorldCancelTrade(trade.Id)), Is.EqualTo(TradeResults.NoSuchTrade));
            Assert.That(Run(world, Bob, new WorldCancelTrade(trade.Id)), Is.EqualTo(TradeResults.NoSuchTrade));
            Assert.That(recorder.Ended.Single().Reason, Is.EqualTo(TradeEndReason.Completed));
        }

        // ---- Goods come from the inventory in custody ----

        [Test]
        public void Goods_AreRefused_ForMoreThanTheInventoryHolds()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Trade trade = Negotiating(world);

            Assert.That(Run(world, Alice, new WorldSetTradeGoods(trade.Id, Goods((Seeds, 11)))), Is.EqualTo(ActionResults.NotEnoughItems));
            Assert.That(trade.Revision, Is.EqualTo(1));
        }

        // ---- What ends a trade at a tick ----

        [Test]
        public void WalkingOutOfReach_CancelsTheTrade_AtTheFirstTickTheyAreApart()
        {
            WorldModel world = WorldWithAliceAndBob(out Recorder recorder);
            Trade trade = Negotiating(world);
            IntVector2 aliceTile = PositionRules.TileOf(world, world.Characters[Alice], world.CurrentTime);
            Assert.That(TestModels.Execute(world, ServerMove(world, Bob, FindWalkableTileAway(world, aliceTile, 5))), Is.EqualTo(MetaActionResult.Success));

            // Check tick by tick: the trade stands as long as the two are within reach, and ends at the first tick at which they aren't.
            for (int tick = 0; tick < 50 && world.Trades.ById.Count > 0; tick++)
            {
                world.Tick(checksumCtx: null);
                bool inReach = PositionRules.IsWithinTradingReach(world, world.Characters[Alice], world.Characters[Bob], world.CurrentTime);
                Assert.That(world.Trades.ById.Count == 0, Is.EqualTo(!inReach), $"at tick {tick}");
            }
            Assert.That(recorder.Ended.Single(), Is.EqualTo((trade.Id, TradeEndReason.WalkedAway, Bob)), "Bob was the one walking");
        }

        [Test]
        public void WalkingAround_WithinReach_DoesntCancel()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Negotiating(world);
            IntVector2 aliceTile = PositionRules.TileOf(world, world.Characters[Alice], world.CurrentTime);
            IntVector2 besideAlice = FindWalkableTileAway(world, aliceTile, 1, avoid: PositionRules.TileOf(world, world.Characters[Bob], world.CurrentTime));
            TestModels.Execute(world, ServerMove(world, Bob, besideAlice));
            Advance(world, MetaDuration.FromSeconds(2));
            Assert.That(world.Trades.ById.Count, Is.EqualTo(1));
        }

        [Test]
        public void Leaving_EndsTheTrade_AtOnce()
        {
            WorldModel world = WorldWithAliceAndBob(out Recorder recorder);
            Trade trade = Negotiating(world);
            TestModels.Execute(world, new WorldPlayerLeft(Alice));
            Assert.That(world.Trades.ById.Count, Is.EqualTo(0), "the leaving ends it, with no tick");
            Assert.That(recorder.Ended.Single(), Is.EqualTo((trade.Id, TradeEndReason.Left, Alice)));
        }

        [Test]
        public void LosingTheConnection_EndsTheTrade_AtOnce_EvenAProposal()
        {
            WorldModel world = WorldWithAliceAndBob(out Recorder recorder);
            Run(world, Alice, new WorldProposeTrade(Bob));
            int tradeId = world.Trades.TryGetTradeOf(Bob).Id;
            TestModels.Execute(world, new WorldPlayerAway(Bob, isAway: true));
            Assert.That(world.Trades.ById.Count, Is.EqualTo(0), "going away ends it, with no tick");
            Assert.That(recorder.Ended.Single(), Is.EqualTo((tradeId, TradeEndReason.Disconnected, Bob)));
        }

        /// <summary>
        /// Trades aren't saved, because nobody is in a restored world.
        /// The id of the next trade is saved, so a trade in the restored world doesn't get the id of one that was under way.
        /// </summary>
        [Test]
        public void ARestoredWorld_HasNoTrades_AndGivesNewOnesNewIds()
        {
            WorldModel world = WorldWithAliceAndBob(out _);
            Negotiating(world);
            TestModels.Execute(world, new WorldPlayerArrived(Carol, "Carol", new Outfit()));
            TestModels.Execute(world, new WorldPlayerArrived(EntityId.Create(EntityKindCore.Player, 4), "Dave", new Outfit()));
            TestModels.StandAt(world, Carol, PositionRules.TileOf(world, world.Characters[Alice], world.CurrentTime));
            TestModels.StandAt(world, EntityId.Create(EntityKindCore.Player, 4), PositionRules.TileOf(world, world.Characters[Alice], world.CurrentTime));
            Run(world, Carol, new WorldProposeTrade(EntityId.Create(EntityKindCore.Player, 4)));
            Assert.That(world.Trades.ById.Count, Is.EqualTo(2));
            int lastId = world.Trades.ById.Keys.Max();

            WorldModel restored = TestModels.RestoreWorld(TestModels.Save(world), world.CurrentTime + MetaDuration.FromSeconds(5));
            Assert.That(restored.Trades.ById, Is.Empty);
            TestModels.Execute(restored, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            TestModels.Execute(restored, new WorldPlayerArrived(Bob, "Bob", new Outfit()));
            TestModels.StandAt(restored, Bob, PositionRules.TileOf(restored, restored.Characters[Alice], restored.CurrentTime));
            Assert.That(Run(restored, Alice, new WorldProposeTrade(Bob)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(restored.Trades.TryGetTradeOf(Bob).Id, Is.GreaterThan(lastId));
        }

        // ---- Helpers ----

        static WorldMoveCharacter ServerMove(WorldModel world, EntityId playerId, IntVector2 destination)
        {
            WorldMoveCharacter move = new WorldMoveCharacter(destination);
            Assert.That(move.ValidateOnServer(world, playerId), Is.True);
            Assert.That(move.SearchOutcome, Is.EqualTo(RouteOutcome.Found));
            return move;
        }

        /// <summary>
        /// Returns a walkable tile that is exactly <paramref name="distance"/> tiles from <paramref name="from"/>, counted along the axis
        /// where it is further, and that a route from <paramref name="from"/> reaches.
        /// The tiles are tried in a fixed order, skipping <paramref name="avoid"/>.
        /// </summary>
        static IntVector2 FindWalkableTileAway(WorldModel world, IntVector2 from, int distance, IntVector2? avoid = null)
        {
            MapLayoutInfo layout = world.Layout;
            for (int dy = -distance; dy <= distance; dy++)
            {
                for (int dx = -distance; dx <= distance; dx++)
                {
                    if (System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dy)) != distance)
                        continue;
                    IntVector2 tile = from + new IntVector2(dx, dy);
                    if (tile == avoid || !layout.IsWithinMap(tile) || !layout.IsWalkable(tile))
                        continue;
                    if (RouteFinder.Find(layout, from, tile).Outcome == RouteOutcome.Found)
                        return tile;
                }
            }
            throw new AssertionException($"No walkable tile {distance} from {from}");
        }
    }
}
