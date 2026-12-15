using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the build's checks of the merchant's prices (<c>MerchantPrices.csv</c>), and of the handout's values in
    /// <c>Global.csv</c>.
    /// </summary>
    public partial class GameConfigBuildTests
    {
        /// <summary>
        /// The shipped prices make sense:
        /// <list type="bullet">
        /// <item>The merchant sells every seed, and buys everything but the coin, for less than it sells it for.</item>
        /// <item>It sells produce only second-hand, from its stock, and for no less than it pays for it.</item>
        /// <item>Every crop's harvest sells for more than its seed costs, so a cycle of buying, growing and selling pays.</item>
        /// <item>The handout buys at least one seed, and "almost no coins", the most that a player may hold and still claim the
        /// handout (<c>MerchantHandoutMaxCoins</c>), is too few to buy one.</item>
        /// </list>
        /// </summary>
        [Test]
        public async Task TheShippedMerchantPrices_MakeEveryCropPay_AndTheHandoutBuysASeed()
        {
            SharedGameConfig    config  = await BuildAndImportClientConfigAsync();
            HashSet<ItemTypeId> produce = config.Crops.Values.Select(crop => crop.Produce.GetItem(config).Id).ToHashSet();

            int cheapestSeed = int.MaxValue;
            foreach (ItemInfo item in config.Items.Values)
            {
                if (item.Id == config.CoinType.Id)
                {
                    Assert.That(config.MerchantPrices.ContainsKey(item.Id), Is.False, $"the merchant doesn't trade {item.Id}, the coin");
                    continue;
                }
                MerchantPriceInfo prices = config.MerchantPrices[item.Id];
                Assert.That(prices.SellPrice, Is.Not.Null, $"the merchant buys {item.Id}");
                int sell = prices.SellPrice.Value;
                if (prices.BuyPrice is int buy)
                    Assert.That(sell, Is.LessThan(buy), $"the merchant buys {item.Id} back for less than it sells it");
                if (config.Crops.ContainsKey(item.Id))
                {
                    Assert.That(prices.BuyPrice, Is.Not.Null, $"the merchant sells {item.Id}");
                    cheapestSeed = System.Math.Min(cheapestSeed, prices.BuyPrice.Value);
                }
                else if (produce.Contains(item.Id))
                {
                    Assert.That(prices.BuyPrice, Is.Null, $"the merchant doesn't sell {item.Id} but second-hand");
                    if (prices.SecondHandPrice is int secondHand)
                        Assert.That(secondHand, Is.GreaterThanOrEqualTo(sell), $"the merchant sells {item.Id} second-hand for no less than it pays");
                }
            }
            foreach (CropInfo crop in config.Crops.Values)
            {
                Assert.That(crop.ProduceCount * config.MerchantPrices[crop.Produce.GetItem(config).Id].SellPrice.Value, Is.GreaterThan(config.MerchantPrices[crop.ConfigKey].BuyPrice.Value),
                    $"a harvest of {crop.Seed} sells for more than the seed");
            }
            Assert.That(config.MerchantPrices[config.ShovelType.Id].BuyPrice, Is.Not.Null, "the merchant sells the shovel, the only way to get one");
            Assert.That(config.Global.MerchantHandoutCoins, Is.GreaterThanOrEqualTo(cheapestSeed));
            Assert.That(config.Global.MerchantHandoutMaxCoins, Is.LessThan(cheapestSeed), "a player with almost no coins can't buy a seed");
            Assert.That(config.MerchantPrices.Values.Any(prices => prices.SecondHandPrice != null), Is.True, "the merchant sells something second-hand, so its stock has a use");
        }

        /// <summary>
        /// A blank price cell leaves the price null, which means that the merchant doesn't trade the item type in that way, and a number
        /// is that price.
        /// </summary>
        [Test]
        public async Task ABlankPriceIsNull_AndANumberIsThatPrice()
        {
            string sourcesDir = await SourcesWithAsync("merchant-blank-price-sources", "MerchantPrices.csv",
                ShippedSheetWithRows("MerchantPrices.csv", "carrot-seeds,3,1,", "carrot,,2,3"));
            SharedGameConfig  config = ImportSharedForClient(await BuildArchiveAsync(sourcesDir));
            MerchantPriceInfo seeds  = config.MerchantPrices[ItemTypeId.FromString("carrot-seeds")];
            MerchantPriceInfo carrot = config.MerchantPrices[ItemTypeId.FromString("carrot")];

            Assert.That(seeds.BuyPrice, Is.EqualTo(3));
            Assert.That(seeds.SellPrice, Is.EqualTo(1));
            Assert.That(seeds.SecondHandPrice, Is.Null);
            Assert.That(carrot.BuyPrice, Is.Null);
            Assert.That(carrot.SellPrice, Is.EqualTo(2));
            Assert.That(carrot.SecondHandPrice, Is.EqualTo(3));
        }

        [Test]
        public async Task ASecondHandPriceBelowTheSellPriceIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("merchant-second-hand-below-sources", "MerchantPrices.csv",
                "Item #key,BuyPrice,SellPrice,SecondHandPrice",
                "carrot-seeds,3,,",
                "carrot,,2,1");
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "less than it pays for it (2)");
        }

        [Test]
        public async Task ASecondHandPriceOnWhatTheMerchantDoesntBuyIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("merchant-second-hand-unbought-sources", "MerchantPrices.csv",
                "Item #key,BuyPrice,SellPrice,SecondHandPrice",
                "carrot-seeds,3,,4");
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "a SecondHandPrice needs a SellPrice");
        }

        /// <summary>
        /// An item that the merchant always sells (it has a BuyPrice) has no stock to sell second-hand from, so a second-hand price on it
        /// is an error.
        /// </summary>
        [Test]
        public async Task ASecondHandPriceOnWhatTheMerchantAlwaysSellsIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("merchant-second-hand-always-sold-sources", "MerchantPrices.csv",
                "Item #key,BuyPrice,SellPrice,SecondHandPrice",
                "carrot-seeds,3,1,4");
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "always sells 'carrot-seeds' (it has a BuyPrice), so it keeps no second-hand stock");
        }

        /// <summary>A price's item type refers to the <c>Items</c> sheet, so the build itself refuses one that the sheet doesn't have.</summary>
        [Test]
        public async Task AMerchantPriceForAnUnknownItem_FailsTheBuild()
        {
            string sourcesDir = await SourcesWithAsync("merchant-unknown-sources", "MerchantPrices.csv",
                "Item #key,BuyPrice,SellPrice",
                "carrot-seeds,3,",
                "gold-seeds,5,");
            AssertBuildRefusesAReference(sourcesDir, "unknown item 'gold-seeds'");
        }

        [Test]
        public async Task TheMerchantBuyingTheCoinIsAnError()
        {
            string coin       = (await BuildAndImportClientConfigAsync()).CoinType.Id.ToString();
            string sourcesDir = await SourcesWithAsync("merchant-buys-coin-sources", "MerchantPrices.csv", await ShippedMerchantPricesWithAsync(coin, $"{coin},,1,"));
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "the coin it pays in");
        }

        /// <summary>
        /// Every item but the coin must be one that the merchant buys, so the build refuses an item with no row, and an item whose row
        /// has no SellPrice.
        /// </summary>
        [Test]
        public async Task AnItemTheMerchantDoesntBuyIsAnError()
        {
            SharedGameConfig config      = await BuildAndImportClientConfigAsync();
            ItemTypeId       unpriced    = config.Items.Values.First(item => item.ClothingSlot != null && config.MerchantPrices[item.Id].BuyPrice == null).Id;
            ItemTypeId       alwaysSold  = config.Items.Keys.First(item => config.Crops.ContainsKey(item) && config.MerchantPrices[item].BuyPrice != null);

            string noRow = await SourcesWithAsync("merchant-no-row-sources", "MerchantPrices.csv", await ShippedMerchantPricesWithAsync(unpriced.ToString(), null));
            AssertBuildReportedAnError(await BuildArchiveAsync(noRow), $"The merchant has no price for '{unpriced}'");

            int    buy      = config.MerchantPrices[alwaysSold].BuyPrice.Value;
            string noSell   = await SourcesWithAsync("merchant-no-sell-sources", "MerchantPrices.csv", await ShippedMerchantPricesWithAsync(alwaysSold.ToString(), $"{alwaysSold},{buy},,"));
            AssertBuildReportedAnError(await BuildArchiveAsync(noSell), $"The merchant doesn't buy '{alwaysSold}'");
        }

        /// <summary>
        /// Returns the lines of the shipped <c>MerchantPrices.csv</c>, with the row for <paramref name="item"/> replaced by
        /// <paramref name="row"/>, or removed if <paramref name="row"/> is null.
        /// If there was no row for the item, <paramref name="row"/> is added.
        /// So a test makes one change to sheets that otherwise build clean.
        /// </summary>
        static async Task<string[]> ShippedMerchantPricesWithAsync(string item, string row)
        {
            string[] lines   = await System.IO.File.ReadAllLinesAsync(System.IO.Path.Combine(SourcesDir(), "MerchantPrices.csv"));
            string[] without = lines.Where(line => !line.StartsWith(item + ",", System.StringComparison.Ordinal)).ToArray();
            return row == null ? without : without.Append(row).ToArray();
        }

        /// <summary>
        /// A price must be at least 1.
        /// A price of 0 is refused too, because a blank cell is how the sheet says that the merchant doesn't trade the item type in that way.
        /// </summary>
        [TestCase("-2")]
        [TestCase("0")]
        public async Task AMerchantPriceBelowOneIsAnError(string price)
        {
            string sourcesDir = await SourcesWithAsync($"merchant-below-one-{price}-sources", "MerchantPrices.csv",
                "Item #key,BuyPrice,SellPrice",
                "carrot-seeds,3,",
                $"carrot,,{price}");
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), $"The SellPrice of 'carrot' is {price}; it must be from 1 to");
        }

        [Test]
        public async Task AMerchantRowWithNoPriceIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("merchant-no-price-sources", "MerchantPrices.csv",
                "Item #key,BuyPrice,SellPrice",
                "carrot-seeds,3,",
                "carrot,,");
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "The merchant neither sells nor buys 'carrot'");
        }

        /// <summary>
        /// An item that the merchant both sells and buys back must be bought back for less than it sells for, so that buying and selling
        /// again can't make coins.
        /// </summary>
        [Test]
        public async Task BuyingBackForNoLessThanTheSellingPriceIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("merchant-buy-back-sources", "MerchantPrices.csv",
                "Item #key,BuyPrice,SellPrice",
                "carrot-seeds,3,3");
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "not less than it sells it for (3)");
        }

        [Test]
        public async Task AMerchantThatSellsNoSeedsIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("merchant-no-seeds-sources", "MerchantPrices.csv",
                "Item #key,BuyPrice,SellPrice",
                "carrot,,2");
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "The merchant sells no seeds");
        }

        [TestCase("MerchantHandoutCoins", "0", "MerchantHandoutCoins is 0")]
        [TestCase("MerchantHandoutCoins", "2", "less than the cheapest seed")]
        [TestCase("MerchantHandoutMaxCoins", "20", "MerchantHandoutMaxCoins is 20")]
        [TestCase("MerchantHandoutMaxCoins", "-1", "MerchantHandoutMaxCoins is -1")]
        [TestCase("MerchantHandoutMaxCoins", "3", "not below the cheapest seed (3)")]
        [TestCase("MerchantHandoutCooldown", "59m", "MerchantHandoutCooldown is 59m 0.000s; it must be from 1h 0m 0.000s to 30d 0h 0m 0.000s.")]
        [TestCase("MerchantHandoutCooldown", "30d 1s", "MerchantHandoutCooldown is 30d 0h 0m 1.000s; it must be from 1h 0m 0.000s to 30d 0h 0m 0.000s.")]
        [TestCase("MerchantStockMax", "0", "MerchantStockMax is 0")]
        [TestCase("MerchantStockMax", "10001", "MerchantStockMax is 10001")]
        public async Task AHandoutValueOutOfRangeIsAnError(string member, string value, string message)
        {
            string[] global = (await System.IO.File.ReadAllLinesAsync(System.IO.Path.Combine(SourcesDir(), "Global.csv")))
                .Where(line => !line.StartsWith(member + ",", System.StringComparison.Ordinal))
                .Append($"{member},{value}")
                .ToArray();
            string sourcesDir = await SourcesWithAsync($"handout-{member}-{value}-sources", "Global.csv", global);
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), message);
        }
    }
}
