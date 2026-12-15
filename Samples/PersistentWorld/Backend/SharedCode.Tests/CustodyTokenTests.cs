using Metaplay.Core;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of "custody tokens" (<see cref="CustodyToken"/>).
    /// Each join opens a new "stay" of the player's belongings in a world, and the world makes a new custody token for the place that it
    /// gives the player, which identifies that stay too (<see cref="WorldCustody.NewToken"/>).
    /// The tests cover:
    /// <list type="bullet">
    /// <item>how a world numbers and orders its tokens, across the epochs that it starts each time its actor takes up its model;</item>
    /// <item>which answers to a check-in give the belongings back (<see cref="CheckInOutcome"/>);</item>
    /// <item>the world's and the player's custody surviving a save, and a check-in and a "check-out" (which sends the belongings back home)
    /// surviving serialization.</item>
    /// </list>
    /// The rules that decide a check-in by its token are tested in <c>CustodyTests</c>, and those that decide a check-out in the server's
    /// tests (<c>PlayerCustodyRulesTests</c>, <c>CustodyCrashTests</c>).
    /// </summary>
    [TestFixture]
    public class CustodyTokenTests
    {
        static readonly EntityId   Alice      = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId   Bob        = EntityId.Create(EntityKindCore.Player, 2);
        static readonly EntityId   World      = EntityId.Create(EntityKindGame.World, 7);
        static readonly EntityId   OtherWorld = EntityId.Create(EntityKindGame.World, 8);
        /// <summary>Any item type will do, even one that isn't in the config, because nothing in these tests reads the config.</summary>
        static readonly ItemTypeId Item       = ItemTypeId.FromString("test-item");
        static readonly MetaTime   T0         = MetaTime.FromMillisecondsSinceEpoch(1_700_000_000_000);

        /// <summary>Returns a world's custody as its actor takes up a new world at <paramref name="at"/>, in its first epoch.</summary>
        static WorldCustody NewCustody(MetaTime at)
        {
            WorldCustody custody = new WorldCustody();
            custody.StartNewEpoch(at);
            return custody;
        }

        /// <summary>Returns a copy of the world's custody as the world saves it, and its actor loads it again.</summary>
        static WorldCustody SavedAndLoaded(WorldCustody custody) => MetaSerialization.CloneTagged(custody, MetaSerializationFlags.Persisted, logicVersion: null, resolver: null);

        [Test]
        public void ACheckInsAnswer_GivesTheBelongingsBack_OnEveryRefusalButStale()
        {
            foreach (CheckInOutcome outcome in Enum.GetValues<CheckInOutcome>())
                Assert.That(outcome.GivesBack(), Is.EqualTo(outcome != CheckInOutcome.Accepted && outcome != CheckInOutcome.Stale), outcome.ToString());
        }

        [Test]
        public void EachJoin_GetsANewTokenFromTheWorld_ThatOnlyGrows()
        {
            WorldCustody custody = NewCustody(T0);
            CustodyToken first   = custody.NewToken(Alice, World);
            CustodyToken second  = custody.NewToken(Alice, World);
            CustodyToken bobs    = custody.NewToken(Bob, World);

            Assert.That(first, Is.EqualTo(new CustodyToken(Alice, World, T0.MillisecondsSinceEpoch, 1)), "the world's epoch, and its first number");
            Assert.That(second.Seq, Is.EqualTo(2), "a number is never handed out again in the epoch");
            Assert.That(bobs.Seq, Is.EqualTo(3), "one sequence for all of the world's players");
            Assert.That(custody.NextSeq, Is.EqualTo(4));
        }

        [Test]
        public void Epochs_OnlyGrow_EvenWithTheClockBehind_AndEachStartsTheNumbersAgain()
        {
            WorldCustody custody = NewCustody(T0);
            long first = custody.Epoch;
            custody.NewToken(Alice, World);

            custody.StartNewEpoch(T0 - MetaDuration.FromHours(1));
            Assert.That(custody.Epoch, Is.EqualTo(first + 1));
            Assert.That(custody.NextSeq, Is.EqualTo(1));
            custody.StartNewEpoch(T0 + MetaDuration.FromHours(1));
            Assert.That(custody.Epoch, Is.EqualTo((T0 + MetaDuration.FromHours(1)).MillisecondsSinceEpoch));
        }

        /// <summary>
        /// The world doesn't save for each token that it makes, so a crash can lose the tokens made since the last save, and the epoch
        /// that they were made in.
        /// The next start's epoch is still larger than that lost one, because it comes from a clock that has moved on.
        /// So the tokens that the world makes after the crash are new, and newer than every token made before it, even those that its
        /// saved state doesn't know of.
        /// </summary>
        [Test]
        public void AWorldStartingAgainAfterACrash_MakesNewerTokens_ThanAnyItMadeBefore_SavedOrNot()
        {
            WorldCustody firstRun = NewCustody(T0);
            WorldCustody saved    = SavedAndLoaded(firstRun);

            // The world's actor starts again from that save, makes tokens, and crashes before it saves again.
            WorldCustody lostRun = SavedAndLoaded(saved);
            lostRun.StartNewEpoch(T0 + MetaDuration.FromMinutes(1));
            CustodyToken lost1   = lostRun.NewToken(Alice, World);
            CustodyToken lost2   = lostRun.NewToken(Alice, World);

            // It starts again from the same save.
            WorldCustody nextRun = SavedAndLoaded(saved);
            nextRun.StartNewEpoch(T0 + MetaDuration.FromMinutes(2));
            CustodyToken next    = nextRun.NewToken(Alice, World);

            Assert.That(nextRun.Epoch, Is.GreaterThan(lostRun.Epoch), "a new epoch, larger than the one the crash lost");
            Assert.That(next, Is.Not.EqualTo(lost1).And.Not.EqualTo(lost2), "the same number, but a token of its own");
            Assert.That(next.IsNewerThan(lost2), Is.True);
        }

        [Test]
        public void Tokens_AreInTheOrderTheWorldMadeThem_AcrossEpochs_AndOnlyAmongOnePlayersInOneWorld()
        {
            WorldCustody custody = NewCustody(T0);
            CustodyToken first   = custody.NewToken(Alice, World);
            CustodyToken second  = custody.NewToken(Alice, World);
            custody.StartNewEpoch(T0 + MetaDuration.FromMinutes(1)); // The world's actor restarted, and the numbers start again.
            CustodyToken third   = custody.NewToken(Alice, World);

            Assert.That(second.IsNewerThan(first), Is.True);
            Assert.That(first.IsNewerThan(second), Is.False);
            Assert.That(third.Seq, Is.EqualTo(1));
            Assert.That(third.IsNewerThan(second), Is.True, "a later epoch is newer, whatever its numbers");
            Assert.That(first.IsNewerThan(first), Is.False);
            Assert.That(first.IsNewerThan(null), Is.False);

            CustodyToken bobs = custody.NewToken(Bob, World);
            Assert.That((bobs.IsNewerThan(first), first.IsNewerThan(bobs)), Is.EqualTo((false, false)), "another player's isn't comparable");

            CustodyToken elsewhere = NewCustody(T0 + MetaDuration.FromDays(1)).NewToken(Alice, OtherWorld);
            Assert.That((elsewhere.IsNewerThan(first), first.IsNewerThan(elsewhere)), Is.EqualTo((false, false)), "another world's isn't comparable");
        }

        [Test]
        public void ATokenIsEqualOnly_ToTheSamePlayersInTheSameWorld_InTheSameEpochWithTheSameNumber()
        {
            CustodyToken token = new CustodyToken(Alice, World, epoch: 5, seq: 1);

            Assert.That(token, Is.EqualTo(new CustodyToken(Alice, World, 5, 1)));
            Assert.That(token == new CustodyToken(Alice, World, 5, 1), Is.True);
            Assert.That(token.GetHashCode(), Is.EqualTo(new CustodyToken(Alice, World, 5, 1).GetHashCode()));
            Assert.That(token, Is.Not.EqualTo(new CustodyToken(Bob, World, 5, 1)), "another player");
            Assert.That(token, Is.Not.EqualTo(new CustodyToken(Alice, OtherWorld, 5, 1)), "another world");
            Assert.That(token, Is.Not.EqualTo(new CustodyToken(Alice, World, 6, 1)), "another epoch");
            Assert.That(token, Is.Not.EqualTo(new CustodyToken(Alice, World, 5, 2)), "another number");
            Assert.That(token == null, Is.False);
        }

        [Test]
        public void TheWorldsCustody_WithItsEpochAndNumber_SurvivesBeingSavedAndRestored()
        {
            WorldCustody custody = NewCustody(T0);
            custody.NewToken(Alice, World);
            custody.NewToken(Bob, World);

            WorldCustody restored = SavedAndLoaded(custody);

            Assert.That((restored.Epoch, restored.NextSeq), Is.EqualTo((T0.MillisecondsSinceEpoch, 3L)));
        }

        [Test]
        public void ThePlayersCustody_WithItsCheckIn_SurvivesBeingSavedAndRestored()
        {
            WorldCustody  world   = NewCustody(T0);
            PlayerCustody custody = new PlayerCustody();
            Belongings    items   = new Belongings();
            items.Inventory.Add(Item, 5);
            Belongings    mirror  = MetaSerialization.CloneTagged(items, MetaSerializationFlags.IncludeAll, logicVersion: null, resolver: null);
            CheckIn checkIn = custody.Start(world.NewToken(Alice, World), "Fernhollow", items, mirror, T0);

            PlayerCustody restored = MetaSerialization.CloneTagged(custody, MetaSerializationFlags.Persisted, logicVersion: null, resolver: null);

            Assert.That((restored.WorldId, restored.Token, restored.WorldName), Is.EqualTo((World, checkIn.Token, "Fernhollow")));
            Assert.That(restored.CheckIn.Token, Is.EqualTo(checkIn.Token));
            Assert.That(restored.CheckIn.WorldId, Is.EqualTo(World));
            Assert.That(restored.CheckIn.Belongings.CountOf(Item), Is.EqualTo(5));
            Assert.That(restored.BelongingsMirror.CountOf(Item), Is.EqualTo(5), "the mirror");
        }

        [Test]
        public void ACheckInAndACheckOut_SurviveTheWire()
        {
            Belongings items = new Belongings();
            items.Inventory.Add(Item, 2);
            CustodyToken token    = new CustodyToken(Alice, World, 5, 1);
            CheckIn      checkIn  = MetaSerialization.CloneTagged(new CheckIn(token, items), MetaSerializationFlags.IncludeAll, logicVersion: null, resolver: null);
            CheckOut     checkOut = MetaSerialization.CloneTagged(new CheckOut(token, items), MetaSerializationFlags.IncludeAll, logicVersion: null, resolver: null);

            Assert.That((checkIn.WorldId, checkIn.Token, checkIn.PlayerId, checkIn.Belongings.CountOf(Item)), Is.EqualTo((World, token, Alice, 2L)));
            Assert.That((checkOut.WorldId, checkOut.Token, checkOut.PlayerId, checkOut.Belongings.CountOf(Item)), Is.EqualTo((World, token, Alice, 2L)));
        }
    }
}
