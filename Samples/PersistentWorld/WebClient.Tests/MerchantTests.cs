using System.Globalization;
using System.Text.RegularExpressions;
using Game.Logic;
using Microsoft.Playwright;
using WebClient.Components;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the merchant, through the real server:
/// <list type="bullet">
/// <item>buying seeds from the merchant, and selling produce to it;</item>
/// <item>the merchant not being offered away from it, and an order sent from there being refused, with nothing taken;</item>
/// <item>the merchant's "handout" of coins for a broke player.</item>
/// </list>
/// Requires a running game server and web client.
/// <para>
/// The tiles come from the world's layout (see <see cref="E2EMap"/>): the merchant, used from open ground beside it, and the
/// allotment nearest the spawn point.
/// The items, the prices, the starter kit, the allotment's price and the handout are read from the config (see <see cref="E2EConfig"/>)
/// rather than restated.
/// </para>
/// </summary>
[TestFixture]
public class MerchantTests : MultiplayerPageTest
{
    private static readonly string BaseUrl     = ClientUrl();
    private static readonly string AnywhereUrl = ClientUrl(query: "merchantAnywhere=1");
    static readonly string Coin         = E2EConfig.Currency;
    static readonly int    StarterCoins = E2EConfig.StarterCoins;
    static readonly int    HandoutCoins = E2EConfig.Global.MerchantHandoutCoins;
    static readonly int    HandoutMax   = E2EConfig.Global.MerchantHandoutMaxCoins;

    /// <summary>
    /// The seed that the tests buy: one that the merchant sells and a new player holds some of, and that a new player can afford two of.
    /// </summary>
    static readonly string Seed         = E2EConfig.StarterSeeds.First(seed => E2EConfig.BuyPrice(seed) is int price && 2 * price <= StarterCoins);
    static readonly string SeedName     = E2EConfig.DisplayName(Seed);
    static readonly int    SeedPrice    = E2EConfig.BuyPrice(Seed)!.Value;
    static readonly int    StarterSeeds = E2EConfig.StarterHeld(Seed);

    /// <summary>The seed that a test grows, which is the one that ripens soonest, and its produce, which the merchant must buy.</summary>
    static readonly string GrownSeed    = E2EConfig.StarterSeed;
    static readonly string Produce      = E2EConfig.Produce(GrownSeed);
    static readonly string ProduceName  = E2EConfig.DisplayName(Produce);
    static readonly int    ProducePrice = E2EConfig.SellPrice(Produce) is int price ? price : throw new InvalidOperationException($"The merchant doesn't buy '{Produce}', which this test sells.");
    static readonly int    Harvest      = E2EConfig.ProduceCount(GrownSeed);

    /// <summary>Long enough for the crop to ripen after it was seen planted, with room for a slow machine.</summary>
    static readonly float RipenTimeoutMs = E2EConfig.RipenTimeoutMs(GrownSeed);

    /// <summary>
    /// What <see cref="GrantUrl"/> grants: two kinds of produce that the merchant buys.
    /// The first kind comes first in the merchant's sheet.
    /// </summary>
    static readonly string FirstProduce  = E2EConfig.SellableProduce[0];
    static readonly string SecondProduce = E2EConfig.SellableProduce.Count > 1 ? E2EConfig.SellableProduce[1] : throw new InvalidOperationException("The merchant buys only one kind of produce, and this test needs two.");
    const int GrantedFirst  = 2;
    const int GrantedSecond = 3;

    private static readonly string GrantUrl = ClientUrl(query: $"grant={FirstProduce}:{GrantedFirst},{SecondProduce}:{GrantedSecond}");

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    static ILocator MerchantAction(GamePlayer player) => player.Page.GetByTestId("merchant-action");
    static ILocator MerchantSheet(GamePlayer player)  => player.Page.GetByTestId("merchant-sheet");
    static ILocator MerchantNote(GamePlayer player)   => player.NotesFrom(MapNoteSource.Merchant).Last;
    static ILocator Row(GamePlayer player, string itemId) => player.Page.Locator($"[data-testid='merchant-row'][data-item-id='{itemId}']");
    static ILocator Confirm(GamePlayer player)        => player.Page.GetByTestId("merchant-confirm");
    static ILocator Handout(GamePlayer player)        => player.Page.GetByTestId("merchant-handout");
    static ILocator Claim(GamePlayer player)          => player.Page.GetByTestId("merchant-claim");
    static ILocator HandoutTab(GamePlayer player)     => player.Page.GetByTestId("merchant-tab-handout");
    static ILocator HandoutMarker(GamePlayer player) => player.Page.GetByTestId("merchant-handout-marker");
    static ILocator Tab(GamePlayer player, string tab) => player.Page.GetByTestId($"merchant-tab-{tab}");

