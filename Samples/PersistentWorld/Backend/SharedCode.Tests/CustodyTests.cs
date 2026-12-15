using Metaplay.Core;
using Metaplay.Core.InGameMail;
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
    /// Tests of "custody" (<see cref="CustodyRules"/>): while a player is in a world, the world has the player's belongings in custody.
    /// The belongings leave the player's model, their "home", in a "check-in" to the world, and come back in a "check-out".
    /// A "custody token" identifies each "stay" of the belongings in a world.
    /// The tests cover:
    /// <list type="bullet">
    /// <item>what a check-in takes from home, and what the world then has in custody;</item>
    /// <item>what a check-out brings back;</item>
    /// <item>what reaches home during a visit, such as the items of a mail claimed meanwhile;</item>
    /// <item>when the belongings count as home again;</item>
    /// <item>the owner's private copy of the belongings in custody, against the server's copy and other clients' copies, and the debug
    /// check of that copy;</item>
    /// <item>the "mirror", i.e. the player's copy of what the world has in custody, and the player properties that read it;</item>
    /// <item>going into a world, and asking for the world list, only when all of its belongings are at home;</item>
    /// <item>the world that the player's next session takes them back into;</item>
    /// <item>an operator's release, for a world that is gone.</item>
    /// </list>
    /// The server's tests cover the rest:
    /// <list type="bullet">
    /// <item>the player's actor's side, which counts the custody actions it has queued as done: which check-outs the player takes, and
    /// when the actor counts a stay as ended (<c>PlayerCustodyRulesTests</c>);</item>
    /// <item>the crash cases (<c>CustodyCrashTests</c>).</item>
    /// </list>
    /// </summary>
    [TestFixture]
    public class CustodyTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 2);

        static ItemTypeId Seeds   => TestModels.Seed;
        static ItemTypeId Produce => TestModels.Produce;
        static ItemTypeId Coin    => TestModels.Coin;

        /// <summary>An item type that no config has, standing for e.g. a type that a config being rolled out adds.</summary>
        static readonly ItemTypeId Unknown = ItemTypeId.FromString("not-in-any-config");

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        static OwnedAllotment SomeAllotment(EntityId playerId) => new OwnedAllotment(EntityId.Create(EntityKindGame.World, 99), TestModels.Allotment(0));
        static OwnedAllotment AllotmentIn(EntityId worldId, AllotmentId allotment) => new OwnedAllotment(worldId, allotment);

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

        /// <summary>
        /// Runs the action that takes <paramref name="checkOut"/> on the player's model, which brings the belongings home.
        /// The player's actor queues this action once it has decided to take the check-out (on the server,
        /// <c>PlayerCustodyRules.DecideCheckOut</c>).
        /// </summary>
        static void TakeCheckOut(PlayerModel player, CheckOut checkOut)
            => Assert.That(TestModels.Execute(player, new PlayerAcceptCheckOut(checkOut)), Is.EqualTo(MetaActionResult.Success));

        #region Checking in

        [Test]
        public void ACheckIn_TakesEverythingInWorldFeaturesTouch_OutOfHome_IntoOneCheckIn()
        {
            PlayerModel player   = PlayerWithEverything();
            MetaTime    claimed  = player.Belongings.HandoutClaimedAt;
            MetaTime    dug      = player.Belongings.LastDigAt;
            ItemTypeId  hat      = TestModels.GarmentFor(TestModels.HeadSlot);

            CheckIn checkIn = CheckIn(player, TestModels.CreateWorld());

            Assert.That(checkIn.WorldId, Is.EqualTo(TestModels.WorldId));
            Belongings belongings = checkIn.Belongings;
            Assert.That(belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(12));
            Assert.That(belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(hat));
            Assert.That(belongings.Allotments.Single(), Is.EqualTo(SomeAllotment(Alice)));
            Assert.That(belongings.HandoutClaimedAt, Is.EqualTo(claimed));
            Assert.That(belongings.LastDigAt, Is.EqualTo(dug));

            Assert.That(player.Belongings.Inventory.Items, Is.Empty);
            Assert.That(player.Belongings.Outfit.Worn, Is.Empty);
            Assert.That(player.Belongings.Allotments, Is.Empty);
            Assert.That(player.Belongings.HandoutClaimedAt, Is.EqualTo(MetaTime.Epoch));
            Assert.That(player.Custody.IsCurrent(checkIn.Token), Is.True);
            Assert.That(player.Custody.WorldId, Is.EqualTo(TestModels.WorldId));
            Assert.That(checkIn.Token.PlayerId, Is.EqualTo(Alice));
            Assert.That(TestModels.SameBelongings(player.Custody.BelongingsMirror, belongings), Is.True, "the mirror shows what went");
            Assert.That(player.Custody.BelongingsMirror, Is.Not.SameAs(belongings), "a copy");
        }

        [Test]
        public void ACheckIn_RecordsTheSameOnTheClientsCopy_AsOnTheServers()
        {
            PlayerModel server = PlayerWithEverything();
            PlayerModel client = TestModels.ClientCopyOf(server);

            PlayerCheckIn checkIn = TestModels.CheckInTo(TestModels.CreateWorld(), Alice);
            TestModels.Execute(server, checkIn);
            TestModels.Execute(client, checkIn);

            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(server)), "the check-in and the mirror come from the action and checksummed state alone");
        }

        [Test]
        public void TheWorld_AcceptsACheckIn_FromAPlayerWithAPlace()
        {
            PlayerModel player  = PlayerWithEverything();
            WorldModel  world   = TestModels.CreateWorld();
            CheckIn     checkIn = CheckIn(player, world);

            Assert.That(Receive(world, checkIn), Is.EqualTo(CheckInOutcome.Accepted));

            BelongingsInCustody inCustody = world.Custody.ByPlayer.GetValueOrDefault(Alice);
            Assert.That(TestModels.SameBelongings(inCustody.Belongings, checkIn.Belongings), Is.True);
            Assert.That(inCustody.Belongings, Is.Not.SameAs(checkIn.Belongings), "a copy");
            Assert.That(inCustody.Token, Is.EqualTo(checkIn.Token));
        }

        [Test]
        public void TheWorld_RefusesACheckIn_FromAPlayerWithoutAPlace_AndEverythingComesHome()
        {
            PlayerModel player  = PlayerWithEverything();
            WorldModel  world   = TestModels.CreateWorld();
            CheckIn     checkIn = CheckIn(player, world);

            CheckInOutcome outcome = Receive(world, checkIn, hasPlace: false);
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, outcome));

            Assert.That(outcome, Is.EqualTo(CheckInOutcome.NoPlaceInWorld));
            Assert.That(world.Custody.ByPlayer.GetValueOrDefault(Alice), Is.Null);
            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(12));
            Assert.That(player.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(TestModels.GarmentFor(TestModels.HeadSlot)));
            Assert.That(player.Belongings.Allotments.Single(), Is.EqualTo(SomeAllotment(Alice)));
            Assert.That(player.Belongings.HandoutClaimedAt, Is.EqualTo(TestModels.T0 - MetaDuration.FromHours(3)));
            Assert.That(player.Belongings.LastDigAt, Is.EqualTo(TestModels.T0 - MetaDuration.FromMinutes(2)));
        }

        /// <summary>
        /// A world refuses a check-in whose belongings hold an item type that its config doesn't have, and everything comes home.
        /// The refusal records nothing in the world, so a copy of the check-in delivered again is decided again, alike.
        /// The player's next session doesn't take the player back into that world.
        /// </summary>
        [Test]
        public void TheWorld_RefusesACheckIn_WithAnItemTypeItsConfigDoesntHave_AndEverythingComesHome()
        {
            PlayerModel player = PlayerWithEverything();
            player.Belongings.Inventory.Add(Unknown, 3);
            WorldModel world   = TestModels.CreateWorld();
            CheckIn    checkIn = CheckIn(player, world);
            Assert.That(player.WorldToRejoin?.WorldId, Is.EqualTo(TestModels.WorldId));

            CheckInOutcome outcome = Receive(world, checkIn);

            Assert.That(outcome, Is.EqualTo(CheckInOutcome.UnknownItems));
            Assert.That(world.Custody.ByPlayer.GetValueOrDefault(Alice), Is.Null);
            Assert.That(world.CheckOuts, Is.Empty);
            Assert.That(Receive(world, checkIn), Is.EqualTo(CheckInOutcome.UnknownItems), "a copy delivered again");

            Assert.That(TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, outcome)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That((player.Belongings.Inventory.Items.GetValueOrDefault(Unknown), player.Belongings.Inventory.Items.GetValueOrDefault(Seeds)), Is.EqualTo((3, 5)));
            Assert.That(player.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(TestModels.GarmentFor(TestModels.HeadSlot)));
            Assert.That(player.Belongings.Allotments.Single(), Is.EqualTo(SomeAllotment(Alice)));
            Assert.That(player.WorldToRejoin, Is.Null);
        }

        /// <summary>A world refuses a check-in in which the player wears a garment that the world's config can't represent.</summary>
        [Test]
        public void TheWorld_RefusesACheckIn_WearingAGarmentItsConfigCanNotRepresent()
        {
            PlayerModel player = PlayerWithEverything();
            player.Belongings.Outfit.Worn[TestModels.FeetSlot] = Unknown;
            WorldModel world = TestModels.CreateWorld();

            Assert.That(Receive(world, CheckIn(player, world)), Is.EqualTo(CheckInOutcome.UnknownItems));
            Assert.That(world.Custody.ByPlayer.GetValueOrDefault(Alice), Is.Null);
        }

        /// <summary>
        /// The world decides a check-in in this order (<see cref="CustodyRules.DecideCheckIn"/>):
        /// <list type="number">
        /// <item>a copy of a check-in that it accepted is accepted again;</item>
        /// <item>a late copy of an old check-in is stale;</item>
        /// <item>a new check-in whose belongings the world's config can't represent is refused, whether the player has a place or not;</item>
        /// <item>any other new check-in is accepted if the player has a place, and refused if not.</item>
        /// </list>
        /// The first two give the same answer whatever the belongings hold, because the world decided that check-in before.
        /// </summary>
        [Test]
        public void TheWorld_DecidesACheckIn_ByItsToken_ThenByWhatItsConfigCanRepresent_ThenByThePlace()
        {
            WorldModel world = TestModels.CreateWorld();

            // The world accepted the first check-in, as if under a config that had the type.
            PlayerModel player = PlayerWithEverything();
            player.Belongings.Inventory.Add(Unknown, 1);
            CheckIn accepted = CheckIn(player, world);
            CustodyRules.AcceptCheckIn(world, accepted);
            Assert.That(CustodyRules.DecideCheckIn(world, accepted, hasPlace: false), Is.EqualTo((CheckInOutcome.Accepted, false, (ItemTypeId)null)), "a copy of an accepted check-in");

            // A check-in older than the stay in custody is a late copy, whatever it holds.
            CheckIn old = new CheckIn(new CustodyToken(Alice, TestModels.WorldId, accepted.Token.Epoch, accepted.Token.Seq - 1), accepted.Belongings);
            Assert.That(CustodyRules.DecideCheckIn(world, old, hasPlace: true), Is.EqualTo((CheckInOutcome.Stale, false, (ItemTypeId)null)), "a stale one");

            // A new check-in.
            CheckIn newer = new CheckIn(world.Custody.NewToken(Alice, TestModels.WorldId), accepted.Belongings);
            Assert.That(CustodyRules.DecideCheckIn(world, newer, hasPlace: true), Is.EqualTo((CheckInOutcome.UnknownItems, false, Unknown)), "unknown items, with a place");
            Assert.That(CustodyRules.DecideCheckIn(world, newer, hasPlace: false), Is.EqualTo((CheckInOutcome.UnknownItems, false, Unknown)), "unknown items, without a place");

            Belongings known = MetaSerialization.CloneTagged(accepted.Belongings, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig);
            known.Inventory.Remove(Unknown, 1);
            CheckIn knownOnly = new CheckIn(newer.Token, known);
            Assert.That(CustodyRules.DecideCheckIn(world, knownOnly, hasPlace: true), Is.EqualTo((CheckInOutcome.Accepted, true, (ItemTypeId)null)), "known items, with a place");
            Assert.That(CustodyRules.DecideCheckIn(world, knownOnly, hasPlace: false), Is.EqualTo((CheckInOutcome.NoPlaceInWorld, false, (ItemTypeId)null)), "known items, without a place");
        }

        /// <summary>
        /// A config can represent belongings whose items are all of types that it has, and whose garments are all clothing worn in their
        /// own slots (<see cref="Belongings.TryFindUnknownItemType"/>).
        /// The rule names the first item type that the config can't represent.
        /// </summary>
        [Test]
        public void TheConfig_CanRepresentBelongings_OnlyWithKnownItems_AndClothingWornInItsOwnSlot()
        {
            SharedGameConfig config = TestModels.Config;
            ItemTypeId       hat    = TestModels.GarmentFor(TestModels.HeadSlot);
            ItemTypeId       boots  = TestModels.GarmentFor(TestModels.FeetSlot);

            Belongings everythingKnown = PlayerWithEverything().Belongings;
            everythingKnown.Outfit.Worn[TestModels.FeetSlot] = boots;
            Assert.That(everythingKnown.TryFindUnknownItemType(config), Is.Null, "all known");
            Assert.That(new Belongings().TryFindUnknownItemType(config), Is.Null, "nothing at all");

            Belongings unknownHeld = MetaSerialization.CloneTagged(everythingKnown, MetaSerializationFlags.IncludeAll, TestModels.LatestLogicVersion, config);
            unknownHeld.Inventory.Add(Unknown, 1);
            Assert.That(unknownHeld.TryFindUnknownItemType(config), Is.EqualTo(Unknown), "an item type that the config doesn't have");

            Belongings unknownWorn = MetaSerialization.CloneTagged(everythingKnown, MetaSerializationFlags.IncludeAll, TestModels.LatestLogicVersion, config);
            unknownWorn.Outfit.Worn[TestModels.TopSlot] = Unknown;
            Assert.That(unknownWorn.TryFindUnknownItemType(config), Is.EqualTo(Unknown), "a garment that the config doesn't have");

            Belongings notClothing = MetaSerialization.CloneTagged(everythingKnown, MetaSerializationFlags.IncludeAll, TestModels.LatestLogicVersion, config);
            notClothing.Outfit.Worn[TestModels.TopSlot] = Seeds;
            Assert.That(notClothing.TryFindUnknownItemType(config), Is.EqualTo(Seeds), "something worn that isn't clothing");

            Belongings wrongSlot = MetaSerialization.CloneTagged(everythingKnown, MetaSerializationFlags.IncludeAll, TestModels.LatestLogicVersion, config);
            wrongSlot.Outfit.Worn[TestModels.HeadSlot] = boots;
            Assert.That(wrongSlot.TryFindUnknownItemType(config), Is.EqualTo(boots), "a garment worn in another slot than its own");

            Belongings notASlot = new Belongings();
            notASlot.Outfit.Worn[ClothingSlotId.FromString("no-such-slot")] = hat;
            Assert.That(notASlot.TryFindUnknownItemType(config), Is.EqualTo(hat), "a garment worn in a slot that the config doesn't have");
        }

        [Test]
        public void ACheckIn_ReplacesBelongingsTheWorldStillHadInCustodyForThePlayer_FromACustodyThePlayerMovedOnFrom()
        {
            WorldModel world = TestModels.CreateWorld();
            TestModels.PutInCustody(world, Alice, (Produce, 9)); // An old copy, as in a world restored from an older save.
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            player.Belongings.Inventory.Add(Seeds, 1);
            CheckIn checkIn = CheckIn(player, world);

            Assert.That(Receive(world, checkIn), Is.EqualTo(CheckInOutcome.Accepted));

            BelongingsInCustody inCustody = world.Custody.ByPlayer.GetValueOrDefault(Alice);
            Assert.That(inCustody.Token, Is.EqualTo(checkIn.Token));
            Assert.That(inCustody.Belongings.Inventory.Items.Keys, Is.EqualTo(new[] { Seeds }), "nothing of the old copy is merged in");
        }

        #endregion

        #region Checking out

        [Test]
        public void ACheckOut_TakesTheBelongingsOutOfTheWorld_WithTheirToken()
        {
            WorldModel world   = TestModels.CreateWorld();
            CheckIn    checkIn = CheckIn(PlayerWithEverything(), world);
            Receive(world, checkIn);

            CheckOut checkOut = CheckOut(world, Alice);

            Assert.That(checkOut.Token, Is.EqualTo(checkIn.Token), "the custody it ends");
            Assert.That(TestModels.SameBelongings(checkOut.Belongings, checkIn.Belongings), Is.True);
            Assert.That(world.Custody.ByPlayer.GetValueOrDefault(Alice), Is.Null);
            Assert.That(TestModels.Execute(world, new WorldCheckOut(Alice)), Is.EqualTo(ActionResults.BelongingsNotInCustody), "nothing is checked out twice");
        }

        #endregion

        #region What reaches home while a world has the belongings in custody

        /// <summary>
        /// A mail that a player claims while a world has its belongings in custody adds the mail's items to the belongings at home, on the
        /// server's copy and the client's copy alike, and they stay there.
        /// Only a modified client claims mail away from home, but the server accepts the claim (<see cref="MailTests"/>).
        /// Nothing goes to the world, and neither the world's belongings in custody nor the mirror change.
        /// The player's properties count the mail's items once, on top of what the mirror shows.
        /// When the check-out brings the belongings in custody home, they are merged with the mail's items:
        /// <list type="bullet">
        /// <item>the item counts are added together;</item>
        /// <item>the outfit in custody is worn again, and the hat from the mail stays in the inventory;</item>
        /// <item>the allotments and the cooldown times are as the world had them.</item>
        /// </list>
        /// </summary>
        [Test]
        public void AMailClaimedDuringAVisit_StaysHome_AndIsMergedWithTheBelongingsInCustody_OnTheCheckOut()
        {
            PlayerModel player  = PlayerWithEverything();
            WorldModel  world   = TestModels.CreateWorld();
            CheckIn     checkIn = CheckIn(player, world);
            Receive(world, checkIn);
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, CheckInOutcome.Accepted));
            PlayerModel client    = TestModels.ClientCopyOf(player);
            uint        inCustody = ChecksumUtil.ComputeHashForMetaSerialized(world.Custody.ByPlayer.GetValueOrDefault(Alice), MetaSerializationFlags.ComputeChecksum, world.LogicVersion);
            uint        mirror    = ChecksumUtil.ComputeHashForMetaSerialized(player.Custody.BelongingsMirror, MetaSerializationFlags.ComputeChecksum, player.LogicVersion);
            ItemTypeId  hat       = TestModels.GarmentFor(TestModels.HeadSlot);

            SimplePlayerMail mail = TestModels.MailWith((Seeds, 3), (Coin, 20), (hat, 1));
            TestModels.DeliverAndClaim(player, mail);
            TestModels.DeliverAndClaim(client, mail);

            Assert.That((player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), player.GetCoins(), player.Belongings.Inventory.Items.GetValueOrDefault(hat)), Is.EqualTo((3, 20, 1)), "at home");
            Assert.That(player.Custody.CheckIn, Is.Null, "nothing goes to the world");
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(world.Custody.ByPlayer.GetValueOrDefault(Alice), MetaSerializationFlags.ComputeChecksum, world.LogicVersion), Is.EqualTo(inCustody),
                "the world's belongings in custody are as they were");
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(player.Custody.BelongingsMirror, MetaSerializationFlags.ComputeChecksum, player.LogicVersion), Is.EqualTo(mirror),
                "and so is the mirror of it");
            Assert.That(player.Custody.IsHome, Is.False, "the player is still in the world");
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(player)), "it runs in step with the client");
            Assert.That(new PlayerPropertyItemCount(Coin).GetTypedValueForPlayer(player), Is.EqualTo(12 + 20), "home and in custody, each once");
            Assert.That(new PlayerPropertyItemCount(Seeds).GetTypedValueForPlayer(player), Is.EqualTo(5 + 3));
            Assert.That(new PlayerPropertyItemCount(hat).GetTypedValueForPlayer(player), Is.EqualTo(2), "one worn in the world, one at home");

            TakeCheckOut(player, CheckOut(world, Alice));

            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That((player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), player.GetCoins(), player.Belongings.Inventory.Items.GetValueOrDefault(hat)), Is.EqualTo((5 + 3, 12 + 20, 1)));
            Assert.That(player.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(hat), "the hat in custody is worn, the mail's in the inventory");
            Assert.That(player.Belongings.Allotments, Is.EqualTo(new[] { SomeAllotment(Alice) }));
            Assert.That(player.Belongings.HandoutClaimedAt, Is.EqualTo(TestModels.T0 - MetaDuration.FromHours(3)));
            Assert.That(player.Belongings.LastDigAt, Is.EqualTo(TestModels.T0 - MetaDuration.FromMinutes(2)));
            Assert.That(new PlayerPropertyItemCount(Coin).GetTypedValueForPlayer(player), Is.EqualTo(12 + 20), "still counted once");
        }

        /// <summary>
        /// The items of a mail claimed while the check-in is on its way are merged with the belongings that come home when the world turns
        /// the check-in away.
        /// </summary>
        [Test]
        public void AMailClaimedWhileTheCheckInIsOnItsWay_IsMergedWithTheBelongings_ACheckInTurnedAwayGivesBack()
        {
            PlayerModel player  = PlayerWithEverything();
            WorldModel  world   = TestModels.CreateWorld();
            CheckIn     checkIn = CheckIn(player, world);
            TestModels.DeliverAndClaim(player, TestModels.MailWith((Seeds, 3)));

            CheckInOutcome refused = Receive(world, checkIn, hasPlace: false);
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, refused));

            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That((player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), player.GetCoins()), Is.EqualTo((5 + 3, 12)));
        }

        #endregion

        #region How the client tells that custody has ended (PlayerCustody.IsHome)

        [Test]
        public void CustodyEnds_OnlyAsTheCheckOutLands_OnTheServersCopyAndTheClientsAlike()
        {
            PlayerModel player = PlayerWithEverything();
            PlayerModel client = TestModels.ClientCopyOf(player);
            WorldModel  world  = TestModels.CreateWorld();
            Assert.That(player.Custody.IsHome, Is.True);

            PlayerCheckIn checkIn = TestModels.CheckInTo(world, Alice, worldName: "Fernhollow");
            TestModels.Execute(player, checkIn);
            TestModels.Execute(client, checkIn);
            Assert.That((player.Custody.IsHome, client.Custody.IsHome), Is.EqualTo((false, false)), "away from the check-in on");
            Receive(world, player.Custody.CheckIn);

            // The player's actor takes the check-out, and queues the action that brings the belongings home.
            // The action runs on the client's copy and on the server's copy later.
            PlayerAcceptCheckOut receive = new PlayerAcceptCheckOut(CheckOut(world, Alice));
            Assert.That(player.Custody.IsHome, Is.False, "the belongings haven't landed on the server's copy");

            TestModels.Execute(client, receive);
            Assert.That(client.Custody.IsHome, Is.True, "the client has it home, and shows the home view");
            Assert.That(client.Belongings.Allotments.Single(), Is.EqualTo(SomeAllotment(Alice)), "with the allotments home");
            TestModels.Execute(player, receive);
            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(player)));
        }

        [Test]
        public void ACheckInTheWorldTurnsAway_EndsCustody_AsItsBelongingsComeHome()
        {
            PlayerModel player  = PlayerWithEverything();
            WorldModel  world   = TestModels.CreateWorld();
            CheckIn     checkIn = CheckIn(player, world);

            CheckInOutcome outcome = Receive(world, checkIn, hasPlace: false);
            Assert.That(player.Custody.IsHome, Is.False);
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, outcome));

            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That(player.Custody.CheckIn, Is.Null);
        }

        [Test]
        public void AnOperatorsRelease_EndsCustody()
        {
            PlayerModel player  = PlayerWithEverything();
            CheckIn     checkIn = CheckIn(player, TestModels.CreateWorld());
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, CheckInOutcome.Accepted));

            Assert.That(player.Custody.IsHome, Is.False, "the mirror's copy comes home only when the release runs");
            TestModels.Execute(player, new PlayerReleaseFromCustody(checkIn.Token));

            Assert.That(player.Custody.IsHome, Is.True);
        }

        [Test]
        public void TheMirror_NamesTheWorld_FromTheCheckIn_UntilTheBelongingsComeHome()
        {
            PlayerModel player = PlayerWithEverything();
            WorldModel  world  = TestModels.CreateWorld();
            TestModels.Execute(player, TestModels.CheckInTo(world, Alice, worldName: "Fernhollow"));
            CheckIn checkIn = player.Custody.CheckIn;
            Assert.That(player.Custody.WorldName, Is.EqualTo("Fernhollow"));

            Assert.That(TestModels.Execute(player, new PlayerSetCustodyMirror(checkIn.Token, TestModels.T0, MetaSerialization.CloneTagged(checkIn.Belongings, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig))), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.Custody.WorldName, Is.EqualTo("Fernhollow"), "an update keeps the name");
            Assert.That(player.Custody.WorldId, Is.EqualTo(TestModels.WorldId));

            Receive(world, checkIn);
            TakeCheckOut(player, CheckOut(world, Alice));
            Assert.That(player.Custody.WorldName, Is.Null);
        }

        #endregion

        #region The owner's private copy

        [Test]
        public void TheOwnersClient_GetsItsOwnBelongingsInCustody_AndNoOtherClientGetsAny()
        {
            WorldModel world = TestModels.CreateWorld();
            TestModels.PutInCustody(world, Alice, (Seeds, 3));
            TestModels.PutInCustody(world, Bob, (Produce, 2));

            WorldModel alices = TestModels.OwnerCopyOf(world, Alice);
            WorldModel others = TestModels.ClientCopyOf(world);

            Assert.That(alices.Custody.ByPlayer.Keys, Is.EqualTo(new[] { Alice }));
            Assert.That(alices.Custody.ByPlayer[Alice].Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(3));
            Assert.That(others.Custody.ByPlayer, Is.Empty);
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)), "private state is outside the checksum");
        }

        [Test]
        public void TheWorldsServerOnlyState_IsNotSentToClients()
        {
            WorldModel world = TestModels.CreateWorld();
            TestModels.PutInCustody(world, Alice, (Seeds, 4));
            TestModels.Execute(world, new WorldCheckOut(Alice));

            WorldModel client = TestModels.ClientCopyOf(world);

            Assert.That(world.CheckOuts.Count, Is.EqualTo(1));
            Assert.That(client.CheckOuts, Is.Empty);
            Assert.That(client.IsServerCopy, Is.False);
            Assert.That(client.Custody.ByPlayer, Is.Empty);
        }

        /// <summary>
        /// The world's actor makes a custody token for each join outside any action, on the server's copy
        /// (<see cref="WorldCustody.NewToken"/>).
        /// The epoch and the sequence number that it makes them from are server-only: they are saved, but never sent to clients, and
        /// making a token changes no checksum.
        /// </summary>
        [Test]
        public void TheWorldsTokenNumbering_IsServerOnly_AndMakingATokenChangesNoChecksum()
        {
            WorldModel world  = TestModels.CreateWorld();
            byte[]     before = TestModels.Checksummed(world);

            world.Custody.NewToken(Alice, world.EntityId);

            Assert.That(TestModels.Checksummed(world), Is.EqualTo(before));
            WorldModel client = TestModels.ClientCopyOf(world);
            Assert.That((client.Custody.Epoch, client.Custody.NextSeq), Is.EqualTo((0L, 1L)), "not sent to clients");
            WorldModel restored = TestModels.RestoreWorld(TestModels.Save(world), world.CurrentTime);
            Assert.That((restored.Custody.Epoch, restored.Custody.NextSeq), Is.EqualTo((world.Custody.Epoch, 2L)), "saved");
        }

        /// <summary>
        /// A member whose belongings the world doesn't have in custody as it subscribes gets no private state, and its copy has no
        /// belongings in custody.
        /// That happens when the session subscribes before the world accepts its check-in; the belongings in custody then come with the
        /// per-member action that follows the check-in, before the member's character arrives.
        /// </summary>
        [Test]
        public void AMemberWithNothingInCustody_GetsNoPrivateState_UntilTheCheckInsOwnCopyComes()
        {
            WorldModel world = TestModels.CreateWorld();
            Assert.That(world.GetMemberPrivateState(Alice), Is.Null);
            WorldModel alices = TestModels.OwnerCopyOf(world, Alice);
            Assert.That(alices.Custody.ByPlayer, Is.Empty);

            BelongingsInCustody inCustody = TestModels.PutInCustody(world, Alice, (Seeds, 2));
            TestModels.Execute(alices, new WorldSetOwnBelongingsInCustody(Alice, MetaSerialization.CloneTagged(inCustody, MetaSerializationFlags.IncludeAll, world.LogicVersion, world.GameConfig)));

            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(alices.Custody.ByPlayer[Alice], MetaSerializationFlags.ComputeChecksum, alices.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(inCustody, MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
        }

        /// <summary>
        /// The world's actor sends this action only to the owner's client, as a per-member action, which the SDK runs on that client
        /// alone, so the action sets the copy it runs on.
        /// </summary>
        [Test]
        public void SettingTheOwnBelongingsInCustody_SetsOrRemovesTheOwnersCopy()
        {
            WorldModel          world     = TestModels.CreateWorld();
            WorldModel          alices    = TestModels.OwnerCopyOf(world, Alice);
            BelongingsInCustody inCustody = new BelongingsInCustody { Token = world.Custody.NewToken(Alice, world.EntityId) };
            inCustody.Belongings.Inventory.Add(Seeds, 2);

            TestModels.Execute(alices, new WorldSetOwnBelongingsInCustody(Alice, inCustody));

            Assert.That(alices.Custody.ByPlayer[Alice].Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(2));
            TestModels.Execute(alices, new WorldSetOwnBelongingsInCustody(Alice, null));
            Assert.That(alices.Custody.ByPlayer, Is.Empty);
        }

        [Test]
        public void TheDriftCheck_IsQuietWhileTheChecksumsAgree_AndReportsOneThatDiffers()
        {
            WorldModel          world     = TestModels.CreateWorld();
            BelongingsInCustody inCustody = TestModels.PutInCustody(world, Alice, (Seeds, 3));
            WorldModel alices = TestModels.OwnerCopyOf(world, Alice);
            RecordingListener listener = new RecordingListener();
            alices.ClientListener = listener;

            TestModels.Execute(alices, new WorldCheckOwnBelongingsInCustody(Alice, ChecksumUtil.ComputeHashForMetaSerialized(inCustody, MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(listener.Drifts, Is.Empty);

            uint before = ChecksumUtil.ComputeHashForMetaSerialized(alices.Custody.ByPlayer[Alice], MetaSerializationFlags.ComputeChecksum, alices.LogicVersion);
            inCustody.Belongings.Inventory.Add(Seeds, 1); // Only the server's copy changes, so the owner's copy now differs from it.
            uint after  = ChecksumUtil.ComputeHashForMetaSerialized(inCustody, MetaSerializationFlags.ComputeChecksum, world.LogicVersion);
            TestModels.Execute(alices, new WorldCheckOwnBelongingsInCustody(Alice, after));
            Assert.That(listener.Drifts.Single(), Is.EqualTo((Alice, before, after)));

            // When neither side has anything in custody for the player, the checksums agree too.
            WorldModel bobs = TestModels.OwnerCopyOf(world, Bob);
            bobs.ClientListener = listener;
            TestModels.Execute(bobs, new WorldCheckOwnBelongingsInCustody(Bob, ChecksumUtil.ComputeHashForMetaSerialized<BelongingsInCustody>(null, MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(listener.Drifts, Has.Count.EqualTo(1));
        }

        /// <summary>Creates belongings in custody with something in every member.</summary>
        static BelongingsInCustody FullCustody()
        {
            BelongingsInCustody custody = new BelongingsInCustody
            {
                Belongings = { HandoutClaimedAt = TestModels.T0 - MetaDuration.FromHours(5), LastDigAt = TestModels.T0 - MetaDuration.FromSeconds(9) },
                Token      = new CustodyToken(Alice, TestModels.WorldId, 17, 3),
            };
            custody.Belongings.Inventory.Add(Seeds, 5);
            custody.Belongings.Inventory.Add(Coin, 12);
            custody.Belongings.Inventory.Add(Produce, 2);
            custody.Belongings.Outfit.Worn[TestModels.HeadSlot] = TestModels.GarmentFor(TestModels.HeadSlot);
            custody.Belongings.Outfit.Worn[TestModels.FeetSlot] = TestModels.GarmentFor(TestModels.FeetSlot);
            custody.Belongings.Allotments.Add(SomeAllotment(Alice));
            custody.Belongings.Allotments.Add(AllotmentIn(TestModels.WorldId, TestModels.Allotment(1)));
            return custody;
        }

        [Test]
        public void TheChecksum_IsTheSameOnTheServerAndOnTheOwnersCopy()
        {
            WorldModel          world  = TestModels.CreateWorld();
            BelongingsInCustody server = FullCustody();
            world.Custody.ByPlayer[Alice] = server;

            WorldModel alices = TestModels.OwnerCopyOf(world, Alice);

            uint servers = ChecksumUtil.ComputeHashForMetaSerialized(server, MetaSerializationFlags.ComputeChecksum, world.LogicVersion);

            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(alices.Custody.ByPlayer[Alice], MetaSerializationFlags.ComputeChecksum, alices.LogicVersion), Is.EqualTo(servers),
                "the copy the owner's client starts from, sent over the network");
            BelongingsInCustody copy = MetaSerialization.CloneTagged(server, MetaSerializationFlags.IncludeAll, world.LogicVersion, world.GameConfig);
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(copy, MetaSerializationFlags.ComputeChecksum, world.LogicVersion), Is.EqualTo(servers));
            uint nothing = ChecksumUtil.ComputeHashForMetaSerialized<BelongingsInCustody>(null, MetaSerializationFlags.ComputeChecksum, world.LogicVersion);
            Assert.That(servers, Is.Not.EqualTo(nothing));
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(new BelongingsInCustody(), MetaSerializationFlags.ComputeChecksum, world.LogicVersion), Is.Not.EqualTo(nothing),
                "empty belongings in custody aren't the same as nothing in custody");
        }

        /// <summary>
        /// The checksum of fixed belongings in custody is a fixed number.
        /// The server and the browser client run this same code, so a change to what is serialized, or to how it is hashed, fails this
        /// test, rather than showing up later as a mismatch that the debug check of the owner's copy reports between a new server and an
        /// old client.
        /// </summary>
        [Test]
        public void TheChecksum_OfFixedBelongingsInCustody_IsAFixedNumber()
        {
            BelongingsInCustody custody = new BelongingsInCustody { Belongings = { LastDigAt = MetaTime.FromMillisecondsSinceEpoch(1_000) }, Token = new CustodyToken(Alice, TestModels.WorldId, 2, 1) };
            custody.Belongings.Inventory.Add(ItemTypeId.FromString("coin"), 7);
            custody.Belongings.Outfit.Worn[TestModels.HeadSlot] = ItemTypeId.FromString("straw-hat");
            custody.Belongings.Allotments.Add(AllotmentIn(TestModels.WorldId, AllotmentId.FromString("A1")));

            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(custody, MetaSerializationFlags.ComputeChecksum, TestModels.LatestLogicVersion), Is.EqualTo(FixedCustodyChecksum));
        }

        const uint FixedCustodyChecksum = 1431348923;

        [TestCaseSource(nameof(Changes))]
        public void TheChecksum_ChangesWithAnyChange(string what, Action<BelongingsInCustody> change)
        {
            BelongingsInCustody custody  = FullCustody();
            uint                before = ChecksumUtil.ComputeHashForMetaSerialized(custody, MetaSerializationFlags.ComputeChecksum, TestModels.LatestLogicVersion);

            change(custody);

            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(custody, MetaSerializationFlags.ComputeChecksum, TestModels.LatestLogicVersion), Is.Not.EqualTo(before), what);
        }

        static IEnumerable<TestCaseData> Changes()
        {
            yield return new TestCaseData("one more in the inventory", (Action<BelongingsInCustody>)(custody => custody.Belongings.Inventory.Add(Seeds, 1)));
            yield return new TestCaseData("one less in the inventory", (Action<BelongingsInCustody>)(custody => custody.Belongings.Inventory.Remove(Coin, 1)));
            yield return new TestCaseData("a new item type in the inventory", (Action<BelongingsInCustody>)(custody => custody.Belongings.Inventory.Add(TestModels.OtherSeed, 1)));
            yield return new TestCaseData("a garment taken off", (Action<BelongingsInCustody>)(custody => custody.Belongings.Outfit.Worn.Remove(TestModels.HeadSlot)));
            yield return new TestCaseData("another garment worn", (Action<BelongingsInCustody>)(custody => custody.Belongings.Outfit.Worn[TestModels.HeadSlot] = TestModels.GarmentFor(TestModels.HeadSlot, 1)));
            yield return new TestCaseData("a garment in another slot", (Action<BelongingsInCustody>)(custody => custody.Belongings.Outfit.Worn[TestModels.TopSlot] = TestModels.GarmentFor(TestModels.TopSlot)));
            yield return new TestCaseData("the claim time", (Action<BelongingsInCustody>)(custody => custody.Belongings.HandoutClaimedAt = custody.Belongings.HandoutClaimedAt + MetaDuration.FromMilliseconds(1)));
            yield return new TestCaseData("the dig time", (Action<BelongingsInCustody>)(custody => custody.Belongings.LastDigAt = custody.Belongings.LastDigAt + MetaDuration.FromMilliseconds(1)));
            yield return new TestCaseData("an allotment bought", (Action<BelongingsInCustody>)(custody => custody.Belongings.Allotments.Add(AllotmentIn(TestModels.WorldId, TestModels.Allotment(2)))));
            yield return new TestCaseData("an allotment sold", (Action<BelongingsInCustody>)(custody => custody.Belongings.Allotments.RemoveAt(0)));
            yield return new TestCaseData("the token", (Action<BelongingsInCustody>)(custody => custody.Token = new CustodyToken(Alice, TestModels.WorldId, 17, 4)));
            yield return new TestCaseData("the token's world", (Action<BelongingsInCustody>)(custody => custody.Token = new CustodyToken(Alice, EntityId.Create(EntityKindGame.World, 8), 17, 3)));
        }

        [Test]
        public void ADrop_OnTheServer_TheOwnersCopy_AndAnotherClients_LeavesOneGround_AndTakesFromTheOwnersInventoryOnly()
        {
            WorldModel world = TestModels.CreateWorld();
            IntVector2 tile  = TestModels.OpenGroundTile(world);
            TestModels.StandAt(world, Alice, tile);
            TestModels.PutInCustody(world, Alice, (Seeds, 5));
            WorldModel alices = TestModels.OwnerCopyOf(world, Alice);
            WorldModel others = TestModels.ClientCopyOf(world);

            WorldDropItems drop = new WorldDropItems(Seeds, 2);
            Assert.That(TestModels.ExecuteFrom(world, Alice, drop), Is.EqualTo(MetaActionResult.Success));
            WorldAction sent = TestModels.AsSent(drop);
            Assert.That(TestModels.Execute(alices, sent), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(others, sent), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.Custody.ByPlayer[Alice].Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(3));
            Assert.That(alices.Custody.ByPlayer[Alice].Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(3));
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(others), Is.EqualTo(TestModels.Checksummed(world)));
            GroundItem stack = world.GroundItems.Values.Single();
            Assert.That((stack.Type, stack.Count, stack.Tile, stack.DroppedBy), Is.EqualTo((Seeds, 2, tile, Alice)));
        }

        [Test]
        public void ADropOfMoreThanIsHeld_IsRefused_ByTheServerAndTheOwnersCopyAlike()
        {
            WorldModel world = TestModels.CreateWorld();
            TestModels.StandAt(world, Alice, TestModels.OpenGroundTile(world));
            TestModels.PutInCustody(world, Alice, (Seeds, 2));
            WorldModel alices = TestModels.OwnerCopyOf(world, Alice);

            WorldDropItems drop = new WorldDropItems(Seeds, 3);
            Assert.That(TestModels.ExecuteFrom(world, Alice, drop), Is.EqualTo(ActionResults.NotEnoughItems));
            // The server sends a refused client action only to its sender, whose copy refuses it the same way; every other client gets
            // a no-op in its place.
            Assert.That(TestModels.Execute(alices, TestModels.AsSent(drop)), Is.EqualTo(ActionResults.NotEnoughItems));
            Assert.That(world.GroundItems, Is.Empty);
            Assert.That(alices.GroundItems, Is.Empty);
        }

        [Test]
        public void APickUp_OnTheServer_TheOwnersCopy_AndAnotherClients_Agrees_AndFillsTheOwnersInventoryOnly()
        {
            WorldModel world = TestModels.CreateWorld();
            IntVector2 tile  = TestModels.OpenGroundTile(world);
            TestModels.StandAt(world, Bob, tile);
            TestModels.PutInCustody(world, Bob, (Coin, 1));
            GroundItem stack = world.AddGroundItem(Produce, 4, tile, Alice, world.CurrentTime);
            WorldModel bobs   = TestModels.OwnerCopyOf(world, Bob);
            WorldModel others = TestModels.ClientCopyOf(world);

            WorldPickUpItem pickUp = new WorldPickUpItem(stack.Id);
            Assert.That(TestModels.ExecuteFrom(world, Bob, pickUp), Is.EqualTo(MetaActionResult.Success));
            WorldAction sent = TestModels.AsSent(pickUp);
            TestModels.Execute(bobs, sent);
            TestModels.Execute(others, sent);

            Assert.That(world.GroundItems, Is.Empty);
            Assert.That(world.Custody.ByPlayer[Bob].Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(4));
            Assert.That(bobs.Custody.ByPlayer[Bob].Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(4));
            Assert.That(others.Custody.ByPlayer, Is.Empty);
            Assert.That(TestModels.Checksummed(bobs), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(others), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(world.CheckOuts, Is.Empty, "no check-out: the world's next save holds the change");
        }

        [Test]
        public void APickUpThatWouldOverflowTheInventoryInCustody_IsRefused()
        {
            WorldModel world = TestModels.CreateWorld();
            IntVector2 tile  = TestModels.OpenGroundTile(world);
            TestModels.StandAt(world, Bob, tile);
            TestModels.PutInCustody(world, Bob, (Produce, Inventory.MaxCount - 1));
            GroundItem stack = world.AddGroundItem(Produce, 2, tile, Alice, world.CurrentTime);

            Assert.That(TestModels.ExecuteFrom(world, Bob, new WorldPickUpItem(stack.Id)), Is.EqualTo(ActionResults.InventoryFull));
            Assert.That(world.GroundItems.Count, Is.EqualTo(1));
        }

        #endregion

        #region The mirror, and the properties that read it

        [Test]
        public void TheMirror_TakesAnUpdate_OnlyForTheCustodyItShows()
        {
            PlayerModel player  = PlayerWithEverything();
            CheckIn     checkIn = CheckIn(player, TestModels.CreateWorld());
            Belongings  saved   = MetaSerialization.CloneTagged(checkIn.Belongings, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig);
            saved.Inventory.Add(Produce, 7);
            MetaTime savedAt = TestModels.T0 + MetaDuration.FromSeconds(30);

            Assert.That(TestModels.Execute(player, new PlayerSetCustodyMirror(checkIn.Token, savedAt, saved)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.Custody.BelongingsMirror.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(7));
            Assert.That(player.Custody.MirrorAsOf, Is.EqualTo(savedAt));

            Belongings other = MetaSerialization.CloneTagged(saved, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig);
            other.Inventory.Add(Produce, 1);
            Assert.That(TestModels.Execute(player, new PlayerSetCustodyMirror(new CustodyToken(Alice, TestModels.WorldId, 1, 999), savedAt, other)), Is.EqualTo(ActionResults.CustodyNotCurrent));
            Assert.That(player.Custody.BelongingsMirror.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(7));
        }

        /// <summary>
        /// The player's mirror and the world's check-out are copies of the belongings in custody, so later changes to the belongings in
        /// custody don't change them.
        /// The player's properties count what the mirror shows.
        /// </summary>
        [Test]
        public void TheMirrorAndTheCheckOut_CarryACopyOfTheBelongingsInCustody()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            player.Belongings.Inventory.Add(Seeds, 2);
            player.Belongings.Inventory.Add(Produce, 3);
            WorldModel world   = TestModels.CreateWorld();
            CheckIn    checkIn = CheckIn(player, world);
            Receive(world, checkIn);
            BelongingsInCustody inCustody = world.Custody.ByPlayer.GetValueOrDefault(Alice);

            Assert.That(TestModels.Execute(player, new PlayerSetCustodyMirror(checkIn.Token, TestModels.T0, inCustody.Belongings)), Is.EqualTo(MetaActionResult.Success));
            inCustody.Belongings.Inventory.Add(Seeds, 1);
            Assert.That(player.Custody.BelongingsMirror.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(2), "a copy");
            Assert.That(new PlayerPropertyItemCount(Produce).GetTypedValueForPlayer(player), Is.EqualTo(3));

            CheckOut checkOut = CheckOut(world, Alice);
            Assert.That((checkOut.Belongings.Inventory.Items.GetValueOrDefault(Seeds), checkOut.Belongings.Inventory.Items.GetValueOrDefault(Produce)), Is.EqualTo((3, 3)));
            Assert.That(checkOut.Belongings, Is.Not.SameAs(inCustody.Belongings), "a copy");
        }

        [Test]
        public void ThePlayersProperties_CountWhatIsHome_AndWhatTheMirrorShows()
        {
            PlayerModel player = PlayerWithEverything();
            ItemTypeId  hat    = TestModels.GarmentFor(TestModels.HeadSlot);
            PlayerPropertyItemCount coins = new PlayerPropertyItemCount(Coin);
            PlayerPropertyItemCount seeds = new PlayerPropertyItemCount(Seeds);
            PlayerPropertyItemCount hats  = new PlayerPropertyItemCount(hat);
            Assert.That(coins.GetTypedValueForPlayer(player), Is.EqualTo(12));
            Assert.That(hats.GetTypedValueForPlayer(player), Is.EqualTo(1), "worn counts");

            CheckIn checkIn = CheckIn(player, TestModels.CreateWorld());
            player.Belongings.Inventory.Add(Coin, 3); // These coins are at home while the rest is in custody.

            Assert.That(coins.GetTypedValueForPlayer(player), Is.EqualTo(15), "home and in custody together");
            Assert.That(seeds.GetTypedValueForPlayer(player), Is.EqualTo(5));
            Assert.That(hats.GetTypedValueForPlayer(player), Is.EqualTo(1));
            Assert.That(seeds.GetTypedValueForPlayer(TestModels.ClientCopyOf(player)), Is.EqualTo(5), "the client reads the same");
            Assert.That(checkIn.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
        }

        #endregion

        #region Joining or creating a world, and asking for the world list, only when all of the player's belongings are at home (PlayerJoinWorld, PlayerCreateWorld, PlayerRequestWorldList)

        static readonly EntityId OtherWorld = EntityId.Create(EntityKindGame.World, 8);

        /// <summary>Records what the actions that ran asked of the player's actor.</summary>
        sealed class RecordingServerListener : IPlayerModelServerListener
        {
            public readonly List<EntityId> Joined = new List<EntityId>();
            public int                     Created;
            public int                     Left;
            public int                     WorldListAsks;

            public void CreateWorld(int playerLimitOverride) => Created++;
            public void JoinWorld(EntityId worldId) => Joined.Add(worldId);
            public void LeaveWorld() => Left++;
            public void SendWorldList() => WorldListAsks++;
        }

        /// <summary>
        /// A join or a create is refused while a world has the player's belongings in custody, or while they are on their way into one, by
        /// the server's copy and the client's copy alike.
        /// The action refuses before it asks the player's actor for anything, so no world is created, and the session goes into no world.
        /// </summary>
        [Test]
        public void AJoinOrACreate_IsRefused_WhileTheBelongingsAreAway_OnTheServerAndTheClientAlike()
        {
            PlayerModel server = PlayerWithEverything();
            CheckIn(server, TestModels.CreateWorld());
            PlayerModel client = TestModels.ClientCopyOf(server);

            foreach ((string copy, PlayerModel player) in new[] { ("server", server), ("client", client) })
            {
                RecordingServerListener listener = new RecordingServerListener();
                player.ServerListener = listener;
                Assert.That(player.Custody.IsHome, Is.False, copy);
                Assert.That(TestModels.Execute(player, new PlayerJoinWorld(OtherWorld)), Is.EqualTo(ActionResults.BelongingsAway), copy);
                Assert.That(TestModels.Execute(player, new PlayerJoinWorld(TestModels.WorldId)), Is.EqualTo(ActionResults.BelongingsAway), copy + ": the custodian world");
                Assert.That(TestModels.Execute(player, new PlayerCreateWorld(playerLimitOverride: 0)), Is.EqualTo(ActionResults.BelongingsAway), copy);
                Assert.That(listener.Joined, Is.Empty, copy);
                Assert.That(listener.Created, Is.Zero, copy);
            }
        }

        /// <summary>
        /// The world list pins the worlds where the player owns allotments, which the player's model knows only while all of its
        /// belongings are at home.
        /// So the list is refused while the belongings are on their way into a world, while the world has them in custody, and until the
        /// check-out has brought them home.
        /// The server's copy and the client's copy refuse alike, and the player's actor isn't asked for the list.
        /// Once the belongings are home, with an allotment bought in the world among them, the list is asked for.
        /// </summary>
        [Test]
        public void TheWorldList_IsRefused_WhileTheBelongingsAreAway_AndAskedFor_OnceTheyAreHome()
        {
            PlayerModel player  = PlayerWithEverything();
            WorldModel  world   = TestModels.CreateWorld();
            CheckIn     checkIn = CheckIn(player, world);
            void AssertRefused(string when)
            {
                foreach ((string copy, PlayerModel model) in new[] { ("server", player), ("client", TestModels.ClientCopyOf(player)) })
                {
                    RecordingServerListener listener = new RecordingServerListener();
                    model.ServerListener = listener;
                    Assert.That(TestModels.Execute(model, new PlayerRequestWorldList()), Is.EqualTo(ActionResults.BelongingsAway), $"{when}, {copy}");
                    Assert.That(listener.WorldListAsks, Is.Zero, $"{when}, {copy}");
                }
            }

            AssertRefused("on their way in");
            Receive(world, checkIn);
            Assert.That(TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, CheckInOutcome.Accepted)), Is.EqualTo(MetaActionResult.Success));
            AssertRefused("in custody");
            AllotmentId bought = TestModels.Allotment(world, 1);
            TestModels.GiveAllotment(world, Alice, bought);
            CheckOut checkOut = CheckOut(world, Alice);
            AssertRefused("checked out, on their way home");

            TakeCheckOut(player, checkOut);
            RecordingServerListener home = new RecordingServerListener();
            player.ServerListener = home;
            Assert.That(TestModels.Execute(player, new PlayerRequestWorldList()), Is.EqualTo(MetaActionResult.Success));
            Assert.That(home.WorldListAsks, Is.EqualTo(1));
            Assert.That(player.Belongings.Allotments, Does.Contain(AllotmentIn(TestModels.WorldId, bought)), "the allotments at home, which the list reads, have the one bought in the world");
        }

        /// <summary>When the world turns a check-in away, the belongings come home, and the player can go into a world again.</summary>
        [Test]
        public void AJoin_GoesThrough_OnceACheckInTheWorldTurnedAwayHasComeHome()
        {
            PlayerModel    player  = PlayerWithEverything();
            WorldModel     world   = TestModels.CreateWorld();
            CheckIn        checkIn = CheckIn(player, world);
            CheckInOutcome refused = Receive(world, checkIn, hasPlace: false);
            Assert.That(TestModels.Execute(player, new PlayerJoinWorld(OtherWorld)), Is.EqualTo(ActionResults.BelongingsAway));

            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, refused));

            Assert.That(TestModels.Execute(player, new PlayerJoinWorld(OtherWorld)), Is.EqualTo(MetaActionResult.Success));
        }

        #endregion

        #region The world that the next session rejoins (PlayerModel.WorldToRejoin)

        /// <summary>
        /// Returns the world that the player's next session would take them back into, as (id, name), or (None, null) if there is none.
        /// </summary>
        static (EntityId, string) RejoinOf(PlayerModel player) => (player.WorldToRejoin?.WorldId ?? EntityId.None, player.WorldToRejoin?.WorldName);

        /// <summary>
        /// The check-in sets the world to rejoin (<see cref="PlayerModel.WorldToRejoin"/>), with the name that the world gave in its
        /// answer to the join, on the server's copy and the client's copy alike.
        /// Both must agree, because the client reads it to take the player back, and it is checksummed.
        /// A new player has no world to rejoin.
        /// </summary>
        [Test]
        public void TheCheckIn_NamesTheWorldToRejoin_OnTheServerAndTheClientAlike()
        {
            PlayerModel server = PlayerWithEverything();
            PlayerModel client = TestModels.ClientCopyOf(server);
            Assert.That(server.WorldToRejoin, Is.Null, "a new player");

            PlayerCheckIn checkIn = TestModels.CheckInTo(TestModels.CreateWorld(), Alice, worldName: "Fernhollow");
            TestModels.Execute(server, checkIn);
            TestModels.Execute(client, checkIn);

            Assert.That(RejoinOf(server), Is.EqualTo((TestModels.WorldId, "Fernhollow")));
            Assert.That(RejoinOf(client), Is.EqualTo((TestModels.WorldId, "Fernhollow")));
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(server)));
        }

        [Test]
        public void TheWorldToRejoin_IsSaved_SentToTheClient_AndChecksummed()
        {
            PlayerModel player = PlayerWithEverything();
            TestModels.Execute(player, TestModels.CheckInTo(TestModels.CreateWorld(), Alice, worldName: "Fernhollow"));
            PlayerModel nothingElse = TestModels.ClientCopyOf(player);
            nothingElse.WorldToRejoin = null;

            PlayerModel restored = TestModels.RestorePlayer(TestModels.Save(player));
            PlayerModel sent     = TestModels.ClientCopyOf(player);

            Assert.That(RejoinOf(restored), Is.EqualTo((TestModels.WorldId, "Fernhollow")));
            Assert.That(RejoinOf(sent), Is.EqualTo((TestModels.WorldId, "Fernhollow")));
            Assert.That(TestModels.Checksummed(nothingElse), Is.Not.EqualTo(TestModels.Checksummed(player)), "the checksum covers it");
        }

        /// <summary>
        /// A session that ends in the world doesn't count as leaving it.
        /// The world gives the belongings back, but the world to rejoin stays set, so the next session takes the player back into it.
        /// </summary>
        [Test]
        public void TheBelongingsComingHome_AfterTheSessionEnded_KeepTheWorldToRejoin()
        {
            PlayerModel player = PlayerWithEverything();
            WorldModel  world  = TestModels.CreateWorld();
            TestModels.Execute(player, TestModels.CheckInTo(world, Alice, worldName: "Fernhollow"));
            CheckIn checkIn = player.Custody.CheckIn;
            Receive(world, checkIn);
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, CheckInOutcome.Accepted));

            TakeCheckOut(player, CheckOut(world, Alice));

            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That(RejoinOf(player), Is.EqualTo((TestModels.WorldId, "Fernhollow")));
        }

        /// <summary>
        /// Leaving the world explicitly unsets the world to rejoin, on the server's copy and the client's copy alike, so the next session
        /// doesn't take the player back into it.
        /// </summary>
        [Test]
        public void Leaving_ForgetsTheWorldToRejoin_OnTheServerAndTheClientAlike()
        {
            PlayerModel server = PlayerWithEverything();
            TestModels.Execute(server, TestModels.CheckInTo(TestModels.CreateWorld(), Alice, worldName: "Fernhollow"));
            PlayerModel client = TestModels.ClientCopyOf(server);
            RecordingServerListener listener = new RecordingServerListener();
            server.ServerListener = listener;

            Assert.That(TestModels.Execute(server, new PlayerLeaveWorld()), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(client, new PlayerLeaveWorld()), Is.EqualTo(MetaActionResult.Success));

            Assert.That(server.WorldToRejoin, Is.Null);
            Assert.That(client.WorldToRejoin, Is.Null);
            Assert.That(listener.Left, Is.EqualTo(1), "the actor still takes the session out of the world");
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(server)));
        }

        /// <summary>
        /// The rejoin is an ordinary join, and a join unsets the world to rejoin when the action runs, before the player's actor asks the
        /// world for a place.
        /// So if the world refuses the join, which only the actor learns later, the world to rejoin is already unset, and the next session
        /// doesn't try again.
        /// If the world lets the player in, the check-in sets the world to rejoin again.
        /// A create unsets it the same way as a join.
        /// </summary>
        [Test]
        public void AJoinOrACreate_ForgetsTheWorldToRejoin_BeforeTheWorldAnswers_AndTheNextCheckInNamesItAgain()
        {
            PlayerModel player = PlayerWithEverything();
            WorldModel  world  = TestModels.CreateWorld();
            TestModels.Execute(player, TestModels.CheckInTo(world, Alice, worldName: "Fernhollow"));
            CheckIn checkIn = player.Custody.CheckIn;
            Receive(world, checkIn);
            TakeCheckOut(player, CheckOut(world, Alice));
            PlayerModel             client   = TestModels.ClientCopyOf(player);
            RecordingServerListener listener = new RecordingServerListener();
            player.ServerListener = listener;

            Assert.That(TestModels.Execute(player, new PlayerJoinWorld(TestModels.WorldId)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(client, new PlayerJoinWorld(TestModels.WorldId)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(listener.Joined, Is.EqualTo(new[] { TestModels.WorldId }), "the actor asks the world for a place after the action");
            Assert.That(player.WorldToRejoin, Is.Null, "forgotten whatever the world answers");
            Assert.That(client.WorldToRejoin, Is.Null);
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(player)));

            TestModels.Execute(player, TestModels.CheckInTo(world, Alice, worldName: "Fernhollow"));
            Assert.That(RejoinOf(player), Is.EqualTo((TestModels.WorldId, "Fernhollow")), "the world let the player in");

            PlayerModel creating = PlayerWithEverything();
            creating.WorldToRejoin = new WorldToRejoin(TestModels.WorldId, "Fernhollow");
            creating.ServerListener = new RecordingServerListener();
            Assert.That(TestModels.Execute(creating, new PlayerCreateWorld(playerLimitOverride: 0)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(creating.WorldToRejoin, Is.Null);
        }

        /// <summary>
        /// A join or a create that the action itself refuses, because the belongings are in a world (as with a join sent from inside the
        /// world), changes nothing: the player stays in the world, and the world to rejoin stays set.
        /// </summary>
        [Test]
        public void AJoinTheActionRefuses_KeepsTheWorldToRejoin()
        {
            PlayerModel player = PlayerWithEverything();
            TestModels.Execute(player, TestModels.CheckInTo(TestModels.CreateWorld(), Alice, worldName: "Fernhollow"));
            player.ServerListener = new RecordingServerListener();

            Assert.That(TestModels.Execute(player, new PlayerJoinWorld(OtherWorld)), Is.EqualTo(ActionResults.BelongingsAway));
            Assert.That(TestModels.Execute(player, new PlayerCreateWorld(playerLimitOverride: 0)), Is.EqualTo(ActionResults.BelongingsAway));

            Assert.That(RejoinOf(player), Is.EqualTo((TestModels.WorldId, "Fernhollow")));
        }

        /// <summary>
        /// A check-in that the world turns away means that the world never had the belongings in custody: the player's session had already
        /// ended or left the world when the check-in arrived, or a restart of the world lost track of the player.
        /// So the world to rejoin is unset as the belongings come home, on the server's copy and the client's copy alike.
        /// </summary>
        [Test]
        public void ACheckInTheWorldTurnsAway_ForgetsTheWorldToRejoin_AsTheBelongingsComeHome()
        {
            PlayerModel    server  = PlayerWithEverything();
            WorldModel     world   = TestModels.CreateWorld();
            CheckIn        checkIn = CheckIn(server, world);
            PlayerModel    client  = TestModels.ClientCopyOf(server);
            CheckInOutcome refused = Receive(world, checkIn, hasPlace: false);
            Assert.That(server.WorldToRejoin?.WorldId, Is.EqualTo(TestModels.WorldId));

            TestModels.Execute(server, new PlayerResolveCheckIn(checkIn.Token, refused));
            TestModels.Execute(client, new PlayerResolveCheckIn(checkIn.Token, refused));

            Assert.That(server.WorldToRejoin, Is.Null);
            Assert.That(client.WorldToRejoin, Is.Null);
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(server)));
        }

        /// <summary>
        /// An accepted check-in keeps the world to rejoin set, and so does a check-in refused as stale, which gives nothing back.
        /// </summary>
        [Test]
        public void ACheckInAcceptedOrRefusedAsStale_KeepsTheWorldToRejoin()
        {
            PlayerModel accepted = PlayerWithEverything();
            CheckIn     first    = CheckIn(accepted, TestModels.CreateWorld());
            TestModels.Execute(accepted, new PlayerResolveCheckIn(first.Token, CheckInOutcome.Accepted));
            Assert.That(accepted.WorldToRejoin?.WorldId, Is.EqualTo(TestModels.WorldId));

            PlayerModel stale  = PlayerWithEverything();
            CheckIn     second = CheckIn(stale, TestModels.CreateWorld());
            TestModels.Execute(stale, new PlayerResolveCheckIn(second.Token, CheckInOutcome.Stale));
            Assert.That(stale.WorldToRejoin?.WorldId, Is.EqualTo(TestModels.WorldId));
        }

        #endregion

        #region An operator's release of the belongings, when the world is gone

        /// <summary>
        /// When the custodian world is gone, an operator's release brings home what the mirror shows, as of the world's last
        /// save.
        /// The release ends the custody, the mirror with it, so a check-out of the same stay can never also be taken.
        /// </summary>
        [Test]
        public void AnOperatorsRelease_BringsTheMirrorHome_AndClearsIt()
        {
            PlayerModel player  = PlayerWithEverything();
            CheckIn     checkIn = CheckIn(player, TestModels.CreateWorld());
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, CheckInOutcome.Accepted));
            Belongings saved = MetaSerialization.CloneTagged(checkIn.Belongings, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig);
            saved.Inventory.Add(Produce, 4);
            TestModels.Execute(player, new PlayerSetCustodyMirror(checkIn.Token, TestModels.T0, saved));
            PlayerModel client = TestModels.ClientCopyOf(player);

            PlayerReleaseFromCustody release = new PlayerReleaseFromCustody(checkIn.Token);
            Assert.That(TestModels.Execute(player, release), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(client, release), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That((player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), player.Belongings.Inventory.Items.GetValueOrDefault(Produce), player.GetCoins()), Is.EqualTo((5, 4, 12)));
            Assert.That(player.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(TestModels.GarmentFor(TestModels.HeadSlot)));
            Assert.That(player.Belongings.Allotments, Is.EqualTo(new[] { SomeAllotment(Alice) }));
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(player)), "it runs in step with the client");

            // If a copy of the world is restored after all, its check-out of that stay is refused.
            CheckOut late = new CheckOut(checkIn.Token, MetaSerialization.CloneTagged(saved, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig));
            Assert.That(TestModels.Execute(player, new PlayerAcceptCheckOut(late)), Is.EqualTo(ActionResults.CustodyNotCurrent));
        }

        [Test]
        public void AnOperatorsRelease_IsRefused_UnlessTheMirrorShowsTheCustodyItNames()
        {
            PlayerModel player  = PlayerWithEverything();
            CheckIn     checkIn = CheckIn(player, TestModels.CreateWorld());

            Assert.That(TestModels.Execute(player, new PlayerReleaseFromCustody(new CustodyToken(Alice, TestModels.WorldId, 1, 999))), Is.EqualTo(ActionResults.CustodyNotCurrent));
            Assert.That(TestModels.Execute(player, new PlayerReleaseFromCustody(new CustodyToken(Alice, EntityId.Create(EntityKindGame.World, 8), checkIn.Token.Epoch, checkIn.Token.Seq))), Is.EqualTo(ActionResults.CustodyNotCurrent));
            Assert.That(player.Custody.IsHome, Is.False);
            Assert.That(player.Belongings.Inventory.Items, Is.Empty);

            Assert.That(TestModels.Execute(player, new PlayerReleaseFromCustody(checkIn.Token)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(player, new PlayerReleaseFromCustody(checkIn.Token)), Is.EqualTo(ActionResults.CustodyNotCurrent), "only once");
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
        }

        #endregion

        sealed class RecordingListener : IWorldModelClientListener
        {
            public readonly List<(EntityId Player, uint Own, uint Expected)> Drifts = new List<(EntityId, uint, uint)>();

            public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }
            public void OnCustodyDrift(EntityId playerId, uint own, uint expected) => Drifts.Add((playerId, own, expected));
        }
    }
}
