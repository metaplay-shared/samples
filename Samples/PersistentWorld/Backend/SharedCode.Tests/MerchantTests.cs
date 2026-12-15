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
    /// Tests of the merchant, the non-player character in every world that buys items from players and sells items to them for coins.
    /// The merchant's actions work on the player's belongings, which the world has in custody while the player is in it
    /// (<see cref="CustodyRules"/>).
    /// The tests cover:
    /// <list type="bullet">
    /// <item>selling to the merchant (<see cref="WorldSellToMerchant"/>) and buying what it always sells
    /// (<see cref="WorldBuyFromMerchant"/>), each in one action, and every reason an order is refused;</item>
    /// <item>the "handout", coins that a player with almost no coins (at most <see cref="GlobalConfig.MerchantHandoutMaxCoins"/>) can
    /// claim from the merchant once per <see cref="GlobalConfig.MerchantHandoutCooldown"/> (<see cref="WorldClaimHandoutFromMerchant"/>):
    /// who may claim it, the wait between claims, and the refusals.</item>
    /// </list>
    /// Each action also runs on the server's copy, the owner's client's copy and another client's copy, which must agree.
    /// The merchant's stock is tested in <see cref="MerchantStockTests"/>.
    /// </summary>
    [TestFixture]
    public class MerchantTests
    {
        static readonly EntityId   Alice       = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId   Bob         = EntityId.Create(EntityKindCore.Player, 2);
        static ItemTypeId Coin     => TestModels.Coin;
        static ItemTypeId Produce  => TestModels.SellableProduce;
        static ItemTypeId Seeds    => TestModels.BuyableSeed;
        /// <summary>Every item type except the coin. In the shipped config, the merchant buys all of them.</summary>
        static List<ItemTypeId> AllButTheCoin => Config.Items.Keys.Where(item => item != Coin).ToList();

        /// <summary>Every item type, except the coin, that the merchant doesn't sell.</summary>
        static List<ItemTypeId> NotSold => AllButTheCoin.Where(item => Config.MerchantPrices[item].BuyPrice == null).ToList();

        static SharedGameConfig Config => TestModels.Config;
        static int ProducePrice => Config.MerchantPrices[Produce].SellPrice.Value;
        static int SeedPrice    => Config.MerchantPrices[Seeds].BuyPrice.Value;
        static int HandoutCoins => Config.Global.MerchantHandoutCoins;
        static int AlmostNone   => Config.Global.MerchantHandoutMaxCoins;

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        /// <summary>
        /// Returns a walkable tile next to the merchant, where a character counts as "at the merchant": the first such tile in reading
        /// order.
        /// </summary>
        public static IntVector2 NearTheMerchant(WorldModel world)
        {
            foreach (IntVector2 tile in AroundTheMerchant(world.Layout, distance: 1))
            {
                if (world.Layout.IsWalkable(tile))
                    return tile;
            }
            throw new AssertionException("the merchant has no walkable tile beside it");
        }

        /// <summary>
        /// Returns the tiles that are exactly <paramref name="distance"/> tiles from the merchant's footprint, in reading order.
        /// A diagonal step counts as one tile, so a distance of 1 gives every tile next to the footprint.
        /// </summary>
        static IEnumerable<IntVector2> AroundTheMerchant(MapLayoutInfo layout, int distance)
        {
            IntVector2 corner = layout.Merchant;
            int        last   = MapLayoutInfo.MerchantSize - 1;
            for (int y = corner.Y - distance; y <= corner.Y + last + distance; y++)
            {
                for (int x = corner.X - distance; x <= corner.X + last + distance; x++)
                {
                    int dx = System.Math.Max(System.Math.Max(corner.X - x, x - (corner.X + last)), 0);
                    int dy = System.Math.Max(System.Math.Max(corner.Y - y, y - (corner.Y + last)), 0);
                    if (System.Math.Max(dx, dy) == distance)
                        yield return new IntVector2(x, y);
                }
            }
        }

        /// <summary>
        /// Creates a world where Alice's character stands beside the merchant, or at the spawn point, away from the merchant.
        /// The world has her belongings in custody, with nothing but <paramref name="items"/>.
        /// </summary>
        static WorldModel AliceInAWorld(bool nearTheMerchant = true, params (ItemTypeId Type, int Count)[] items)
        {
            WorldModel world = TestModels.CreateWorld();
            TestModels.StandAt(world, Alice, nearTheMerchant ? NearTheMerchant(world) : world.Layout.Spawn);
            TestModels.PutInCustody(world, Alice, items);
            return world;
        }
        static Inventory InventoryOf(WorldModel world) => TestModels.InCustodyOf(world, Alice).Belongings.Inventory;

        static MetaActionResult Sell(WorldModel world, ItemTypeId item, int count, EntityId? playerId = null)
            => TestModels.ExecuteFrom(world, playerId ?? Alice, new WorldSellToMerchant(item, count));
        static MetaActionResult Buy(WorldModel world, ItemTypeId item, int count) => TestModels.ExecuteFrom(world, Alice, new WorldBuyFromMerchant(item, count));
        static MetaActionResult Claim(WorldModel world) => TestModels.ExecuteFrom(world, Alice, new WorldClaimHandoutFromMerchant());

        // Selling

        [Test]
        public void Selling_NearTheMerchant_TakesTheItems_AndPaysTheSellPrice_IntoTheInventory()
        {
            WorldModel world = AliceInAWorld(nearTheMerchant: true, (Produce, 5));

            Assert.That(Sell(world, Produce, 3), Is.EqualTo(MetaActionResult.Success));

            Assert.That((InventoryOf(world).Items.GetValueOrDefault(Coin), InventoryOf(world).Items.GetValueOrDefault(Produce)), Is.EqualTo((3 * ProducePrice, 2)));
            Assert.That(world.CheckOuts, Is.Empty, "nothing crosses to the player: the world has the inventory in custody");
        }

        [Test]
        public void Selling_AwayFromTheMerchant_IsRefused_AndTheProduceStays()
        {
            WorldModel world = AliceInAWorld(nearTheMerchant: false, (Produce, 4));
            Assert.That(Sell(world, Produce, 4), Is.EqualTo(MerchantResults.NotNearMerchant));
            Assert.That((InventoryOf(world).Items.GetValueOrDefault(Coin), InventoryOf(world).Items.GetValueOrDefault(Produce)), Is.EqualTo((0, 4)));
        }

        /// <summary>
        /// A character is beside the merchant on any tile next to a tile of the merchant's footprint, diagonals included,
        /// but not two tiles away.
        /// </summary>
        [Test]
        public void TheMerchant_IsReachedFromEveryTileBesideIt_AndNoFurther()
        {
            WorldModel world = TestModels.CreateWorld();

            List<IntVector2> beside = AroundTheMerchant(world.Layout, distance: 1).Where(tile => world.Layout.IsWalkable(tile)).ToList();
            List<IntVector2> twoOff = AroundTheMerchant(world.Layout, distance: 2).Where(tile => world.Layout.IsWalkable(tile)).ToList();
            Assert.That(beside, Is.Not.Empty);
            Assert.That(twoOff, Is.Not.Empty);
            foreach (IntVector2 tile in beside)
                Assert.That(PositionRules.IsNearMerchant(world, TestModels.StandAt(world, Alice, tile), world.CurrentTime), Is.True, $"at {tile}");
            foreach (IntVector2 tile in twoOff)
                Assert.That(PositionRules.IsNearMerchant(world, TestModels.StandAt(world, Alice, tile), world.CurrentTime), Is.False, $"at {tile}");
        }

        /// <summary>
        /// On a map with open ground all around the merchant, the merchant takes an order from beside the far corner of its footprint,
        /// more than a tile from its top-left tile, and refuses one from a tile further away.
        /// So the reach is measured from the whole footprint, not only from its top-left tile.
        /// </summary>
        [Test]
        public void Selling_BesideTheFarCornerOfTheMerchant_IsAccepted_AndATileFurtherIsRefused()
        {
            MapLayoutInfo    field  = TestModels.ParseMap("OpenField", TestModels.OpenField);
            SharedGameConfig config = TestModels.ConfigWith(layouts: field);
            WorldModel       world  = TestModels.CreateWorld(config, field.Id);
            IntVector2       corner = field.Merchant + new IntVector2(MapLayoutInfo.MerchantSize - 1, MapLayoutInfo.MerchantSize - 1);

            foreach ((EntityId playerId, IntVector2 tile, MetaActionResult expected) in new[]
            {
                (Alice, corner + new IntVector2(1, 1), MetaActionResult.Success),
                (Bob,   corner + new IntVector2(2, 1), MerchantResults.NotNearMerchant),
            })
            {
                TestModels.StandAt(world, playerId, tile);
                TestModels.PutInCustody(world, playerId, (Produce, 1));
                Assert.That(Sell(world, Produce, 1, playerId), Is.EqualTo(expected), $"from {tile}");
            }
        }

        [Test]
        public void Selling_IsRefused_ForTheCoin_WhatTheInventoryDoesntHold_OrNonsense_AndChangesNothing()
        {
            WorldModel world = AliceInAWorld(nearTheMerchant: true, (Produce, 2), (Coin, 5));

            Assert.That(Sell(world, Coin, 1), Is.EqualTo(MerchantResults.NotBoughtHere), "the coin isn't bought");
            Assert.That(Sell(world, Seeds, 1), Is.EqualTo(ActionResults.NotEnoughItems), "seeds she doesn't hold");
            Assert.That(Sell(world, ItemTypeId.FromString("gold"), 1), Is.EqualTo(MerchantResults.NotBoughtHere), "an item type the config doesn't have");
            Assert.That(Sell(world, null, 1), Is.EqualTo(MerchantResults.NotBoughtHere), "no item type");
            Assert.That(Sell(world, Produce, 0), Is.EqualTo(ActionResults.InvalidItemCount));
            Assert.That(Sell(world, Produce, -1), Is.EqualTo(ActionResults.InvalidItemCount));
            Assert.That(Sell(world, Produce, 3), Is.EqualTo(ActionResults.NotEnoughItems));
            Assert.That((InventoryOf(world).Items.GetValueOrDefault(Produce), InventoryOf(world).Items.GetValueOrDefault(Coin)), Is.EqualTo((2, 5)));
        }

        /// <summary>
        /// The merchant buys a seed, the shovel and a garment too, not only produce, each at its sell price.
        /// <see cref="MerchantStockTests"/> checks that the merchant doesn't stock any of those three.
        /// </summary>
        [Test]
        public void Selling_ASeed_TheShovel_OrAGarment_NearTheMerchant_PaysItsSellPrice()
        {
            foreach (ItemTypeId item in new[] { Seeds, TestModels.Shovel, TestModels.Garment })
            {
                Assert.That(Config.MerchantPrices[item].SellPrice, Is.Not.Null, $"the merchant buys {item}");
                int price = Config.MerchantPrices[item].SellPrice.Value;
                WorldModel world = AliceInAWorld(nearTheMerchant: true, (item, 2));
                Assert.That(Sell(world, item, 1), Is.EqualTo(MetaActionResult.Success), item.ToString());
                Assert.That((InventoryOf(world).Items.GetValueOrDefault(Coin), InventoryOf(world).Items.GetValueOrDefault(item)), Is.EqualTo((price, 1)), item.ToString());
            }
        }

        /// <summary>
        /// A sale whose payment wouldn't fit in the inventory is refused, rather than paying coins that would be lost.
        /// So is an order whose total price is more than an inventory can hold of one item type (<see cref="Inventory.MaxCount"/>).
        /// </summary>
        [Test]
        public void Selling_WhenThePaymentWouldntFit_OrTooMuchAtOnce_IsRefused()
        {
            WorldModel world = AliceInAWorld(nearTheMerchant: true, (Produce, 2), (Coin, Inventory.MaxCount));
            Assert.That(Sell(world, Produce, 1), Is.EqualTo(ActionResults.InventoryFull));

            InventoryOf(world).Remove(Coin, Inventory.MaxCount);
            InventoryOf(world).Add(Produce, Inventory.MaxCount - 2);
            Assert.That(Sell(world, Produce, Inventory.MaxCount), Is.EqualTo(MerchantResults.OrderTooLarge));
        }

        /// <summary>
        /// A sale and a purchase each run on the server's copy, the owner's client's copy and another player's client's copy alike, and
        /// change only the owner's belongings in custody.
        /// The owner's client hears of each order, with its total.
        /// The second-hand purchase is tested in <see cref="MerchantStockTests"/>.
        /// </summary>
        [Test]
        public void AnOrder_OnTheServer_TheOwnersCopy_AndAnotherClients_Agrees_AndChangesTheOwnersInventoryOnly()
        {
            WorldModel world = AliceInAWorld(nearTheMerchant: true, (Produce, 5), (Coin, 2 * SeedPrice));
            TestModels.StandAt(world, Bob, TestModels.OpenGroundTile(world));
            TestModels.PutInCustody(world, Bob, (Coin, 1));
            WorldModel       alices   = TestModels.OwnerCopyOf(world, Alice);
            WorldModel       bobs     = TestModels.OwnerCopyOf(world, Bob);
            MerchantListener listener = new MerchantListener();
            alices.ClientListener = listener;

            foreach (WorldClientAction action in new WorldClientAction[] { new WorldSellToMerchant(Produce, 3), new WorldBuyFromMerchant(Seeds, 2) })
            {
                Assert.That(TestModels.ExecuteFrom(world, Alice, action), Is.EqualTo(MetaActionResult.Success));
                WorldAction sent = TestModels.AsSent(action);
                Assert.That(TestModels.Execute(alices, sent), Is.EqualTo(MetaActionResult.Success));
                Assert.That(TestModels.Execute(bobs, sent), Is.EqualTo(MetaActionResult.Success));
            }

            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(alices, Alice), MetaSerializationFlags.ComputeChecksum, alices.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(world, Alice), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(bobs, Bob), MetaSerializationFlags.ComputeChecksum, bobs.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(world, Bob), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)), "Bob's own belongings in custody are untouched");
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(bobs), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That((InventoryOf(world).Items.GetValueOrDefault(Seeds), InventoryOf(world).Items.GetValueOrDefault(Coin)), Is.EqualTo((2, 3 * ProducePrice)));
            Assert.That(listener.Orders, Is.EqualTo(new[]
            {
                (typeof(WorldSellToMerchant), Produce, 3, 3 * ProducePrice, true),
                (typeof(WorldBuyFromMerchant), Seeds, 2, 2 * SeedPrice, true),
            }));
        }

        [Test]
        public void ARefusedOrder_GoesBackToItsSender_WhoseCopyRefusesItAlike_AndHears()
        {
            WorldModel       world    = AliceInAWorld(nearTheMerchant: false, (Produce, 5));
            WorldModel       alices   = TestModels.OwnerCopyOf(world, Alice);
            MerchantListener listener = new MerchantListener();
            alices.ClientListener = listener;

            WorldSellToMerchant sell = new WorldSellToMerchant(Produce, 2);
            Assert.That(TestModels.ExecuteFrom(world, Alice, sell), Is.EqualTo(MerchantResults.NotNearMerchant));
            Assert.That(TestModels.Execute(alices, TestModels.AsSent(sell)), Is.EqualTo(MerchantResults.NotNearMerchant));

            Assert.That(listener.Orders.Single().Ran, Is.False);
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
        }

        // Buying

        [Test]
        public void Buying_NearTheMerchant_TakesThePrice_AndPutsTheItemsInTheInventory()
        {
            WorldModel world = AliceInAWorld(nearTheMerchant: true, (Coin, 3 * SeedPrice + 1));

            Assert.That(Buy(world, Seeds, 3), Is.EqualTo(MetaActionResult.Success));

            Assert.That((InventoryOf(world).Items.GetValueOrDefault(Coin), InventoryOf(world).Items.GetValueOrDefault(Seeds)), Is.EqualTo((1, 3)));
        }

        [Test]
        public void Buying_AwayFromTheMerchant_IsRefused_AndTheCoinsStay()
        {
            WorldModel world = AliceInAWorld(nearTheMerchant: false, (Coin, SeedPrice));
            Assert.That(Buy(world, Seeds, 1), Is.EqualTo(MerchantResults.NotNearMerchant));
            Assert.That(InventoryOf(world).Items.GetValueOrDefault(Coin), Is.EqualTo(SeedPrice));
        }

        [Test]
        public void Buying_IsRefused_ForWhatTheMerchantDoesntSell_OrCantBePaidFor_OrWontFit_AndChangesNothing()
        {
            WorldModel world = AliceInAWorld(nearTheMerchant: true, (Coin, SeedPrice));

            foreach (ItemTypeId item in NotSold)
                Assert.That(Buy(world, item, 1), Is.EqualTo(MerchantResults.NotSoldHere), item.ToString());
            Assert.That(Buy(world, ItemTypeId.FromString("gold"), 1), Is.EqualTo(MerchantResults.NotSoldHere), "an item type the config doesn't have");
            Assert.That(Buy(world, Seeds, 2), Is.EqualTo(ActionResults.NotEnoughCoins));
            InventoryOf(world).Add(Seeds, Inventory.MaxCount);
            Assert.That(Buy(world, Seeds, 1), Is.EqualTo(ActionResults.InventoryFull));
            Assert.That(InventoryOf(world).Items.GetValueOrDefault(Coin), Is.EqualTo(SeedPrice));
        }

        /// <summary>
        /// A purchase that the world refuses for too few coins carries its total, so that the client can say how many coins it needs.
        /// That happens when the client's own check passed but the world's failed, e.g. because the coins were spent meanwhile.
        /// An order refused before the total is worked out, such as one for no items, carries 0.
        /// </summary>
        [Test]
        public void APurchaseRefusedForTooFewCoins_CarriesItsTotal()
        {
            WorldModel       world    = AliceInAWorld(nearTheMerchant: true, (Coin, SeedPrice));
            WorldModel       alices   = TestModels.OwnerCopyOf(world, Alice);
            MerchantListener listener = new MerchantListener();
            alices.ClientListener = listener;

            WorldBuyFromMerchant buy = new WorldBuyFromMerchant(Seeds, 2);
            Assert.That(TestModels.ExecuteFrom(world, Alice, buy), Is.EqualTo(ActionResults.NotEnoughCoins));
            Assert.That(TestModels.Execute(alices, TestModels.AsSent(buy)), Is.EqualTo(ActionResults.NotEnoughCoins));
            Assert.That(listener.Orders.Single(), Is.EqualTo((typeof(WorldBuyFromMerchant), Seeds, 2, 2 * SeedPrice, false)));

            Assert.That(MerchantRules.WhyNotBuy(world, Alice, Seeds, 0, out int none), Is.EqualTo(ActionResults.InvalidItemCount));
            Assert.That(none, Is.Zero, "refused before the total is worked out");
        }

        // The handout

        /// <summary>
        /// A player with almost no coins claims the handout beside the merchant, whatever else they hold.
        /// The world adds the handout's coins to the inventory in custody, and records the claim's time in the belongings in custody;
        /// the wait before the next claim counts from that time.
        /// </summary>
        [Test]
        public void TheHandout_ForAPlayerWithAlmostNoCoins_NearTheMerchant_PaysItsCoins_AndStartsTheWait()
        {
            WorldModel world = AliceInAWorld(nearTheMerchant: true, AllButTheCoin.Select(type => (type, 1)).Append((Coin, AlmostNone)).ToArray());
            MetaTime now = world.CurrentTime;

            Assert.That(MerchantRules.WhyNotClaimHandout(world, Alice), Is.EqualTo(MetaActionResult.Success), "only coins count, not what else she could sell");
            Assert.That(Claim(world), Is.EqualTo(MetaActionResult.Success));

            Assert.That(InventoryOf(world).Items.GetValueOrDefault(Coin), Is.EqualTo(AlmostNone + HandoutCoins));
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.HandoutClaimedAt, Is.EqualTo(now));
            Assert.That(Claim(world), Is.EqualTo(MerchantResults.HandoutTooSoon));
        }

        [Test]
        public void TheHandout_IsOnlyForAPlayerWithAlmostNoCoins_AndNothingElseCounts()
        {
            WorldModel world = AliceInAWorld(nearTheMerchant: true, (Coin, AlmostNone + 1));
            Assert.That(Claim(world), Is.EqualTo(MerchantResults.HandoutHasCoins));

            InventoryOf(world).Remove(Coin, 1);
            foreach (ItemTypeId item in AllButTheCoin)
                InventoryOf(world).Add(item, 1);
            InventoryOf(world).Add(Produce, 10);
            Assert.That(MerchantRules.WhyNotClaimHandout(world, Alice), Is.EqualTo(MetaActionResult.Success), "what else she holds doesn't count");
        }

        /// <summary>
        /// The handout can be claimed once per <see cref="GlobalConfig.MerchantHandoutCooldown"/>: a claim is refused until that long
        /// after the last claim, in world time.
        /// </summary>
        [Test]
        public void TheHandout_CanBeClaimedAgain_OnlyACooldownAfterTheLast()
        {
            WorldModel world     = AliceInAWorld(nearTheMerchant: true);
            MetaTime   claimedAt = world.CurrentTime;
            Assert.That(Claim(world), Is.EqualTo(MetaActionResult.Success));
            InventoryOf(world).Remove(Coin, HandoutCoins);

            MetaDuration cooldown = Config.Global.MerchantHandoutCooldown;
            TestModels.SetTime(world, claimedAt + cooldown - MetaDuration.FromSeconds(1));
            Assert.That(Claim(world), Is.EqualTo(MerchantResults.HandoutTooSoon));
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.HandoutAvailableAt(Config), Is.EqualTo(claimedAt + cooldown));

            TestModels.SetTime(world, claimedAt + cooldown);
            Assert.That(Claim(world), Is.EqualTo(MetaActionResult.Success));
            Assert.That(InventoryOf(world).Items.GetValueOrDefault(Coin), Is.EqualTo(HandoutCoins));
        }

        [Test]
        public void TheHandout_AwayFromTheMerchant_IsRefused_AndUsesNothing()
        {
            WorldModel world = AliceInAWorld(nearTheMerchant: false);
            Assert.That(Claim(world), Is.EqualTo(MerchantResults.NotNearMerchant));
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.HandoutClaimedAt, Is.EqualTo(MetaTime.Epoch));

            TestModels.StandAt(world, Alice, NearTheMerchant(world));
            Assert.That(Claim(world), Is.EqualTo(MetaActionResult.Success), "the day wasn't used");
        }

        [Test]
        public void TheHandout_OnTheServer_TheOwnersCopy_AndAnotherClients_Agrees()
        {
            WorldModel       world    = AliceInAWorld(nearTheMerchant: true);
            WorldModel       alices   = TestModels.OwnerCopyOf(world, Alice);
            WorldModel       others   = TestModels.ClientCopyOf(world);
            MerchantListener listener = new MerchantListener();
            alices.ClientListener = listener;

            WorldClaimHandoutFromMerchant claim = new WorldClaimHandoutFromMerchant();
            Assert.That(TestModels.ExecuteFrom(world, Alice, claim), Is.EqualTo(MetaActionResult.Success));
            WorldAction sent = TestModels.AsSent(claim);
            Assert.That(TestModels.Execute(alices, sent), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(others, sent), Is.EqualTo(MetaActionResult.Success));

            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(alices, Alice), MetaSerializationFlags.ComputeChecksum, alices.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(world, Alice), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(others), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(listener.Handouts, Is.EqualTo(new[] { HandoutCoins }));
        }

        /// <summary>
        /// The handout claim's time is part of the player's belongings, so it travels with them:
        /// it leaves home when the belongings are taken for a check-in, comes back when they are merged in at home, and is saved there.
        /// </summary>
        [Test]
        public void TheHandoutsTime_TravelsWithTheBelongingsInCustody()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            MetaTime    at     = TestModels.T0 - MetaDuration.FromHours(2);
            player.Belongings.HandoutClaimedAt = at;

            Belongings taken = player.TakeBelongings();
            Assert.That((taken.HandoutClaimedAt, player.Belongings.HandoutClaimedAt), Is.EqualTo((at, MetaTime.Epoch)));

            player.Belongings.MergeIn(taken);
            Assert.That(player.Belongings.HandoutClaimedAt, Is.EqualTo(at));
            Assert.That(TestModels.RestorePlayer(TestModels.Save(player)).Belongings.HandoutClaimedAt, Is.EqualTo(at), "saved at home");
        }

        /// <summary>A client listener that records what it hears of orders to the merchant and of handout claims.</summary>
        internal sealed class MerchantListener : IWorldModelClientListener
        {
            /// <summary>
            /// Each order heard of: the type of the order's action, the item, the count, the total in coins, and whether it ran.
            /// </summary>
            public readonly List<(Type Order, ItemTypeId Item, int Count, int Coins, bool Ran)> Orders = new List<(Type, ItemTypeId, int, int, bool)>();
            public readonly List<int> Handouts = new List<int>();

            public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }
            public void OnSellToMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result)
                => Orders.Add((typeof(WorldSellToMerchant), item, count, coins, result.IsSuccess));
            public void OnBuyFromMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result)
                => Orders.Add((typeof(WorldBuyFromMerchant), item, count, coins, result.IsSuccess));
            public void OnBuySecondHandFromMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result)
                => Orders.Add((typeof(WorldBuySecondHandFromMerchant), item, count, coins, result.IsSuccess));
            public void OnHandoutClaim(EntityId playerId, int coins, MetaActionResult result)
            {
                if (result.IsSuccess)
                    Handouts.Add(coins);
            }
        }
    }
}