    /// <summary>The tabs that list items, by the end of their test id, in the sheet's order.</summary>
    static readonly string[] ItemTabs = { "buy", "sell", "second-hand" };

    /// <summary>All of the merchant's tabs, by their test ids, in the sheet's order.</summary>
    static readonly string[] AllTabIds = { "merchant-tab-buy", "merchant-tab-sell", "merchant-tab-second-hand", "merchant-tab-handout" };

    /// <summary>The merchant's tabs are on one row inside the tab list, and each tab's name shows whole, on one line.</summary>
    static async Task ExpectTheTabsFitAsync(GamePlayer player)
    {
        string problem = await player.Page.EvaluateAsync<string>(@"() => {
            const list = document.querySelector('.merchant-tabs');
            const tabs = [...list.querySelectorAll('[role=tab]')];
            const row  = list.getBoundingClientRect();
            for (const tab of tabs) {
                const box = tab.getBoundingClientRect();
                if (Math.abs(box.top - tabs[0].getBoundingClientRect().top) > 0.5) return `${tab.id} is on another row`;
                if (box.left < row.left - 0.5 || box.right > row.right + 0.5) return `${tab.id} reaches out of the tab list`;
                if (tab.scrollWidth > tab.clientWidth + 0.5) return `${tab.id}'s name is wider than the tab (${tab.scrollWidth} > ${tab.clientWidth})`;
                if (box.height > parseFloat(getComputedStyle(tab).minHeight) + 0.5) return `${tab.id}'s name wraps (${box.height} px high)`;
            }
            return list.scrollWidth > list.clientWidth + 0.5 ? 'the tab list overflows' : '';
        }");
        Assert.That(problem, Is.Empty, "the merchant's tabs fit on one row");
    }

    /// <summary>Where each of the merchant's tabs is across the sheet, and how wide, to see that none moves.</summary>
    static Task<string> TabPlacesAsync(GamePlayer player) => player.Page.EvaluateAsync<string>(
        "() => [...document.querySelectorAll('.merchant-tabs [role=tab]')].map(tab => `${tab.id} at ${tab.offsetLeft}, ${tab.offsetWidth} wide`).join('; ')");

    /// <summary>
    /// Bring the merchant into view, and walk to the tile beside it (<see cref="E2EMap.MerchantUseTile"/>).
    /// The camera pans in both directions at once, so when its centre reaches the merchant's column it can still be moving.
    /// So the tap waits until the camera has stopped.
    /// </summary>
    async Task WalkToTheMerchantAsync(GamePlayer player)
    {
        E2EMap map = await player.WorldMapAsync();
        await player.Page.GetByTestId("pan-merchant").ClickAsync();
        await Expect(player.Map).ToHaveAttributeAsync("data-center-x", map.MerchantCentre.X.ToString("0.00", CultureInfo.InvariantCulture));
        await player.WaitForCameraAtRestAsync();
        await player.WalkToAsync(map.MerchantUseTile);
    }

    async Task OpenTheMerchantAsync(GamePlayer player)
    {
        await MerchantAction(player).ClickAsync();
        await Expect(MerchantSheet(player)).ToBeVisibleAsync();
    }

    async Task CloseTheMerchantAsync(GamePlayer player)
    {
        if (await MerchantSheet(player).CountAsync() > 0)
            await player.Page.GetByRole(AriaRole.Button, new() { Name = "Close merchant" }).ClickAsync();
        await Expect(MerchantSheet(player)).ToHaveCountAsync(0);
    }

