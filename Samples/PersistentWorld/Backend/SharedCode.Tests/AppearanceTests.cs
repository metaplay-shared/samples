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
    /// Tests of appearance: the clothes that a player wears, and how their character shows them.
    /// The tests cover:
    /// <list type="bullet">
    /// <item>wearing, taking off and swapping clothes (<see cref="WorldWearItem"/>, <see cref="WorldTakeOffItem"/>), and the reasons
    /// these are refused.
    /// They change the player's belongings, which the world has in custody while the player is in it;</item>
    /// <item>the same at home (<see cref="PlayerWearItem"/>, <see cref="PlayerTakeOffItem"/>), which is refused while the belongings
    /// aren't all home, and whose change a check-in made after it carries into the world;</item>
    /// <item>the character showing the outfit alike on every copy of the world;</item>
    /// <item>worn garments being out of reach of drops and of a trader's goods;</item>
    /// <item>the starter kit's worn clothes, and the outfit being saved and sent to the client;</item>
    /// <item>the outfit that a character arrives in when the player joins a world.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    public class AppearanceTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 2);

        // Garments picked from the config by their slot: two for the head, and one for each of the other slots.
        static ItemTypeId HeadGarment      => TestModels.GarmentFor(TestModels.HeadSlot, 0);
        static ItemTypeId OtherHeadGarment => TestModels.GarmentFor(TestModels.HeadSlot, 1);
        static ItemTypeId TopGarment       => TestModels.GarmentFor(TestModels.TopSlot);
        static ItemTypeId BottomGarment    => TestModels.GarmentFor(TestModels.BottomSlot);
        static ItemTypeId FeetGarment      => TestModels.GarmentFor(TestModels.FeetSlot);

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        /// <summary>
        /// Creates a world with Alice's character in it.
        /// The world has her belongings in custody, with nothing worn, and with one of each of <paramref name="items"/> in the inventory
        /// and nothing else.
        /// </summary>
        static WorldModel WorldWithInCustody(params ItemTypeId[] items)
        {
            WorldModel world = TestModels.CreateWorld();
            TestModels.StandAt(world, Alice, TestModels.OpenGroundTile(world));
            BelongingsInCustody inCustody = TestModels.PutInCustody(world, Alice);
            foreach (ItemTypeId item in items)
                inCustody.Belongings.Inventory.Add(item, 1);
            return world;
        }

        static BelongingsInCustody InCustody(WorldModel world) => world.Custody.ByPlayer.GetValueOrDefault(Alice);

        static MetaActionResult Wear(WorldModel world, ItemTypeId item)
            => TestModels.ExecuteFrom(world, Alice, new WorldWearItem(TestModels.SlotOf(item, world.SharedConfig), item));

        static MetaActionResult TakeOff(WorldModel world, ClothingSlotId slot) => TestModels.ExecuteFrom(world, Alice, new WorldTakeOffItem(slot));

        // ---- Wearing, taking off, swapping ----

        [Test]
        public void Wearing_MovesTheGarmentFromTheInventoryIntoItsSlot_AndOntoTheCharacter()
        {
            WorldModel world = WorldWithInCustody(HeadGarment);

            Assert.That(Wear(world, HeadGarment), Is.EqualTo(MetaActionResult.Success));

            Assert.That(InCustody(world).Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(HeadGarment));
            Assert.That(InCustody(world).Belongings.Inventory.Items.GetValueOrDefault(HeadGarment), Is.EqualTo(0));
            Assert.That(world.Characters[Alice].Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(HeadGarment));
        }

        [Test]
        public void TakingOff_MovesTheGarmentBackToTheInventory_AndOffTheCharacter()
        {
            WorldModel world = WorldWithInCustody(HeadGarment);
            Wear(world, HeadGarment);

            Assert.That(TakeOff(world, TestModels.HeadSlot), Is.EqualTo(MetaActionResult.Success));

            Assert.That(InCustody(world).Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.Null);
            Assert.That(InCustody(world).Belongings.Inventory.Items.GetValueOrDefault(HeadGarment), Is.EqualTo(1));
            Assert.That(world.Characters[Alice].Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.Null);
        }

        [Test]
        public void WearingIntoAnOccupiedSlot_Swaps()
        {
            WorldModel world = WorldWithInCustody(HeadGarment, OtherHeadGarment);
            Wear(world, HeadGarment);

            Assert.That(Wear(world, OtherHeadGarment), Is.EqualTo(MetaActionResult.Success));

            Assert.That(InCustody(world).Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(OtherHeadGarment));
            Assert.That(InCustody(world).Belongings.Inventory.Items.GetValueOrDefault(HeadGarment), Is.EqualTo(1), "the one taken off is back in the inventory");
            Assert.That(InCustody(world).Belongings.Inventory.Items.GetValueOrDefault(OtherHeadGarment), Is.EqualTo(0));
            Assert.That(world.Characters[Alice].Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(OtherHeadGarment));
        }

        [Test]
        public void EverySlot_HoldsItsOwnGarment()
        {
            WorldModel world = WorldWithInCustody(HeadGarment, TopGarment, BottomGarment, FeetGarment);

            foreach (ItemTypeId item in new[] { HeadGarment, TopGarment, BottomGarment, FeetGarment })
                Assert.That(Wear(world, item), Is.EqualTo(MetaActionResult.Success), item.ToString());

            Assert.That(InCustody(world).Belongings.Outfit.Worn.Count, Is.EqualTo(4));
            Assert.That(InCustody(world).Belongings.Inventory.Items, Is.Empty);
            Assert.That(Outfit.SameGarments(world.Characters[Alice].Outfit, InCustody(world).Belongings.Outfit), Is.True);
        }

        [Test]
        public void WearingOneOfSeveral_LeavesTheRestInTheInventory()
        {
            WorldModel world = WorldWithInCustody(HeadGarment);
            InCustody(world).Belongings.Inventory.Add(HeadGarment, 2);

            Wear(world, HeadGarment);

            Assert.That(InCustody(world).Belongings.Inventory.Items.GetValueOrDefault(HeadGarment), Is.EqualTo(2));
            Assert.That(InCustody(world).Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(HeadGarment));
        }

        [Test]
        public void TakingOff_AddsToTheSameGarmentHeld()
        {
            WorldModel world = WorldWithInCustody(HeadGarment);
            InCustody(world).Belongings.Inventory.Add(HeadGarment, 2);
            Wear(world, HeadGarment);

            TakeOff(world, TestModels.HeadSlot);

            Assert.That(InCustody(world).Belongings.Inventory.Items.GetValueOrDefault(HeadGarment), Is.EqualTo(3));
        }

        [Test]
        public void WearingSomethingNotHeld_IsRefused()
        {
            WorldModel world = WorldWithInCustody();

            Assert.That(Wear(world, HeadGarment), Is.EqualTo(ActionResults.NotEnoughItems));
            Assert.That(InCustody(world).Belongings.Outfit.Worn, Is.Empty);
            Assert.That(world.Characters[Alice].Outfit.Worn, Is.Empty);
        }

        [Test]
        public void WearingSomethingThatIsNotClothing_IsRefused()
        {
            WorldModel world = WorldWithInCustody(TestModels.Produce);

            Assert.That(TestModels.ExecuteFrom(world, Alice, new WorldWearItem(TestModels.HeadSlot, TestModels.Produce)), Is.EqualTo(AppearanceResults.NotClothing));
            Assert.That(TestModels.ExecuteFrom(world, Alice, new WorldWearItem(TestModels.HeadSlot, ItemTypeId.FromString("no-such-item"))), Is.EqualTo(ActionResults.UnknownItemType));
            Assert.That(InCustody(world).Belongings.Inventory.Items.GetValueOrDefault(TestModels.Produce), Is.EqualTo(1));
        }

        [Test]
        public void WearingInTheWrongSlot_IsRefused()
        {
            WorldModel world = WorldWithInCustody(HeadGarment);

            Assert.That(TestModels.ExecuteFrom(world, Alice, new WorldWearItem(TestModels.FeetSlot, HeadGarment)), Is.EqualTo(AppearanceResults.WrongSlot));
            Assert.That(InCustody(world).Belongings.Outfit.Worn, Is.Empty);
        }

        [Test]
        public void TakingOffAnEmptyOrUnknownSlot_IsRefused()
        {
            WorldModel world = WorldWithInCustody();

            Assert.That(TakeOff(world, TestModels.HeadSlot), Is.EqualTo(AppearanceResults.NothingWorn));
            Assert.That(TakeOff(world, ClothingSlotId.FromString("no-such-slot")), Is.EqualTo(AppearanceResults.InvalidSlot));
            Assert.That(TakeOff(world, null), Is.EqualTo(AppearanceResults.InvalidSlot));
        }

        [Test]
        public void TakingOffIntoAFullInventory_IsRefused_AndSoIsASwapThatWouldOverflow()
        {
            WorldModel world = WorldWithInCustody(OtherHeadGarment, HeadGarment);
            Wear(world, HeadGarment);
            InCustody(world).Belongings.Inventory.Add(HeadGarment, Inventory.MaxCount);

            Assert.That(TakeOff(world, TestModels.HeadSlot), Is.EqualTo(ActionResults.InventoryFull));
            Assert.That(Wear(world, OtherHeadGarment), Is.EqualTo(ActionResults.InventoryFull), "the one coming off wouldn't fit");
            Assert.That(InCustody(world).Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(HeadGarment));
            Assert.That(InCustody(world).Belongings.Inventory.Items.GetValueOrDefault(OtherHeadGarment), Is.EqualTo(1));
        }

        [Test]
        public void AChangeOfClothes_OnTheServer_TheOwnersCopy_AndAnotherClients_Agrees_AndChangesTheOwnersBelongingsInCustodyOnly()
        {
            WorldModel world = WorldWithInCustody(HeadGarment, TopGarment);
            TestModels.StandAt(world, Bob, TestModels.OpenGroundTile(world));
            TestModels.PutInCustody(world, Bob);
            WorldModel alices = TestModels.OwnerCopyOf(world, Alice);
            WorldModel bobs   = TestModels.OwnerCopyOf(world, Bob);
            ClothesListener listener = new ClothesListener();
            alices.ClientListener = listener;

            foreach (WorldClientAction change in new WorldClientAction[] { new WorldWearItem(TestModels.HeadSlot, HeadGarment), new WorldWearItem(TestModels.TopSlot, TopGarment), new WorldTakeOffItem(TestModels.HeadSlot) })
            {
                Assert.That(TestModels.ExecuteFrom(world, Alice, change), Is.EqualTo(MetaActionResult.Success));
                WorldAction sent = TestModels.AsSent(change);
                Assert.That(TestModels.Execute(alices, sent), Is.EqualTo(MetaActionResult.Success));
                Assert.That(TestModels.Execute(bobs, sent), Is.EqualTo(MetaActionResult.Success));
            }

            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(bobs), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(alices.Custody.ByPlayer[Alice], MetaSerializationFlags.ComputeChecksum, alices.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(InCustody(world), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(bobs.Custody.ByPlayer.ContainsKey(Alice), Is.False);
            Assert.That(bobs.Characters[Alice].Outfit.Worn.GetValueOrDefault(TestModels.TopSlot), Is.EqualTo(TopGarment));
            Assert.That(listener.Changes, Is.EqualTo(new[] { (TestModels.HeadSlot, true), (TestModels.TopSlot, true), (TestModels.HeadSlot, true) }));
        }

        [Test]
        public void ARefusedChange_GoesBackToItsSenderOnly_WhoseCopyRefusesItAlike_AndHears()
        {
            WorldModel      world    = WorldWithInCustody();
            WorldModel      alices   = TestModels.OwnerCopyOf(world, Alice);
            ClothesListener listener = new ClothesListener();
            alices.ClientListener = listener;

            WorldWearItem wear = new WorldWearItem(TestModels.HeadSlot, HeadGarment);
            Assert.That(TestModels.ExecuteFrom(world, Alice, wear), Is.EqualTo(ActionResults.NotEnoughItems));
            Assert.That(TestModels.Execute(alices, TestModels.AsSent(wear)), Is.EqualTo(ActionResults.NotEnoughItems));

            Assert.That(listener.Changes, Is.EqualTo(new[] { (TestModels.HeadSlot, false) }));
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
        }

        sealed class ClothesListener : IWorldModelClientListener
        {
            public readonly List<(ClothingSlotId Slot, bool Ran)> Changes = new List<(ClothingSlotId, bool)>();
            public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }
            public void OnClothesChanged(EntityId playerId, ClothingSlotId slot, MetaActionResult result) => Changes.Add((slot, result.IsSuccess));
        }

        // ---- Changing clothes at home ----

        /// <summary>Creates Alice's player with nothing in the inventory or the outfit at home but one of each of <paramref name="items"/>.</summary>
        static PlayerModel PlayerHolding(params ItemTypeId[] items)
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            foreach (ItemTypeId item in items)
                player.Belongings.Inventory.Add(item, 1);
            return player;
        }

        static MetaActionResult WearAtHome(PlayerModel player, ItemTypeId item)
            => TestModels.Execute(player, new PlayerWearItem(TestModels.SlotOf(item, player.GameConfig), item));

        static MetaActionResult TakeOffAtHome(PlayerModel player, ClothingSlotId slot) => TestModels.Execute(player, new PlayerTakeOffItem(slot));

        [Test]
        public void WearingAtHome_MovesTheGarmentFromTheInventoryIntoItsSlot()
        {
            PlayerModel player = PlayerHolding(HeadGarment);

            Assert.That(WearAtHome(player, HeadGarment), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(HeadGarment));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(HeadGarment), Is.EqualTo(0));
        }

        [Test]
        public void TakingOffAtHome_MovesTheGarmentBackToTheInventory()
        {
            PlayerModel player = PlayerHolding(HeadGarment);
            WearAtHome(player, HeadGarment);

            Assert.That(TakeOffAtHome(player, TestModels.HeadSlot), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.Null);
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(HeadGarment), Is.EqualTo(1));
        }

        [Test]
        public void WearingAtHomeIntoAnOccupiedSlot_Swaps()
        {
            PlayerModel player = PlayerHolding(HeadGarment, OtherHeadGarment);
            WearAtHome(player, HeadGarment);

            Assert.That(WearAtHome(player, OtherHeadGarment), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(OtherHeadGarment));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(HeadGarment), Is.EqualTo(1), "the one taken off is back in the inventory");
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(OtherHeadGarment), Is.EqualTo(0));
        }

        /// <summary>A new player can take off the starter kit's clothes at home, and put them on again.</summary>
        [Test]
        public void ANewPlayer_CanTakeOffAndPutOnTheStarterClothes_AtHome()
        {
            PlayerModel player = TestModels.CreatePlayer(Alice);
            Outfit      kit    = MetaSerialization.CloneTagged(player.Belongings.Outfit, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig);
            ItemTypeId  hat    = kit.Worn.GetValueOrDefault(TestModels.HeadSlot);
            Assert.That(hat, Is.Not.Null, "the starter kit wears a hat");

            Assert.That(TakeOffAtHome(player, TestModels.HeadSlot), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(hat), Is.EqualTo(TestModels.Config.StarterKit[hat].Count));
            Assert.That(WearAtHome(player, hat), Is.EqualTo(MetaActionResult.Success));

            Assert.That(Outfit.SameGarments(player.Belongings.Outfit, kit), Is.True);
        }

        [Test]
        public void ChangingClothesAtHome_IsRefused_ForTheSameReasonsAsInAWorld()
        {
            PlayerModel player = PlayerHolding(HeadGarment, OtherHeadGarment, TestModels.Produce);
            WearAtHome(player, HeadGarment);
            Belongings before = MetaSerialization.CloneTagged(player.Belongings, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig);

            Assert.That(WearAtHome(player, TopGarment), Is.EqualTo(ActionResults.NotEnoughItems), "not held");
            Assert.That(TestModels.Execute(player, new PlayerWearItem(TestModels.HeadSlot, TestModels.Produce)), Is.EqualTo(AppearanceResults.NotClothing));
            Assert.That(TestModels.Execute(player, new PlayerWearItem(TestModels.HeadSlot, ItemTypeId.FromString("no-such-item"))), Is.EqualTo(ActionResults.UnknownItemType));
            Assert.That(TestModels.Execute(player, new PlayerWearItem(TestModels.FeetSlot, OtherHeadGarment)), Is.EqualTo(AppearanceResults.WrongSlot));
            Assert.That(TakeOffAtHome(player, TestModels.TopSlot), Is.EqualTo(AppearanceResults.NothingWorn));
            Assert.That(TakeOffAtHome(player, ClothingSlotId.FromString("no-such-slot")), Is.EqualTo(AppearanceResults.InvalidSlot));
            Assert.That(TakeOffAtHome(player, null), Is.EqualTo(AppearanceResults.InvalidSlot));
            Assert.That(TestModels.SameBelongings(player.Belongings, before), Is.True, "nothing changed");

            // A second of the garment worn is held, and wearing it in the same slot changes nothing.
            player.Belongings.Inventory.Add(HeadGarment, 1);
            Assert.That(WearAtHome(player, HeadGarment), Is.EqualTo(AppearanceResults.AlreadyWearing));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(HeadGarment), Is.EqualTo(1));
        }

        [Test]
        public void TakingOffAtHomeIntoAFullInventory_IsRefused_AndSoIsASwapThatWouldOverflow()
        {
            PlayerModel player = PlayerHolding(OtherHeadGarment, HeadGarment);
            WearAtHome(player, HeadGarment);
            player.Belongings.Inventory.Add(HeadGarment, Inventory.MaxCount);

            Assert.That(TakeOffAtHome(player, TestModels.HeadSlot), Is.EqualTo(ActionResults.InventoryFull));
            Assert.That(WearAtHome(player, OtherHeadGarment), Is.EqualTo(ActionResults.InventoryFull), "the one coming off wouldn't fit");
            Assert.That(player.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(HeadGarment));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(OtherHeadGarment), Is.EqualTo(1));
        }

        /// <summary>
        /// The client runs a change of clothes at home at once, and the server runs it later as the client sent it.
        /// The two copies change alike, and refuse alike.
        /// </summary>
        [Test]
        public void AChangeOfClothesAtHome_OnTheServerAndTheClient_Agrees()
        {
            PlayerModel server = PlayerHolding(HeadGarment, OtherHeadGarment, TopGarment);
            PlayerModel client = TestModels.ClientCopyOf(server);

            PlayerAction[] changes =
            {
                new PlayerWearItem(TestModels.HeadSlot, HeadGarment),
                new PlayerWearItem(TestModels.TopSlot, TopGarment),
                new PlayerWearItem(TestModels.HeadSlot, OtherHeadGarment),
                new PlayerTakeOffItem(TestModels.TopSlot),
                new PlayerTakeOffItem(TestModels.FeetSlot),
            };
            foreach (PlayerAction change in changes)
            {
                PlayerAction sent = MetaSerialization.CloneTagged(change, MetaSerializationFlags.SendOverNetwork, logicVersion: server.LogicVersion, resolver: TestModels.Config);
                Assert.That(TestModels.Execute(server, sent), Is.EqualTo(TestModels.Execute(client, change)), change.GetType().Name);
            }

            Assert.That(server.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(OtherHeadGarment));
            Assert.That(server.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.TopSlot), Is.Null);
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(server)));
        }

        /// <summary>
        /// While the player's belongings aren't all home, a change of clothes at home is refused on the server's and the client's copy
        /// alike, and changes nothing.
        /// This is so with the check-in on its way to the world, and with the world having accepted it.
        /// A garment that reaches home meanwhile, as one from a mail claimed meanwhile does, waits there, and can't be worn.
        /// Once the world has checked the belongings out, the player can change clothes at home again.
        /// </summary>
        [Test]
        public void ChangingClothesAtHome_IsRefused_WhileTheBelongingsAreAway_AndWorksAgainOnceTheyAreHome()
        {
            PlayerModel player = PlayerHolding(TopGarment);
            WearAtHome(player, TopGarment);
            WorldModel world = TestModels.CreateWorld();
            Assert.That(TestModels.Execute(player, TestModels.CheckInTo(world, Alice)), Is.EqualTo(MetaActionResult.Success));
            CheckIn checkIn = player.Custody.CheckIn;
            player.Belongings.Inventory.Add(HeadGarment, 1);

            void ExpectRefused(string when)
            {
                foreach ((string copy, PlayerModel model) in new[] { ("server", player), ("client", TestModels.ClientCopyOf(player)) })
                {
                    byte[] before = TestModels.Checksummed(model);
                    Assert.That(WearAtHome(model, HeadGarment), Is.EqualTo(ActionResults.BelongingsAway), $"{when}, {copy}: wearing");
                    Assert.That(TakeOffAtHome(model, TestModels.TopSlot), Is.EqualTo(ActionResults.BelongingsAway), $"{when}, {copy}: taking off");
                    Assert.That(TestModels.Checksummed(model), Is.EqualTo(before), $"{when}, {copy}: nothing changed");
                }
            }

            ExpectRefused("the check-in on its way");
            Assert.That(TestModels.WorldReceives(world, checkIn, hasPlace: true), Is.EqualTo(CheckInOutcome.Accepted));
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, CheckInOutcome.Accepted));
            ExpectRefused("in custody");

            TestModels.Execute(world, new WorldCheckOut(Alice));
            Assert.That(TestModels.Execute(player, new PlayerAcceptCheckOut(world.CheckOuts.Last())), Is.EqualTo(MetaActionResult.Success));
            Assert.That(WearAtHome(player, HeadGarment), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TakeOffAtHome(player, TestModels.TopSlot), Is.EqualTo(MetaActionResult.Success));
        }

        /// <summary>
        /// A check-in carries the belongings as they are when it runs, so a change of clothes at home made before it goes into the
        /// world: the belongings in custody have the new outfit, and the character arrives wearing it.
        /// </summary>
        [Test]
        public void AChangeOfClothesAtHome_GoesIntoTheWorld_WithTheCheckInAfterIt()
        {
            PlayerModel player = TestModels.CreatePlayer(Alice);
            player.Belongings.Inventory.Add(OtherHeadGarment, 1);
            Assert.That(WearAtHome(player, OtherHeadGarment), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TakeOffAtHome(player, TestModels.FeetSlot), Is.EqualTo(MetaActionResult.Success));
            Outfit changed = MetaSerialization.CloneTagged(player.Belongings.Outfit, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig);

            WorldModel world = TestModels.CreateWorld();
            TestModels.Execute(player, TestModels.CheckInTo(world, Alice));
            Assert.That(TestModels.WorldReceives(world, player.Custody.CheckIn, hasPlace: true), Is.EqualTo(CheckInOutcome.Accepted));
            TestModels.Execute(world, new WorldPlayerArrived(Alice, player.PlayerName, MetaSerialization.CloneTagged(InCustody(world).Belongings.Outfit, MetaSerializationFlags.IncludeAll, world.LogicVersion, world.GameConfig)));

            Assert.That(Outfit.SameGarments(InCustody(world).Belongings.Outfit, changed), Is.True, "in custody");
            Assert.That(Outfit.SameGarments(world.Characters[Alice].Outfit, changed), Is.True, "on the character");
            Assert.That(world.Characters[Alice].Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(OtherHeadGarment));
            Assert.That(world.Characters[Alice].Outfit.Worn.GetValueOrDefault(TestModels.FeetSlot), Is.Null);
        }

        // ---- Worn garments are out of reach ----

        [Test]
        public void AWornGarment_IsNotInTheInventory_SoItCanNotBeDroppedOrTraded()
        {
            WorldModel world = WorldWithInCustody(HeadGarment);
            TestModels.StandAt(world, Bob, TestModels.OpenGroundTile(world));
            Wear(world, HeadGarment);

            Assert.That(TestModels.ExecuteFrom(world, Alice, new WorldDropItems(HeadGarment, 1)), Is.EqualTo(ActionResults.NotEnoughItems));
            TestModels.ExecuteFrom(world, Alice, new WorldProposeTrade(Bob));
            Trade trade = world.Trades.TryGetTradeOf(Alice);
            TestModels.ExecuteFrom(world, Bob, new WorldRespondToTrade(trade.Id, accept: true));
            Assert.That(TestModels.ExecuteFrom(world, Alice, new WorldSetTradeGoods(trade.Id, new ItemBundle(new MetaDictionary<ItemTypeId, int> { [HeadGarment] = 1 }))), Is.EqualTo(ActionResults.NotEnoughItems));
            Assert.That(InCustody(world).Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(HeadGarment));
        }

        [Test]
        public void ASecondOfAWornGarment_CanStillBeDropped()
        {
            WorldModel world = WorldWithInCustody();
            InCustody(world).Belongings.Inventory.Add(HeadGarment, 2);
            Wear(world, HeadGarment);

            Assert.That(TestModels.ExecuteFrom(world, Alice, new WorldDropItems(HeadGarment, 2)), Is.EqualTo(ActionResults.NotEnoughItems), "only one is held");
            Assert.That(TestModels.ExecuteFrom(world, Alice, new WorldDropItems(HeadGarment, 1)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(InCustody(world).Belongings.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(HeadGarment), "the worn one stays on");
        }

        // ---- The starter kit ----

        [Test]
        public void ANewPlayer_StartsWearingTheStarterClothes()
        {
            PlayerModel      player = TestModels.CreatePlayer(Alice);
            SharedGameConfig config = TestModels.Config;
            List<StarterKitItem> worn = config.StarterKit.Values.Where(kit => kit.Wear).ToList();

            // Each starter kit row that is marked to be worn puts one garment in its slot, and the rest of the row's count in the
            // inventory.
            Assert.That(worn, Is.Not.Empty);
            foreach (StarterKitItem kit in worn)
            {
                Assert.That(player.Belongings.Outfit.Worn.GetValueOrDefault(TestModels.SlotOf(kit.ConfigKey, config)), Is.EqualTo(kit.ConfigKey), kit.ConfigKey.ToString());
                Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(kit.ConfigKey), Is.EqualTo(kit.Count - 1), $"{kit.ConfigKey}: one worn, not held");
            }
            Assert.That(player.Belongings.Outfit.Worn.Count, Is.EqualTo(worn.Count));
        }

        // ---- Saved and sent ----

        [Test]
        public void TheOutfitAtHome_IsSaved_AndSentToTheClient()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            player.Belongings.Outfit.Worn[TestModels.TopSlot] = TopGarment;
            player.Belongings.Outfit.Worn[TestModels.FeetSlot] = FeetGarment;

            PlayerModel restored = TestModels.RestorePlayer(TestModels.Save(player));
            Assert.That(Outfit.SameGarments(restored.Belongings.Outfit, player.Belongings.Outfit), Is.True, "saved");

            PlayerModel client = TestModels.ClientCopyOf(player);
            Assert.That(Outfit.SameGarments(client.Belongings.Outfit, player.Belongings.Outfit), Is.True, "sent");
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(player)));
        }

        // ---- The world ----

        static Outfit OutfitOf(params (ClothingSlotId Slot, ItemTypeId Item)[] worn)
        {
            Outfit outfit = new Outfit();
            foreach ((ClothingSlotId slot, ItemTypeId item) in worn)
                outfit.Worn[slot] = item;
            return outfit;
        }

        [Test]
        public void ACharacter_ArrivesInTheOutfitItsArrivalCarries()
        {
            WorldModel world = TestModels.CreateWorld();

            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", OutfitOf((TestModels.HeadSlot, OtherHeadGarment), (TestModels.FeetSlot, FeetGarment))));
            TestModels.Execute(world, new WorldPlayerArrived(Bob, "Bob", new Outfit()));

            Assert.That(world.Characters[Alice].Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(OtherHeadGarment));
            Assert.That(world.Characters[Alice].Outfit.Worn.GetValueOrDefault(TestModels.FeetSlot), Is.EqualTo(FeetGarment));
            Assert.That(world.Characters[Bob].Outfit.Worn, Is.Empty, "no outfit is the plain base character");
        }

        [Test]
        public void TheWorldsOutfit_IsACopy_ThatTheSenderCanNotChangeLater()
        {
            WorldModel world  = TestModels.CreateWorld();
            Outfit     outfit = OutfitOf((TestModels.HeadSlot, HeadGarment));
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", outfit));

            outfit.Worn[TestModels.HeadSlot] = OtherHeadGarment;

            Assert.That(world.Characters[Alice].Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(HeadGarment));
        }

        [Test]
        public void ACharactersOutfit_IsSentToClients_ButNeverSaved()
        {
            WorldModel world = TestModels.CreateWorld();
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", OutfitOf((TestModels.HeadSlot, HeadGarment))));

            WorldModel client = TestModels.ClientCopyOf(world);
            Assert.That(client.Characters[Alice].Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(HeadGarment));
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(world)), "a joining client starts in step");

            WorldModel restored = TestModels.RestoreWorld(TestModels.Save(world), world.CurrentTime);
            Assert.That(restored.Characters, Is.Empty, "characters, and their outfits, aren't saved");
        }

        // ---- Arriving in the outfit in custody ----

        /// <summary>
        /// This follows a join as the world's actor handles it: the world accepts the player's check-in, and the player's character
        /// arrives wearing the outfit in the belongings in custody, which is the outfit that the player had on at home.
        /// </summary>
        [Test]
        public void ACharacter_ArrivesInTheOutfitOfItsBelongingsInCustody()
        {
            PlayerModel  player = TestModels.CreatePlayer(Alice);
            WorldModel   world  = TestModels.CreateWorld();
            CustodyToken token  = world.Custody.NewToken(Alice, world.EntityId);
            Outfit       atHome = MetaSerialization.CloneTagged(player.Belongings.Outfit, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig);
            CustodyRules.AcceptCheckIn(world, new CheckIn(token, player.TakeBelongings()));

            TestModels.Execute(world, new WorldPlayerArrived(Alice, player.PlayerName, MetaSerialization.CloneTagged(InCustody(world).Belongings.Outfit, MetaSerializationFlags.IncludeAll, world.LogicVersion, world.GameConfig)));

            Assert.That(Outfit.SameGarments(world.Characters[Alice].Outfit, atHome), Is.True);
            Assert.That(world.Characters[Alice].Outfit.Worn, Is.Not.Empty, "the starter clothes");
        }

        /// <summary>
        /// The art lists each slot where a garment is worn, with the garment's art, in the config's slot order whatever order the
        /// garments were put on in.
        /// </summary>
        [Test]
        public void ClothingArt_MapsEachSlotToTheGarmentsArt()
        {
            List<(ClothingSlotId Slot, string Art)> art = OutfitOf((TestModels.FeetSlot, FeetGarment), (TestModels.HeadSlot, HeadGarment)).GetArt(TestModels.Config);

            Assert.That(art, Is.EqualTo(new[] { (TestModels.HeadSlot, TestModels.Config.Items[HeadGarment].ClothingArt), (TestModels.FeetSlot, TestModels.Config.Items[FeetGarment].ClothingArt) }));
            Assert.That(art[0].Art, Is.Not.Null.And.Not.Empty, "a garment has its art");
            Assert.That(new Outfit().GetArt(TestModels.Config), Is.Empty);
        }
    }
}
