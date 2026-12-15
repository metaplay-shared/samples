using Game.Logic;
using WebClient.Components.Items;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests the list of the player's things at home that the home screen shows (<see cref="HomeInventory"/>): its order, and that
    /// the list is built again only when the inventory changes.
    /// The view itself is tested end to end in <see cref="HomeBelongingsViewTests"/>.
    /// </summary>
    [TestFixture]
    public class HomeInventoryTests
    {
        static readonly SharedGameConfig Config = E2EConfig.Config;
        static readonly ItemTypeId       Coin   = Config.CoinType.Id;

        static Inventory InventoryOf(params (ItemTypeId Type, int Count)[] items)
        {
            Inventory inventory = new Inventory();
            foreach ((ItemTypeId type, int count) in items)
                inventory.Add(type, count);
            return inventory;
        }

        /// <summary>
        /// The items are in the in-world inventory sheet's order, with the coins first and the rest in the config's order, whatever
        /// order the inventory has them in.
        /// Each has its name and icon from the config.
        /// </summary>
        [Test]
        public void TheItems_AreInTheInventorySheetsOrder_WithTheirNamesAndIcons()
        {
            List<ItemInfo> others = Config.Items.Values.Where(info => info.Id != Coin).Take(3).ToList();
            Assert.That(others, Has.Count.EqualTo(3), "the config has at least three item types besides the coin");
            Inventory inventory = InventoryOf((others[2].Id, 4), (Coin, 1234), (others[0].Id, 1), (others[1].Id, 7));

            HomeInventory home = new HomeInventory();
            Assert.That(home.Update(inventory, Config), Is.True);

            Assert.That(home.Items.Select(item => item.ItemId), Is.EqualTo(new[] { Coin.Value, others[0].Id.Value, others[1].Id.Value, others[2].Id.Value }));
            List<string> sheetOrder = InventoryOrder.Of(Config).Select(info => info.Id.Value).Where(id => inventory.Items.GetValueOrDefault(ItemTypeId.FromString(id)) > 0).ToList();
            Assert.That(home.Items.Select(item => item.ItemId), Is.EqualTo(sheetOrder));

            HomeInventoryItem coins = home.Items[0];
            Assert.That(coins.Name, Is.EqualTo(Config.CoinType.DisplayName));
            Assert.That(coins.Icon, Is.EqualTo(ItemIconRef.Of(Config.CoinType)));
            Assert.That(coins.Count, Is.EqualTo(1234));
            Assert.That(home.Items[2].Count, Is.EqualTo(7));
        }

        [Test]
        public void AnEmptyInventory_ShowsNothing()
        {
            HomeInventory home = new HomeInventory();
            home.Update(new Inventory(), Config);
            Assert.That(home.Items, Is.Empty);
        }

        /// <summary>
        /// An unchanged inventory keeps the list as it is, so that the view has nothing to render.
        /// Any change to it builds a new list: a count, or a type that comes or goes.
        /// </summary>
        [Test]
        public void TheList_IsBuiltAgain_OnlyWhenTheInventoryChanges()
        {
            ItemTypeId seed      = Config.Items.Keys.First(Config.Crops.ContainsKey);
            Inventory  inventory = InventoryOf((Coin, 5), (seed, 2));
            HomeInventory home   = new HomeInventory();
            home.Update(inventory, Config);
            IReadOnlyList<HomeInventoryItem> shown = home.Items;

            Assert.That(home.Update(inventory, Config), Is.False);
            Assert.That(home.Update(InventoryOf((Coin, 5), (seed, 2)), Config), Is.False, "the same items in another inventory");
            Assert.That(home.Items, Is.SameAs(shown));

            inventory.Add(Coin, 1);
            Assert.That(home.Update(inventory, Config), Is.True, "a count changed");
            Assert.That(home.Items, Is.Not.SameAs(shown));
            Assert.That(home.Items[0].Count, Is.EqualTo(6));

            inventory.Remove(seed, 2);
            Assert.That(home.Update(inventory, Config), Is.True, "a type went");
            Assert.That(home.Items.Select(item => item.ItemId), Is.EqualTo(new[] { Coin.Value }));
            Assert.That(home.Update(inventory, Config), Is.False);

            inventory.Add(seed, 1);
            Assert.That(home.Update(inventory, Config), Is.True, "a type came");
            Assert.That(home.Items.Select(item => item.ItemId), Is.EqualTo(new[] { Coin.Value, seed.Value }));
        }
    }
}