    /// <summary>Pick <paramref name="count"/> in the sheet's quantity picker for the selected row.</summary>
    async Task SetQuantityAsync(GamePlayer player, int count)
    {
        ILocator quantity = player.Page.GetByTestId("merchant-quantity");
        await quantity.FillAsync(count.ToString(CultureInfo.InvariantCulture));
        await quantity.PressAsync("Tab");
        await Expect(quantity).ToHaveValueAsync(count.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// The tab shown lists <paramref name="items"/> in groups by category, each headed by its category's name, in the order of the
    /// ItemCategories sheet.
    /// A tab with only one group shows its heading too.
    /// </summary>
    async Task ExpectGroupsAsync(GamePlayer player, IEnumerable<string> items)
    {
        string[] headings = E2EConfig.ItemCategoriesInOrder
            .Where(category => items.Any(item => E2EConfig.CategoryOf(item).Id == category.Id))
            .Select(category => category.DisplayName).ToArray();
        await Expect(player.Page.GetByTestId("merchant-group")).ToHaveTextAsync(headings);
    }

    /// <summary>The merchant's row for <paramref name="item"/> shows its icon: its art when it has some, and otherwise its emoji.</summary>
    async Task ExpectRowIconAsync(GamePlayer player, string item)
    {
        if (E2EConfig.IconArt(item) is string art)
            await Expect(Row(player, item).Locator("img.item-icon")).ToHaveAttributeAsync("data-icon-art", art);
        else
            await Expect(Row(player, item).Locator(".item-icon")).ToHaveTextAsync(E2EConfig.Icon(item));
    }

    /// <summary>A screenshot of <paramref name="player"/>'s page, attached for a look.</summary>
    static async Task ScreenshotAsync(GamePlayer player, string file, string description)
    {
        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, file);
        await player.Page.WaitForFunctionAsync("() => [...document.querySelectorAll('img.item-icon')].every(img => img.complete && img.naturalWidth > 0)");
        // The sheet slides in when it opens.
        await player.Page.WaitForTimeoutAsync(500);
        await player.Page.ScreenshotAsync(new() { Path = path });
        TestContext.AddTestAttachment(path, description);
    }

    [Test]
    public async Task BuyingSeeds_NearTheMerchant_TakesTheCoins_AndBringsTheSeeds()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // Away from the merchant, the merchant isn't offered.
        await Expect(MerchantAction(alice)).ToHaveCountAsync(0);

        await WalkToTheMerchantAsync(alice);
        await OpenTheMerchantAsync(alice);

        // The sheet opens on the Buy tab, which comes first.
        // The Sell tab has her seeds, at the price the merchant pays for them, and not her coins.
        Assert.That(await alice.Page.Locator(".merchant-tabs [role=tab]").EvaluateAllAsync<string[]>("tabs => tabs.map(tab => tab.id)"), Is.EqualTo(AllTabIds));
        await Expect(Tab(alice, "buy")).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(Row(alice, Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {SeedPrice} coins each, {StarterSeeds} held");
        await ExpectRowIconAsync(alice, Seed);
        // The Buy tab lists what the merchant always sells in groups by category, in the order of the ItemCategories sheet.
        await ExpectGroupsAsync(alice, E2EConfig.AlwaysSold);
        await Expect(alice.Page.GetByRole(AriaRole.List, new() { Name = $"{E2EConfig.CategoryName(Seed)} for sale" }).Locator($"[data-item-id='{Seed}']")).ToBeVisibleAsync();
        await ScreenshotAsync(alice, "merchant-buy-seeds.png", "The merchant's Buy tab with the seeds");
        await Tab(alice, "sell").ClickAsync();
        await Expect(Row(alice, Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {CoinsEach(E2EConfig.SellPrice(Seed)!.Value)}, {StarterSeeds} held");
        // The Sell tab heads its groups too, even if what she holds is all in one category.
        await ExpectGroupsAsync(alice, E2EConfig.StarterInventory.Where(item => E2EConfig.SellPrice(item) != null));
        await Expect(alice.Page.GetByRole(AriaRole.List, new() { Name = $"Your {E2EConfig.CategoryName(Seed).ToLowerInvariant()}" }).Locator($"[data-item-id='{Seed}']")).ToBeVisibleAsync();
        await Expect(Row(alice, Coin)).ToHaveCountAsync(0);

        // The Handout tab has no marker.
        // It says why the handout isn't hers, and has no rows and no claim button.
        await Expect(HandoutMarker(alice)).ToBeHiddenAsync();
        await Expect(HandoutTab(alice)).ToHaveAccessibleNameAsync("Handout");
        await HandoutTab(alice).ClickAsync();
        await Expect(alice.Page.GetByTestId("merchant-handout-why")).ToHaveTextAsync($"The merchant's handout is for players down to their last {(HandoutMax == 1 ? "1 coin" : $"{HandoutMax} coins")}.");
        await Expect(alice.Page.GetByTestId("merchant-row")).ToHaveCountAsync(0);
        await Expect(Claim(alice)).ToHaveCountAsync(0);
        await Tab(alice, "buy").ClickAsync();

        await Row(alice, Seed).ClickAsync();
        await SetQuantityAsync(alice, 2);
        await Expect(alice.Page.GetByTestId("merchant-total")).ToHaveTextAsync($"{2 * SeedPrice}");
        await Confirm(alice).ClickAsync();

        await Expect(MerchantNote(alice)).ToHaveTextAsync($"Bought {SeedName} ×2", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins - 2 * SeedPrice} coins");
        await Expect(Row(alice, Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {SeedPrice} coins each, {StarterSeeds + 2} held");

        // She closes the sheet and walks away, and the merchant is no longer offered.
        await CloseTheMerchantAsync(alice);
        // Walk to open ground a few tiles from the merchant, which is in view from beside the merchant, but not next to it.
        E2EMap map = await alice.WorldMapAsync();
        await alice.WalkToAsync(map.OpenGroundNear(map.Merchant, 3));
        await Expect(MerchantAction(alice)).ToHaveCountAsync(0);
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds + 2}");
    }

    /// <summary>
    /// With the client offering the merchant anywhere (<c>?merchantAnywhere=1</c>), orders sent away from the merchant reach the world,
    /// which refuses them.
    /// The coins stay in the inventory, and a refused handout claim uses nothing up, so the handout is offered again.
    /// </summary>
    [Test]
    public async Task AwayFromTheMerchant_TheWorldRefusesAnOrder_AndNothingChanges()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(AnywhereUrl);
        await alice.CreateWorldAsync();
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });

        await OpenTheMerchantAsync(alice);
        await Row(alice, Seed).ClickAsync();
        await Confirm(alice).ClickAsync();
        await Expect(MerchantNote(alice)).ToHaveTextAsync("You weren't next to the merchant.", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins} coins");
        await CloseTheMerchantAsync(alice);

        // Once Alice is broke, she is offered the handout anywhere too.
        // The world refuses that claim as well, and the claim uses nothing up.
        await alice.DropAsync(Coin, StarterCoins);
        await Expect(alice.Coins).ToHaveAccessibleNameAsync("0 coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await OpenTheMerchantAsync(alice);
        await HandoutTab(alice).ClickAsync();
        await Claim(alice).ClickAsync();
        await Expect(MerchantNote(alice)).ToHaveTextAsync("You weren't next to the merchant.", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Claim(alice)).ToBeVisibleAsync();
        await Expect(alice.Coins).ToHaveAccessibleNameAsync("0 coins");
    }

    [Test]
    public async Task SellingProduce_NearTheMerchant_PaysTheCoins()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();

        // Grow a crop on her own allotment.
        await alice.BuyNearestAllotmentAsync();
        int coins = StarterCoins - E2EConfig.Global.AllotmentPrice;
        await alice.PlantAsync(GrownSeed);
        await alice.WaitForCropsAsync(seen => seen.Count == 1, "the crop on the map");
        await alice.CloseInventoryAsync();
        await alice.WaitForCropsAsync(seen => seen.Count == 1 && seen[0].Ripe && seen[0].Highlighted, "the crop ripe and in reach", RipenTimeoutMs);
        await alice.HarvestAction.ClickAsync();
        await Expect(alice.ItemNote).ToHaveTextAsync($"Harvested {ProduceName} ×{Harvest}", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // Go straight from her allotment to the merchant.
        // The view pans there first, so the tap is near the middle of the map, clear of the pills over its lower part.
        await WalkToTheMerchantAsync(alice);
        await OpenTheMerchantAsync(alice);

        // On the Sell tab, she picks her produce. The quantity starts at one, and she raises it to her whole harvest.
        await Expect(alice.Page.GetByTestId("merchant-tab-buy")).ToHaveAttributeAsync("aria-selected", "true");
        await alice.Page.GetByTestId("merchant-tab-sell").ClickAsync();
        await Expect(Row(alice, Produce)).ToHaveAccessibleNameAsync($"{ProduceName}, {ProducePrice} coins each, {E2EConfig.StarterHeld(Produce) + Harvest} held");
        await Row(alice, Produce).ClickAsync();
        await Expect(Confirm(alice)).ToHaveAccessibleNameAsync($"Sell 1 {ProduceName} for {CoinsLabel(ProducePrice)}");
        if (Harvest > 1)
            await SetQuantityAsync(alice, Harvest);
        await Expect(Confirm(alice)).ToHaveAccessibleNameAsync($"Sell {Harvest} {ProduceName} for {CoinsLabel(Harvest * ProducePrice)}");
        await Confirm(alice).ClickAsync();

        await Expect(MerchantNote(alice)).ToHaveTextAsync($"Sold {ProduceName} ×{Harvest} for {Harvest * ProducePrice} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{coins + Harvest * ProducePrice} coins");
        await Expect(Row(alice, Produce)).ToHaveCountAsync(0);
    }

    /// <summary>
    /// A garment in the inventory sells to the merchant like produce, from its category's group in the Sell tab.
    /// The coins come, the garment goes, and the merchant doesn't sell it second-hand, because the merchant stocks only what has a
    /// second-hand price, and no garment has one.
    /// The garment is the first one with a sell price that the starter kit doesn't give, and it is granted through the page URL
    /// (<c>?grant=</c>).
    /// </summary>
    [Test]
    public async Task SellingAGarment_NearTheMerchant_PaysItsSellPrice_AndIsntSoldSecondHand()
    {
        string garment = E2EConfig.GarmentTypes.First(item => E2EConfig.SellPrice(item) != null && E2EConfig.StarterCount(item) == 0);
        string name    = E2EConfig.DisplayName(garment);
        int    price   = E2EConfig.SellPrice(garment)!.Value;

        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(ClientUrl(query: $"grant={garment}:1"));
        await alice.CreateWorldAsync();
        await WalkToTheMerchantAsync(alice);
        await OpenTheMerchantAsync(alice);

        await alice.Page.GetByTestId("merchant-tab-sell").ClickAsync();
        await Expect(alice.Page.GetByTestId("merchant-group").Filter(new() { HasText = E2EConfig.CategoryName(garment) })).ToBeVisibleAsync();
        await Expect(Row(alice, garment)).ToHaveAccessibleNameAsync($"{name}, {CoinsEach(price)}, 1 held");
        await Row(alice, garment).ClickAsync();
        await Expect(Confirm(alice)).ToHaveAccessibleNameAsync($"Sell 1 {name} for {(price == 1 ? "1 coin" : $"{price} coins")}");
        await ScreenshotAsync(alice, "merchant-sell-garment.png", "The merchant's Sell tab with a garment");
        await Confirm(alice).ClickAsync();

        await Expect(MerchantNote(alice)).ToHaveTextAsync($"Sold {name} ×1 for {(price == 1 ? "1 coin" : $"{price} coins")}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins + price} coins");
        await Expect(Row(alice, garment)).ToHaveCountAsync(0);
        await alice.Page.GetByTestId("merchant-tab-second-hand").ClickAsync();
        await Expect(Row(alice, garment)).ToHaveCountAsync(0);
    }

    /// <summary>A price as a row of the merchant's sheet says it: "1 coin each" or "5 coins each".</summary>
    static string CoinsEach(int price) => price == 1 ? "1 coin each" : $"{price} coins each";

    /// <summary>An amount of coins as the order button says it: "1 coin" or "5 coins".</summary>
    static string CoinsLabel(int coins) => coins == 1 ? "1 coin" : $"{coins} coins";

    /// <summary>
    /// With two kinds of produce, selling out the selected one leaves nothing selected and no order button.
    /// The selection doesn't move on to the next kind under the same button, so a second tap can't sell it by accident.
    /// The Sell tab lists the produce and the starter kit's items in groups by category, in the order of the ItemCategories sheet.
    /// The produce is granted through the page URL (<c>?grant=</c>, a development action) rather than grown.
    /// </summary>
    [Test]
    public async Task SellingOutTheSelectedProduce_SelectsNothing_SoASecondTapSellsNothingElse()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(GrantUrl);
        await alice.CreateWorldAsync();
        await WalkToTheMerchantAsync(alice);
        await OpenTheMerchantAsync(alice);

        // On the Sell tab, what she holds is in groups by category, and she picks the first produce, and all of it.
        string firstName   = E2EConfig.DisplayName(FirstProduce);
        string secondName  = E2EConfig.DisplayName(SecondProduce);
        int    firstPrice  = E2EConfig.SellPrice(FirstProduce)!.Value;
        int    secondPrice = E2EConfig.SellPrice(SecondProduce)!.Value;
        int    firstHeld   = E2EConfig.StarterHeld(FirstProduce) + GrantedFirst;
        int    secondHeld  = E2EConfig.StarterHeld(SecondProduce) + GrantedSecond;
        await alice.Page.GetByTestId("merchant-tab-sell").ClickAsync();
        await ExpectGroupsAsync(alice, E2EConfig.StarterInventory.Append(FirstProduce).Append(SecondProduce).Where(item => E2EConfig.SellPrice(item) != null));
        await Row(alice, FirstProduce).ClickAsync();
        await Expect(Row(alice, FirstProduce)).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(Row(alice, SecondProduce)).ToHaveAttributeAsync("aria-pressed", "false");
        await ExpectRowIconAsync(alice, FirstProduce);
        await ExpectRowIconAsync(alice, SecondProduce);
        await ScreenshotAsync(alice, "merchant-sell-produce.png", "The merchant's Sell tab with the produce");
        await SetQuantityAsync(alice, firstHeld);
        await Confirm(alice).ClickAsync();
        await Expect(MerchantNote(alice)).ToHaveTextAsync($"Sold {firstName} ×{firstHeld} for {firstHeld * firstPrice} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // The first produce's row has gone, and nothing is selected, so there is no button that a second tap could land on.
        await Expect(Row(alice, FirstProduce)).ToHaveCountAsync(0);
        await Expect(Row(alice, SecondProduce)).ToHaveAttributeAsync("aria-pressed", "false");
        await Expect(Confirm(alice)).ToHaveCountAsync(0);
        await Expect(alice.Page.GetByTestId("merchant-pick")).ToHaveTextAsync("Tap what you'd like to sell.");
        await Expect(Row(alice, SecondProduce)).ToHaveAccessibleNameAsync($"{secondName}, {secondPrice} coins each, {secondHeld} held");

        // Tapping the second produce offers one of it for sale.
        await Row(alice, SecondProduce).ClickAsync();
        await Expect(Confirm(alice)).ToHaveAccessibleNameAsync($"Sell 1 {secondName} for {CoinsLabel(secondPrice)}");
    }

    /// <summary>
    /// A garment that the merchant sells is bought from its category's group in the Buy tab, and then worn from the wardrobe.
    /// The coins go, the garment is in the wardrobe with its art icon, and wearing it puts its art on the character.
    /// The garment is the first one that the merchant sells and the starter kit doesn't give, and the coins to buy it are granted
    /// through the page URL (<c>?grant=</c>).
    /// </summary>
    [Test]
    public async Task BuyingAGarment_NearTheMerchant_ThenWearingIt()
    {
        string garment = E2EConfig.GarmentTypes.First(item => E2EConfig.BuyPrice(item) != null && E2EConfig.StarterCount(item) == 0);
        string name    = E2EConfig.DisplayName(garment);
        int    price   = E2EConfig.BuyPrice(garment)!.Value;
        string slot    = E2EConfig.SlotOf(garment)!;

        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(ClientUrl(query: $"grant={Coin}:{price}"));
        await alice.CreateWorldAsync();
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins + price} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });

        await WalkToTheMerchantAsync(alice);
        await OpenTheMerchantAsync(alice);
        await alice.Page.GetByTestId("merchant-tab-buy").ClickAsync();
        await Expect(alice.Page.GetByTestId("merchant-group").Filter(new() { HasText = E2EConfig.CategoryName(garment) })).ToBeVisibleAsync();
        await Expect(Row(alice, garment)).ToHaveAccessibleNameAsync($"{name}, {price} coins each");
        await Expect(Row(alice, garment).Locator("img.item-icon")).ToHaveAttributeAsync("data-icon-art", E2EConfig.IconArt(garment) ?? "");
        await Row(alice, garment).ClickAsync();
        await Expect(Confirm(alice)).ToHaveAccessibleNameAsync($"Buy 1 {name} for {price} coins");
        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string sheet = Path.Combine(directory, "merchant-clothes.png");
        await alice.Page.ScreenshotAsync(new() { Path = sheet });
        TestContext.AddTestAttachment(sheet, "The merchant's Buy tab with the clothes");
        await Confirm(alice).ClickAsync();

        await Expect(MerchantNote(alice)).ToHaveTextAsync($"Bought {name} ×1", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins} coins");
        await CloseTheMerchantAsync(alice);

        // The wardrobe has it, with its icon, and wearing it dresses the character in its art.
        await alice.OpenWardrobeAsync();
        await Expect(alice.WardrobeGarment(garment).Locator("img.item-icon")).ToHaveAttributeAsync("data-icon-art", E2EConfig.IconArt(garment) ?? "");
        await alice.WardrobeGarment(garment).ClickAsync();
        await Expect(alice.WardrobeSlot(slot)).ToHaveAttributeAsync("data-item-id", garment);
        string art = E2EConfig.ClothingArt(garment)!;
        await alice.WaitForCharactersAsync(seen => seen.Any(c => c.Local && c.Outfit.Split('|').Contains($"{slot}={art}")), $"the character wearing {art}");
    }

