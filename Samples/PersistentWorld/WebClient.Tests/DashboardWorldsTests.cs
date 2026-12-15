using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E smoke tests of the worlds pages of the game's LiveOps Dashboard (<c>Backend/Dashboard</c>): the list shows a world, the
/// button creates one, and a world's page opens.
/// <para>
/// The game server serves the dashboard on its admin port from <c>Backend/Dashboard/dist</c>, which <c>run_e2e.py</c> builds
/// before it brings the server up.
/// Without a build there, the tests are skipped rather than run against whichever dashboard the server falls back to
/// (<see cref="DashboardUnderTest"/>).
/// </para>
/// </summary>
[TestFixture]
public class DashboardWorldsTests : PageTestBase
{
    [OneTimeSetUp]
    public static Task VerifyDashboardUnderTestIsThisBuild() => DashboardUnderTest.VerifyIsThisBuildAsync(AdminApi.Origin);

    [Test]
    public async Task TheWorldsPage_ListsAWorld_AndOpensItsPage()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());
        E2EMap       map        = await E2EConfig.MapOfWorldAsync(created.WorldId);
        int          count      = map.AllotmentCount;
        E2EAllotment allotment  = map.NearestAllotment;

        await Page.GotoAsync($"{AdminApi.Origin}/worlds");

        // Other tests' worlds are listed too, and the card draws only the rows near the view, so the test searches for its world.
        await DashboardPage.SearchListCardAsync(Page.GetByTestId("worlds-list-card"), created.WorldId);
        ILocator row = Page.GetByTestId($"world-{created.WorldId}");
        await Expect(row).ToBeVisibleAsync(new() { Timeout = DashboardPage.TimeoutMs });
        await Expect(row.GetByTestId("world-name")).ToHaveTextAsync(created.Name);
        await Expect(row.GetByTestId("world-vacant")).ToHaveTextAsync($"{count} / {count} allotments vacant");

        await row.GetByTestId("world-view").ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex($"/worlds/{Regex.Escape(created.WorldId)}$"));
        ILocator overview = Page.GetByTestId("world-overview-card");
        await Expect(overview).ToContainTextAsync(created.Name, new() { Timeout = DashboardPage.TimeoutMs });
        await Expect(overview.GetByTestId("world-vacant")).ToHaveTextAsync($"{count} / {count}");
        await Expect(Page.GetByTestId("world-players-present")).ToContainTextAsync("Nobody is in this world");

        // Every allotment is listed with its owner, and in a new world, every allotment is vacant.
        // The card draws only the rows near the view, so the test reads the count from the badge in the card's title, and finds the
        // allotment with the card's search.
        ILocator allotments = Page.GetByTestId("world-allotments");
        ILocator one        = allotments.GetByTestId($"world-allotment-{allotment.Label}");
        await Expect(allotments.GetByTestId("card-title")).ToHaveTextAsync("Allotments");
        await Expect(allotments.GetByTestId("card-badge")).ToHaveTextAsync($"{count}");
        await DashboardPage.SearchListCardAsync(allotments, allotment.Label);
        await Expect(one).ToBeVisibleAsync();
        await Expect(one).ToContainTextAsync("Vacant");
        await Expect(one).ToContainTextAsync($"{allotment.NumTiles} tiles");
        await Expect(one.GetByTestId("world-allotment-crops")).ToHaveTextAsync("0 crops");
    }

    [Test]
    public async Task TheCreateButton_CreatesAWorldWithTheGivenName_AndARandomLayout()
    {
        string name = AdminApi.UniqueWorldName();
        await Page.GotoAsync($"{AdminApi.Origin}/worlds");

        await Page.GetByTestId("create-world-button").ClickAsync(new() { Timeout = DashboardPage.TimeoutMs });
        ILocator modal = Page.GetByTestId("create-world-modal");
        await modal.GetByTestId("create-world-name").FillAsync(name);
        await Expect(modal.GetByTestId("create-world-layout-selected-option")).ToHaveTextAsync("Random");
        await DashboardPage.ClickMButtonAsync(Page.GetByTestId("create-world-modal-ok-button"));

        // The list refreshes once the world is created, so the world's row appears without a reload.
        // The card draws only the rows near the view, so the test searches for the world.
        await DashboardPage.SearchListCardAsync(Page.GetByTestId("worlds-list-card"), name);
        await Expect(Page.GetByTestId("world-name").Filter(new() { HasText = name })).ToBeVisibleAsync(new() { Timeout = DashboardPage.TimeoutMs });
        AdminApi.WorldListItem listed = (await AdminApi.GetWorldsAsync()).Single(world => world.Name == name);
        Assert.That(E2EConfig.LayoutIds, Does.Contain(listed.LayoutId));
    }

    [Test]
    public async Task TheCreateButton_CreatesAWorldWithTheChosenLayout()
    {
        string name     = AdminApi.UniqueWorldName();
        // Pick the last layout in the config, an option other than Random.
        string layoutId = E2EConfig.LayoutIds[^1];
        await Page.GotoAsync($"{AdminApi.Origin}/worlds");

        await Page.GetByTestId("create-world-button").ClickAsync(new() { Timeout = DashboardPage.TimeoutMs });
        ILocator modal = Page.GetByTestId("create-world-modal");
        await modal.GetByTestId("create-world-name").FillAsync(name);
        // The layout dropdown lists Random, and then every layout in the config.
        // Its options open in a popover outside the modal.
        await modal.GetByTestId("create-world-layout").ClickAsync();
        ILocator options = Page.GetByTestId("create-world-layout-dropdown").Locator("li");
        await Expect(options).ToHaveTextAsync(new[] { "Random" }.Concat(E2EConfig.LayoutIds).ToArray());
        await Page.GetByTestId($"create-world-layout-option-{layoutId}").ClickAsync();
        await Expect(modal.GetByTestId("create-world-layout-selected-option")).ToHaveTextAsync(layoutId);
        await DashboardPage.ClickMButtonAsync(Page.GetByTestId("create-world-modal-ok-button"));

        await DashboardPage.SearchListCardAsync(Page.GetByTestId("worlds-list-card"), name);
        await Expect(Page.GetByTestId("world-name").Filter(new() { HasText = name })).ToBeVisibleAsync(new() { Timeout = DashboardPage.TimeoutMs });
        AdminApi.WorldListItem listed = (await AdminApi.GetWorldsAsync()).Single(world => world.Name == name);
        Assert.That(listed.LayoutId, Is.EqualTo(layoutId));
        Assert.That(listed.AllotmentCount, Is.EqualTo(E2EConfig.Map(layoutId).AllotmentCount));
    }
}

