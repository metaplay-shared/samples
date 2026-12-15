using Game.Logic;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E smoke tests of items on the player's page of the game's LiveOps Dashboard (<c>Backend/Dashboard</c>), for a player at home:
/// the Inventory card shows what the player has, and the Outfit card what they wear.
/// What the cards show while the player is in a world is tested in <see cref="CustodyTests"/>.
/// The tests are skipped without a dashboard build, as <see cref="DashboardWorldsTests"/> are.
/// </summary>
[TestFixture]
public class DashboardPlayerItemsTests : PageTestBase
{
    /// <summary>A seed that the starter kit holds, from the config (see <see cref="E2EConfig"/>).</summary>
    static readonly string Seed    = E2EConfig.StarterSeeds[0];
    static readonly string Garment = E2EConfig.RequireStarterWorn(E2EConfig.HeadSlot);

    /// <summary>
    /// Returns the label that the dashboard shows for an item type, with the game's own decorator for item type ids: the item's icon
    /// and its name.
    /// </summary>
    static string Label(string item) => $"{E2EConfig.Icon(item)} {E2EConfig.DisplayName(item)}";

    [OneTimeSetUp]
    public static Task VerifyDashboardUnderTestIsThisBuild() => DashboardUnderTest.VerifyIsThisBuildAsync(AdminApi.Origin);

    [Test]
    public async Task TheInventoryCard_ListsTheItemsAtHome_ByIconAndName()
    {
        string playerId = await AdminApi.CreateTestPlayerAsync();
        await Page.GotoAsync($"{AdminApi.Origin}/players/{playerId}");

        // The card lists the starter kit, by icon and name, with no asterisk on any count: everything is at home.
        // A garment that the kit wears isn't in the inventory, unless the kit has more of it than the one worn.
        ILocator inventory = Page.GetByTestId("player-inventory");
        ILocator seeds     = DashboardPage.TableRow(inventory, $"player-inventory-item-{Seed}");
        ILocator hats      = DashboardPage.TableRow(inventory, $"player-inventory-item-{Garment}");
        await Expect(seeds).ToContainTextAsync(Label(Seed), new() { Timeout = DashboardPage.TimeoutMs });
        await Expect(seeds.GetByTestId("player-inventory-count")).ToHaveTextAsync($"{E2EConfig.StarterHeld(Seed)}");
        await Expect(hats).ToHaveCountAsync(E2EConfig.StarterHeld(Garment) > 0 ? 1 : 0);
        await Expect(inventory.GetByTestId("player-inventory-split")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task TheOutfitCard_ListsEveryClothingSlot_WithTheGarmentWornThere()
    {
        string playerId = await AdminApi.CreateTestPlayerAsync();
        await Page.GotoAsync($"{AdminApi.Origin}/players/{playerId}");

        // A row for each slot of the config, by the slot's name, with what the starter kit wears there.
        ILocator outfit = Page.GetByTestId("player-outfit");
        await Expect(outfit.Locator("[data-testid^='player-outfit-slot-']")).ToHaveCountAsync(E2EConfig.ClothingSlotsInOrder.Count, new() { Timeout = DashboardPage.TimeoutMs });
        foreach (string slot in E2EConfig.ClothingSlotsInOrder)
        {
            ILocator row  = outfit.GetByTestId($"player-outfit-slot-{slot}");
            string?  worn = E2EConfig.StarterWorn(slot);
            await Expect(row).ToContainTextAsync(E2EConfig.SlotName(slot));
            await Expect(row.GetByTestId("player-outfit-worn")).ToHaveTextAsync(worn == null ? "Nothing" : Label(worn));
        }
    }
}
