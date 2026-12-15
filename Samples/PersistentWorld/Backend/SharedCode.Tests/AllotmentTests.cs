using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of owning "allotments", the plots of land in a world that players buy to farm on.
    /// Buying and selling happen in the world, on the player's belongings, which the world has in custody while the player is in it
    /// (<see cref="CustodyRules"/>): the price comes from the inventory in custody, and the allotment is added to the belongings in
    /// custody.
    /// The tests cover:
    /// <list type="bullet">
    /// <item>buying, and every reason it is refused, including the per-world and game-wide limits and two players buying the same
    /// allotment;</item>
    /// <item>selling, and what a sale does to the items lying on the allotment;</item>
    /// <item>an owner getting into a full world;</item>
    /// <item>the ownership records surviving a save, also on the largest layout with every allotment owned;</item>
    /// <item>labels that differ only in case, which are different allotments.</item>
    /// </list>
    /// Buying and selling also run on the server's copy, the owner's client's copy and another client's copy, which must agree.
    /// </summary>
    [TestFixture]
    public class AllotmentTests
    {
        static readonly EntityId    Alice  = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId    Bob    = EntityId.Create(EntityKindCore.Player, 2);
        static ItemTypeId  Coin  => TestModels.Coin;
        static ItemTypeId  Seeds => TestModels.Seed;
        static AllotmentId One   => TestModels.Allotment(0);
        static AllotmentId Two   => TestModels.Allotment(1);

        static int Price     => TestModels.Config.Global.AllotmentPrice;
        static int GameWide  => TestModels.Config.Global.MaxAllotmentsPerPlayer;
        static int SalePrice => TestModels.Config.Global.AllotmentSalePrice;
        static MetaDuration Lifetime => TestModels.Config.Global.GroundItemLifetime;

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        static EntityId World(int n) => EntityId.Create(EntityKindGame.World, (ulong)n);

        /// <summary>
        /// Puts the player's character on <paramref name="tile"/>, and the player's belongings in the world's custody, with
        /// <paramref name="coins"/> coins.
        /// </summary>
        static void Arrive(WorldModel world, EntityId playerId, IntVector2 tile, int coins)
        {
            TestModels.StandAt(world, playerId, tile);
            if (coins > 0)
                TestModels.PutInCustody(world, playerId, (Coin, coins));
            else
                TestModels.PutInCustody(world, playerId);
        }

        static MetaActionResult Buy(WorldModel world, EntityId playerId, AllotmentId allotment) => TestModels.ExecuteFrom(world, playerId, new WorldBuyAllotment(allotment));
        static MetaActionResult Sell(WorldModel world, EntityId playerId, AllotmentId allotment) => TestModels.ExecuteFrom(world, playerId, new WorldSellAllotment(allotment));

        /// <summary>
        /// Creates a world with the shipped layout, where Alice stands on <paramref name="allotment"/> and buys it.
        /// She has exactly the price in coins, so none are left after the purchase.
        /// </summary>
        static WorldModel AliceOwns(AllotmentId allotment)
        {
            WorldModel world = TestModels.CreateWorld();
            Arrive(world, Alice, world.Layout.GetAllotmentTiles(allotment)[0], Price);
            Assert.That(Buy(world, Alice, allotment), Is.EqualTo(MetaActionResult.Success));
            return world;
        }

        /// <summary>
        /// Returns a walkable tile that isn't on any allotment, <paramref name="distance"/> tiles from the nearest tile of
        /// <paramref name="allotment"/>.
        /// The distance is the larger of the distances along x and y (the Chebyshev distance).
        /// </summary>
        static IntVector2 TileAtDistanceFrom(WorldModel world, AllotmentId allotment, int distance)
        {
            MapLayoutInfo    layout = world.Layout;
            List<IntVector2> tiles  = layout.GetAllotmentTiles(allotment);
            for (int y = 0; y < layout.Height; y++)
            {
                for (int x = 0; x < layout.Width; x++)
                {
                    IntVector2 tile = new IntVector2(x, y);
                    if (!layout.IsWalkable(tile) || layout.TryGetAllotmentAt(tile) != null)
                        continue;
                    int nearest = tiles.Min(t => Math.Max(Math.Abs(t.X - x), Math.Abs(t.Y - y)));
                    if (nearest == distance)
                        return tile;
                }
            }
            throw new InvalidOperationException($"No open tile {distance} from allotment {allotment}");
        }

        #region Buying

        [Test]
        public void Buying_TakesThePriceFromTheInventory_AddsTheAllotmentInCustody_AndRecordsTheOwner_InOneAction()
        {
            WorldModel world = TestModels.CreateWorld();
            Arrive(world, Alice, TestModels.AllotmentTile(world, One), Price + 3);

            Assert.That(Buy(world, Alice, One), Is.EqualTo(MetaActionResult.Success));

            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(3));
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Allotments, Is.EqualTo(new[] { new OwnedAllotment(world.EntityId, One) }));
            AllotmentOwnership ownership = world.AllotmentOwners[One];
            Assert.That(ownership.Owner, Is.EqualTo(Alice));
            Assert.That(ownership.OwnerName, Is.EqualTo(Alice.ToString()), "the name the character had");
            Assert.That(ownership.BoughtAt, Is.EqualTo(world.CurrentTime));
            Assert.That(world.OwnsAllotment(Alice), Is.True);
            Assert.That(world.GetNumVacantAllotments(), Is.EqualTo(world.Layout.AllotmentCount - 1));
            Assert.That(world.CheckOuts, Is.Empty, "nothing crosses to the player: the world has the player's allotments in custody");
        }

        [Test]
        public void AnOwner_TakesUpTheirNewName_OnTheirAllotments_WhenTheyArrive()
        {
            WorldModel world = AliceOwns(One);
            TestModels.Execute(world, new WorldPlayerLeft(Alice));

            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alicia", new Outfit()));

            Assert.That(world.AllotmentOwners[One].OwnerName, Is.EqualTo("Alicia"));
        }

        [Test]
        public void Buying_CanBeDoneFromNextToTheAllotment_ButNotFromFurther()
        {
            WorldModel world = TestModels.CreateWorld();
            Arrive(world, Alice, TileAtDistanceFrom(world, One, 1), Price);
            Arrive(world, Bob, TileAtDistanceFrom(world, Two, 2), Price);

            Assert.That(Buy(world, Alice, One), Is.EqualTo(MetaActionResult.Success));
            Assert.That(Buy(world, Bob, Two), Is.EqualTo(ActionResults.AllotmentOutOfReach));
        }

        [Test]
        public void WhyNotBuy_JudgesReach_AtTheMomentAskedAbout()
        {
            // The client asks about the moment that it draws the world for, its "drawing time".
            // Between the world's updates, the client extrapolates the drawing time past the model's time, so the two differ.
            WorldModel world = TestModels.CreateWorld();
            Arrive(world, Alice, TileAtDistanceFrom(world, One, 2), Price);
            Assert.That(TestModels.ExecuteFrom(world, Alice, new WorldMoveCharacter(TestModels.AllotmentTile(world, One))), Is.EqualTo(MetaActionResult.Success));
            MetaTime there = world.CurrentTime + TestModels.RouteDuration(world.Characters[Alice].Route, world.GetWalkTiming());

            Assert.That(AllotmentRules.WhyNotBuy(world, Alice, One, world.CurrentTime), Is.EqualTo(ActionResults.AllotmentOutOfReach), "still where she set off");
            Assert.That(AllotmentRules.WhyNotBuy(world, Alice, One, there), Is.EqualTo(MetaActionResult.Success), "on it, by then");
        }

        [Test]
        public void TheAllotmentInReach_IsTheOneUnderfoot_ElseOneNextToIt()
        {
            WorldModel world = TestModels.CreateWorld();
            IntVector2 onOne = world.Layout.GetAllotmentTiles(One)[0];

            Assert.That(world.Layout.TryGetAllotmentInReach(onOne), Is.EqualTo(One));
            Assert.That(world.Layout.TryGetAllotmentInReach(TileAtDistanceFrom(world, One, 1)), Is.Not.Null);
            Assert.That(world.Layout.TryGetAllotmentInReach(TestModels.OpenGroundTile(world)), Is.Null, "the spawn point is away from the allotments");
        }

        [Test]
        public void Buying_IsRefused_WithoutTheCoins_OrWithNonsense_AndChangesNothing()
        {
            WorldModel world = TestModels.CreateWorld();
            Arrive(world, Alice, TestModels.AllotmentTile(world, One), Price - 1);

            Assert.That(Buy(world, Alice, One), Is.EqualTo(ActionResults.NotEnoughCoins));
            TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Add(Coin, 1);
            Assert.That(Buy(world, Alice, null), Is.EqualTo(ActionResults.InvalidAllotment));
            Assert.That(Buy(world, Alice, AllotmentId.FromString("no-such-allotment")), Is.EqualTo(ActionResults.InvalidAllotment));

            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(Price));
            Assert.That(world.AllotmentOwners, Is.Empty);
        }

        [Test]
        public void Buying_AnAllotmentWithAnOwner_IsRefused()
        {
            WorldModel world = AliceOwns(One);
            Arrive(world, Bob, TestModels.AllotmentTile(world, One), Price);

            Assert.That(Buy(world, Bob, One), Is.EqualTo(ActionResults.AllotmentTaken));
            Assert.That(world.TryGetAllotmentOwner(One), Is.EqualTo(Alice));
            Assert.That(TestModels.InCustodyOf(world, Bob).Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(Price));
        }

        [Test]
        public void ThePerWorldLimit_CountsWhatThePlayerOwnsHere()
        {
            WorldModel world = TestModels.CreateWorld(TestModels.ConfigWithGlobal(global => global.MaxAllotmentsPerPlayerPerWorld = 2));
            Arrive(world, Alice, TestModels.AllotmentTile(world, TestModels.Allotment(world, 0)), Price * 3);
            BelongingsInCustody inCustody = TestModels.InCustodyOf(world, Alice);

            for (int n = 0; n < 2; n++)
            {
                TestModels.StandAt(world, Alice, TestModels.AllotmentTile(world, TestModels.Allotment(world, n)));
                Assert.That(Buy(world, Alice, TestModels.Allotment(world, n)), Is.EqualTo(MetaActionResult.Success), $"allotment {n}");
            }
            AllotmentId next = TestModels.Allotment(world, 2);
            TestModels.StandAt(world, Alice, TestModels.AllotmentTile(world, next));
            Assert.That(Buy(world, Alice, next), Is.EqualTo(ActionResults.AlreadyOwnsAllotmentHere));
            Assert.That(inCustody.Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(Price));
        }

        /// <summary>
        /// The belongings in custody list the allotments that the player owns in every world.
        /// So the world where the purchase happens can check the game-wide limit itself, in the same action as the purchase.
        /// </summary>
        [Test]
        public void TheGameWideLimit_CountsTheAllotmentsInCustody_InEveryWorld()
        {
            WorldModel world = TestModels.CreateWorld();
            Arrive(world, Alice, TestModels.AllotmentTile(world, One), Price);
            BelongingsInCustody inCustody = TestModels.InCustodyOf(world, Alice);
            for (int n = 1; n <= GameWide; n++)
                inCustody.Belongings.Allotments.Add(new OwnedAllotment(World(100 + n), One));

            Assert.That(Buy(world, Alice, One), Is.EqualTo(ActionResults.TooManyAllotments));

            inCustody.Belongings.Allotments.RemoveAt(0);
            Assert.That(Buy(world, Alice, One), Is.EqualTo(MetaActionResult.Success), "one place free");
            Assert.That(inCustody.Belongings.Allotments, Has.Count.EqualTo(GameWide));
        }

        /// <summary>
        /// Two players buy the same allotment.
        /// The world runs the purchases in turn, so the first purchase to reach the world gets the allotment, and the other player keeps
        /// their coins.
        /// </summary>
        [Test]
        public void TwoPlayersBuyingTheSameAllotment_TheFirstToReachTheWorldGetsIt_AndTheOtherKeepsTheirCoins()
        {
            WorldModel world = TestModels.CreateWorld();
            Arrive(world, Alice, TestModels.AllotmentTile(world, One), Price);
            Arrive(world, Bob, TestModels.AllotmentTile(world, One), Price);

            Assert.That(Buy(world, Bob, One), Is.EqualTo(MetaActionResult.Success));
            Assert.That(Buy(world, Alice, One), Is.EqualTo(ActionResults.AllotmentTaken));

            Assert.That(world.TryGetAllotmentOwner(One), Is.EqualTo(Bob));
            Assert.That((TestModels.InCustodyOf(world, Bob).Belongings.Inventory.Items.GetValueOrDefault(Coin), TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Coin)), Is.EqualTo((0, Price)));
        }

        [Test]
        public void APurchase_OnTheServer_TheOwnersCopy_AndAnotherClients_Agrees_AndChangesTheBuyersBelongingsInCustodyOnly()
        {
            WorldModel world = TestModels.CreateWorld();
            Arrive(world, Alice, TestModels.AllotmentTile(world, One), Price);
            Arrive(world, Bob, TestModels.OpenGroundTile(world), Price);
            WorldModel    alices   = TestModels.OwnerCopyOf(world, Alice);
            WorldModel    bobs     = TestModels.OwnerCopyOf(world, Bob);
            AllotmentListener  listener = new AllotmentListener();
            bobs.ClientListener = listener;

            WorldBuyAllotment buy = new WorldBuyAllotment(One);
            Assert.That(TestModels.ExecuteFrom(world, Alice, buy), Is.EqualTo(MetaActionResult.Success));
            WorldAction sent = TestModels.AsSent(buy);
            Assert.That(TestModels.Execute(alices, sent), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(bobs, sent), Is.EqualTo(MetaActionResult.Success));

            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(alices, Alice), MetaSerializationFlags.ComputeChecksum, alices.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(world, Alice), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(bobs, Bob), MetaSerializationFlags.ComputeChecksum, bobs.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(world, Bob), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)), "Bob's own belongings in custody are untouched");
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(bobs), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(bobs.TryGetAllotmentOwner(One), Is.EqualTo(Alice));
            Assert.That(listener.Bought, Is.EqualTo(new[] { (Alice, One) }), "every client hears it");
        }

        [Test]
        public void ARefusedPurchase_GoesBackToItsSender_WhoseCopyRefusesItAlike_AndHears()
        {
            WorldModel world = TestModels.CreateWorld();
            Arrive(world, Alice, TestModels.AllotmentTile(world, One), Price - 1);
            WorldModel   alices   = TestModels.OwnerCopyOf(world, Alice);
            AllotmentListener listener = new AllotmentListener();
            alices.ClientListener = listener;

            WorldBuyAllotment buy = new WorldBuyAllotment(One);
            Assert.That(TestModels.ExecuteFrom(world, Alice, buy), Is.EqualTo(ActionResults.NotEnoughCoins));
            Assert.That(TestModels.Execute(alices, TestModels.AsSent(buy)), Is.EqualTo(ActionResults.NotEnoughCoins));

            Assert.That(listener.RefusedPurchases, Is.EqualTo(new[] { (One, ActionResults.NotEnoughCoins) }));
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
        }

        [Test]
        public void APurchase_RemovesStacksThatExpiredOnTheVacantAllotment_RatherThanKeepingThemForGood()
        {
            WorldModel world   = TestModels.CreateWorld();
            IntVector2 tile    = TestModels.AllotmentTile(world, One);
            GroundItem expired = world.AddGroundItem(Seeds, 1, tile, Bob, world.CurrentTime);
            TestModels.SetTime(world, TestModels.T0 + Lifetime);
            GroundItem fresh   = world.AddGroundItem(Seeds, 2, tile, Bob, world.CurrentTime);
            Arrive(world, Alice, tile, Price);

            Assert.That(Buy(world, Alice, One), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.GroundItems.Keys, Is.EqualTo(new[] { fresh.Id }), $"stack {expired.Id} had expired and stays gone");
            Assert.That(GroundItemRules.ExpiresAt(world, fresh), Is.Null, "what lies on an owned allotment stays");
        }

        #endregion

        #region Selling

        [Test]
        public void Selling_MakesTheAllotmentVacant_PaysIntoTheInventory_AndTakesItOffTheAllotmentsInCustody()
        {
            WorldModel world = AliceOwns(One);

            Assert.That(Sell(world, Alice, One), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.TryGetAllotmentOwner(One), Is.EqualTo(EntityId.None));
            Assert.That(world.OwnsAllotment(Alice), Is.False);
            Assert.That(world.GetNumVacantAllotments(), Is.EqualTo(world.Layout.AllotmentCount));
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(SalePrice));
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Allotments, Is.Empty);
            Assert.That(SalePrice, Is.LessThan(Price));
            Assert.That(world.CheckOuts, Is.Empty);

            // Once sold, the allotment can be bought again, by anyone.
            Arrive(world, Bob, TestModels.AllotmentTile(world, One), Price);
            Assert.That(Buy(world, Bob, One), Is.EqualTo(MetaActionResult.Success));
        }

        [Test]
        public void Selling_IsRefused_ToAnyoneButTheOwner_AndTheClientHears()
        {
            WorldModel   world    = AliceOwns(One);
            AllotmentListener listener = new AllotmentListener();
            world.ClientListener = listener;
            Arrive(world, Bob, TestModels.OpenGroundTile(world), 0);

            Assert.That(Sell(world, Bob, One), Is.EqualTo(ActionResults.NotYourAllotment));
            Assert.That(Sell(world, Alice, Two), Is.EqualTo(ActionResults.NotYourAllotment), "vacant");
            Assert.That(Sell(world, Alice, AllotmentId.FromString("no-such-allotment")), Is.EqualTo(ActionResults.NotYourAllotment));
            Assert.That(Sell(world, Alice, null), Is.EqualTo(ActionResults.NotYourAllotment));

            Assert.That(world.TryGetAllotmentOwner(One), Is.EqualTo(Alice));
            Assert.That(listener.RefusedSales.Select(r => r.Item1), Is.EqualTo(new[] { Bob, Alice, Alice, Alice }));
        }

        [Test]
        public void ASale_IntoAFullInventory_StillEndsTheOwnership()
        {
            WorldModel world = AliceOwns(One);
            TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Add(Coin, Inventory.MaxCount - 1);

            Assert.That(Sell(world, Alice, One), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.TryGetAllotmentOwner(One), Is.EqualTo(EntityId.None));
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(Inventory.MaxCount), "the payment fills it up, and the rest is lost");
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Allotments, Is.Empty);
        }

        [Test]
        public void ASale_OnTheServer_TheOwnersCopy_AndAnotherClients_Agrees()
        {
            WorldModel world = AliceOwns(One);
            Arrive(world, Bob, TestModels.OpenGroundTile(world), 0);
            WorldModel   alices   = TestModels.OwnerCopyOf(world, Alice);
            WorldModel   bobs     = TestModels.OwnerCopyOf(world, Bob);
            AllotmentListener listener = new AllotmentListener();
            alices.ClientListener = listener;

            WorldSellAllotment sell = new WorldSellAllotment(One);
            Assert.That(TestModels.ExecuteFrom(world, Alice, sell), Is.EqualTo(MetaActionResult.Success));
            WorldAction sent = TestModels.AsSent(sell);
            Assert.That(TestModels.Execute(alices, sent), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(bobs, sent), Is.EqualTo(MetaActionResult.Success));

            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(alices, Alice), MetaSerializationFlags.ComputeChecksum, alices.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(world, Alice), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(bobs), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(listener.Sold, Is.EqualTo(new[] { (One, SalePrice) }));
        }

        [Test]
        public void AfterASale_WhatLiesOnTheAllotmentStays_AndCountsAsOpenGround_WithItsLifetimeFromTheSale()
        {
            WorldModel world = AliceOwns(One);
            IntVector2 tile   = TestModels.AllotmentTile(world, One);
            GroundItem bobs   = world.AddGroundItem(Seeds, 2, tile, Bob, world.CurrentTime);
            GroundItem alices = world.AddGroundItem(Seeds, 3, tile, Alice, world.CurrentTime);

            // Alice sells hours later, long after a stack on open ground would have expired.
            MetaTime soldAt = TestModels.T0 + MetaDuration.FromHours(5);
            TestModels.SetTime(world, soldAt);
            Assert.That(GroundItemRules.HasExpired(world, bobs, soldAt), Is.False, "an owned allotment keeps what lies on it");
            Assert.That(Sell(world, Alice, One), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.GroundItems.Keys, Is.EquivalentTo(new[] { bobs.Id, alices.Id }), "the stacks stay");
            Assert.That(GroundItemRules.ExpiresAt(world, bobs), Is.EqualTo(soldAt + Lifetime), "counted from the sale, not the drop");
            Assert.That(GroundItemRules.HasExpired(world, bobs, soldAt), Is.False, "old stacks don't vanish the moment the allotment is sold");
            Assert.That(GroundItemRules.IsAllowedToPickUp(world, Bob, alices), Is.True, "open ground: anyone may");
            Assert.That(GroundItemRules.IsAllowedToPickUp(world, Bob, bobs), Is.True, "and so may the dropper");

            MetaTime expiresAt = soldAt + Lifetime;
            Assert.That(GroundItemRules.GetExpired(world, expiresAt - MetaDuration.FromMilliseconds(1)), Is.Empty);
            Assert.That(GroundItemRules.GetExpired(world, expiresAt), Is.EquivalentTo(new[] { bobs.Id, alices.Id }));
        }

        [Test]
        public void ASale_LeavesStacksElsewhereAlone()
        {
            WorldModel world = AliceOwns(One);
            GroundItem onGrass = world.AddGroundItem(Seeds, 1, TestModels.OpenGroundTile(world), Bob, world.CurrentTime);
            GroundItem onTwo   = world.AddGroundItem(Seeds, 1, TestModels.AllotmentTile(world, Two), Bob, world.CurrentTime);
            TestModels.SetTime(world, TestModels.T0 + Lifetime - MetaDuration.Minute);

            Assert.That(Sell(world, Alice, One), Is.EqualTo(MetaActionResult.Success));

            Assert.That(onGrass.ExpiryCountsFrom, Is.EqualTo(TestModels.T0), "still from the drop");
            Assert.That(onTwo.ExpiryCountsFrom, Is.EqualTo(TestModels.T0), "still from the drop");
            Assert.That(GroundItemRules.ExpiresAt(world, onGrass), Is.EqualTo(TestModels.T0 + Lifetime));
        }

        #endregion

        #region Admission to a full world

        [Test]
        public void AnOwner_IsAdmittedToAFullWorld_AndBuyingTakesAVisitorPlaceOff()
        {
            WorldModel world = AliceOwns(One);
            world.PlayerLimitOverride = 3;
            EntityId carol = EntityId.Create(EntityKindCore.Player, 3);
            EntityId dave  = EntityId.Create(EntityKindCore.Player, 4);

            Assert.That(world.GetVisitorRoom(), Is.EqualTo(2), "the limit less the one owned allotment");
            Assert.That(world.CanAdmit(dave, new[] { Bob, carol }), Is.False, "two visitors fill it");
            Assert.That(world.CanAdmit(Alice, new[] { Bob, carol }), Is.True, "an owner always gets in");
            Assert.That(world.GetNumVisitorsPresent(), Is.EqualTo(0), "Alice, the only one present, owns an allotment");
        }

        #endregion

        #region Saving, and sending to clients

        [Test]
        public void Ownership_AndTheAllotmentsInCustody_AreSaved_AndOwnershipIsSentToClients()
        {
            WorldModel world = AliceOwns(One);
            GroundItem stack = world.AddGroundItem(Seeds, 1, TestModels.AllotmentTile(world, One), Bob, world.CurrentTime);
            TestModels.SetTime(world, TestModels.T0 + MetaDuration.FromMinutes(1));
            Assert.That(Sell(world, Alice, One), Is.EqualTo(MetaActionResult.Success));
            Arrive(world, Bob, TestModels.AllotmentTile(world, Two), Price);
            Assert.That(Buy(world, Bob, Two), Is.EqualTo(MetaActionResult.Success));

            WorldModel savedWorld  = TestModels.RestoreWorld(TestModels.Save(world), world.CurrentTime);
            WorldModel clientWorld = TestModels.ClientCopyOf(world);
            foreach (WorldModel copy in new[] { savedWorld, clientWorld })
            {
                Assert.That(copy.TryGetAllotmentOwner(Two), Is.EqualTo(Bob));
                Assert.That(copy.AllotmentOwners[Two].OwnerName, Is.EqualTo(Bob.ToString()));
                Assert.That(copy.TryGetAllotmentOwner(One), Is.EqualTo(EntityId.None));
                Assert.That(copy.GroundItems[stack.Id].ExpiryCountsFrom, Is.EqualTo(TestModels.T0 + MetaDuration.FromMinutes(1)));
            }
            Assert.That(TestModels.InCustodyOf(savedWorld, Bob).Belongings.Allotments, Is.EqualTo(new[] { new OwnedAllotment(world.EntityId, Two) }));
            Assert.That(TestModels.InCustodyOf(savedWorld, Alice).Belongings.Allotments, Is.Empty);
            Assert.That(clientWorld.Custody.ByPlayer, Is.Empty, "server-only");
        }

        /// <summary>
        /// A world on a layout of the largest size, with every allotment owned and planted and a stack on every walkable tile, still saves,
        /// restores and goes to a client.
        /// Its owners, crops and stacks are each about four times the serializer's default limit for one collection, so those collections
        /// take up to as many entries as the largest map has tiles (<see cref="MapLayoutParser.MaxMapTiles"/>).
        /// </summary>
        [Test]
        public void AWorldOnTheLargestLayout_WithEveryAllotmentOwnedAndPlanted_IsSaved_AndSentToClients()
        {
            MapLayoutInfo    layout = TestModels.MostAllotmentsLayout("Largest");
            SharedGameConfig config = TestModels.ConfigWith(global => global.MaxPlayersPerWorld = layout.AllotmentCount, layout);
            WorldModel       world  = TestModels.CreateWorld(config, layout.Id);
            CropInfo         crop   = config.Crops.Values.First();
            MetaTime         now    = world.CurrentTime;
            for (int ndx = 0; ndx < layout.TileAllotments.Length; ndx++)
            {
                IntVector2  tile      = new IntVector2(ndx % layout.Width, ndx / layout.Width);
                AllotmentId allotment = layout.TileAllotments[ndx];
                if (allotment != null)
                {
                    // This layout's allotments have one tile each, so the tile's index gives each allotment an owner of its own.
                    EntityId owner = EntityId.Create(EntityKindCore.Player, 1000 + (ulong)ndx);
                    world.AllotmentOwners[allotment] = new AllotmentOwnership(owner, owner.ToString(), now);
                    world.Crops.Add(tile, Crop.Plant(crop, config, tile, owner, now));
                }
                if (layout.IsWalkable(tile))
                    world.AddGroundItem(Seeds, 1, tile, Bob, now);
            }
            Assert.That(world.AllotmentOwners.Count, Is.EqualTo(layout.AllotmentCount).And.GreaterThan(MetaSerializationContext.DefaultMaxCollectionSize));
            Assert.That(world.Crops.Count, Is.GreaterThan(MetaSerializationContext.DefaultMaxCollectionSize));
            Assert.That(world.GroundItems.Count, Is.GreaterThan(MetaSerializationContext.DefaultMaxCollectionSize));

            WorldModel restored = TestModels.RestoreWorld(TestModels.Save(world), now, config);
            WorldModel client   = TestModels.ClientCopyOf(world, config);
            foreach (WorldModel copy in new[] { restored, client })
            {
                Assert.That(copy.AllotmentOwners.Count, Is.EqualTo(world.AllotmentOwners.Count));
                Assert.That(copy.Crops.Count, Is.EqualTo(world.Crops.Count));
                Assert.That(copy.GroundItems.Count, Is.EqualTo(world.GroundItems.Count));
            }
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(world)));
        }

        #endregion

        #region Labels are case-sensitive

        [Test]
        public void LabelsThatDifferOnlyInCase_AreOwnedApart()
        {
            AllotmentId north = AllotmentId.FromString("north");
            AllotmentId North = AllotmentId.FromString("North");
            WorldModel  world = CreateWorldWithNorthAndNorth(out IntVector2 northTile, out IntVector2 NorthTile);
            Arrive(world, Alice, northTile, Price * 2);
            Assert.That(Buy(world, Alice, north), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.TryGetAllotmentOwner(north), Is.EqualTo(Alice));
            Assert.That(world.TryGetAllotmentOwner(North), Is.EqualTo(EntityId.None));
            Assert.That(world.AllotmentOwners.Count, Is.EqualTo(1));
            Assert.That(world.GetAllotmentsOwnedBy(Alice), Is.EqualTo(new[] { north }));

            GroundItem onNorth = world.AddGroundItem(Seeds, 1, NorthTile, Alice, world.CurrentTime);
            GroundItem onnorth = world.AddGroundItem(Seeds, 1, northTile, Alice, world.CurrentTime);
            Assert.That(GroundItemRules.IsAllowedToPickUp(world, Bob, onNorth), Is.True, "North is vacant, so open ground");
            Assert.That(GroundItemRules.IsAllowedToPickUp(world, Bob, onnorth), Is.False, "north is Alice's");

            Assert.That(new OwnedAllotment(world.EntityId, north), Is.Not.EqualTo(new OwnedAllotment(world.EntityId, North)));
            Assert.That(new OwnedAllotment(world.EntityId, north), Is.EqualTo(new OwnedAllotment(world.EntityId, AllotmentId.FromString("north"))));

            // North differs from north only in case, but it is a different allotment, so buying it would be Alice's second allotment
            // in this world.
            TestModels.StandAt(world, Alice, NorthTile);
            Assert.That(Buy(world, Alice, North), Is.EqualTo(ActionResults.AlreadyOwnsAllotmentHere));
            Arrive(world, Bob, NorthTile, Price);
            Assert.That(Buy(world, Bob, North), Is.EqualTo(MetaActionResult.Success), "not taken: north's owner doesn't own North");
        }

        /// <summary>
        /// Creates a world on a small map with two allotments, labelled "north" and "North".
        /// The config has the shipped items and prices, but allows only one allotment per player per world.
        /// </summary>
        static WorldModel CreateWorldWithNorthAndNorth(out IntVector2 northTile, out IntVector2 NorthTile)
        {
            string[] rows =
            {
                "##########",
                "#nnn.NNN.#",
                "#nnn.NNN.#",
                "#..#..TT.#",
                "#.S._.TT~#",
                "####_#####",
            };
            List<IReadOnlyList<string>> cells = rows
                .Select(row => (IReadOnlyList<string>)row.Select(code => code == 'n' ? "A:north" : code == 'N' ? "A:North" : code.ToString()).ToList())
                .ToList();
            List<string>  errors = new List<string>();
            MapLayoutInfo layout = MapLayoutParser.TryParse(MapLayoutId.FromString("NorthAndNorth"), cells, errors);
            Assert.That(errors, Is.Empty);
            northTile = new IntVector2(1, 1);
            NorthTile = new IntVector2(5, 1);

            // Allow one allotment per player per world, whatever the shipped limit, so that buying North after north is one too many.
            SharedGameConfig config = TestModels.ConfigWithGlobal(global => global.MaxAllotmentsPerPlayerPerWorld = 1);
            TestModels.SetMember(config, nameof(SharedGameConfig.MapLayouts), GameConfigLibrary<MapLayoutId, MapLayoutInfo>.CreateSolo(new List<MapLayoutInfo> { layout }));

            WorldModel world = new WorldModel { Name = "Northfield", LayoutId = layout.Id, EntityId = TestModels.WorldId, IsServerCopy = true };
            world.GameConfig = config;
            ((IMultiplayerModel)world).ResetTime(TestModels.T0);
            return world;
        }

        #endregion

        sealed class AllotmentListener : IWorldModelClientListener
        {
            public readonly List<(EntityId, AllotmentId)> Bought = new List<(EntityId, AllotmentId)>();
            public readonly List<(AllotmentId, MetaActionResult)> RefusedPurchases = new List<(AllotmentId, MetaActionResult)>();
            public readonly List<(AllotmentId, int)> Sold = new List<(AllotmentId, int)>();
            public readonly List<(EntityId, AllotmentId, MetaActionResult)> RefusedSales = new List<(EntityId, AllotmentId, MetaActionResult)>();

            public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }
            public void OnAllotmentBought(EntityId playerId, AllotmentId allotment) => Bought.Add((playerId, allotment));
            public void OnBuyRefused(EntityId playerId, AllotmentId allotment, MetaActionResult result) => RefusedPurchases.Add((allotment, result));
            public void OnAllotmentSold(EntityId playerId, AllotmentId allotment, int coins) => Sold.Add((allotment, coins));
            public void OnSaleRefused(EntityId playerId, AllotmentId allotment, MetaActionResult result) => RefusedSales.Add((playerId, allotment, result));
        }
    }
}
