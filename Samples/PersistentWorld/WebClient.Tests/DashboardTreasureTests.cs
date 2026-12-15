using System.Net;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of the treasure card on a world's dashboard page (<c>Backend/Dashboard/src/views/WorldTreasureCard.vue</c>): burying
/// a treasure now, removing it, and setting and clearing the world's own interval between burials.
/// The tests check each step against the admin API and the world's audit log.
/// They are skipped without a dashboard build, as <see cref="DashboardWorldsTests"/> are.
/// </summary>
[TestFixture]
public class DashboardTreasureTests : PageTestBase
{
    [OneTimeSetUp]
    public static Task VerifyDashboardUnderTestIsThisBuild() => DashboardUnderTest.VerifyIsThisBuildAsync(AdminApi.Origin);

    ILocator Card => Page.GetByTestId("world-treasure");

    [Test]
    public async Task TheTreasureCard_BuriesRemovesAndSetsTheInterval()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());
        await Page.GotoAsync($"{AdminApi.Origin}/worlds/{created.WorldId}");

        await Expect(Card.GetByTestId("treasure-status")).ToHaveTextAsync("No treasure buried", new() { Timeout = DashboardPage.TimeoutMs });

        // Bury a treasure now.
        await DashboardPage.ClickMButtonOnceEnabledAsync(Page.GetByTestId("treasure-bury-button"));
        await DashboardPage.ClickMButtonOnceEnabledAsync(Page.GetByTestId("treasure-bury-modal-ok-button"));
        // The modal closes as soon as the request is sent, and the card shows the burial once it is done.
        await Expect(Card.GetByTestId("treasure-status")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^Treasure \d+ buried$"), new() { Timeout = DashboardPage.TimeoutMs });
        TreasureAdminApi.Treasure buried = (await AdminApi.GetWorldAsync(created.WorldId)).Treasure;
        Assert.That(buried.IsBuried, Is.True);
        await Expect(Card.GetByTestId("treasure-status")).ToHaveTextAsync($"Treasure {buried.TreasureId} buried");
        await Expect(Card.GetByTestId("treasure-tile")).ToHaveTextAsync($"{buried.Tile!.X}, {buried.Tile.Y}");
        foreach (TreasureAdminApi.ContentItem item in buried.Contents)
            await Expect(Card.GetByTestId("treasure-contents")).ToContainTextAsync($"{item.Name} ×{item.Count}");

        // Remove it.
        await DashboardPage.ClickMButtonOnceEnabledAsync(Page.GetByTestId("treasure-remove-button"));
        await DashboardPage.ClickMButtonOnceEnabledAsync(Page.GetByTestId("treasure-remove-modal-ok-button"));
        await Expect(Card.GetByTestId("treasure-status")).ToHaveTextAsync("No treasure buried", new() { Timeout = DashboardPage.TimeoutMs });
        TreasureAdminApi.Treasure removed = (await AdminApi.GetWorldAsync(created.WorldId)).Treasure;
        Assert.That(removed.IsBuried, Is.False);
        Assert.That(removed.NextBurialAt, Is.Not.Null, "removing restarts the timer");

        // Set the interval, then clear it.
        await DashboardPage.ClickMButtonOnceEnabledAsync(Page.GetByTestId("treasure-set-interval-button"));
        ILocator modal = Page.GetByTestId("treasure-set-interval-modal");
        await modal.GetByLabel("Minutes:").FillAsync("2");
        await DashboardPage.ClickMButtonOnceEnabledAsync(Page.GetByTestId("treasure-set-interval-modal-ok-button"));
        await Expect(Card.GetByTestId("treasure-interval")).ToHaveTextAsync("Set for this world: 2 minutes", new() { Timeout = DashboardPage.TimeoutMs });
        TreasureAdminApi.Treasure overridden = (await AdminApi.GetWorldAsync(created.WorldId)).Treasure;
        Assert.That(overridden.IntervalOverride, Is.EqualTo(TimeSpan.FromMinutes(2)));
        Assert.That(overridden.NextBurialAt, Is.EqualTo(DateTime.UtcNow.AddMinutes(2)).Within(TimeSpan.FromMinutes(1)), "the next one is rescheduled with it");

        await DashboardPage.ClickMButtonOnceEnabledAsync(Page.GetByTestId("treasure-clear-interval-button"));
        await DashboardPage.ClickMButtonOnceEnabledAsync(Page.GetByTestId("treasure-clear-interval-modal-ok-button"));
        await Expect(Card.GetByTestId("treasure-interval")).ToContainTextAsync("From game config", new() { Timeout = DashboardPage.TimeoutMs });
        Assert.That((await AdminApi.GetWorldAsync(created.WorldId)).Treasure.IntervalOverride, Is.Null);

        List<string> titles = (await AdminApi.GetAuditLogEventsAsync(created.WorldId)).Select(logEvent => logEvent.Payload.EventTitle).ToList();
        Assert.That(titles, Does.Contain("Treasure buried").And.Contain("Treasure removed").And.Contain("Treasure interval changed"));
        string buriedEvent = (await AdminApi.GetAuditLogEventsAsync(created.WorldId)).First(logEvent => logEvent.Payload.EventTitle == "Treasure buried").Payload.EventDescription;
        Assert.That(buriedEvent, Does.Not.Contain($"{buried.Tile.X},{buried.Tile.Y}").And.Not.Contain($"{buried.Tile.X}, {buried.Tile.Y}"), "the audit log doesn't say where");
    }
}

/// <summary>
/// Tests of the admin API behind the treasure card: what it refuses, and who may see and change a world's treasure.
/// Everyone who may view worlds may see it, with the rest of the world's details, and only those who may edit worlds may change it.
/// Requires a running game server.
/// </summary>
[TestFixture]
public class TreasureAdminApiTests
{
    [Test]
    public async Task TheAdminApi_RefusesASecondTreasure_AndARemovalWithNone_AndAChangeByAViewer()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());
        string treasure = $"worlds/{created.WorldId}/treasure";

        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, $"{treasure}/remove", new { }), Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, $"{treasure}/bury", new { }), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, $"{treasure}/bury", new { }), Is.EqualTo(HttpStatusCode.Conflict));
        // An interval must be from a minute to a week, in the admin API's duration format.
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, $"{treasure}/interval", new { interval = "0.00:00:30.0000000" }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, $"{treasure}/interval", new { interval = "8.00:00:00.0000000" }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, $"{treasure}/interval", new { interval = "2 minutes" }), Is.EqualTo(HttpStatusCode.BadRequest));

        Assert.That((await AdminApi.GetWorldAsync(created.WorldId, roles: "game-viewer")).Treasure.IsBuried, Is.True);
        Assert.That((await AdminApi.GetWorldAsync(created.WorldId, roles: "customer-support-agent")).Treasure.IsBuried, Is.True);
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, $"{treasure}/remove", new { }, roles: "game-viewer"), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, $"{treasure}/remove", new { }, roles: "customer-support-senior"), Is.EqualTo(HttpStatusCode.Forbidden));
    }
}
