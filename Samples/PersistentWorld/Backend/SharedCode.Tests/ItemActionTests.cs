using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of items, on the player's side and on the world's side:
    /// <list type="bullet">
    /// <item>On the player's side: the inventory, the starter kit, the development grant, and the player's side of the check-in.</item>
    /// <item>On the world's side: dropping items from the player's belongings (which the world has in custody while the player is in
    /// it), where a drop lands as a "ground stack", who may pick a stack up, and when stacks expire.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    public class ItemActionTests
    {
        static readonly EntityId   Alice  = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId   Bob    = EntityId.Create(EntityKindCore.Player, 2);
        static readonly EntityId   Carol  = EntityId.Create(EntityKindCore.Player, 3);
        static ItemTypeId Seeds   => TestModels.Seed;
        static ItemTypeId Produce => TestModels.Produce;
        static ItemTypeId Coin    => TestModels.Coin;

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        static IntVector2 V(int x, int y) => new IntVector2(x, y);

        #region Inventory

        [Test]
        public void Inventory_AddsAndRemoves_AndNeverGoesNegative()
        {
            Inventory inventory = new Inventory();
            inventory.Add(Produce, 3);
            inventory.Remove(Produce, 2);
            Assert.That(inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(1));

            Assert.Throws<InvalidOperationException>(() => inventory.Remove(Produce, 2));
            Assert.That(inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(1), "a failed removal takes nothing");
            Assert.Throws<ArgumentOutOfRangeException>(() => inventory.Add(Produce, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => inventory.Remove(Produce, -1));

            inventory.Remove(Produce, 1);
            Assert.That(inventory.Items.ContainsKey(Produce), Is.False, "a type whose count reaches zero is gone");
        }

        [Test]
        public void Coins_AreTheInventorysCountOfTheCoinType()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            Assert.That(TestModels.Config.CoinType?.Id, Is.EqualTo(Coin));
            Assert.That(player.GetCoins(), Is.EqualTo(0));

            player.Belongings.Inventory.Add(Coin, 5);
            player.Belongings.Inventory.Add(Produce, 2);
            Assert.That(player.GetCoins(), Is.EqualTo(5));

            Assert.Throws<InvalidOperationException>(() => player.Belongings.Inventory.Remove(Coin, 6), "coins never go below zero, like any item");
            player.Belongings.Inventory.Remove(Coin, 5);
            Assert.That(player.GetCoins(), Is.EqualTo(0));
            Assert.That(player.Belongings.Inventory.Items.ContainsKey(Coin), Is.False);
        }

        [Test]
        public void Inventory_Bundles_AreAllOrNothing()
        {
            Inventory  inventory = new Inventory();
            inventory.Add(Produce, 2);
            inventory.Add(Coin, 10);
            ItemBundle tooMuch   = new ItemBundle(new MetaDictionary<ItemTypeId, int> { [Produce] = 1, [Coin] = 5, [Seeds] = 1 });

            Assert.That(inventory.HasAll(tooMuch), Is.False);
            Assert.Throws<InvalidOperationException>(() => inventory.RemoveAll(tooMuch));
            Assert.That(inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(2), "nothing was taken");
            Assert.That(inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(10));

            foreach ((ItemTypeId type, int count) in tooMuch.Items)
                inventory.Add(type, count);
            inventory.RemoveAll(tooMuch);
            Assert.That(inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(2));
            Assert.That(inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(10));
        }

        #endregion

        #region The starter kit, and the development grant

        [Test]
        public void NewPlayer_GetsTheStarterKit()
        {
            PlayerModel      player = TestModels.CreatePlayer(Alice);
            SharedGameConfig config = TestModels.Config;

            Assert.That(config.StarterKit.Count, Is.GreaterThan(0));
            int numHeld = 0;
            foreach ((ItemTypeId type, StarterKitItem kitItem) in config.StarterKit)
            {
                // For a row that the player wears, one item is worn and the rest are in the inventory.
                // AppearanceTests covers the outfit itself.
                int held = kitItem.Wear ? kitItem.Count - 1 : kitItem.Count;
                Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(type), Is.EqualTo(held), type.ToString());
                if (held > 0)
                    numHeld++;
            }
            Assert.That(player.Belongings.Inventory.Items.Count, Is.EqualTo(numHeld));
            Assert.That(player.GetCoins(), Is.EqualTo(config.StarterKit[TestModels.Coin].Count), "the kit's coins are a row of it");
        }

        [Test]
        public void DevGrant_GivesItems_CoinsLikeAnyOther()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);

            Assert.That(TestModels.Execute(player, new PlayerDevGrantItems(Produce, 4)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(player, new PlayerDevGrantItems(Coin, 7)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(player, new PlayerDevGrantItems(Coin, 3)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(4));
            Assert.That(player.GetCoins(), Is.EqualTo(10));
        }

        [Test]
        public void DevGrant_RefusesNonsense()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);

            Assert.That(TestModels.Execute(player, new PlayerDevGrantItems(ItemTypeId.FromString("no-such-item"), 1)), Is.EqualTo(ActionResults.UnknownItemType));
            Assert.That(TestModels.Execute(player, new PlayerDevGrantItems(null, 1)), Is.EqualTo(ActionResults.UnknownItemType));
            Assert.That(TestModels.Execute(player, new PlayerDevGrantItems(Produce, 0)), Is.EqualTo(ActionResults.InvalidItemCount));
            Assert.That(TestModels.Execute(player, new PlayerDevGrantItems(Coin, -1)), Is.EqualTo(ActionResults.InvalidItemCount));
            Assert.That(TestModels.Execute(player, new PlayerDevGrantItems(Produce, PlayerDevGrantItems.MaxGrant + 1)), Is.EqualTo(ActionResults.InvalidItemCount));
            Assert.That(player.Belongings.Inventory.Items, Is.Empty);
        }

        [Test]
        public void DevGrant_IsDevelopmentOnly()
        {
            Assert.That(typeof(PlayerDevGrantItems).GetCustomAttributes(typeof(DevelopmentOnlyActionAttribute), inherit: false), Is.Not.Empty);
        }

        #endregion

        #region The check-in, as the player's model runs it

        /// <summary>Creates a player with nothing at home but <paramref name="seeds"/> seeds.</summary>
        static PlayerModel PlayerWithSeeds(int seeds)
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            if (seeds > 0)
                player.Belongings.Inventory.Add(Seeds, seeds);
            return player;
        }

        [Test]
        public void ACheckIn_TakesWhatIsHomeIntoTheCheckIn_UnderTheTokenTheWorldMadeForTheJoin()
        {
            PlayerModel   player = PlayerWithSeeds(5);
            PlayerCheckIn action = TestModels.CheckInTo(TestModels.CreateWorld(), Alice);

            MetaActionResult result = TestModels.Execute(player, action);

            Assert.That(result, Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.Belongings.Inventory.Items, Is.Empty);
            CheckIn checkIn = player.Custody.CheckIn;
            Assert.That(checkIn.WorldId, Is.EqualTo(TestModels.WorldId));
            Assert.That(checkIn.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5));
            Assert.That(checkIn.PlayerId, Is.EqualTo(Alice));
            Assert.That(checkIn.Token, Is.EqualTo(action.Token));
            Assert.That(player.Custody.Token, Is.EqualTo(action.Token));
        }

        [Test]
        public void ACheckIn_WhileTheBelongingsAreAway_IsRefused_AndChangesNothing()
        {
            PlayerModel player = PlayerWithSeeds(5);
            WorldModel  world  = TestModels.CreateWorld();
            TestModels.Execute(player, TestModels.CheckInTo(world, Alice));
            CheckIn first = player.Custody.CheckIn;
            player.Belongings.Inventory.Add(Seeds, 2); // These items reached home in the meantime.

            Assert.That(TestModels.Execute(player, TestModels.CheckInTo(world, Alice)), Is.EqualTo(ActionResults.BelongingsAway));
            Assert.That(player.Custody.CheckIn, Is.SameAs(first));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(2));
        }

        [Test]
        public void ACheckIn_ToSomethingThatIsntAWorld_IsRefused_AndChangesNothing()
        {
            PlayerModel  player = PlayerWithSeeds(2);
            CustodyToken token  = TestModels.CreateWorld().Custody.NewToken(Alice, Alice);

            Assert.That(TestModels.Execute(player, new PlayerCheckIn(worldName: null, token)), Is.EqualTo(ActionResults.InvalidWorldId));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(2));
            Assert.That(player.Custody.CheckIn, Is.Null);
            Assert.That(player.Custody.IsHome, Is.True);
        }

        /// <summary>
        /// A check-in carries the custody token that the world made for the player's join.
        /// One under a token of another player, or under no token at all, is refused, and changes nothing.
        /// </summary>
        [Test]
        public void ACheckIn_UnderATokenNotOfThePlayer_IsRefused_AndChangesNothing()
        {
            PlayerModel player = PlayerWithSeeds(2);
            WorldModel  world  = TestModels.CreateWorld();

            Assert.That(TestModels.Execute(player, TestModels.CheckInTo(world, Bob)), Is.EqualTo(ActionResults.InvalidCustodyToken), "another player's");
            Assert.That(TestModels.Execute(player, new PlayerCheckIn(worldName: null, token: null)), Is.EqualTo(ActionResults.InvalidCustodyToken), "none");
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(2));
            Assert.That(player.Custody.CheckIn, Is.Null);
            Assert.That(player.Custody.IsHome, Is.True);
        }

        [Test]
        public void Resolve_OfAnAcceptedCheckIn_EndsIt_AndOfARejectedOne_BringsItHome()
        {
            WorldModel  world    = TestModels.CreateWorld();
            PlayerModel accepted = PlayerWithSeeds(2);
            TestModels.Execute(accepted, TestModels.CheckInTo(world, Alice));
            CustodyToken acceptedToken = accepted.Custody.CheckIn.Token;
            PlayerModel  rejected      = PlayerWithSeeds(2);
            TestModels.Execute(rejected, TestModels.CheckInTo(world, Alice));
            CustodyToken rejectedToken = rejected.Custody.CheckIn.Token;

            Assert.That(TestModels.Execute(accepted, new PlayerResolveCheckIn(acceptedToken, CheckInOutcome.Accepted)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(rejected, new PlayerResolveCheckIn(rejectedToken, CheckInOutcome.NoPlaceInWorld)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(rejected, new PlayerResolveCheckIn(rejectedToken, CheckInOutcome.NoPlaceInWorld)), Is.EqualTo(ActionResults.CheckInNotPending), "a second answer changes nothing");

            Assert.That((accepted.Belongings.Inventory.Items.Count, accepted.Custody.CheckIn == null, accepted.Custody.IsHome), Is.EqualTo((0, true, false)), "in the world's custody");
            Assert.That((rejected.Belongings.Inventory.Items.GetValueOrDefault(Seeds), rejected.Custody.CheckIn == null, rejected.Custody.IsHome), Is.EqualTo((2, true, true)), "home again, once");
        }

        [Test]
        public void PlayersInventoryAndCheckIn_AreSaved_AndSentToTheClient()
        {
            PlayerModel player = PlayerWithSeeds(0);
            player.Belongings.Inventory.Add(Coin, 9);
            TestModels.Execute(player, TestModels.CheckInTo(TestModels.CreateWorld(), Alice));
            player.Belongings.Inventory.Add(Seeds, 3);

            PlayerModel saved  = TestModels.RestorePlayer(TestModels.Save(player));
            PlayerModel client = TestModels.ClientCopyOf(player);

            Assert.That(saved.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(3));
            Assert.That(saved.Custody.CheckIn, Is.Not.Null);

            Assert.That(client.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(3));
            Assert.That(client.Custody.CheckIn, Is.Not.Null, "the client runs the actions that read it");
        }

        [Test]
        public void ACheckInThatComesHome_IntoAnInventoryFilledMeanwhile_FillsItUpToTheMaximum()
        {
            PlayerModel player = PlayerWithSeeds(5);
            TestModels.Execute(player, TestModels.CheckInTo(TestModels.CreateWorld(), Alice));
            player.Belongings.Inventory.Add(Seeds, Inventory.MaxCount - 2);
            CustodyToken token = player.Custody.CheckIn.Token;

            Assert.That(TestModels.Execute(player, new PlayerResolveCheckIn(token, CheckInOutcome.NoPlaceInWorld)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(Inventory.MaxCount));
            Assert.That(player.Custody.CheckIn, Is.Null);
        }

        [Test]
        public void AStaleAnswer_ToAPendingCheckIn_GivesNothingBack()
        {
            PlayerModel player = PlayerWithSeeds(2);
            TestModels.Execute(player, TestModels.CheckInTo(TestModels.CreateWorld(), Alice));
            CustodyToken token = player.Custody.CheckIn.Token;

            TestModels.Execute(player, new PlayerResolveCheckIn(token, CheckInOutcome.Stale));

            Assert.That(player.Belongings.Inventory.Items, Is.Empty);
            Assert.That(player.Custody.CheckIn, Is.Null);
        }

        #endregion

        #region Where a drop lands

        /// <summary>
        /// Runs a drop from the player's inventory in custody, as the server runs a drop that a client sent: the server fills in the
        /// sender, and then the action runs.
        /// </summary>
        static MetaActionResult Drop(WorldModel world, EntityId playerId, ItemTypeId type, int count)
            => TestModels.ExecuteFrom(world, playerId, new WorldDropItems(type, count));

        [Test]
        public void ADrop_LandsOnTheCharactersTile_AsAStackThatRemembersWhoAndWhen_AndLeavesTheInventoryInCustody()
        {
            WorldModel              world    = TestModels.CreateWorld();
            RecordingClientListener listener = new RecordingClientListener();
            world.ClientListener = listener;
            IntVector2 tile = TestModels.OpenGroundTile(world);
            TestModels.StandAt(world, Alice, tile);
            TestModels.PutInCustody(world, Alice, (Seeds, 5));

            Assert.That(Drop(world, Alice, Seeds, 3), Is.EqualTo(MetaActionResult.Success));

            GroundItem stack = world.GroundItems.Values.Single();
            Assert.That(stack.Type, Is.EqualTo(Seeds));
            Assert.That(stack.Count, Is.EqualTo(3));
            Assert.That(stack.Tile, Is.EqualTo(tile));
            Assert.That(stack.DroppedBy, Is.EqualTo(Alice));
            Assert.That(stack.ExpiryCountsFrom, Is.EqualTo(world.CurrentTime), "the expiry timer starts at the drop");
            Assert.That(world.Custody.ByPlayer[Alice].Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(2));
            Assert.That(world.CheckOuts, Is.Empty, "no check-out: the world's next save holds the change");
            Assert.That(listener.Dropped.Single(), Is.EqualTo((Alice, stack.Id)));
        }

        [Test]
        public void SeveralDrops_OnOneTile_AreSeparateStacks()
        {
            WorldModel world = TestModels.CreateWorld();
            IntVector2 tile  = TestModels.OpenGroundTile(world);
            TestModels.StandAt(world, Alice, tile);
            TestModels.PutInCustody(world, Alice, (Seeds, 5));

            Drop(world, Alice, Seeds, 1);
            Drop(world, Alice, Seeds, 2);

            List<GroundItem> stacks = world.GetGroundItemsAt(tile, world.CurrentTime);
            Assert.That(stacks.Select(s => s.Count), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(stacks[0].Id, Is.Not.EqualTo(stacks[1].Id));
        }

        [Test]
        public void ADropMidStep_LandsOnTheTileBeingSteppedOnto()
        {
            WorldModel     world     = TestModels.CreateWorld();
            IntVector2     start     = TestModels.OpenGroundTile(world);
            WorldCharacter character = TestModels.StandAt(world, Alice, start);
            TestModels.PutInCustody(world, Alice, (Seeds, 1));
            IntVector2     next      = new[] { V(0, -1), V(1, 0), V(0, 1), V(-1, 0) }
                .Select(offset => start + offset)
                .First(t => world.Layout.IsWalkable(t));
            character.Route = new CharacterRoute(new List<IntVector2> { start, next }, world.CurrentTime - MetaDuration.FromMilliseconds(50));

            Drop(world, Alice, Seeds, 1);

            Assert.That(world.GroundItems.Values.Single().Tile, Is.EqualTo(next));
        }

        [Test]
        public void ADrop_IsRefused_WithoutRoom_OrWithAnUnknownItem_OrABadCount_AndTheClientHears()
        {
            WorldModel              world    = TestModels.CreateWorld();
            RecordingClientListener listener = new RecordingClientListener();
            world.ClientListener = listener;
            TestModels.PutInCustody(world, Alice, (Seeds, 5));
            TestModels.StandAt(world, Alice, TestModels.OpenGroundTile(world));
            Assert.That(Drop(world, Alice, ItemTypeId.FromString("no-such-item"), 1), Is.EqualTo(ActionResults.UnknownItemType));
            Assert.That(Drop(world, Alice, Seeds, 0), Is.EqualTo(ActionResults.InvalidItemCount));
            Assert.That(Drop(world, Alice, Seeds, 6), Is.EqualTo(ActionResults.NotEnoughItems));
            Assert.That(Drop(world, Alice, Produce, 1), Is.EqualTo(ActionResults.NotEnoughItems));

            for (int ndx = world.GroundItems.Count; ndx < TestModels.Config.Global.MaxGroundItemsPerWorld; ndx++)
                world.AddGroundItem(Produce, 1, TestModels.OpenGroundTile(world), Bob, world.CurrentTime);
            Assert.That(Drop(world, Alice, Seeds, 1), Is.EqualTo(ActionResults.NoRoomOnGround));

            Assert.That(world.GroundItems.Values.Count(item => item.Type == Seeds), Is.EqualTo(0));
            Assert.That(world.Custody.ByPlayer[Alice].Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(5), "nothing left the inventory");
            Assert.That(listener.RefusedDrops.Select(refusal => refusal.Item4), Is.EqualTo(new[]
            {
                ActionResults.UnknownItemType, ActionResults.InvalidItemCount, ActionResults.NotEnoughItems, ActionResults.NotEnoughItems,
                ActionResults.NoRoomOnGround,
            }));
        }

        [Test]
        public void AWornGarment_IsNotInTheInventory_SoItCantBeDropped()
        {
            WorldModel world = TestModels.CreateWorld();
            TestModels.StandAt(world, Alice, TestModels.OpenGroundTile(world));
            BelongingsInCustody inCustody = TestModels.PutInCustody(world, Alice);
            ItemTypeId          hat       = TestModels.GarmentFor(TestModels.HeadSlot);
            inCustody.Belongings.Outfit.Worn[TestModels.HeadSlot] = hat;

            Assert.That(Drop(world, Alice, hat, 1), Is.EqualTo(ActionResults.NotEnoughItems));
        }

        [Test]
        public void ADrop_HasTheSameVisibleEffectOnEveryClient_AndOnlyTheOwnersInventoryChanges()
        {
            WorldModel world = TestModels.CreateWorld();
            TestModels.StandAt(world, Alice, TestModels.OpenGroundTile(world));
            TestModels.PutInCustody(world, Alice, (Seeds, 2));
            WorldModel alices = TestModels.OwnerCopyOf(world, Alice);
            WorldModel bobs   = TestModels.OwnerCopyOf(world, Bob);
            WorldDropItems drop = new WorldDropItems(Seeds, 2);

            Assert.That(TestModels.ExecuteFrom(world, Alice, drop), Is.EqualTo(MetaActionResult.Success));
            TestModels.Execute(alices, TestModels.AsSent(drop));
            TestModels.Execute(bobs, TestModels.AsSent(drop));

            Assert.That(bobs.GroundItems.Values.Select(s => (s.Id, s.Count, s.Tile)), Is.EqualTo(world.GroundItems.Values.Select(s => (s.Id, s.Count, s.Tile))));
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(bobs), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(alices.Custody.ByPlayer[Alice].Belongings.Inventory.Items, Is.Empty);
            Assert.That(bobs.Custody.ByPlayer, Is.Empty);
        }

        [Test]
        public void DevGrant_RefusesWhatWouldOverflowTheInventory()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            player.Belongings.Inventory.Add(Produce, Inventory.MaxCount - 1);

            Assert.That(TestModels.Execute(player, new PlayerDevGrantItems(Produce, 2)), Is.EqualTo(ActionResults.InventoryFull));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(Inventory.MaxCount - 1));
            Assert.Throws<InvalidOperationException>(() => player.Belongings.Inventory.Add(Produce, 2));
        }

        [Test]
        public void GroundItemsAndBelongingsInCustody_AreSaved_WithTheWorld()
        {
            WorldModel world = TestModels.CreateWorld();
            world.AddGroundItem(Seeds, 3, TestModels.OpenGroundTile(world), Alice, world.CurrentTime);
            TestModels.PutInCustody(world, Bob, (Produce, 4));

            WorldModel restored = TestModels.RestoreWorld(TestModels.Save(world), world.CurrentTime);

            Assert.That(restored.GroundItems.Values.Single().Count, Is.EqualTo(3));
            Assert.That(restored.NextGroundItemId, Is.EqualTo(world.NextGroundItemId));
            Assert.That(restored.Custody.ByPlayer[Bob].Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(4));
        }

        #endregion

        #region Picking up

        static MetaActionResult PickUp(WorldModel world, EntityId playerId, int groundItemId)
        {
            WorldPickUpItem pickUp = new WorldPickUpItem(groundItemId);
            Assert.That(pickUp.ValidateOnServer(world, playerId), Is.True);
            return TestModels.Execute(world, pickUp);
        }

        [Test]
        public void OnOpenGround_AnyoneCanPickUp_TheWholeStack_IntoTheirInventoryInCustody()
        {
            WorldModel              world    = TestModels.CreateWorld();
            RecordingClientListener listener = new RecordingClientListener();
            world.ClientListener = listener;
            IntVector2 tile  = TestModels.OpenGroundTile(world);
            GroundItem stack = world.AddGroundItem(Seeds, 4, tile, Alice, world.CurrentTime);
            TestModels.StandAt(world, Bob, tile);
            TestModels.PutInCustody(world, Bob);

            Assert.That(PickUp(world, Bob, stack.Id), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.GroundItems, Is.Empty);
            Assert.That(world.Custody.ByPlayer[Bob].Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(4));
            Assert.That(world.CheckOuts, Is.Empty, "no check-out: the world's next save holds the change");
            Assert.That(listener.PickedUp.Single(), Is.EqualTo((Bob, stack.Id)));
        }

        [Test]
        public void Coins_AreDropped_AndPickedUp_LikeAnyItem()
        {
            WorldModel world = TestModels.CreateWorld();
            IntVector2 tile  = TestModels.OpenGroundTile(world);
            TestModels.StandAt(world, Alice, tile);
            TestModels.StandAt(world, Bob, tile);
            TestModels.PutInCustody(world, Alice, (Coin, 20));
            TestModels.PutInCustody(world, Bob, (Coin, 3));

            // Alice drops 7 of her coins on her tile, and Bob picks them up.
            Assert.That(Drop(world, Alice, Coin, 7), Is.EqualTo(MetaActionResult.Success));
            GroundItem stack = world.GroundItems.Values.Single();
            Assert.That((stack.Type, stack.Count, stack.Tile), Is.EqualTo((Coin, 7, tile)));
            Assert.That(PickUp(world, Bob, stack.Id), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.GroundItems, Is.Empty);
            Assert.That(world.Custody.ByPlayer[Bob].Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(10));
            Assert.That(world.Custody.ByPlayer[Alice].Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(13));
        }

        [Test]
        public void PickUp_ReachesTheOwnTileAndTheEightAround_AndNoFurther()
        {
            WorldModel world  = TestModels.CreateWorld();
            IntVector2 centre = TestModels.OpenGroundTile(world);
            TestModels.StandAt(world, Bob, centre);
            TestModels.PutInCustody(world, Bob);
            GroundItem near = world.AddGroundItem(Seeds, 1, centre + V(1, 1), Alice, world.CurrentTime);
            GroundItem far  = world.AddGroundItem(Seeds, 1, centre + V(2, 0), Alice, world.CurrentTime);

            Assert.That(PickUp(world, Bob, far.Id), Is.EqualTo(ActionResults.GroundItemOutOfReach));
            Assert.That(PickUp(world, Bob, near.Id), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.GroundItems.Keys, Is.EqualTo(new[] { far.Id }));
        }

        [Test]
        public void OnAnOwnedAllotment_OnlyTheDropperAndTheOwnerCanPickUp()
        {
            WorldModel world = TestModels.CreateWorld();
            IntVector2 tile  = TestModels.AllotmentTile(world, TestModels.Allotment(0));
            TestModels.GiveAllotment(world, Carol, TestModels.Allotment(0));
            GroundItem first  = world.AddGroundItem(Seeds, 2, tile, Alice, world.CurrentTime);
            GroundItem second = world.AddGroundItem(Seeds, 1, tile, Alice, world.CurrentTime);
            foreach (EntityId player in new[] { Alice, Bob, Carol })
            {
                TestModels.StandAt(world, player, tile);
                TestModels.PutInCustody(world, player);
            }

            Assert.That(PickUp(world, Bob, first.Id), Is.EqualTo(ActionResults.GroundItemNotYours));
            Assert.That(PickUp(world, Alice, first.Id), Is.EqualTo(MetaActionResult.Success), "the dropper");
            Assert.That(PickUp(world, Carol, second.Id), Is.EqualTo(MetaActionResult.Success), "the owner");
        }

        [Test]
        public void OnAVacantAllotment_AnyoneCanPickUp_AsOnOpenGround()
        {
            WorldModel world = TestModels.CreateWorld();
            IntVector2 tile  = TestModels.AllotmentTile(world, TestModels.Allotment(0));
            GroundItem stack = world.AddGroundItem(Seeds, 2, tile, Alice, world.CurrentTime);
            TestModels.StandAt(world, Bob, tile);
            TestModels.PutInCustody(world, Bob);
            Assert.That(world.TryGetAllotmentOwner(TestModels.Allotment(0)), Is.EqualTo(EntityId.None));

            Assert.That(PickUp(world, Bob, stack.Id), Is.EqualTo(MetaActionResult.Success));
        }

        [Test]
        public void PickUpRule_AsksTheAllotmentsOwner()
        {
            WorldModel world = TestModels.CreateWorld();
            GroundItem onAllotment = world.AddGroundItem(Seeds, 2, TestModels.AllotmentTile(world, TestModels.Allotment(0)), Alice, world.CurrentTime);
            GroundItem onGrass     = world.AddGroundItem(Seeds, 2, TestModels.OpenGroundTile(world), Alice, world.CurrentTime);

            Assert.That(GroundItemRules.IsAllowedToPickUp(world, Bob, onAllotment), Is.True, "a vacant allotment is open ground");

            TestModels.GiveAllotment(world, Carol, TestModels.Allotment(0));
            Assert.That(GroundItemRules.IsAllowedToPickUp(world, Alice, onAllotment), Is.True, "the dropper");
            Assert.That(GroundItemRules.IsAllowedToPickUp(world, Carol, onAllotment), Is.True, "the owner");
            Assert.That(GroundItemRules.IsAllowedToPickUp(world, Bob, onAllotment), Is.False, "not the dropper, not the owner");
            Assert.That(GroundItemRules.IsAllowedToPickUp(world, Bob, onGrass), Is.True, "open ground");
        }

        [Test]
        public void PickUp_IsRefused_ForAStackThatIsGoneOrAPlayerWhoIsnt_AndTheClientHearsOnlyOfTheStack()
        {
            WorldModel              world    = TestModels.CreateWorld();
            RecordingClientListener listener = new RecordingClientListener();
            world.ClientListener = listener;
            IntVector2 tile  = TestModels.OpenGroundTile(world);
            GroundItem stack = world.AddGroundItem(Seeds, 1, tile, Alice, world.CurrentTime);

            Assert.That(PickUp(world, Bob, stack.Id), Is.EqualTo(ActionResults.PlayerNotInWorld));
            TestModels.StandAt(world, Bob, tile);
            Assert.That(PickUp(world, Bob, stack.Id + 100), Is.EqualTo(ActionResults.GroundItemNotFound));

            Assert.That(listener.RefusedPickUps, Is.EqualTo(new[] { (Bob, stack.Id + 100, ActionResults.GroundItemNotFound) }), "a sender with no character isn't heard");
            Assert.That(world.CheckOuts, Is.Empty);
        }

        [Test]
        public void PickUp_FillsInTheSenderOnTheServer()
        {
            WorldModel      world  = TestModels.CreateWorld();
            WorldPickUpItem pickUp = new WorldPickUpItem(1);

            pickUp.ValidateOnServer(world, Bob);

            Assert.That(pickUp.PlayerId, Is.EqualTo(Bob));
        }

        #endregion

        #region Expiry of the items on the ground

        [Test]
        public void ItemsOnOpenGround_ExpireAfterTheConfiguredTime_ThoseOnOwnedAllotmentsNever()
        {
            WorldModel world     = TestModels.CreateWorld();
            TestModels.GiveAllotment(world, Bob, TestModels.Allotment(0));
            GroundItem onGrass   = world.AddGroundItem(Seeds, 1, TestModels.OpenGroundTile(world), Alice, world.CurrentTime);
            GroundItem onPlot    = world.AddGroundItem(Seeds, 1, TestModels.AllotmentTile(world, TestModels.Allotment(0)), Alice, world.CurrentTime);
            GroundItem onVacant  = world.AddGroundItem(Seeds, 1, TestModels.AllotmentTile(world, TestModels.Allotment(1)), Alice, world.CurrentTime);
            MetaTime   expiresAt = TestModels.T0 + TestModels.Config.Global.GroundItemLifetime;

            Assert.That(GroundItemRules.ExpiresAt(world, onGrass), Is.EqualTo(expiresAt));
            Assert.That(GroundItemRules.ExpiresAt(world, onVacant), Is.EqualTo(expiresAt), "a vacant allotment is open ground");
            Assert.That(GroundItemRules.ExpiresAt(world, onPlot), Is.Null);
            Assert.That(GroundItemRules.HasExpired(world, onGrass, expiresAt - MetaDuration.FromMilliseconds(1)), Is.False);
            Assert.That(GroundItemRules.HasExpired(world, onGrass, expiresAt), Is.True);
            Assert.That(GroundItemRules.HasExpired(world, onPlot, expiresAt + MetaDuration.FromDays(365)), Is.False);
        }

        [Test]
        public void RemovingExpiredItems_TakesOnlyThoseExpired()
        {
            WorldModel world   = TestModels.CreateWorld();
            TestModels.GiveAllotment(world, Bob, TestModels.Allotment(0));
            GroundItem old     = world.AddGroundItem(Seeds, 1, TestModels.OpenGroundTile(world), Alice, world.CurrentTime);
            GroundItem onPlot  = world.AddGroundItem(Seeds, 1, TestModels.AllotmentTile(world, TestModels.Allotment(0)), Alice, world.CurrentTime);
            TestModels.SetTime(world, TestModels.T0 + TestModels.Config.Global.GroundItemLifetime - MetaDuration.Minute);
            GroundItem fresh   = world.AddGroundItem(Seeds, 1, TestModels.OpenGroundTile(world), Alice, world.CurrentTime);
            TestModels.SetTime(world, TestModels.T0 + TestModels.Config.Global.GroundItemLifetime);

            Assert.That(GroundItemRules.GetExpired(world, world.CurrentTime), Is.EqualTo(new[] { old.Id }));
            TestModels.Execute(world, new WorldRemoveExpiredGroundItems());

            Assert.That(world.GroundItems.Keys, Is.EquivalentTo(new[] { onPlot.Id, fresh.Id }));
        }

        [Test]
        public void AnExpiredStack_CountsAsGone_BeforeItIsRemoved()
        {
            WorldModel world = TestModels.CreateWorld();
            IntVector2 tile  = TestModels.OpenGroundTile(world);
            GroundItem stack = world.AddGroundItem(Seeds, 1, tile, Alice, world.CurrentTime);
            TestModels.SetTime(world, TestModels.T0 + TestModels.Config.Global.GroundItemLifetime);
            TestModels.StandAt(world, Bob, tile);

            Assert.That(world.GetGroundItemsAt(tile, world.CurrentTime), Is.Empty);
            Assert.That(PickUp(world, Bob, stack.Id), Is.EqualTo(ActionResults.GroundItemNotFound));
        }

        #endregion

        sealed class RecordingClientListener : IWorldModelClientListener
        {
            public List<(EntityId, int, MetaActionResult)>                    RefusedPickUps = new List<(EntityId, int, MetaActionResult)>();
            public List<(EntityId, int)>                                      PickedUp       = new List<(EntityId, int)>();
            public List<(EntityId, int)>                                      Dropped        = new List<(EntityId, int)>();
            public List<(EntityId, ItemTypeId, int, MetaActionResult)>        RefusedDrops   = new List<(EntityId, ItemTypeId, int, MetaActionResult)>();

            public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }
            public void OnPickUpRefused(EntityId playerId, int groundItemId, MetaActionResult result) => RefusedPickUps.Add((playerId, groundItemId, result));
            public void OnPickedUp(EntityId playerId, GroundItem stack) => PickedUp.Add((playerId, stack.Id));
            public void OnDropped(EntityId playerId, GroundItem stack) => Dropped.Add((playerId, stack.Id));
            public void OnDropRefused(EntityId playerId, ItemTypeId type, int count, MetaActionResult result) => RefusedDrops.Add((playerId, type, count, result));
        }
    }
}
