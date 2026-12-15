using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of the Allotments card on a player's dashboard page (<c>Backend/Dashboard/src/views/PlayerAllotmentsCard.vue</c>).
/// The card lists the allotments that the player owns, wherever the player's record of them is: at home, or, while a world has the
/// player's belongings in custody, in the player's "mirror" of what that world has in custody, which is as of the world's last save.
/// It lists them the same either way.
/// The players are in the web client, in phone-sized pages, and the dashboard is in a desktop-sized browser context of its own.
/// The tests are skipped without a dashboard build, as <see cref="DashboardWorldsTests"/> are.
/// </summary>
[TestFixture]
public class DashboardPlayerAllotmentsTests : MultiplayerPageTest
{
    [OneTimeSetUp]
    public static Task VerifyDashboardUnderTestIsThisBuild() => DashboardUnderTest.VerifyIsThisBuildAsync(AdminApi.Origin);

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize = new ViewportSize { Width = 390, Height = 844 },
    };

    /// <summary>
    /// A player buys an allotment and stays in the world.
    /// The card lists it once the world's next save has reached the player's mirror, and lists it the same once the player leaves and
    /// the allotment is at home: with its label and world, and a link to the world, and with no note of where the record is.
    /// </summary>
    [Test]
    public async Task AnAllotmentBoughtInAWorld_IsListed_WhileThePlayerIsThere_AndOnceThePlayerLeaves()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        // The clients boot in parallel.
        await Task.WhenAll(alice.OpenAsync(ClientUrl()), bob.OpenAsync(ClientUrl()));
        string       worldId = await alice.CreateWorldAsync();
        string       aliceId = await alice.OwnIdAsync();
        E2EAllotment bought  = await alice.BuyNearestAllotmentAsync();

        IBrowserContext dashboardContext = await Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1600, Height = 1100 } });
        try
        {
            IPage dashboard = await dashboardContext.NewPageAsync();
            await dashboard.GotoAsync($"{AdminApi.Origin}/players/{aliceId}");
            ILocator card = dashboard.GetByTestId("player-allotments");
            ILocator row  = card.GetByTestId("player-allotment");

            // The purchase reaches the mirror at the world's next save.
            // The world saves soon after a player arrives, which Bob's join brings about.
            await bob.JoinWorldAsync(worldId);
            await ExpectListedAsync(row, bought, worldId);
            await Expect(card.GetByTestId("card-subtitle")).ToHaveCountAsync(0);

            string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
            Directory.CreateDirectory(directory);
            string shot = Path.Combine(directory, "dashboard-player-allotments-in-world.png");
            await card.ScreenshotAsync(new() { Path = shot });
            TestContext.AddTestAttachment(shot, "The Allotments card on the dashboard, while a world has the player's belongings in custody");

            // Once Alice leaves, the world gives her belongings back, which the World card shows, and the card lists the allotment the
            // same, from home.
            await alice.LeaveWorldAsync();
            await Expect(dashboard.GetByTestId("player-world-none")).ToBeVisibleAsync(new() { Timeout = DashboardPage.TimeoutMs });
            await ExpectListedAsync(row, bought, worldId);
            await Expect(card.GetByTestId("card-subtitle")).ToHaveCountAsync(0);
        }
        finally
        {
            await dashboardContext.CloseAsync();
        }
    }

    /// <summary>Expects the card to list one allotment, <paramref name="bought"/> in <paramref name="worldId"/>, with a link to the world.</summary>
    async Task ExpectListedAsync(ILocator row, E2EAllotment bought, string worldId)
    {
        await Expect(row).ToHaveCountAsync(1, new() { Timeout = DashboardPage.TimeoutMs });
        await Expect(row).ToContainTextAsync($"Allotment {bought.Label}");
        await Expect(row).ToContainTextAsync(worldId);
        await Expect(row.GetByRole(AriaRole.Link, new() { Name = "View world" })).ToHaveAttributeAsync("href", $"/worlds/{worldId}");
    }
}
