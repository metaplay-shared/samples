using Game.Server.Custody;
using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the player's actor's side of custody (<see cref="PlayerCustodyRules"/>).
    /// The actor queues the custody actions as synchronized server actions, which run on the player's model only later, and counts their
    /// effect as done from the moment it queues them (<see cref="PendingCustodyActions"/>).
    /// The custody actions themselves, on the server's copy and the clients', are tested in <c>CustodyTests</c>, and the crash cases in
    /// <see cref="CustodyCrashTests"/>.
    /// </summary>
    [TestFixture]
    public class PlayerCustodyRulesTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);

        static ItemTypeId Seeds => TestModels.Seed;
        static ItemTypeId Coin  => TestModels.Coin;

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        static OwnedAllotment SomeAllotment(EntityId playerId) => new OwnedAllotment(EntityId.Create(EntityKindGame.World, 99), TestModels.Allotment(0));

        /// <summary>
        /// Creates Alice with something of every kind of belonging: items, a worn garment, an allotment, and the times of a past handout
        /// claim and a past dig.
        /// </summary>
        static PlayerModel PlayerWithEverything()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            player.Belongings.Inventory.Add(Seeds, 5);
            player.Belongings.Inventory.Add(Coin, 12);
            player.Belongings.Outfit.Worn[TestModels.HeadSlot] = TestModels.GarmentFor(TestModels.HeadSlot);
            player.Belongings.Allotments.Add(SomeAllotment(Alice));
            player.Belongings.HandoutClaimedAt = TestModels.T0 - MetaDuration.FromHours(3);
            player.Belongings.LastDigAt = TestModels.T0 - MetaDuration.FromMinutes(2);
            return player;
        }

        /// <summary>
        /// Checks the player's belongings in to <paramref name="world"/>, under a new custody token that the world makes for the join,
        /// and returns the check-in.
        /// </summary>
        static CheckIn CheckIn(PlayerModel player, WorldModel world)
        {
            Assert.That(TestModels.Execute(player, TestModels.CheckInTo(world, player.PlayerId)), Is.EqualTo(MetaActionResult.Success));
            return player.Custody.CheckIn;
        }

        /// <summary>
        /// Delivers <paramref name="checkIn"/> to the world, which handles it as the world's actor does, and returns the world's answer.
        /// <paramref name="hasPlace"/> says whether the player has a place or a session in the world.
        /// </summary>
        static CheckInOutcome Receive(WorldModel world, CheckIn checkIn, bool hasPlace = true)
            => TestModels.WorldReceives(world, checkIn, hasPlace);

        /// <summary>Makes the world check out the player's belongings in custody, and returns the check-out.</summary>
        static CheckOut CheckOut(WorldModel world, EntityId playerId)
        {
            Assert.That(TestModels.Execute(world, new WorldCheckOut(playerId)), Is.EqualTo(MetaActionResult.Success));
            return world.CheckOuts.Last(checkOut => checkOut.PlayerId == playerId);
        }

        static readonly EntityId OtherWorld = EntityId.Create(EntityKindGame.World, 8);

        /// <summary>Records what the actions that ran asked of the player's actor.</summary>
        sealed class RecordingServerListener : IPlayerModelServerListener
        {
            public readonly List<EntityId> Joined = new List<EntityId>();
            public int                     Created;
            public int                     Left;

            public void CreateWorld(int playerLimitOverride) => Created++;
            public void JoinWorld(EntityId worldId) => Joined.Add(worldId);
            public void LeaveWorld() => Left++;
            public void SendWorldList() { }
        }

        #region The check-in's answer, as the player's actor acts on it

        /// <summary>
        /// The player's actor acts on the world's answer to the check-in by queuing a synchronized server action
        /// (<see cref="TestModels.ResolveCheckIn"/>), which runs on the player's model later.
        /// From the moment the action is queued, the check-in isn't delivered again, and another copy of the answer is ignored.
        /// Once the action has run, the check-in is gone from the player's custody.
        /// If the world turned the check-in away, the action brings the belongings home, and the actor counts them as home from the
        /// moment it queues the action.
        /// </summary>
        [TestCase(CheckInOutcome.Accepted)]
        [TestCase(CheckInOutcome.NoPlaceInWorld)]
        [TestCase(CheckInOutcome.UnknownItems)]
        public void ACheckInsAnswer_Queued_SettlesIt_AndAnotherCopyOfTheAnswerIsIgnored(CheckInOutcome outcome)
        {
            PlayerModel                          player  = PlayerWithEverything();
            CheckIn                              checkIn = CheckIn(player, TestModels.CreateWorld());
            PendingCustodyActions                        pending  = new PendingCustodyActions();
            List<PlayerSynchronizedServerAction> queued  = new List<PlayerSynchronizedServerAction>();
            Assert.That(PlayerCustodyRules.TryGetCheckInToDeliver(player, pending), Is.SameAs(checkIn));

            Assert.That(TestModels.ResolveCheckIn(player, checkIn.Token, outcome, pending, queued.Add), Is.True);
            Assert.That(PlayerCustodyRules.TryGetCheckInToDeliver(player, pending), Is.Null, "not delivered again");
            Assert.That(player.Custody.CheckIn, Is.SameAs(checkIn), "it leaves the model as the resolution lands");
            Assert.That(PlayerCustodyRules.TryGetCustodianWorld(player, pending), Is.EqualTo(outcome == CheckInOutcome.Accepted ? TestModels.WorldId : EntityId.None));
            Assert.That(TestModels.ResolveCheckIn(player, checkIn.Token, outcome, pending, queued.Add), Is.False, "another copy of the answer");
            Assert.That(queued, Has.Count.EqualTo(1));

            TestModels.Execute(player, queued.Single());
            pending.OnAfterAction(queued.Single());
            Assert.That(player.Custody.CheckIn, Is.Null);
            Assert.That(player.Custody.IsHome, Is.EqualTo(outcome != CheckInOutcome.Accepted));
            Assert.That(TestModels.Execute(player, queued.Single()), Is.EqualTo(ActionResults.CheckInNotPending), "run twice, it changes nothing");
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(outcome == CheckInOutcome.Accepted ? 0 : 5), "given back once at most");
        }

        /// <summary>
        /// A check-in to a world that doesn't exist (it has no database row, or was never set up) can't have been accepted.
        /// So the player's actor answers the check-in itself, with <see cref="CheckInOutcome.NoSuchWorld"/>, and the belongings come home.
        /// </summary>
        [Test]
        public void ACheckInToAWorldThatDoesntExist_ComesHome()
        {
            PlayerModel player  = PlayerWithEverything();
            CheckIn     checkIn = CheckIn(player, TestModels.CreateWorld());

            Assert.That(TestModels.ResolveCheckIn(player, checkIn.Token, CheckInOutcome.NoSuchWorld, new PendingCustodyActions(), action => TestModels.Execute(player, action)), Is.True);

            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That((player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), player.GetCoins()), Is.EqualTo((5, 12)));
            Assert.That(player.WorldToRejoin, Is.Null, "the player was never in it");
        }

        /// <summary>
        /// A world refuses a check-in whose belongings hold an item type that its config doesn't have, as a world does that runs an older
        /// config than the player's.
        /// The player's actor settles the check-in, which brings the belongings home, and tells the client that the world is updating
        /// (<see cref="CheckInOutcomeServerExtensions.ToJoinFailure"/>).
        /// </summary>
        [Test]
        public void ACheckInRefusedForUnknownItems_ComesHome_AndTheJoinFailsAsTheWorldIsUpdating()
        {
            ItemTypeId  unknown = ItemTypeId.FromString("not-in-any-config");
            PlayerModel player  = PlayerWithEverything();
            player.Belongings.Inventory.Add(unknown, 2);
            WorldModel  world   = TestModels.CreateWorld();
            CheckIn     checkIn = CheckIn(player, world);

            CheckInOutcome outcome = Receive(world, checkIn);
            Assert.That(outcome, Is.EqualTo(CheckInOutcome.UnknownItems));
            Assert.That(outcome.ToJoinFailure(), Is.EqualTo(WorldJoinFailure.WorldUpdating));

            PendingCustodyActions pending = new PendingCustodyActions();
            Assert.That(TestModels.ResolveCheckIn(player, checkIn.Token, outcome, pending, action => TestModels.Execute(player, action)), Is.True);
            Assert.That(PlayerCustodyRules.TryGetCustodianWorld(player, pending), Is.EqualTo(EntityId.None));
            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That((player.Belongings.Inventory.Items.GetValueOrDefault(unknown), player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), player.GetCoins()), Is.EqualTo((2, 5, 12)));
            Assert.That(player.WorldToRejoin, Is.Null);
        }

        /// <summary>
        /// The player is told of a world's answer to the check-in only when the world refused it for items that its config doesn't have.
        /// Any other answer comes when the join has already ended, or doesn't end it.
        /// </summary>
        [Test]
        public void OnlyARefusalForUnknownItems_EndsTheJoinWithANote()
        {
            foreach (CheckInOutcome outcome in System.Enum.GetValues<CheckInOutcome>())
            {
                WorldJoinFailure expected = outcome == CheckInOutcome.UnknownItems ? WorldJoinFailure.WorldUpdating : WorldJoinFailure.None;
                Assert.That(outcome.ToJoinFailure(), Is.EqualTo(expected), $"{outcome}");
            }
        }

        #endregion

        #region The check-outs that the player takes

        [Test]
        public void ThePlayer_TakesACheckOut_ForItsCurrentToken_AndEverythingIsHomeAgain()
        {
            PlayerModel     player = PlayerWithEverything();
            WorldModel      world  = TestModels.CreateWorld();
            Receive(world, CheckIn(player, world));

            CheckOutDecision decision = TestModels.Receive(player, CheckOut(world, Alice));

            Assert.That(decision, Is.EqualTo(CheckOutDecision.Take));
            Assert.That(player.Custody.IsHome, Is.True, "the custody ends, and the mirror is replaced by the real thing");
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(12));
            Assert.That(player.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(TestModels.GarmentFor(TestModels.HeadSlot)));
            Assert.That(player.Belongings.Allotments.Single(), Is.EqualTo(SomeAllotment(Alice)));
            Assert.That(player.Belongings.HandoutClaimedAt, Is.EqualTo(TestModels.T0 - MetaDuration.FromHours(3)));
            Assert.That(player.Belongings.LastDigAt, Is.EqualTo(TestModels.T0 - MetaDuration.FromMinutes(2)));
        }

        [Test]
        public void ThePlayer_RefusesACheckOut_OfACustodyNotItsCurrentOne()
        {
            PlayerModel player = PlayerWithEverything();
            WorldModel  world  = TestModels.CreateWorld();
            Receive(world, CheckIn(player, world));
            CheckOut first = CheckOut(world, Alice);
            TestModels.Receive(player, first);

            // A copy of the same stay arrives from a world restored from a save that still had it in custody.
            WorldModel restored = TestModels.CreateWorld();
            restored.Custody.ByPlayer[Alice] = new BelongingsInCustody(MetaSerialization.CloneTagged(first.Belongings, MetaSerializationFlags.IncludeAll, restored.LogicVersion, restored.GameConfig)) { Token = first.Token };
            CheckOutDecision again = TestModels.Receive(player, CheckOut(restored, Alice));

            Assert.That(again, Is.EqualTo(CheckOutDecision.NotCurrent));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5), "not doubled");
        }

        [Test]
        public void ThePlayer_RefusesACheckOut_FromAWorldOtherThanTheCustodianWorld()
        {
            PlayerModel player  = PlayerWithEverything();
            CheckIn     checkIn = CheckIn(player, TestModels.CreateWorld());
            WorldModel  other   = TestModels.CreateWorld();
            other.EntityId = EntityId.Create(EntityKindGame.World, 8);
            CustodyToken sameNumbers = new CustodyToken(Alice, other.EntityId, checkIn.Token.Epoch, checkIn.Token.Seq);
            other.Custody.ByPlayer[Alice] = new BelongingsInCustody(MetaSerialization.CloneTagged(checkIn.Belongings, MetaSerializationFlags.IncludeAll, other.LogicVersion, other.GameConfig)) { Token = sameNumbers };

            Assert.That(TestModels.Receive(player, CheckOut(other, Alice)), Is.EqualTo(CheckOutDecision.NotCurrent));
        }

        [Test]
        public void AnAcceptedCheckOut_EndsTheCustodyAtOnce_BeforeItsBelongingsLand()
        {
            PlayerModel player = PlayerWithEverything();
            WorldModel  world  = TestModels.CreateWorld();
            Receive(world, CheckIn(player, world));
            CheckOut checkOut = CheckOut(world, Alice);

            List<PlayerSynchronizedServerAction> queued = new List<PlayerSynchronizedServerAction>();
            PendingCustodyActions                        pending = new PendingCustodyActions();
            TestModels.ReceiveCheckOut(player, checkOut, pending, queued.Add);

            Assert.That(PlayerCustodyRules.TryGetCustodianWorld(player, pending), Is.EqualTo(EntityId.None), "the actor counts the custody as ended");
            Assert.That(TestModels.ReceiveCheckOut(player, checkOut, pending, queued.Add), Is.EqualTo(CheckOutDecision.NotCurrent), "no other copy of this custody is taken from now on");
            Assert.That(player.Custody.IsHome, Is.False, "the custody ends in the model when the queued action lands");
            Assert.That(player.Belongings.Inventory.Items, Is.Empty, "the belongings come home when the queued action lands");

            TestModels.Execute(player, queued.Single());
            pending.OnAfterAction(queued.Single());
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That(TestModels.ReceiveCheckOut(player, checkOut, pending, queued.Add), Is.EqualTo(CheckOutDecision.NotCurrent));
            Assert.That(TestModels.Execute(player, queued.Single()), Is.EqualTo(ActionResults.CustodyNotCurrent), "run twice, it brings the belongings home once");
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
        }

        #endregion

        #region Joining once the check-out has landed, and the queued check-in

        /// <summary>
        /// Checks Alice's belongings in to a new world, which accepts them and saves, so her mirror shows what the world had in custody at
        /// that save.
        /// Returns the world, which still has her belongings in custody.
        /// </summary>
        static WorldModel InCustodyAndSaved(PlayerModel player)
        {
            WorldModel world   = TestModels.CreateWorld();
            CheckIn    checkIn = CheckIn(player, world);
            Receive(world, checkIn);
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, CheckInOutcome.Accepted));
            PlayerSetCustodyMirror saved = new PlayerSetCustodyMirror(checkIn.Token, TestModels.T0, MetaSerialization.CloneTagged(world.Custody.ByPlayer[Alice].Belongings, MetaSerializationFlags.IncludeAll, world.LogicVersion, world.GameConfig));
            Assert.That(TestModels.Execute(player, saved), Is.EqualTo(MetaActionResult.Success));
            return world;
        }

        /// <summary>
        /// When the world gives the belongings back, the player's actor counts them as home as soon as it takes the check-out.
        /// But a join is refused until the action that takes the check-out has run on the player's model, which is also when the client
        /// sees the belongings home.
        /// After that, a join or a create goes through.
        /// </summary>
        [Test]
        public void AJoin_GoesThrough_OnceTheCheckOutHasLanded()
        {
            PlayerModel                          player   = PlayerWithEverything();
            WorldModel                           world    = InCustodyAndSaved(player);
            List<PlayerSynchronizedServerAction> queued   = new List<PlayerSynchronizedServerAction>();
            RecordingServerListener              listener = new RecordingServerListener();
            player.ServerListener = listener;

            PendingCustodyActions pending = new PendingCustodyActions();
            TestModels.ReceiveCheckOut(player, CheckOut(world, Alice), pending, queued.Add);
            Assert.That(PlayerCustodyRules.TryGetCustodianWorld(player, pending), Is.EqualTo(EntityId.None), "the actor counts it home at once");
            Assert.That(TestModels.Execute(player, new PlayerJoinWorld(OtherWorld)), Is.EqualTo(ActionResults.BelongingsAway), "before the check-out lands");

            foreach (PlayerSynchronizedServerAction action in queued)
                TestModels.Execute(player, action);
            Assert.That(TestModels.Execute(player, new PlayerJoinWorld(OtherWorld)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(player, new PlayerCreateWorld(playerLimitOverride: 0)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(listener.Joined, Is.EqualTo(new[] { OtherWorld }));
            Assert.That(listener.Created, Is.EqualTo(1));
        }

        /// <summary>
        /// A check-in that the actor has queued counts as queued until it runs on the server's model, whether it succeeds or is refused.
        /// Another action running meanwhile changes nothing.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void AQueuedCheckIn_IsQueued_UntilItRuns_HoweverItGoes(bool succeeds)
        {
            WorldModel other = TestModels.CreateWorld();
            other.EntityId = OtherWorld;
            PendingCustodyActions pending  = new PendingCustodyActions();
            PlayerCheckIn checkIn = TestModels.CheckInTo(other, Alice);
            pending.OnCheckInQueued(checkIn);
            Assert.That(pending.IsCheckInQueued, Is.True);

            pending.OnAfterAction(TestModels.CheckInTo(other, Alice));
            Assert.That(pending.IsCheckInQueued, Is.True, "another action, even another check-in, isn't this one");

            PlayerModel player = PlayerWithEverything();
            if (!succeeds)
                TestModels.Execute(player, TestModels.CheckInTo(other, Alice));
            MetaActionResult result = TestModels.Execute(player, checkIn);
            Assert.That(result.IsSuccess, Is.EqualTo(succeeds), succeeds ? "the check-in from home" : "a second check-in is refused");
            pending.OnAfterAction(checkIn);
            Assert.That(pending.IsCheckInQueued, Is.False);
        }

        #endregion

        #region An operator's release

        /// <summary>
        /// An operator's release ends the custody, so if a copy of the world is restored after all, the player refuses its check-out of
        /// that stay.
        /// </summary>
        [Test]
        public void ACheckOutOfAStayAnOperatorReleased_IsRefused()
        {
            PlayerModel player  = PlayerWithEverything();
            CheckIn     checkIn = CheckIn(player, TestModels.CreateWorld());
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, CheckInOutcome.Accepted));
            Assert.That(TestModels.Execute(player, new PlayerReleaseFromCustody(checkIn.Token)), Is.EqualTo(MetaActionResult.Success));

            CheckOut late = new CheckOut(checkIn.Token, MetaSerialization.CloneTagged(checkIn.Belongings, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig));
            Assert.That(PlayerCustodyRules.DecideCheckOut(player, late, new PendingCustodyActions()), Is.EqualTo(CheckOutDecision.NotCurrent));
        }

        #endregion
    }
}