/// <summary>
/// E2E tests of the overview on a world's dashboard page, which comes from the world itself rather than from its database row.
/// The player is in the web client, and the dashboard is in a desktop-sized browser context of its own.
/// The tests are skipped without a dashboard build, as <see cref="DashboardWorldsTests"/> are.
/// </summary>
[TestFixture]
public class DashboardWorldOverviewTests : MultiplayerPageTest
{
    [OneTimeSetUp]
    public static Task VerifyDashboardUnderTestIsThisBuild() => DashboardUnderTest.VerifyIsThisBuildAsync(AdminApi.Origin);

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize = new ViewportSize { Width = 390, Height = 844 },
    };

    /// <summary>
    /// The page of a world that has stopped asks the world, which starts it, so the overview shows the world running at once, although
    /// the world's database row, which the world list reads, says that it stopped.
    /// </summary>
    [Test]
    public async Task AStoppedWorldsPage_ShowsItRunning_AtOnce()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(ClientUrl());
        string worldId = await alice.CreateWorldAsync();
        await alice.LeaveWorldAsync();

        // With nobody in it, the world shuts down a second later (the harness's GameTimings:WorldEmptyLinger), and marks its last save
        // final.
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while ((await AdminApi.GetWorldsAsync()).Single(world => world.WorldId == worldId).IsRunning)
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(deadline), "The world didn't stop after its last player left.");
            await Task.Delay(500);
        }

        IBrowserContext dashboardContext = await Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1600, Height = 1100 } });
        try
        {
            IPage dashboard = await dashboardContext.NewPageAsync();
            await dashboard.GotoAsync($"{AdminApi.Origin}/worlds/{worldId}");

            ILocator overview = dashboard.GetByTestId("world-overview-card");
            await Expect(overview.GetByTestId("world-players")).ToHaveTextAsync(new Regex(@"^\s*0 / \d+\s*$"), new() { Timeout = DashboardPage.TimeoutMs });
            E2EMap map = await E2EConfig.MapOfWorldAsync(worldId);
            await Expect(overview.GetByTestId("world-vacant")).ToHaveTextAsync($"{map.AllotmentCount} / {map.AllotmentCount}");
            await Expect(overview.GetByTestId("world-layout")).ToHaveTextAsync(map.Layout.Id.Value);
        }
        finally
        {
            await dashboardContext.CloseAsync();
        }
    }
}
