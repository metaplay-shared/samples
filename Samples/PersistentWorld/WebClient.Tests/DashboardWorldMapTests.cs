using Game.Logic;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of the map card on a world's dashboard page (<c>Backend/Dashboard/src/views/WorldMapCard.vue</c>).
/// The map and its legend render, and clicking a tile shows what is on it, next to the map.
/// The player is in the web client, in a phone-sized page of the test's own, and the dashboard is in a desktop-sized browser
/// context of its own.
/// The tests are skipped without a dashboard build, as <see cref="DashboardWorldsTests"/> are.
/// </summary>
[TestFixture]
public class DashboardWorldMapTests : MultiplayerPageTest
{
    [OneTimeSetUp]
    public static Task VerifyDashboardUnderTestIsThisBuild() => DashboardUnderTest.VerifyIsThisBuildAsync(AdminApi.Origin);

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize = new ViewportSize { Width = 390, Height = 844 },
    };

    [Test]
    public async Task TheMap_RendersWithItsLegend_AndClickingATileShowsWhatIsOnIt()
    {
        string     item      = E2EConfig.StarterSeeds.First(seed => E2EConfig.StarterHeld(seed) >= 2);
        GamePlayer alice     = FirstPlayer;
        string     aliceName = await alice.OpenAsync(ClientUrl());
        string     worldId   = await alice.CreateWorldAsync();
        await alice.DropAsync(item, 2);
        GamePlayer.SeenStack seen = (await alice.WaitForGroundItemsAsync(stacks => stacks.Count == 1, "Alice's drop on the ground")).Single();
        AdminApi.WorldDetails world  = await AdminApi.WaitForWorldAsync(worldId, candidate => candidate.GroundStacks.Count == 1, "the dropped stack");
        MapLayoutInfo         layout = (await E2EConfig.MapOfWorldAsync(worldId)).Layout;

        IBrowserContext dashboardContext = await Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1600, Height = 1100 } });
        try
        {
            IPage dashboard = await dashboardContext.NewPageAsync();
            await dashboard.GotoAsync($"{AdminApi.Origin}/worlds/{worldId}");

            ILocator card   = dashboard.GetByTestId("world-map-card");
            ILocator canvas = card.GetByTestId("world-map-card-canvas");
            await Expect(canvas).ToBeVisibleAsync(new() { Timeout = DashboardPage.TimeoutMs });
            await Expect(canvas).ToHaveAttributeAsync("data-width", layout.Width.ToString());
            await Expect(canvas).ToHaveAttributeAsync("data-height", layout.Height.ToString());

            // The legend says what each colour and mark means.
            ILocator legend = card.GetByTestId("world-map-card-legend");
            await Expect(legend).ToBeVisibleAsync();
            foreach (string label in new[] { "Grass", "Path", "Allotment, owned", "Allotment, vacant", "Obstacle", "Water", "Merchant", "Spawn point", "Items on the ground", "Character" })
                await Expect(legend).ToContainTextAsync(label);
            await Expect(legend).ToContainTextAsync("Treasure", new() { Timeout = DashboardPage.TimeoutMs }); // A game-admin may see the treasure.

            await Expect(card.GetByTestId("world-map-card-tile")).ToContainTextAsync("Click a tile");

            // Alice's tile shows her character and her stack.
            await ClickTileAsync(canvas, seen.X, seen.Y);
            ILocator info = card.GetByTestId("world-map-card-tile");
            await Expect(info.GetByTestId("world-map-card-tile-coords")).ToHaveTextAsync($"{seen.X}, {seen.Y}");
            await Expect(info.GetByTestId("world-map-card-tile-type")).Not.ToBeEmptyAsync();
            await Expect(info.GetByTestId("world-map-card-tile-characters")).ToContainTextAsync(aliceName);
            ILocator stack = info.GetByTestId("world-map-card-tile-stack");
            await Expect(stack).ToHaveCountAsync(1);
            await Expect(stack).ToContainTextAsync($"{E2EConfig.DisplayName(item)} ×2");
            await Expect(stack).ToContainTextAsync(aliceName);
            await Expect(canvas).ToHaveAttributeAsync("data-selected", $"{seen.X},{seen.Y}");

            string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
            Directory.CreateDirectory(directory);
            string shot = Path.Combine(directory, "dashboard-world-map.png");
            await card.ScreenshotAsync(new() { Path = shot });
            TestContext.AddTestAttachment(shot, "The world's map on the dashboard, with Alice's tile selected");

            // A tile of an allotment, found from the layout in the game config, shows its type and its allotment.
            // The world is new, so the allotment is vacant.
            int allotmentTile = Enumerable.Range(0, layout.Tiles.Length).First(index => layout.TileAllotments[index] != null);
            (int x, int y) = (allotmentTile % layout.Width, allotmentTile / layout.Width);
            await ClickTileAsync(canvas, x, y);
            await Expect(info.GetByTestId("world-map-card-tile-coords")).ToHaveTextAsync($"{x}, {y}");
            await Expect(info.GetByTestId("world-map-card-tile-type")).ToHaveTextAsync("Allotment soil");
            await Expect(info.GetByTestId("world-map-card-tile-allotment")).ToContainTextAsync(layout.TileAllotments[allotmentTile].Value);
            await Expect(info.GetByTestId("world-map-card-tile-allotment")).ToContainTextAsync("Vacant");
            await Expect(info.GetByTestId("world-map-card-tile-stacks")).ToHaveTextAsync("Nothing");

            // The selection stays through the page's next refresh.
            await dashboard.WaitForTimeoutAsync(6000);
            await Expect(info.GetByTestId("world-map-card-tile-coords")).ToHaveTextAsync($"{x}, {y}");

            // Alice is in the list of players present, as here rather than away, with a link to her player page.
            string   aliceId = world.Characters.Single(character => character.Name == aliceName).PlayerId;
            ILocator present = dashboard.GetByTestId("world-players-present").GetByTestId($"world-player-{aliceId}");
            await Expect(present).ToContainTextAsync(aliceName);
            await Expect(present.GetByTestId("world-player-away")).ToHaveCountAsync(0);
            await Expect(present.GetByRole(AriaRole.Link, new() { Name = "View player" })).ToHaveAttributeAsync("href", $"/players/{aliceId}");

            // The page scrolls inside the dashboard's own container, so the test scrolls the cards below the map into view, and then
            // takes the screenshot.
            await present.ScrollIntoViewIfNeededAsync();
            string cardsShot = Path.Combine(directory, "dashboard-world-cards.png");
            await dashboard.ScreenshotAsync(new() { Path = cardsShot });
            TestContext.AddTestAttachment(cardsShot, "The cards below the world's map on the dashboard");
        }
        finally
        {
            await dashboardContext.CloseAsync();
        }
    }

    /// <summary>
    /// Clicks the middle of the tile (<paramref name="x"/>, <paramref name="y"/>) on the map canvas, at the size it is drawn at.
    /// </summary>
    private static async Task ClickTileAsync(ILocator canvas, int x, int y)
    {
        int size = int.Parse((await canvas.GetAttributeAsync("data-tile-size"))!);
        await canvas.ClickAsync(new() { Position = new Position { X = x * size + size / 2f, Y = y * size + size / 2f } });
    }
}
