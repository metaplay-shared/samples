using Game.Server.Custody;
using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests that custody survives crashes: a player's belongings are never lost or duplicated, whichever side crashes at whichever step.
    /// The tests move the belongings between a real <see cref="PlayerModel"/> and a real <see cref="WorldModel"/>, with the same actions
    /// and rules that the actors use: in a "check-in" from the player's "home" to the world, and in a "check-out" from the world back home.
    /// A simulation (<see cref="Sim"/>) keeps each side's saved state as the database would.
    /// A crash of a side throws away its live model and restores its last save.
    /// <para>
    /// At some step, most tests crash a side, lose an answer, deliver a copy of a check-in or a check-out again, or restore an older
    /// save.
    /// Once everything has come to rest, they check two invariants (<see cref="Sim.AssertAtRest"/>):
    /// <list type="bullet">
    /// <item><b>No item is lost or duplicated</b>, counting every item wherever it is (<see cref="TestModels.CountEverywhere"/>).</item>
    /// <item><b>At most one place has the player's belongings</b>: either they are at home, or the world that the player's custody
    /// names has them in custody, under the same custody token.</item>
    /// </list>
    /// A database restore loses whatever happened after the restored save, by definition.
    /// So after a restore, the invariants are only that nothing is duplicated, and that at most one place has the belongings.
    /// </para>
    /// <para>
    /// <b>No records.</b> Each join opens a new "stay" of the belongings in the world, and the "custody token" that the world makes for
    /// the join identifies that stay.
    /// Neither side keeps a record of the check-ins and check-outs it has handled; each decides a delivery by its custody token alone:
    /// <list type="bullet">
    /// <item>The world decides a check-in by its token (<see cref="CustodyRules.DecideCheckIn"/>).</item>
    /// <item>The player decides a check-out by its token (<see cref="PlayerCustodyRules.DecideCheckOut"/>).</item>
    /// <item>Taking the check-out also settles the player's check-in of the same stay (<see cref="CustodyRules.AcceptCheckOut"/>).</item>
    /// </list>
    /// Anything that reaches home during a stay (e.g. the items of a mail claimed meanwhile) stays there, and is merged with the
    /// belongings that the check-out brings home.
    /// </para>
    /// <para>
    /// <b>The steps.</b> The simulation takes the same steps as the actors:
    /// <list type="bullet">
    /// <item>The world gives the player a place for a join, under a new custody token.
    /// The player makes a check-in under that token (an action), saves and delivers it.
    /// The world decides it, accepts it if it is new, saves and answers.
    /// Then the player acts on the answer.</item>
    /// <item>The world makes a check-out, saves and delivers it.
    /// The world makes one as a session leaves, for all the belongings in custody as the world starts, and now and then for the belongings
    /// in custody of any player who isn't there.
    /// The player takes the check-out only if its token is of the current stay, saves and answers.
    /// Then the world drops the check-out, whether the player took it or refused it.</item>
    /// </list>
    /// The player's synchronized server actions are queued, as the player's actor queues them, and run on the player's model ("land")
    /// later: with a session (<see cref="Sim.Session"/>), when the client's flush reaches the server, a round trip later;
    /// without one, when the actor handles its next message.
    /// In the meantime, the actor counts their effect as done: a check-in that a queued action settles counts as settled, and a stay
    /// that a queued action ends by bringing the belongings home counts as ended (<see cref="PlayerCustodyRules.TryGetCustodianWorld"/>).
    /// </para>
    /// </summary>
    [TestFixture]
    public class CustodyCrashTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static ItemTypeId Seeds   => TestModels.Seed;
        static ItemTypeId Produce => TestModels.Produce;

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        /// <summary>Simulates a player and a world, with their saved states, and each step of custody between them.</summary>
        sealed class Sim
        {
            public PlayerModel Player;
            public WorldModel  World;
            byte[]             _playerSaved;
            byte[]             _worldSaved;

            /// <summary>
            /// The queued actions that the player's last save holds.
            /// The SDK saves the queued actions with the model, and runs them when it loads the model.
            /// </summary>
            List<PlayerSynchronizedServerAction> _playerSavedQueued = new List<PlayerSynchronizedServerAction>();

            /// <summary>
            /// Whether the player still has the place that the world gave it for its latest join (<see cref="JoinToken"/>), or the session
            /// that took it.
            /// Only the world's actor knows this, from its own bookkeeping.
            /// The world accepts a new check-in only for the place or the session of the check-in's own join
            /// (<c>WorldAdmissions.HasPlaceForCustody</c>), so this counts only for a check-in under <see cref="JoinToken"/>.
            /// </summary>
            public bool HasPlace = true;

            /// <summary>
            /// The custody token that the world made for the player's latest join (<see cref="CheckIn"/>), or null before the first.
            /// </summary>
            public CustodyToken JoinToken;

            /// <summary>
            /// Whether the player has a session.
            /// Either way, the player's synchronized server actions are queued, as the actor's <c>EnqueueServerAction</c> calls queue them.
            /// With a session, they land when the test calls <see cref="LandQueued"/>, which stands for the client's flush reaching the server.
            /// Without one, they land when the actor handles its next message (<see cref="NextMessage"/>).
            /// </summary>
            public bool Session;

            readonly List<PlayerSynchronizedServerAction> _queued = new List<PlayerSynchronizedServerAction>();

            /// <summary>
            /// The notes that the player's actor keeps of the custody actions it has queued and that haven't landed yet.
            /// The check-in's delivery reads them.
            /// </summary>
            PendingCustodyActions _pendingCustody = new PendingCustodyActions();

            /// <summary>
            /// How many new check-ins the world has accepted, plus how many check-outs the player has taken.
            /// A copy of a check-in that the world accepts again, without changing anything, doesn't count.
            /// </summary>
            public int NumApplied;

            public Sim(int seeds)
            {
                Player = TestModels.CreateEmptyPlayer(Alice);
                if (seeds > 0)
                    Player.Belongings.Inventory.Add(Seeds, seeds);
                World = TestModels.CreateWorld();
                TestModels.StandAt(World, Alice, TestModels.OpenGroundTile(World));
                SavePlayer();
                SaveWorld();
            }

            public void SavePlayer()
            {
                _playerSaved       = TestModels.Save(Player);
                _playerSavedQueued = new List<PlayerSynchronizedServerAction>(_queued);
            }

            public void SaveWorld() => _worldSaved = TestModels.Save(World);

            public byte[] WorldSnapshot => _worldSaved;

            /// <summary>
            /// The player's actor crashes and starts again from the player's last save.
            /// The queued actions that the save holds run as the model loads.
            /// </summary>
            public void CrashPlayer()
            {
                Player = TestModels.RestorePlayer(_playerSaved);
                _queued.Clear();
                _pendingCustody = new PendingCustodyActions();
                foreach (PlayerSynchronizedServerAction action in _playerSavedQueued)
                    TestModels.Execute(Player, action);
            }

            /// <summary>Restores the player from <paramref name="snapshot"/>, as a database restore does.</summary>
            public void RestorePlayerFrom(byte[] snapshot)
            {
                Player = TestModels.RestorePlayer(snapshot);
                _queued.Clear();
                _pendingCustody = new PendingCustodyActions();
                SavePlayer();
            }

            /// <summary>The world's actor crashes and starts again from the world's last save, with nobody in the world.</summary>
            public void CrashWorld() => RestoreWorldFrom(_worldSaved);

            /// <summary>
            /// Restores the world from <paramref name="saved"/>: its last save, or an older one, as a database restore would.
            /// The world's actor then takes up the model as it does after any load: it marks the model as the server's copy, and starts a
            /// new epoch in the world's custody, so the custody tokens that the world makes from then on are new
            /// (<see cref="WorldCustody.StartNewEpoch"/>).
            /// </summary>
            public void RestoreWorldFrom(byte[] saved)
            {
                World = TestModels.RestoreWorld(saved, World.CurrentTime);
                World.IsServerCopy = true;
                World.Custody.StartNewEpoch(World.CurrentTime);
                _worldSaved = TestModels.Save(World);
            }

            /// <summary>
            /// Does what the world's actor does as it starts: it checks out all the belongings in custody, because nobody has a session in
            /// a world that has just started.
            /// </summary>
            public void WorldStarts()
            {
                foreach (EntityId playerId in World.Custody.ByPlayer.Keys.ToList())
                    TestModels.Execute(World, new WorldCheckOut(playerId));
            }

            /// <summary>
            /// The player joins the world: the world gives the player a place, under a new custody token that it makes for the join
            /// (<see cref="JoinToken"/>), and the player checks its belongings in under that token.
            /// The check-in isn't saved yet.
            /// </summary>
            public void CheckIn()
            {
                NextMessage();
                JoinToken = World.Custody.NewToken(Alice, World.EntityId);
                Assert.That(TestModels.Execute(Player, new PlayerCheckIn(worldName: null, JoinToken)), Is.EqualTo(MetaActionResult.Success));
            }

            /// <summary>
            /// An operator's mail with <paramref name="count"/> seeds attached reaches the player, and the player claims it, which adds the
            /// seeds at home (<see cref="PlayerAddMail"/>, <see cref="PlayerConsumeMail"/>).
            /// The claim is the client's action, so it lands with the client's flush, after the queued actions that the client has run.
            /// The simulation has no client, so the claim lands at once, after the queued actions, with or without a session.
            /// The player isn't saved yet.
            /// </summary>
            public void ClaimMail(int count)
            {
                LandQueued();
                TestModels.DeliverAndClaim(Player, TestModels.MailWith((Seeds, count)));
            }

            /// <summary>
            /// An operator releases the belongings that the player's "mirror" (the player's copy of what the world has in custody) shows,
            /// as the player's actor does once it has found that the world is gone.
            /// The actor queues the action that brings the mirror's copy home (<see cref="PlayerReleaseFromCustody"/>), and counts the
            /// stay as ended from then on.
            /// The player is then saved before the answer, so the save holds the queued action.
            /// </summary>
            public void OperatorReleases()
            {
                NextMessage();
                CustodyToken             token   = Player.Custody.Token;
                PlayerReleaseFromCustody release = new PlayerReleaseFromCustody(token);
                _pendingCustody.OnHomecomingQueued(release, token);
                Enqueue(release);
                SavePlayer();
            }

            void Enqueue(PlayerSynchronizedServerAction action) => _queued.Add(action);

            /// <summary>
            /// Without a session, lands what the player's actor has queued, as the actor's next message does: with no client to run a
            /// queued action, the SDK runs it on a command that the actor sends itself.
            /// The simulation calls this at the start of each of the player's steps, at the end of a step that doesn't save before it
            /// answers (acting on a check-in's answer), and in the world's round, right after the player has saved its answer
            /// to the check-out.
            /// With a session, the queued actions wait for the client's flush instead (<see cref="LandQueued"/>).
            /// </summary>
            void NextMessage()
            {
                if (!Session)
                    LandQueued();
            }

            /// <summary>
            /// Lands the queued actions, in order.
            /// With a session, this stands for the client's flush reaching the server; without one, for the actor handling its next message.
            /// </summary>
            public void LandQueued()
            {
                foreach (PlayerSynchronizedServerAction action in _queued.ToList())
                {
                    TestModels.Execute(Player, action);
                    _pendingCustody.OnAfterAction(action);
                }
                _queued.Clear();
            }

            /// <summary>
            /// Returns what the player's actor would deliver to the world now: the player's check-in, unless the actor has queued an
            /// action that settles it.
            /// Returns null if there is nothing to deliver.
            /// </summary>
            public CheckIn PlayerDelivery() => PlayerCustodyRules.TryGetCheckInToDeliver(Player, _pendingCustody);

            /// <summary>
            /// Returns a check-out that the world's actor would deliver to the player now: the oldest of the world's check-outs for the
            /// player, or null if there is none.
            /// The actor delivers each check-out on its own, and the player decides each by its token alone, so the order doesn't matter.
            /// </summary>
            public CheckOut WorldDelivery() => World.CheckOuts.FirstOrDefault(checkOut => checkOut.PlayerId == Alice);

            /// <summary>
            /// Delivers the check-in to the world, which handles it as the world's actor does, up to the save before the answer.
            /// The player has a place for it only if it is the check-in of the player's latest join, and the player still has that join's
            /// place or session (<see cref="HasPlace"/>).
            /// </summary>
            public CheckInOutcome WorldReceives(CheckIn delivery)
                => TestModels.WorldReceives(World, delivery, HasPlace && delivery.Token == JoinToken, _ => NumApplied++);

            /// <summary>
            /// Delivers the check-out to the player, who handles it as the player's actor does, up to the save before the answer;
            /// the caller makes that save.
            /// The player decides by the check-out's custody token whether to take it.
            /// If the player takes it, the actor queues the action that brings the belongings home, and from then on counts the stay as
            /// ended and the player's check-in of that stay as settled.
            /// The queued action lands only after the save, so not here.
            /// </summary>
            public CheckOutDecision PlayerReceives(CheckOut delivery)
            {
                NextMessage();
                CheckOutDecision decision = TestModels.ReceiveCheckOut(Player, delivery, _pendingCustody, enqueue: Enqueue);
                if (decision == CheckOutDecision.Take)
                    NumApplied++;
                return decision;
            }

            /// <summary>
            /// The player acts on the world's answer to its check-in, as the player's actor does, if the check-in is still to be delivered.
            /// The actor queues the action that acts on the answer, and counts the check-in as settled in the meantime.
            /// Handling the answer doesn't save, so without a session the queued action lands right after, as the actor handles its next
            /// message: the SDK's command to run the action.
            /// </summary>
            public void PlayerResolves(CheckIn delivery, CheckInOutcome outcome)
            {
                NextMessage();
                TestModels.ResolveCheckIn(Player, delivery.Token, outcome, _pendingCustody, Enqueue);
                NextMessage();
            }

            /// <summary>The world drops its check-out when the player answers, whatever the answer, as the world's actor does.</summary>
            public void WorldResolves(CheckOut delivery)
            {
                if (World.CheckOuts.Find(unanswered => unanswered.Token == delivery.Token) is CheckOut kept)
                    World.CheckOuts.Remove(kept);
            }

            /// <summary>
            /// Runs the player's round: the player saves and delivers its check-in; the world decides, saves and answers; and the player
            /// acts on the answer and saves.
            /// Returns the world's answer, or null if there was nothing to deliver.
            /// </summary>
            public CheckInOutcome? PlayerDelivers()
            {
                NextMessage();
                SavePlayer();
                CheckIn delivery = PlayerDelivery();
                if (delivery == null)
                    return null;
                CheckInOutcome outcome = WorldReceives(delivery);
                SaveWorld();
                PlayerResolves(delivery, outcome);
                SavePlayer();
                return outcome;
            }

            /// <summary>
            /// Runs the world's round: the world saves and delivers its oldest check-out to the player; the player decides, saves and
            /// answers; and the world drops the check-out and saves.
            /// Without a session, what the player queued lands after the player's save, as the player's actor handles its next message.
            /// </summary>
            public void WorldDelivers()
            {
                SaveWorld();
                CheckOut delivery = WorldDelivery();
                if (delivery == null)
                    return;
                PlayerReceives(delivery);
                SavePlayer();
                NextMessage();
                WorldResolves(delivery);
                SaveWorld();
            }

            /// <summary>
            /// Lets everything come to rest: the queued actions land, the world checks out the belongings in custody of players who have no
            /// place there (as its periodic check does), and both sides deliver until neither has anything on its way.
            /// </summary>
            public void Settle()
            {
                for (int round = 0; round < 10; round++)
                {
                    LandQueued();
                    if (!HasPlace && InCustody != null)
                        TestModels.Execute(World, new WorldCheckOut(Alice));
                    bool busy = false;
                    if (PlayerDelivery() != null)
                    {
                        PlayerDelivers();
                        busy = true;
                    }
                    if (WorldDelivery() != null)
                    {
                        WorldDelivers();
                        busy = true;
                    }
                    if (!busy && _queued.Count == 0)
                        return;
                }
                Assert.Fail("Custody never came to rest");
            }

            /// <summary>
            /// Lets everything come to rest (<see cref="Settle"/>), and then asserts the invariants:
            /// <list type="bullet">
            /// <item>nothing is on its way;</item>
            /// <item>exactly <paramref name="seeds"/> seeds exist, each in one place;</item>
            /// <item>at most one place has the player's belongings: either they are at home and no world has them in custody, or the world
            /// that the player's custody names has them in custody, under the custody's token.</item>
            /// </list>
            /// </summary>
            public void AssertAtRest(int seeds, string why = "every item in exactly one place")
            {
                Settle();
                Assert.That(Player.Custody.CheckIn, Is.Null, "nothing of the player's on its way");
                Assert.That(World.CheckOuts, Is.Empty, "nothing of the world's on its way");
                Assert.That(SeedsEverywhere, Is.EqualTo(seeds), why);
                if (Player.Custody.IsHome)
                    Assert.That(InCustody, Is.Null, "the belongings are home, and no world has them in custody as well");
                else
                {
                    Assert.That(Player.Custody.WorldId, Is.EqualTo(TestModels.WorldId));
                    Assert.That(InCustody?.Token, Is.EqualTo(Player.Custody.Token), "in the custody of the world the custody names, under its token");
                }
            }

            /// <summary>
            /// Whether the player's actor counts the belongings as home: either the player's custody says so, or the actor has queued an
            /// action that brings them home.
            /// The actor counts the stay as ended from the moment it queues such an action
            /// (<see cref="PlayerCustodyRules.TryGetCustodianWorld"/>).
            /// </summary>
            public bool ActorCountsHome => PlayerCustodyRules.TryGetCustodianWorld(Player, _pendingCustody) == EntityId.None;

            public BelongingsInCustody InCustody => World.Custody.ByPlayer.GetValueOrDefault(Alice);
            public int SeedsEverywhere => TestModels.CountEverywhere(Seeds, Player, World);
            public int SeedsInCustody => InCustody?.Belongings.Inventory.Items.GetValueOrDefault(Seeds) ?? 0;
            public int SeedsAtHome => Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds);
        }

        #region A check-in and a check-out, with a crash at each step

        [Test]
        public void ACheckInAndOut_BringsEverythingBack_Once()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.PlayerDelivers();
            Assert.That(sim.InCustody.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(sim.Player.Belongings.Inventory.Items, Is.Empty);

            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.WorldDelivers();

            Assert.That(sim.InCustody, Is.Null);
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(sim.ActorCountsHome, Is.True);
            Assert.That(sim.Player.Custody.CheckIn == null && sim.World.CheckOuts.Count == 0, Is.True);
            Assert.That(sim.NumApplied, Is.EqualTo(2));
        }

        [Test]
        public void CrashOfThePlayer_AfterCheckingIn_BeforeSaving_NothingMoved()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();

            // The player's actor saves before it delivers, so nothing was delivered before the crash.
            sim.CrashPlayer();

            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(sim.ActorCountsHome, Is.True);
            Assert.That(sim.Player.Custody.CheckIn, Is.Null);
            sim.AssertAtRest(seeds: 5);
        }

        [Test]
        public void CrashOfThePlayer_AfterSaving_BeforeDelivering_TheRestartedPlayerDelivers_AndTheWorldAcceptsItOnce()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.SavePlayer();
            sim.CrashPlayer();

            Assert.That(sim.ActorCountsHome, Is.False, "the save has the check-in, so the custody names the world");
            sim.PlayerDelivers();

            Assert.That(sim.InCustody.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            sim.AssertAtRest(seeds: 5);
        }

        [Test]
        public void CrashOfTheWorld_AfterAccepting_BeforeSaving_TheRedeliveryIsAcceptedOnce()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.SavePlayer();
            CheckIn delivery = sim.PlayerDelivery();
            sim.WorldReceives(delivery);

            // The world crashes before its save, so it never answered.
            // The belongings in custody are lost with the crash, and the world knows nothing of it.
            sim.CrashWorld();
            Assert.That(sim.InCustody, Is.Null);

            CheckInOutcome outcome = sim.WorldReceives(delivery);
            sim.SaveWorld();
            sim.PlayerResolves(delivery, outcome);

            Assert.That(outcome, Is.EqualTo(CheckInOutcome.Accepted));
            Assert.That(sim.InCustody.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(sim.NumApplied, Is.EqualTo(2), "accepted twice: once in the run that crashed, once after");
            sim.AssertAtRest(seeds: 5);
        }

        [Test]
        public void ACrashOfTheWorld_RollsItsOperationsBack_Together()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.PlayerDelivers();
            IntVector2 tile  = TestModels.OpenGroundTile(sim.World);
            GroundItem stack = sim.World.AddGroundItem(Produce, 3, tile, EntityId.Create(EntityKindCore.Player, 9), sim.World.CurrentTime);
            sim.SaveWorld();

            // A drop and a pick-up.
            // In-world operations don't save on their own; they are saved with the world's periodic saves.
            Assert.That(TestModels.ExecuteFrom(sim.World, Alice, new WorldDropItems(Seeds, 2)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.ExecuteFrom(sim.World, Alice, new WorldPickUpItem(stack.Id)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(sim.InCustody.Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(3));

            sim.CrashWorld();

            Assert.That(sim.InCustody.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5), "the drop is undone");
            Assert.That(sim.InCustody.Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(0), "and so is the pick-up");
            Assert.That(sim.World.GroundItems.Values.Single().Id, Is.EqualTo(stack.Id), "the stack is back where it lay");
            Assert.That(TestModels.CountEverywhere(Produce, sim.Player, sim.World), Is.EqualTo(3));
            Assert.That(sim.SeedsEverywhere, Is.EqualTo(5));
        }

        [Test]
        public void AWorldStartingWithBelongingsInCustody_ChecksThemOut_AndThePlayerTakesThemOnce()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.PlayerDelivers();

            sim.CrashWorld();
            sim.WorldStarts();
            sim.WorldDelivers();

            Assert.That(sim.InCustody, Is.Null);
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(sim.ActorCountsHome, Is.True);
            sim.AssertAtRest(seeds: 5);
        }

        [Test]
        public void CrashOfTheWorld_AfterCheckingOut_BeforeSaving_ItStillHasItInCustody_AndChecksItOutAgainAsItStarts()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.PlayerDelivers();
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));

            // The world's actor saves before it delivers, so the player never got the check-out.
            sim.CrashWorld();
            Assert.That(sim.InCustody.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(sim.World.CheckOuts, Is.Empty);

            sim.WorldStarts();
            sim.WorldDelivers();

            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            sim.AssertAtRest(seeds: 5);
        }

        /// <summary>
        /// The world accepts the check-in and saves, and then crashes before its answer reaches the player.
        /// As the world starts again, it checks out what it had in custody.
        /// So when the player delivers the check-in again, the world finds that check-out pending, and accepts the copy without changing
        /// anything.
        /// Deciding the check-in afresh would refuse it, because the player has no place in the world any more, and so would give the
        /// belongings back a second time, besides the check-out.
        /// </summary>
        [Test]
        public void CrashOfTheWorld_AfterAcceptingAndSaving_BeforeTheAnswer_TheResendIsAnsweredByTheCheckOutItStartsWith()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.SavePlayer();
            CheckIn delivery = sim.PlayerDelivery();
            sim.WorldReceives(delivery);
            sim.SaveWorld();

            sim.CrashWorld();
            sim.WorldStarts();
            sim.HasPlace = false;
            CheckInOutcome again = sim.WorldReceives(sim.PlayerDelivery());

            Assert.That(again, Is.EqualTo(CheckInOutcome.Accepted));
            Assert.That(sim.NumApplied, Is.EqualTo(1));
            sim.PlayerResolves(delivery, again);
            Assert.That(sim.Player.Belongings.Inventory.Items, Is.Empty, "nothing given back");
            sim.AssertAtRest(seeds: 5);
            Assert.That(sim.ActorCountsHome, Is.True);
        }

        [Test]
        public void CrashOfThePlayer_AfterTakingTheCheckOut_BeforeSaving_TheRedeliveryIsTakenOnce()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.PlayerDelivers();
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.SaveWorld();
            sim.PlayerReceives(sim.WorldDelivery());

            // The player crashes before its save, so the queued action that brings the belongings home is lost, and the stay hasn't ended.
            sim.CrashPlayer();
            Assert.That(sim.Player.Belongings.Inventory.Items, Is.Empty);
            Assert.That(sim.ActorCountsHome, Is.False);

            sim.WorldDelivers();

            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(sim.ActorCountsHome, Is.True);
            sim.AssertAtRest(seeds: 5);
        }

        /// <summary>
        /// The player took the check-out and saved, and then the world restarts before the player's answer reaches it, so the check-out is
        /// still pending.
        /// The player refuses the check-out delivered again, because taking it the first time ended the stay that its token names.
        /// The world drops a refused check-out just as it drops a taken one.
        /// </summary>
        [Test]
        public void CrashOfTheWorld_AfterThePlayerTookTheCheckOut_TheRedeliveryIsRefused_AndDropped()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.PlayerDelivers();
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.SaveWorld();
            sim.PlayerReceives(sim.WorldDelivery());
            sim.SavePlayer();

            sim.CrashWorld();
            sim.WorldStarts();
            CheckOut         delivery = sim.WorldDelivery();
            CheckOutDecision decision = sim.PlayerReceives(delivery);
            sim.WorldResolves(delivery);

            Assert.That(decision, Is.EqualTo(CheckOutDecision.NotCurrent));
            Assert.That(sim.NumApplied, Is.EqualTo(2), "the check-in and the check-out, each once");
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            sim.AssertAtRest(seeds: 5);
        }

        [Test]
        public void ManyCrashes_OverSeveralVisits_ConserveEveryItem()
        {
            Sim sim = new Sim(seeds: 20);
            for (int visit = 0; visit < 6; visit++)
            {
                sim.CheckIn();
                if (visit % 3 == 0)
                    sim.CrashPlayer(); // The check-in was not saved, so the crash undoes it, and the items are back at home.
                if (sim.ActorCountsHome)
                    sim.CheckIn();
                sim.PlayerDelivers();
                Assert.That(TestModels.ExecuteFrom(sim.World, Alice, new WorldDropItems(Seeds, 1)), Is.EqualTo(MetaActionResult.Success));
                if (visit % 2 == 1)
                {
                    sim.CrashWorld(); // The crash undoes the drop, and the world checks out the belongings in custody as it starts.
                    sim.WorldStarts();
                    TestModels.StandAt(sim.World, Alice, TestModels.OpenGroundTile(sim.World));
                }
                else
                    TestModels.Execute(sim.World, new WorldCheckOut(Alice));
                sim.WorldDelivers();
                Assert.That(sim.SeedsEverywhere, Is.EqualTo(20));
            }

            Assert.That(sim.ActorCountsHome, Is.True);
            Assert.That(sim.Player.Custody.CheckIn == null && sim.World.CheckOuts.Count == 0, Is.True);
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds) + sim.World.GroundItems.Values.Sum(stack => stack.Count), Is.EqualTo(20));
        }

        #endregion

        #region What reaches home while a world has the belongings in custody

        // Anything that reaches home while the world has the player's belongings in custody (e.g. the items of a mail claimed meanwhile)
        // stays at home.
        // It is merged with the belongings when the check-out brings them home (Belongings.MergeIn), and none of it goes to the world.

        /// <summary>
        /// The items of a mail claimed while the world has the belongings in custody stay at home, and nothing goes to the world.
        /// The check-out then brings the belongings in custody home to join them, exactly once.
        /// </summary>
        [Test]
        public void AMailClaimedDuringAVisit_StaysHome_AndJoinsTheBelongingsTheCheckOutBringsHome_Once()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.PlayerDelivers();

            sim.ClaimMail(3);
            sim.SavePlayer();
            Assert.That(sim.PlayerDelivery(), Is.Null, "nothing goes to the world");
            Assert.That((sim.SeedsAtHome, sim.SeedsInCustody), Is.EqualTo((3, 5)));

            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.WorldDelivers();

            Assert.That(sim.SeedsAtHome, Is.EqualTo(5 + 3));
            sim.AssertAtRest(seeds: 8);
        }

        /// <summary>
        /// After a mail's claim, the player takes the check-out, and then crashes before saving.
        /// The restarted player has the mail's items at home, because they were saved, and the stay hasn't ended.
        /// The player then takes the check-out delivered again, so everything comes home exactly once.
        /// </summary>
        [Test]
        public void AMailClaimedDuringAVisit_ThenACrashOfThePlayerAfterTakingTheCheckOut_BeforeSaving_ComesOutOnce()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.PlayerDelivers();
            sim.ClaimMail(3);
            sim.SavePlayer();
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.SaveWorld();
            sim.PlayerReceives(sim.WorldDelivery());
            Assert.That((sim.SeedsAtHome, sim.ActorCountsHome), Is.EqualTo((3, true)), "the custody ended at once, the belongings queued to land after the save");

            sim.CrashPlayer();
            Assert.That((sim.SeedsAtHome, sim.ActorCountsHome), Is.EqualTo((3, false)), "the mail's items at home, the custody not yet ended");
            sim.WorldDelivers();

            Assert.That(sim.SeedsAtHome, Is.EqualTo(8));
            sim.AssertAtRest(seeds: 8);
        }

        /// <summary>
        /// With a session, a mail's claim and the queued action that brings the belongings home can land in either order.
        /// Whichever lands first, the other joins it, and both are at home exactly once.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void WithASession_AMailClaimAndTheCheckOut_LandInEitherOrder_AndBothAreHomeOnce(bool claimFirst)
        {
            Sim sim = new Sim(seeds: 5) { Session = true };
            sim.CheckIn();
            sim.PlayerDelivers();
            sim.LandQueued();

            if (claimFirst)
                sim.ClaimMail(3);
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.WorldDelivers();
            Assert.That(sim.ActorCountsHome, Is.True, "the custody ends at once");
            if (!claimFirst)
                sim.ClaimMail(3);
            sim.LandQueued();

            Assert.That(sim.SeedsAtHome, Is.EqualTo(8));
            sim.AssertAtRest(seeds: 8);
        }

        /// <summary>
        /// A mail's items reach home while the check-in is on its way, and then the world turns the check-in away, because the player has
        /// no place there.
        /// The belongings come home and join the mail's items, exactly once.
        /// That holds even if the player crashes before the returned belongings were saved: the restarted player delivers the check-in
        /// again, and the world decides it afresh.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void AMailClaimedWhileTheCheckInIsOnItsWay_AndTheCheckInTurnedAway_IsHomeOnce(bool crashBeforeTheGiveBackIsSaved)
        {
            Sim sim = new Sim(seeds: 5) { HasPlace = false };
            sim.CheckIn();
            sim.SavePlayer();
            sim.ClaimMail(3);
            sim.SavePlayer();
            CheckIn        delivery = sim.PlayerDelivery();
            CheckInOutcome outcome  = sim.WorldReceives(delivery);
            sim.SaveWorld();
            sim.PlayerResolves(delivery, outcome);
            Assert.That(outcome, Is.EqualTo(CheckInOutcome.NoPlaceInWorld));
            Assert.That(sim.SeedsAtHome, Is.EqualTo(8));

            if (crashBeforeTheGiveBackIsSaved)
                sim.CrashPlayer();

            sim.AssertAtRest(seeds: 8);
            Assert.That(sim.ActorCountsHome, Is.True);
            Assert.That(sim.SeedsAtHome, Is.EqualTo(8));
        }

        #endregion

        #region The world's answer is lost, and then the player takes the check-out

        /// <summary>
        /// The world accepts the check-in and saves, but its answer is lost.
        /// Before the player delivers the check-in again, the world checks the belongings out, and the player takes the check-out.
        /// Taking the check-out settles the check-in, because the check-out proves that the world accepted it, so the player never delivers
        /// the check-in again.
        /// That matters because the world, which no longer has that stay in custody or its check-out pending, could no longer tell a copy
        /// of the check-in from a new one, and would give the belongings that it carries back home a second time.
        /// A copy that is already on its way has no place of its own any more, because its join's session has left the world, so the world
        /// refuses it.
        /// The player has settled the check-in already, so it ignores the refusal.
        /// </summary>
        [Test]
        public void TheCheckInsAnswerLost_ThenTheCheckOutTaken_SettlesTheCheckIn_SoItIsNeverDeliveredAgain()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.SavePlayer();
            CheckIn late = sim.PlayerDelivery();
            sim.WorldReceives(late);
            sim.SaveWorld();

            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.WorldDelivers();
            Assert.That(sim.Player.Custody.CheckIn, Is.Null, "the check-in is settled by its check-out");
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));

            sim.HasPlace = false;
            CheckInOutcome outcome = sim.WorldReceives(late);
            sim.PlayerResolves(late, outcome);

            Assert.That(outcome, Is.EqualTo(CheckInOutcome.NoPlaceInWorld));
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5), "not given back a second time");
            sim.AssertAtRest(seeds: 5);
        }

        /// <summary>
        /// The same, with a session.
        /// Taking the check-out ends the stay at once as far as the player's actor is concerned, but the queued action that brings the
        /// belongings home and settles the check-in lands a round trip later.
        /// In the meantime, the actor counts the check-in as settled and doesn't deliver it again, and the world drops its check-out when
        /// the answer arrives.
        /// The player's saved state holds the queued action, so a crash before it lands loses nothing either.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TheCheckInsAnswerLost_ThenTheCheckOutTaken_WithASession_TheCheckInIsNotDeliveredWhileItsSettlingLands(bool crashBeforeItLands)
        {
            Sim sim = new Sim(seeds: 5) { Session = true };
            sim.CheckIn();
            sim.SavePlayer();
            CheckIn late = sim.PlayerDelivery();
            sim.WorldReceives(late);
            sim.SaveWorld();

            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.WorldDelivers();
            Assert.That(sim.ActorCountsHome, Is.True, "the custody ends at once");
            Assert.That(sim.Player.Custody.CheckIn, Is.Not.Null, "the check-in's settling waits to land");
            Assert.That(sim.PlayerDelivery(), Is.Null, "but it isn't delivered again meanwhile");
            Assert.That(sim.World.CheckOuts, Is.Empty, "the world dropped its check-out with the answer");

            // A copy already on its way is refused, and its answer is ignored.
            sim.HasPlace = false;
            sim.PlayerResolves(late, sim.WorldReceives(late));

            if (crashBeforeItLands)
                sim.CrashPlayer();
            else
                sim.LandQueued();
            Assert.That(sim.Player.Custody.CheckIn, Is.Null);
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            sim.AssertAtRest(seeds: 5);
        }

        #endregion

        #region The player crashes before or after saving what it did with the answer, and delivers the check-in again

        /// <summary>
        /// The world accepts the check-in, saves and answers, but the player crashes before saving what it did with the answer, and
        /// delivers the check-in again.
        /// The world has that stay in custody, so it accepts the copy again without changing anything, even though deciding the check-in
        /// afresh would now refuse it.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CrashOfThePlayer_BeforeSavingTheResolution_TheResendIsAnsweredByTheTokenOfTheStayInCustody(bool resolvedBeforeTheCrash)
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.SavePlayer();
            CheckIn        delivery = sim.PlayerDelivery();
            CheckInOutcome outcome  = sim.WorldReceives(delivery);
            sim.SaveWorld();
            if (resolvedBeforeTheCrash)
                sim.PlayerResolves(delivery, outcome);

            sim.CrashPlayer();
            Assert.That(sim.Player.Custody.CheckIn, Is.Not.Null);
            sim.HasPlace = false; // Deciding afresh would refuse the copy now, but the token of the stay in custody answers it.
            sim.PlayerDelivers();

            Assert.That(sim.NumApplied, Is.EqualTo(1));
            Assert.That(sim.InCustody.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(sim.Player.Belongings.Inventory.Items, Is.Empty, "not given back");
            Assert.That(sim.ActorCountsHome, Is.False);
            sim.AssertAtRest(seeds: 5);
        }

        /// <summary>
        /// The same, but in the meantime the world has checked the belongings out, and its check-out is still on its way.
        /// The pending check-out answers the copy of the check-in: the world accepts the copy, so the belongings that the check-in carries
        /// aren't given back a second time, besides the check-out.
        /// </summary>
        [Test]
        public void CrashOfThePlayer_BeforeSavingTheResolution_WhileTheWorldChecksOut_TheResendIsAnsweredByTheCheckOutPending()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.SavePlayer();
            sim.WorldReceives(sim.PlayerDelivery());
            sim.SaveWorld();
            sim.CrashPlayer();

            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.SaveWorld();
            sim.HasPlace = false;
            CheckIn        delivery = sim.PlayerDelivery();
            CheckInOutcome outcome  = sim.WorldReceives(delivery);
            Assert.That(outcome, Is.EqualTo(CheckInOutcome.Accepted));
            sim.PlayerResolves(delivery, outcome);
            Assert.That(sim.Player.Belongings.Inventory.Items, Is.Empty, "not given back: the check-out brings it");

            sim.WorldDelivers();
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            sim.AssertAtRest(seeds: 5);
        }

        /// <summary>
        /// The world's answer to the check-in is lost, and the player takes the check-out, which settles the check-in.
        /// Then the player crashes before saving.
        /// The restarted player has the check-in pending again, and the stay hasn't ended.
        /// The player delivers the check-in again, which the world's pending check-out answers, and then takes the check-out again.
        /// So the belongings come home exactly once.
        /// </summary>
        [Test]
        public void CrashOfThePlayer_AfterTakingTheCheckOut_BeforeSaving_TheResendAndTheRedeliveryLandOnce()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.SavePlayer();
            sim.WorldReceives(sim.PlayerDelivery());
            sim.SaveWorld();
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.SaveWorld();
            sim.PlayerReceives(sim.WorldDelivery());
            Assert.That(sim.PlayerDelivery(), Is.Null, "the check-in counts as settled, its settling queued");

            sim.CrashPlayer();
            Assert.That(sim.Player.Custody.CheckIn, Is.Not.Null, "the check-in is pending again");
            sim.HasPlace = false;
            sim.PlayerDelivers();
            Assert.That(sim.Player.Belongings.Inventory.Items, Is.Empty, "accepted, not given back");

            sim.WorldDelivers();
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            sim.AssertAtRest(seeds: 5);
        }

        /// <summary>
        /// With or without a session, the player takes the check-out and saves, so the save holds the queued action that brings the
        /// belongings home.
        /// The player then crashes before that action lands, and before the answer reaches the world.
        /// As the player's model loads, the queued action brings the belongings home and settles the check-in.
        /// The player refuses the world's check-out delivered again, and the world drops it.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CrashOfThePlayer_AfterSavingTheTakenCheckOut_TheSavedActionLandsAsItLoads_AndTheRedeliveryIsRefused(bool session)
        {
            Sim sim = new Sim(seeds: 5) { Session = session };
            sim.CheckIn();
            sim.SavePlayer();
            sim.WorldReceives(sim.PlayerDelivery());
            sim.SaveWorld();
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.SaveWorld();
            sim.PlayerReceives(sim.WorldDelivery());
            sim.SavePlayer();

            sim.CrashPlayer();
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5), "home as the player loaded");
            Assert.That(sim.Player.Custody.CheckIn, Is.Null, "and the check-in settled");

            CheckOut         delivery = sim.WorldDelivery();
            CheckOutDecision decision = sim.PlayerReceives(delivery);
            sim.WorldResolves(delivery);
            Assert.That(decision, Is.EqualTo(CheckOutDecision.NotCurrent));
            sim.AssertAtRest(seeds: 5);
        }

        /// <summary>
        /// The world turns a check-in away, because the player has no place there, and the player crashes before saving the returned
        /// belongings.
        /// The restarted player delivers the check-in again, and the world decides it afresh, because it keeps no record of the refusal.
        /// If the player still has no place, the world refuses the check-in again, and the belongings come home once.
        /// If the player has a place by then, the world accepts the check-in.
        /// Either way, the belongings end up in one place, exactly once.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ACheckInTurnedAway_ThenACrashBeforeTheGiveBackWasSaved_IsDecidedAfresh_AndEndsUpInOnePlace(bool placeByThen)
        {
            Sim sim = new Sim(seeds: 5) { HasPlace = false };
            sim.CheckIn();
            sim.SavePlayer();
            CheckIn        delivery = sim.PlayerDelivery();
            CheckInOutcome outcome  = sim.WorldReceives(delivery);
            sim.SaveWorld();
            sim.PlayerResolves(delivery, outcome);
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));

            sim.CrashPlayer();
            sim.HasPlace = placeByThen;
            sim.PlayerDelivers();

            Assert.That(sim.ActorCountsHome, Is.EqualTo(!placeByThen));
            Assert.That(sim.InCustody != null, Is.EqualTo(placeByThen));
            sim.AssertAtRest(seeds: 5);
        }

        #endregion

        #region Checking in to the same world again, with a new custody token

        /// <summary>
        /// The player leaves the world and comes back, which is a new join with a new custody token that the world makes, and a new stay that
        /// the world has in custody.
        /// The new stay's belongings include what reached home during the first stay.
        /// A late copy of the old check-in is older than the stay that the world has in custody, so the world answers that it is stale,
        /// which changes nothing and gives nothing back.
        /// </summary>
        [Test]
        public void ACheckInToTheSameWorldAgain_IsANewCustody_AndALateCopyOfTheOldOneChangesNothing()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.SavePlayer();
            CheckIn oldCheckIn = sim.PlayerDelivery();
            sim.PlayerDelivers();
            sim.ClaimMail(1);
            sim.SavePlayer();
            CustodyToken oldToken = sim.Player.Custody.Token;
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.WorldDelivers();

            sim.CheckIn();
            sim.PlayerDelivers();
            CustodyToken newToken = sim.Player.Custody.Token;
            Assert.That(newToken.IsNewerThan(oldToken), Is.True);
            Assert.That(sim.InCustody.Token, Is.EqualTo(newToken));

            CheckInOutcome outcome = sim.WorldReceives(oldCheckIn);
            sim.PlayerResolves(oldCheckIn, outcome);

            Assert.That(outcome, Is.EqualTo(CheckInOutcome.Stale));
            Assert.That(sim.InCustody.Token, Is.EqualTo(newToken), "the stay in custody is the new one");
            Assert.That(sim.InCustody.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(6));
            sim.AssertAtRest(seeds: 6);
        }

        /// <summary>
        /// The player takes the check-out, and checks in to the same world again before the world has the player's answer.
        /// So the world still has the old stay's check-out pending when the new check-in arrives.
        /// The new token is newer, so the check-in is new, and the world accepts it.
        /// A copy of the old check-in that arrives after that is answered by the pending check-out, and changes nothing.
        /// </summary>
        [Test]
        public void ACheckInToTheSameWorldAgain_WhileTheOldCheckOutsAnswerIsOnItsWay_IsAccepted()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.SavePlayer();
            CheckIn oldCheckIn = sim.PlayerDelivery();
            sim.PlayerDelivers();
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.SaveWorld();
            CheckOut checkOut = sim.WorldDelivery();
            sim.PlayerReceives(checkOut);
            sim.SavePlayer();

            sim.CheckIn();
            sim.PlayerDelivers();
            Assert.That(sim.InCustody?.Token, Is.EqualTo(sim.Player.Custody.Token), "in custody, the old check-out still pending");
            Assert.That(sim.WorldReceives(oldCheckIn), Is.EqualTo(CheckInOutcome.Accepted), "the old one, answered by its check-out pending");

            sim.WorldResolves(checkOut);
            Assert.That(sim.InCustody.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            sim.AssertAtRest(seeds: 5);
        }

        /// <summary>
        /// The world turns a check-in away, because the place of its join has gone, and the belongings come home.
        /// The player then joins the same world again, and the world makes a new custody token for the new place.
        /// A late copy of the first check-in, which was still on its way, arrives after that: before the new check-in, or after the world
        /// has accepted it.
        /// <list type="bullet">
        /// <item>Before it, the new place counts only for the new join's check-in, so the world refuses the copy.</item>
        /// <item>After it, the world has a newer stay of the player's in custody, so it answers that the copy is stale.</item>
        /// </list>
        /// Either way the world accepts nothing for the copy, whatever order the messages arrive in.
        /// Accepting it would let the player's actions in the world move items out of a copy of belongings that are already at home, until
        /// the new check-in replaced it.
        /// The player settled that check-in long ago, so it ignores the answer, and the new check-in is accepted as usual.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ALateCopyOfACheckInTurnedAway_ArrivingAfterTheNextJoinToTheSameWorld_IsNeverAccepted(bool afterTheNewCheckIn)
        {
            Sim sim = new Sim(seeds: 5) { HasPlace = false };
            sim.CheckIn();
            sim.SavePlayer();
            CheckIn late = sim.PlayerDelivery();
            Assert.That(sim.PlayerDelivers(), Is.EqualTo(CheckInOutcome.NoPlaceInWorld));
            Assert.That((sim.SeedsAtHome, sim.ActorCountsHome), Is.EqualTo((5, true)), "turned away, and home again");

            sim.HasPlace = true;
            sim.CheckIn();
            CheckIn next = sim.PlayerDelivery();
            Assert.That(next.Token.IsNewerThan(late.Token), Is.True, "the world's new token for the new join");
            if (afterTheNewCheckIn)
                Assert.That(sim.PlayerDelivers(), Is.EqualTo(CheckInOutcome.Accepted));

            CheckInOutcome outcome = sim.WorldReceives(late);
            Assert.That(outcome, Is.EqualTo(afterTheNewCheckIn ? CheckInOutcome.Stale : CheckInOutcome.NoPlaceInWorld));
            Assert.That(sim.InCustody?.Token, Is.EqualTo(afterTheNewCheckIn ? next.Token : null), "nothing in custody for the late copy");
            sim.PlayerResolves(late, outcome);

            if (!afterTheNewCheckIn)
                Assert.That(sim.PlayerDelivers(), Is.EqualTo(CheckInOutcome.Accepted));
            Assert.That(sim.InCustody.Token, Is.EqualTo(next.Token));
            Assert.That(sim.SeedsInCustody, Is.EqualTo(5));
            Assert.That(sim.NumApplied, Is.EqualTo(1), "only the new check-in was accepted");
            sim.AssertAtRest(seeds: 5);
        }

        #endregion

        #region An operator's release of the belongings

        /// <summary>
        /// The custodian world is gone (its database row was removed), so an operator releases what the player's mirror shows.
        /// The player's actor counts the stay as ended at once, and the mirror's copy comes home after the answer, joining what reached
        /// home in the meantime.
        /// A crash of the player before the release lands loses nothing, because the save before the answer holds the queued action.
        /// If the world comes back after all (its row is restored), it checks the belongings out as it starts, and the player refuses them,
        /// so the belongings are at home exactly once.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void AnOperatorsRelease_OfAWorldThatIsGone_BringsTheMirrorHome_AndTheWorldComingBackCantGiveItBackToo(bool crashBeforeItLands)
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.PlayerDelivers();
            sim.ClaimMail(3);
            sim.SavePlayer();
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(3));

            sim.OperatorReleases();
            Assert.That((sim.ActorCountsHome, sim.SeedsAtHome), Is.EqualTo((true, 3)), "counted home at once, the mirror's copy queued");
            if (crashBeforeItLands)
                sim.CrashPlayer();
            else
                sim.LandQueued();
            Assert.That(sim.ActorCountsHome, Is.True);
            Assert.That(sim.Player.Custody.IsHome, Is.True);
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5 + 3));

            // The world comes back from its last save, which had the belongings in custody, and checks them out as it starts.
            // The player refuses the check-out, and the world drops it.
            sim.CrashWorld();
            sim.WorldStarts();
            CheckOut         checkOut = sim.WorldDelivery();
            CheckOutDecision decision = sim.PlayerReceives(checkOut);
            sim.WorldResolves(checkOut);
            Assert.That(decision, Is.EqualTo(CheckOutDecision.NotCurrent));
            sim.AssertAtRest(seeds: 8);
        }

        #endregion

        #region A world restored from an older save

        /// <summary>
        /// After the check-out has landed, the world is restored from a save taken while it had the player's belongings in custody (a
        /// database restore).
        /// The restored world checks the belongings out again as it starts, under the same token.
        /// The player's stay has ended, so the player refuses the check-out, and the world drops it.
        /// Nothing is duplicated, but what the player did in the world after that save is lost.
        /// </summary>
        [Test]
        public void AWorldRestoredFromASaveThatStillHadTheBelongingsInCustody_CantGiveThemBackTwice()
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.PlayerDelivers();
            byte[] whileInCustody = sim.WorldSnapshot;
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.WorldDelivers();
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));

            sim.RestoreWorldFrom(whileInCustody);
            sim.WorldStarts();
            CheckOut         delivery = sim.WorldDelivery();
            CheckOutDecision decision = sim.PlayerReceives(delivery);
            sim.WorldResolves(delivery);

            Assert.That(decision, Is.EqualTo(CheckOutDecision.NotCurrent));
            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5), "not doubled");
            Assert.That(sim.World.CheckOuts, Is.Empty, "the refused copy is dropped");
            sim.AssertAtRest(seeds: 5);
        }

        /// <summary>
        /// The world is restored from a save taken before it accepted the check-in.
        /// <list type="bullet">
        /// <item>If the player has settled the check-in, the restored world has nothing in custody to give back.
        /// The belongings are lost with the restore, and the player's custody still names the world, but nothing is duplicated.</item>
        /// <item>If the world's answer to the check-in was lost, the player delivers the check-in again, and the restored world decides it
        /// afresh.
        /// The world either accepts the belongings once, or refuses them, and they come home once.</item>
        /// </list>
        /// </summary>
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void AWorldRestoredFromBeforeTheCheckIn_LosesItOrDecidesItAfresh_ButNeverDoublesIt(bool answerLost, bool hasPlace)
        {
            Sim    sim    = new Sim(seeds: 5);
            byte[] before = sim.WorldSnapshot;
            sim.CheckIn();
            if (answerLost)
            {
                sim.SavePlayer();
                sim.WorldReceives(sim.PlayerDelivery());
                sim.SaveWorld();
            }
            else
                sim.PlayerDelivers();

            sim.RestoreWorldFrom(before);
            sim.HasPlace = hasPlace;
            sim.Settle();

            Assert.That(sim.SeedsEverywhere, Is.EqualTo(answerLost ? 5 : 0), answerLost ? "decided afresh, in one place" : "lost with the restore, not doubled");
            Assert.That(sim.Player.Custody.CheckIn == null && sim.World.CheckOuts.Count == 0, Is.True);
            if (answerLost)
                sim.AssertAtRest(seeds: 5);
            else
                Assert.That(sim.InCustody, Is.Null, "no world has it in custody");
        }

        #endregion

        #region Restoring the player from an older save

        /// <summary>
        /// While a world has the belongings in custody, the player is restored from a save taken before the check-in (a database restore).
        /// The world's check-out carries a token that the restored player doesn't know, so the player refuses it.
        /// The belongings in custody are lost, but not duplicated.
        /// A rollback of either side can lose what was in flight, and here it does.
        /// So don't roll a player back while a world has the player's belongings in custody.
        /// </summary>
        [Test]
        public void APlayerRestoredFromBeforeTheCheckIn_RefusesTheCheckOut_AndNothingIsDoubled()
        {
            Sim    sim    = new Sim(seeds: 5);
            byte[] before = TestModels.Save(sim.Player);
            sim.CheckIn();
            sim.PlayerDelivers();

            sim.RestorePlayerFrom(before);
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.WorldDelivers();

            Assert.That(sim.Player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5), "the player's own, from before");
            sim.AssertAtRest(seeds: 5);
        }

        /// <summary>
        /// While the world has the belongings in custody, the player is restored from a save taken before the check-in, and checks in to
        /// the same world again.
        /// The world makes the token for the new join, so the new check-in gets a different token, and a newer one, whatever state the
        /// player was restored to.
        /// So the world replaces the older stay that it has in custody with the new one, and accepts the restored player's own belongings,
        /// once.
        /// With the same token, the world would mistake the new check-in for a copy of the old one, accept it again without changing
        /// anything, and never take the belongings that it carries into custody.
        /// </summary>
        [Test]
        public void APlayerRestoredFromBeforeTheCheckIn_ChecksInAgainUnderANewerToken_AndTheWorldAcceptsThatOne()
        {
            Sim    sim    = new Sim(seeds: 5);
            byte[] before = TestModels.Save(sim.Player);
            sim.CheckIn();
            sim.PlayerDelivers();
            CustodyToken oldToken = sim.InCustody.Token;
            Assert.That(TestModels.ExecuteFrom(sim.World, Alice, new WorldDropItems(Seeds, 2)), Is.EqualTo(MetaActionResult.Success));

            sim.RestorePlayerFrom(before);
            sim.CheckIn();
            CustodyToken newToken = sim.Player.Custody.Token;
            Assert.That(newToken, Is.Not.EqualTo(oldToken));
            Assert.That(newToken.IsNewerThan(oldToken), Is.True);
            sim.PlayerDelivers();

            Assert.That(sim.InCustody.Token, Is.EqualTo(newToken));
            Assert.That(sim.InCustody.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5), "the restored player's own belongings, not the old custody's");
            sim.AssertAtRest(seeds: 5 + 2, why: "the player's own five, and the two the old custody dropped, still on the ground");
        }

        /// <summary>
        /// The world has accepted the check-in and checked the belongings out, and the player has taken the check-out.
        /// Then the player is restored from a save taken while the check-in was still pending.
        /// The restored player delivers the check-in again, and the world, which has nothing of that stay in custody any more, decides it
        /// afresh.
        /// If the player has no place there, the world refuses it, and the belongings that the check-in carries come home.
        /// If the player has a place, the world accepts them.
        /// Either way, the belongings are in one place, exactly once: the restore lost the taken check-out, along with everything else that
        /// happened after the save.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void APlayerRestoredToWhileTheCheckInWasPending_DeliversItAgain_AndItEndsUpInOnePlace(bool hasPlace)
        {
            Sim sim = new Sim(seeds: 5);
            sim.CheckIn();
            sim.SavePlayer();
            byte[] whilePending = TestModels.Save(sim.Player);
            sim.PlayerDelivers();
            TestModels.Execute(sim.World, new WorldCheckOut(Alice));
            sim.WorldDelivers();

            sim.RestorePlayerFrom(whilePending);
            Assert.That(sim.Player.Custody.CheckIn, Is.Not.Null);
            sim.HasPlace = hasPlace;
            sim.PlayerDelivers();

            Assert.That(sim.ActorCountsHome, Is.EqualTo(!hasPlace));
            sim.AssertAtRest(seeds: 5);
        }

        #endregion
    }
}
