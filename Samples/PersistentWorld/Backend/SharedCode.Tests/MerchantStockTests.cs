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
    /// Tests of the merchant's "stock" (<see cref="WorldModel.MerchantStock"/>): the items that players have sold to the merchant, and
    /// that the merchant sells second-hand.
    /// <list type="bullet">
    /// <item>When a player sells the merchant an item type that has a second-hand price, the items go into the world's stock, up to a
    /// cap.</item>
    /// <item>Other players then buy them second-hand, from the stock (<see cref="WorldBuySecondHandFromMerchant"/>), at the second-hand
    /// price, until it runs out.</item>
    /// <item>The merchant doesn't stock what it always sells, nor what it has no second-hand price for.</item>
    /// </list>
    /// Every order is one world action on the player's inventory in custody, so the stock changes the same way on every copy of the world.
    /// </summary>
    [TestFixture]
    public class MerchantStockTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 2);

        static SharedGameConfig Config  => TestModels.Config;
        static ItemTypeId       Coin    => TestModels.Coin;
        static ItemTypeId       Produce => TestModels.SecondHandProduce;
        static ItemTypeId       Seeds   => TestModels.BuyableSeed;
        static int SellPrice       => Config.MerchantPrices[Produce].SellPrice.Value;
        static int SecondHandPrice => Config.MerchantPrices[Produce].SecondHandPrice.Value;
        /// <summary>
        /// The most that any test here stocks of one item type.
        /// The tests' default world raises the stock's cap to at least this (<see cref="AWorld"/>).
        /// </summary>
        const int MostStocked = 3;

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        /// <summary>
        /// Creates a world with <paramref name="config"/>, with nobody in it yet.
        /// By default, the world has the shipped config, with the stock's cap raised to <see cref="MostStocked"/> if it is lower,
        /// so that only the cap's own test hits the cap.
        /// </summary>
        static WorldModel AWorld(SharedGameConfig config = null)
            => TestModels.CreateWorld(config ?? TestModels.ConfigWithGlobal(global => global.MerchantStockMax = System.Math.Max(global.MerchantStockMax, MostStocked)));

        static int _numSellers;

        /// <summary>Returns the id of a new player, who hasn't been in any world in these tests before.</summary>
        static EntityId NewSeller() => EntityId.Create(EntityKindCore.Player, (ulong)(100 + ++_numSellers));

        /// <summary>
        /// Puts the player's character at the world's merchant, or at the spawn point, and the player's belongings in the world's
        /// custody, with nothing but <paramref name="items"/>.
        /// </summary>
        static void NearTheMerchant(WorldModel world, EntityId playerId, bool nearTheMerchant = true, params (ItemTypeId Type, int Count)[] items)
        {
            TestModels.StandAt(world, playerId, nearTheMerchant ? MerchantTests.NearTheMerchant(world) : world.Layout.Spawn);
            TestModels.PutInCustody(world, playerId, items);
        }

        static Inventory InventoryOf(WorldModel world, EntityId playerId) => world.Custody.ByPlayer[playerId].Belongings.Inventory;

        static MetaActionResult Sell(WorldModel world, EntityId playerId, ItemTypeId item, int count)
            => TestModels.ExecuteFrom(world, playerId, new WorldSellToMerchant(item, count));

        static MetaActionResult BuySecondHand(WorldModel world, EntityId playerId, ItemTypeId item, int count)
            => TestModels.ExecuteFrom(world, playerId, new WorldBuySecondHandFromMerchant(item, count));

        /// <summary>
        /// Makes a new player sell <paramref name="count"/> of <paramref name="item"/> beside the merchant, and checks that the merchant
        /// pays for all of it.
        /// Then removes the player's character and belongings in custody from the world.
        /// </summary>
        static void SomeoneSells(WorldModel world, ItemTypeId item, int count)
        {
            EntityId sellerId = NewSeller();
            NearTheMerchant(world, sellerId, items: (item, count));
            Assert.That(Sell(world, sellerId, item, count), Is.EqualTo(MetaActionResult.Success));
            Assert.That(InventoryOf(world, sellerId).Items.GetValueOrDefault(Coin), Is.EqualTo(count * world.SharedConfig.MerchantPrices[item].SellPrice.Value), "the merchant pays for all of it");
            world.Characters.Remove(sellerId);
            world.Custody.ByPlayer.Remove(sellerId);
        }

        // Selling into the stock

        /// <summary>
        /// Selling produce that the merchant sells second-hand adds it to the stock, on the server's copy and on a client's copy alike.
        /// </summary>
        [Test]
        public void Selling_ProduceTheMerchantSellsSecondHand_AddsItToTheStock_OnEveryCopy()
        {
            WorldModel world = AWorld();
            NearTheMerchant(world, Alice, items: (Produce, 3));
            WorldModel client = TestModels.ClientCopyOf(world);

            WorldSellToMerchant sale = new WorldSellToMerchant(Produce, 3);
            Assert.That(TestModels.ExecuteFrom(world, Alice, sale), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(client, TestModels.AsSent(sale)), Is.EqualTo(MetaActionResult.Success));

            Assert.That((world.MerchantStock.Counts.GetValueOrDefault(Produce), client.MerchantStock.Counts.GetValueOrDefault(Produce)), Is.EqualTo((3, 3)));
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(world)));
        }

        /// <summary>
        /// At the shipped prices, the merchant buys a seed, the shovel and clothes, pays each one's sell price, and stocks none of them.
        /// The clothes are a garment that the merchant sells, and the config's first garment, whether the merchant sells it or not.
        /// </summary>
        [Test]
        public void Selling_ASeed_TheShovel_AndClothes_PaysTheirSellPrice_AndDoesntStockThem()
        {
            ItemTypeId soldGarment = TestModels.GarmentTypes.First(item => Config.MerchantPrices[item].BuyPrice != null);
            WorldModel world       = AWorld();
            foreach (ItemTypeId item in new[] { Seeds, TestModels.Shovel, soldGarment, TestModels.Garment }.Distinct())
            {
                Assert.That(Config.MerchantPrices[item].SellPrice, Is.Not.Null, $"the merchant buys {item}");
                SomeoneSells(world, item, 2);
            }
            Assert.That(world.MerchantStock.Counts, Is.Empty);
        }

        /// <summary>The merchant buys and pays for produce that has no second-hand price, but doesn't stock it.</summary>
        [Test]
        public void Selling_ProduceWithNoSecondHandPrice_DoesntStockIt()
        {
            SharedGameConfig config = TestModels.ConfigWithMerchantPrices(null, new MerchantPriceInfo(Produce, buyPrice: null, SellPrice, secondHandPrice: null));
            WorldModel world = AWorld(config);

            SomeoneSells(world, Produce, 2);
            Assert.That(world.MerchantStock.Counts, Is.Empty);
        }

        [Test]
        public void ARefusedSale_DoesntStockAnything()
        {
            WorldModel world = AWorld();
            NearTheMerchant(world, Alice, nearTheMerchant: false, (Produce, 2));
            Assert.That(Sell(world, Alice, Produce, 2), Is.EqualTo(MerchantResults.NotNearMerchant));
            Assert.That(world.MerchantStock.Counts, Is.Empty);
        }

        /// <summary>
        /// The stock holds at most <see cref="GlobalConfig.MerchantStockMax"/> of an item type.
        /// The merchant still buys and pays for the rest, but doesn't stock it.
        /// </summary>
        [Test]
        public void TheStock_IsCapped_AndTheMerchantStillPaysForWhatDoesntFit()
        {
            const int cap = 2;
            WorldModel world = AWorld(TestModels.ConfigWithGlobal(global => global.MerchantStockMax = cap));

            SomeoneSells(world, Produce, cap + 1);
            Assert.That(world.MerchantStock.Counts.GetValueOrDefault(Produce), Is.EqualTo(cap));
            SomeoneSells(world, Produce, 1);
            Assert.That(world.MerchantStock.Counts.GetValueOrDefault(Produce), Is.EqualTo(cap), "a full stock stays full");
        }

        // Buying second-hand, out of the stock

        [Test]
        public void BuyingSecondHand_TakesTheSecondHandPrice_PutsTheItemsInTheInventory_AndTakesThemOutOfTheStock()
        {
            WorldModel world = AWorld();
            SomeoneSells(world, Produce, 3);
            NearTheMerchant(world, Bob, items: (Coin, 2 * SecondHandPrice + 1));

            Assert.That(BuySecondHand(world, Bob, Produce, 2), Is.EqualTo(MetaActionResult.Success));

            Assert.That((InventoryOf(world, Bob).Items.GetValueOrDefault(Coin), InventoryOf(world, Bob).Items.GetValueOrDefault(Produce)), Is.EqualTo((1, 2)));
            Assert.That(world.MerchantStock.Counts.GetValueOrDefault(Produce), Is.EqualTo(1));
        }

        /// <summary>Buying the last of an item type removes its entry from the stock.</summary>
        [Test]
        public void BuyingTheWholeStock_EmptiesIt()
        {
            WorldModel world = AWorld();
            SomeoneSells(world, Produce, 2);
            NearTheMerchant(world, Bob, items: (Coin, 2 * SecondHandPrice));
            Assert.That(BuySecondHand(world, Bob, Produce, 2), Is.EqualTo(MetaActionResult.Success));
            Assert.That((world.MerchantStock.Counts.Count, InventoryOf(world, Bob).Items.GetValueOrDefault(Produce), InventoryOf(world, Bob).Items.GetValueOrDefault(Coin)), Is.EqualTo((0, 2, 0)));
        }

        [Test]
        public void BuyingMoreThanIsInStock_IsRefused_AndTheCoinsStay()
        {
            WorldModel world = AWorld();
            SomeoneSells(world, Produce, 1);
            NearTheMerchant(world, Bob, items: (Coin, 2 * SecondHandPrice));

            Assert.That(BuySecondHand(world, Bob, Produce, 2), Is.EqualTo(MerchantResults.OutOfStock));
            Assert.That(world.MerchantStock.Counts.GetValueOrDefault(Produce), Is.EqualTo(1), "the stock is untouched");
            Assert.That((InventoryOf(world, Bob).Items.GetValueOrDefault(Coin), InventoryOf(world, Bob).Items.GetValueOrDefault(Produce)), Is.EqualTo((2 * SecondHandPrice, 0)));
        }

        /// <summary>
        /// Two players order the last item in stock.
        /// The world runs orders one at a time, so the order that reaches the world first gets the item, and the other player keeps their
        /// coins.
        /// </summary>
        [Test]
        public void TwoPlayersOrderingTheLastOne_ExactlyOneGetsIt()
        {
            WorldModel world = AWorld();
            SomeoneSells(world, Produce, 1);
            NearTheMerchant(world, Alice, items: (Coin, SecondHandPrice));
            NearTheMerchant(world, Bob, items: (Coin, SecondHandPrice));

            Assert.That(BuySecondHand(world, Bob, Produce, 1), Is.EqualTo(MetaActionResult.Success), "Bob's reaches the world first");
            Assert.That(BuySecondHand(world, Alice, Produce, 1), Is.EqualTo(MerchantResults.OutOfStock));
            Assert.That((InventoryOf(world, Bob).Items.GetValueOrDefault(Produce), InventoryOf(world, Bob).Items.GetValueOrDefault(Coin)), Is.EqualTo((1, 0)));
            Assert.That((InventoryOf(world, Alice).Items.GetValueOrDefault(Produce), InventoryOf(world, Alice).Items.GetValueOrDefault(Coin)), Is.EqualTo((0, SecondHandPrice)), "Alice keeps her coins");
            Assert.That(world.MerchantStock.Counts, Is.Empty);
        }

        [Test]
        public void BuyingSecondHand_AwayFromTheMerchant_IsRefused_AndLeavesTheStock()
        {
            WorldModel world = AWorld();
            SomeoneSells(world, Produce, 2);
            NearTheMerchant(world, Bob, nearTheMerchant: false, (Coin, SecondHandPrice));
            Assert.That(BuySecondHand(world, Bob, Produce, 1), Is.EqualTo(MerchantResults.NotNearMerchant));
            Assert.That((world.MerchantStock.Counts.GetValueOrDefault(Produce), InventoryOf(world, Bob).Items.GetValueOrDefault(Coin)), Is.EqualTo((2, SecondHandPrice)));
        }

        [Test]
        public void BuyingSecondHand_IsRefused_ForWhatTheMerchantDoesntSellSecondHand_OrCantBePaidFor()
        {
            WorldModel world = AWorld();
            SomeoneSells(world, Produce, MostStocked);
            NearTheMerchant(world, Bob, items: (Coin, SecondHandPrice));
            foreach (ItemInfo item in Config.Items.Values.Where(item => !Config.MerchantPrices.TryGetValue(item.Id, out MerchantPriceInfo prices) || prices.SecondHandPrice == null))
                Assert.That(BuySecondHand(world, Bob, item.Id, 1), Is.EqualTo(MerchantResults.NotSoldSecondHand), item.Id.ToString());
            Assert.That(BuySecondHand(world, Bob, ItemTypeId.FromString("gold"), 1), Is.EqualTo(MerchantResults.NotSoldSecondHand), "an item type the config doesn't have");
            Assert.That(BuySecondHand(world, Bob, Produce, 0), Is.EqualTo(ActionResults.InvalidItemCount));
            Assert.That(BuySecondHand(world, Bob, Produce, 2), Is.EqualTo(ActionResults.NotEnoughCoins));
            Assert.That(BuySecondHand(world, Bob, Produce, int.MaxValue), Is.EqualTo(MerchantResults.OrderTooLarge));
            InventoryOf(world, Bob).Add(Produce, Inventory.MaxCount);
            Assert.That(BuySecondHand(world, Bob, Produce, 1), Is.EqualTo(ActionResults.InventoryFull));
            Assert.That(InventoryOf(world, Bob).Items.GetValueOrDefault(Coin), Is.EqualTo(SecondHandPrice));
        }

        /// <summary>
        /// A second-hand purchase takes the same items from the stock on the server's copy, the buyer's client's copy and another
        /// client's copy.
        /// Only the buyer's inventory changes, and every copy ends up the same.
        /// The buyer's client hears of the purchase, with its total.
        /// </summary>
        [Test]
        public void BuyingSecondHand_OnTheServer_TheBuyersCopy_AndAnotherClients_Agrees()
        {
            WorldModel world = AWorld();
            SomeoneSells(world, Produce, 3);
            NearTheMerchant(world, Bob, items: (Coin, SecondHandPrice));
            WorldModel bobs   = TestModels.OwnerCopyOf(world, Bob);
            WorldModel client = TestModels.ClientCopyOf(world);
            Assert.That(client.MerchantStock.Counts.GetValueOrDefault(Produce), Is.EqualTo(3), "a joining client is sent the stock");
            MerchantTests.MerchantListener listener = new MerchantTests.MerchantListener();
            bobs.ClientListener = listener;

            WorldBuySecondHandFromMerchant buy = new WorldBuySecondHandFromMerchant(Produce, 1);
            Assert.That(TestModels.ExecuteFrom(world, Bob, buy), Is.EqualTo(MetaActionResult.Success));
            WorldAction sent = TestModels.AsSent(buy);
            Assert.That(TestModels.Execute(bobs, sent), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(client, sent), Is.EqualTo(MetaActionResult.Success));

            Assert.That((world.MerchantStock.Counts.GetValueOrDefault(Produce), bobs.MerchantStock.Counts.GetValueOrDefault(Produce), client.MerchantStock.Counts.GetValueOrDefault(Produce)), Is.EqualTo((2, 2, 2)));
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(bobs.Custody.ByPlayer.GetValueOrDefault(Bob), MetaSerializationFlags.ComputeChecksum, bobs.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(world.Custody.ByPlayer.GetValueOrDefault(Bob), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(TestModels.Checksummed(bobs), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(listener.Orders, Is.EqualTo(new[] { (typeof(WorldBuySecondHandFromMerchant), Produce, 1, SecondHandPrice, true) }));
        }

        /// <summary>The stock is saved with the world, so a restored world still has it.</summary>
        [Test]
        public void TheStock_IsSaved_AndRestored()
        {
            WorldModel world = AWorld();
            SomeoneSells(world, Produce, MostStocked);
            WorldModel restored = TestModels.RestoreWorld(TestModels.Save(world), world.CurrentTime);
            Assert.That(restored.MerchantStock.Counts, Is.EqualTo(world.MerchantStock.Counts));
            Assert.That(restored.MerchantStock.Counts.GetValueOrDefault(Produce), Is.EqualTo(MostStocked));
        }
    }
}