    [Test]
    public async Task ABrokePlayer_ClaimsTheHandout_NearTheMerchant_OnceADay()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // Alice drops all her coins.
        // Only coins count for the handout: the seeds she still holds, which the merchant would buy, don't.
        await alice.DropAsync(Coin, StarterCoins);
        await Expect(alice.Coins).ToHaveAccessibleNameAsync("0 coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        Assert.That(E2EConfig.StarterSeeds.Any(seed => E2EConfig.SellPrice(seed) != null), Is.True, "she holds something the merchant buys");
        Assert.That(E2EConfig.SellableProduce.All(produce => E2EConfig.StarterHeld(produce) == 0), Is.True, "she holds no produce");

        await WalkToTheMerchantAsync(alice);
        await OpenTheMerchantAsync(alice);

        // The sheet opens on the Buy tab, and the Handout tab has a marker, since the handout is hers to claim.
        // The Handout tab offers the handout, with the claim button at the foot of the sheet and nothing to pick.
        await Expect(Tab(alice, "buy")).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(HandoutTab(alice)).ToHaveAccessibleNameAsync("Handout, ready to claim");
        await Expect(HandoutMarker(alice)).ToBeVisibleAsync();
        await HandoutTab(alice).ClickAsync();
        await Expect(HandoutTab(alice)).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(Handout(alice)).ToHaveTextAsync($"Down on your luck? Here's {HandoutCoins} coins to get you started.");
        await Expect(Claim(alice)).ToBeVisibleAsync();
        await Expect(alice.Page.GetByTestId("merchant-row")).ToHaveCountAsync(0);
        await Expect(alice.Page.GetByTestId("merchant-pick")).ToHaveCountAsync(0);
        await ExpectTheTabsFitAsync(alice);
        await ScreenshotAsync(alice, "merchant-handout.png", "The merchant's Handout tab, offering the handout");

        // The other tabs don't show the handout, and the Handout tab's marker stays while each of them is open.
        foreach (string tab in ItemTabs)
        {
            await Tab(alice, tab).ClickAsync();
            await Expect(Tab(alice, tab)).ToHaveAttributeAsync("aria-selected", "true");
            await Expect(Handout(alice)).ToHaveCountAsync(0);
            await Expect(Claim(alice)).ToHaveCountAsync(0);
            await Expect(HandoutMarker(alice)).ToBeVisibleAsync();
        }

        await HandoutTab(alice).ClickAsync();
        string tabsMarked = await TabPlacesAsync(alice);
        await Claim(alice).ClickAsync();

        // Once claimed, the Handout tab says when she can have the next one, and the tab has no marker.
        // Removing the marker doesn't move any tab.
        await Expect(MerchantNote(alice)).ToHaveTextAsync($"The merchant gave you {HandoutCoins} coins. Good luck!", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{HandoutCoins} coins");
        await Expect(Claim(alice)).ToHaveCountAsync(0);
        int cooldownHours = (int)Math.Ceiling(E2EConfig.Global.MerchantHandoutCooldown.ToTimeSpan().TotalHours);
        await Expect(alice.Page.GetByTestId("merchant-handout-why")).ToHaveTextAsync(new Regex($@"^You've had your handout\. Come back in {cooldownHours} h\.$"));
        await Expect(HandoutMarker(alice)).ToBeHiddenAsync();
        await Expect(HandoutTab(alice)).ToHaveAccessibleNameAsync("Handout");
        Assert.That(await TabPlacesAsync(alice), Is.EqualTo(tabsMarked), "the tabs where they were with the marker");

        // Broke again the same day, she still can't claim another handout.
        // The sheet opens on the Buy tab, and the Handout tab says why.
        await CloseTheMerchantAsync(alice);
        await alice.DropAsync(Coin, HandoutCoins);
        await Expect(alice.Coins).ToHaveAccessibleNameAsync("0 coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await OpenTheMerchantAsync(alice);
        await Expect(Tab(alice, "buy")).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(HandoutMarker(alice)).ToBeHiddenAsync();
        await HandoutTab(alice).ClickAsync();
        await Expect(Claim(alice)).ToHaveCountAsync(0);
        await Expect(alice.Page.GetByTestId("merchant-handout-why")).ToContainTextAsync("Come back in");
    }

    /// <summary>
    /// What one player sells to the merchant, the merchant sells second-hand to another player in the same world.
    /// <list type="bullet">
    /// <item>Alice sells produce that the merchant sells second-hand.
    /// It shows on the Second-hand tab for both players, with how many are left and the second-hand price, under its category's name.
    /// None of what the merchant always sells is on that tab.</item>
    /// <item>Bob buys all of it, which empties the stock for both players, and his sheet says it is sold out.</item>
    /// </list>
    /// Alice's produce and Bob's coins are granted through the page URL (<c>?grant=</c>).
    /// </summary>
    [Test]
    public async Task WhatOnePlayerSells_AnotherBuysSecondHand()
    {
        string produce    = E2EConfig.SecondHandProduce.Count > 0 ? E2EConfig.SecondHandProduce[0] : throw new InvalidOperationException("The merchant sells no produce second-hand, which this test needs.");
        string name       = E2EConfig.DisplayName(produce);
        int    secondHand = E2EConfig.SecondHandPrice(produce)!.Value;
        int    sold       = E2EConfig.StarterHeld(produce) + GrantedFirst;
        int    stocked    = Math.Min(sold, E2EConfig.Global.MerchantStockMax);

        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        Task<string> aliceOpening = alice.OpenAsync(ClientUrl(query: $"grant={produce}:{GrantedFirst}"));
        Task<string> bobOpening   = bob.OpenAsync(ClientUrl(query: $"grant={Coin}:{stocked * secondHand}"));
        await aliceOpening;
        await bobOpening;
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        await Expect(bob.Coins).ToHaveAccessibleNameAsync($"{StarterCoins + stocked * secondHand} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // Alice sells all her produce.
        // The Second-hand tab then has it, and nothing that the merchant always sells.
        await WalkToTheMerchantAsync(alice);
        await OpenTheMerchantAsync(alice);
        await alice.Page.GetByTestId("merchant-tab-sell").ClickAsync();
        await Row(alice, produce).ClickAsync();
        if (sold > 1)
            await SetQuantityAsync(alice, sold);
        await Expect(Confirm(alice)).ToHaveAccessibleNameAsync($"Sell {sold} {name} for {CoinsLabel(sold * E2EConfig.SellPrice(produce)!.Value)}");
        await Confirm(alice).ClickAsync();
        await Expect(MerchantNote(alice)).ToHaveTextAsync($"Sold {name} ×{sold} for {sold * E2EConfig.SellPrice(produce)!.Value} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.Page.GetByTestId("merchant-tab-second-hand").ClickAsync();
        await Expect(Row(alice, produce)).ToHaveAccessibleNameAsync($"{name}, {secondHand} coins each, {stocked} in stock");
        await Expect(alice.Page.GetByTestId("merchant-row")).ToHaveCountAsync(1);
        await ExpectGroupsAsync(alice, new[] { produce });
        await Expect(alice.Page.GetByRole(AriaRole.List, new() { Name = $"Second-hand {E2EConfig.CategoryName(produce).ToLowerInvariant()} for sale" }).Locator($"[data-item-id='{produce}']")).ToBeVisibleAsync();
        foreach (string alwaysSold in E2EConfig.AlwaysSold)
            await Expect(Row(alice, alwaysSold)).ToHaveCountAsync(0);

        // Bob finds it there, and buys all of it.
        await WalkToTheMerchantAsync(bob);
        await OpenTheMerchantAsync(bob);
        await bob.Page.GetByTestId("merchant-tab-second-hand").ClickAsync();
        await Expect(Row(bob, produce)).ToHaveAccessibleNameAsync($"{name}, {secondHand} coins each, {stocked} in stock");
        await Expect(Row(bob, produce)).ToHaveAttributeAsync("aria-pressed", "true");
        if (stocked > 1)
            await SetQuantityAsync(bob, stocked);
        await Expect(Confirm(bob)).ToHaveAccessibleNameAsync($"Buy {stocked} {name} for {stocked * secondHand} coins");
        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string sheet = Path.Combine(directory, "merchant-second-hand.png");
        await bob.Page.ScreenshotAsync(new() { Path = sheet });
        TestContext.AddTestAttachment(sheet, "The merchant's Second-hand tab");
        await Confirm(bob).ClickAsync();

        await Expect(MerchantNote(bob)).ToHaveTextAsync($"Bought {name} ×{stocked}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bob.Coins).ToHaveAccessibleNameAsync($"{StarterCoins} coins");
        await Expect(bob.Page.GetByTestId("merchant-sold-out")).ToHaveTextAsync($"{name} is sold out.");
        await Expect(bob.Page.GetByTestId("merchant-empty")).ToBeVisibleAsync();
        await Expect(Confirm(bob)).ToHaveCountAsync(0);
        await Expect(Row(alice, produce)).ToHaveCountAsync(0, new() { Timeout = GamePlayer.ServerTimeoutMs });
        await CloseTheMerchantAsync(bob);
        await bob.OpenInventoryAsync();
        await Expect(bob.Slot(produce)).ToHaveAccessibleNameAsync($"{name}, {E2EConfig.StarterHeld(produce) + stocked}");
    }

    /// <summary>A screenshot at phone size of the merchant's sheet, attached for a look.</summary>
    [Test]
    public async Task Screenshot_OfTheMerchant()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();
        await Expect(alice.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await WalkToTheMerchantAsync(alice);
        await OpenTheMerchantAsync(alice);
        await Row(alice, Seed).ClickAsync();

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        await alice.Page.WaitForTimeoutAsync(500);
        string path = Path.Combine(directory, "merchant-buy.png");
        await alice.Page.ScreenshotAsync(new() { Path = path });
        TestContext.AddTestAttachment(path, "The merchant's sheet, on Buy");
    }
}
