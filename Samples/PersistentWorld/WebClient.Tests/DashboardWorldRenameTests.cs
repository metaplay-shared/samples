using System.Net;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of renaming a world from its dashboard page (<c>Backend/Dashboard/src/views/RenameWorldButton.vue</c>), while a player is
/// in it.
/// The player is in the web client, in a phone-sized page of the test's own, and the dashboard is in a desktop-sized browser context of
/// its own.
/// The tests are skipped without a dashboard build, as <see cref="DashboardWorldsTests"/> are.
/// </summary>
[TestFixture]
public class DashboardWorldRenameTests : MultiplayerPageTest
{
    [OneTimeSetUp]
    public static Task VerifyDashboardUnderTestIsThisBuild() => DashboardUnderTest.VerifyIsThisBuildAsync(AdminApi.Origin);

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize = new ViewportSize { Width = 390, Height = 844 },
    };

    /// <summary>
    /// An operator renames the world that Alice is in.
    /// Alice's top bar shows the new name at once, with no chat line or note about it.
    /// The world's page, the operators' world list and, once Alice has left, her own world list all show the new name, and the world's
    /// audit log has the rename, with the old and the new name.
    /// </summary>
    [Test]
    public async Task AnOperatorRenamesAWorld_AndThePlayerInItSeesTheNewNameAtOnce()
    {
        GamePlayer alice   = FirstPlayer;
        await alice.OpenAsync(ClientUrl());
        string     worldId = await alice.CreateWorldAsync();
        string     oldName = (await AdminApi.GetWorldAsync(worldId)).Name;
        string     newName = AdminApi.UniqueWorldName();
        await Expect(alice.WorldName).ToHaveTextAsync(oldName);

        IBrowserContext dashboardContext = await Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1600, Height = 1100 } });
        try
        {
            IPage dashboard = await dashboardContext.NewPageAsync();
            await dashboard.GotoAsync($"{AdminApi.Origin}/worlds/{worldId}");
            ILocator overview = dashboard.GetByTestId("world-overview-card");
            await Expect(overview.GetByTestId("overviewcard-title")).ToHaveTextAsync(oldName, new() { Timeout = DashboardPage.TimeoutMs });

            // The form shows the current name, and starts from it.
            await DashboardPage.ClickMButtonOnceEnabledAsync(dashboard.GetByTestId("rename-world-button"));
            ILocator modal = dashboard.GetByTestId("rename-world-modal");
            await Expect(modal.GetByTestId("rename-world-current")).ToHaveTextAsync(oldName);
            ILocator input = modal.GetByTestId("rename-world-name");
            await Expect(input).ToHaveValueAsync(oldName);

            // The form has the server check the name as it is typed, and shows why a name is refused.
            int maxLength = Game.Logic.WorldNameGenerator.MaxNameLength;
            await input.FillAsync(new string('a', maxLength + 1));
            await Expect(modal).ToContainTextAsync($"at most {maxLength} characters", new() { Timeout = DashboardPage.TimeoutMs });
            await Expect(dashboard.GetByTestId("rename-world-modal-ok-button")).ToBeDisabledAsync();

            await input.FillAsync(newName);
            await DashboardPage.ClickMButtonOnceEnabledAsync(dashboard.GetByTestId("rename-world-modal-ok-button"));

            // Alice sees the new name in her top bar, without leaving or reloading.
            await Expect(alice.WorldName).ToHaveTextAsync(newName, new() { Timeout = GamePlayer.ServerTimeoutMs });

            // The page refreshes after the rename.
            await Expect(overview.GetByTestId("overviewcard-title")).ToHaveTextAsync(newName, new() { Timeout = DashboardPage.TimeoutMs });

            string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
            Directory.CreateDirectory(directory);
            string shot = Path.Combine(directory, "dashboard-world-renamed.png");
            await overview.ScreenshotAsync(new() { Path = shot });
            TestContext.AddTestAttachment(shot, "The world's overview card on the dashboard, after the rename");

            // The world saved the new name before the request returned, so its row, which the world list is read from, has it already.
            Assert.That((await AdminApi.GetWorldsAsync()).Single(world => world.WorldId == worldId).Name, Is.EqualTo(newName));
            await dashboard.GotoAsync($"{AdminApi.Origin}/worlds");
            await DashboardPage.SearchListCardAsync(dashboard.GetByTestId("worlds-list-card"), worldId);
            await Expect(dashboard.GetByTestId($"world-{worldId}").GetByTestId("world-name")).ToHaveTextAsync(newName, new() { Timeout = DashboardPage.TimeoutMs });

            AdminApi.AuditLogEvent renamed = (await AdminApi.GetAuditLogEventsAsync(worldId)).First(logEvent => logEvent.Payload.EventTitle == "World renamed");
            Assert.That(renamed.Payload.EventDescription, Does.Contain($"'{oldName}'").And.Contain($"'{newName}'"));

            // The rename is silent: no chat line, and no note on Alice's map.
            Assert.That((await AdminApi.GetWorldAsync(worldId)).Chat.Messages, Is.Empty);
            await Expect(alice.NotesUp.Filter(new() { HasText = newName })).ToHaveCountAsync(0);

            // Alice's own world list has the new name too, once she has left.
            await alice.LeaveWorldAsync();
            await Expect(alice.Row(worldId).GetByTestId("world-row-name")).ToHaveTextAsync(newName, new() { Timeout = GamePlayer.ServerTimeoutMs });
        }
        finally
        {
            await dashboardContext.CloseAsync();
        }
    }
}

/// <summary>
/// Tests of the admin API behind the dashboard's rename (<c>POST worlds/{id}/name</c>): the names it trims and refuses, a world that
/// doesn't exist, and which roles may rename.
/// Also the check of a new name that the rename makes as the operator types (<c>POST worlds/{id}/validateName</c>).
/// Requires a running game server.
/// </summary>
[TestFixture]
public class WorldRenameAdminApiTests
{
    [Test]
    public async Task TheAdminApi_TrimsTheName_AndWritesTheOldAndNewNameToTheAuditLog()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());
        string                       newName = AdminApi.UniqueWorldName();

        AdminApi.RenameWorldResponse renamed = await AdminApi.RenameWorldAsync(created.WorldId, $"  {newName} ");

        Assert.That(renamed.OldName, Is.EqualTo(created.Name));
        Assert.That(renamed.Name, Is.EqualTo(newName), "trimmed");
        Assert.That((await AdminApi.GetWorldAsync(created.WorldId)).Name, Is.EqualTo(newName));
        AdminApi.AuditLogEvent latest = (await AdminApi.GetAuditLogEventsAsync(created.WorldId))[0];
        Assert.That(latest.Payload.EventTitle, Is.EqualTo("World renamed"));
        Assert.That(latest.Payload.EventDescription, Is.EqualTo($"Renamed the world from '{created.Name}' to '{newName}'."));

        // The name the world already has changes nothing, and adds nothing to the audit log.
        int numEvents = (await AdminApi.GetAuditLogEventsAsync(created.WorldId)).Count;
        Assert.That((await AdminApi.RenameWorldAsync(created.WorldId, newName)).OldName, Is.EqualTo(newName));
        Assert.That((await AdminApi.GetAuditLogEventsAsync(created.WorldId)).Count, Is.EqualTo(numEvents));

        // A change of capitals alone renames the world too.
        Assert.That((await AdminApi.RenameWorldAsync(created.WorldId, newName.ToLowerInvariant())).Name, Is.EqualTo(newName.ToLowerInvariant()));
    }

    [Test]
    public async Task TheAdminApi_RefusesABadName_AndAWorldThatDoesNotExist()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());
        string                       name    = $"worlds/{created.WorldId}/name";

        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, name, new { name = "" }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, name, new { name = "  \t " }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, name, new { }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, name, new { name = new string('a', Game.Logic.WorldNameGenerator.MaxNameLength + 1) }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await AdminApi.GetWorldAsync(created.WorldId)).Name, Is.EqualTo(created.Name), "nothing refused changed the name");

        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, "worlds/World:0000000000/name", new { name = AdminApi.UniqueWorldName() }), Is.EqualTo(HttpStatusCode.NotFound));
    }

    /// <summary>
    /// The check of a new name answers as the rename checks the name, and renames nothing.
    /// It takes the rename's permission, and a world that exists.
    /// </summary>
    [Test]
    public async Task TheNameCheck_AnswersAsTheRenameChecks_AndRenamesNothing()
    {
        AdminApi.CreateWorldResponse created   = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());
        int                          maxLength = Game.Logic.WorldNameGenerator.MaxNameLength;

        AdminApi.ValidateWorldNameResponse valid = await AdminApi.ValidateWorldNameAsync(created.WorldId, $"  {AdminApi.UniqueWorldName()} ");
        Assert.That(valid.NameWasValid, Is.True);
        Assert.That(valid.Reason, Is.Null);

        AdminApi.ValidateWorldNameResponse tooLong = await AdminApi.ValidateWorldNameAsync(created.WorldId, new string('a', maxLength + 1));
        Assert.That(tooLong.NameWasValid, Is.False);
        Assert.That(tooLong.Reason, Does.Contain($"at most {maxLength} characters"));
        Assert.That((await AdminApi.ValidateWorldNameAsync(created.WorldId, new string('a', maxLength))).NameWasValid, Is.True, "the longest name");

        AdminApi.ValidateWorldNameResponse empty = await AdminApi.ValidateWorldNameAsync(created.WorldId, "  \t ");
        Assert.That(empty.NameWasValid, Is.False);
        Assert.That(empty.Reason, Is.Not.Empty);

        Assert.That((await AdminApi.GetWorldAsync(created.WorldId)).Name, Is.EqualTo(created.Name), "nothing checked renamed the world");
        Assert.That((await AdminApi.GetAuditLogEventsAsync(created.WorldId)).Select(logEvent => logEvent.Payload.EventTitle), Does.Not.Contain("World renamed"));

        string validateName = $"worlds/{created.WorldId}/validateName";
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, validateName, new { name = AdminApi.UniqueWorldName() }, roles: "game-viewer"), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, validateName, new { name = AdminApi.UniqueWorldName() }, roles: "customer-support-senior"), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, "worlds/World:0000000000/validateName", new { name = AdminApi.UniqueWorldName() }), Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task OnlyAGameAdmin_CanRenameAWorld()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());
        string                       name    = $"worlds/{created.WorldId}/name";

        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, name, new { name = AdminApi.UniqueWorldName() }, roles: "game-viewer"), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, name, new { name = AdminApi.UniqueWorldName() }, roles: "customer-support-senior"), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, name, new { name = AdminApi.UniqueWorldName() }, roles: "customer-support-agent"), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await AdminApi.GetWorldAsync(created.WorldId)).Name, Is.EqualTo(created.Name));

        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, name, new { name = AdminApi.UniqueWorldName() }, roles: "game-admin"), Is.EqualTo(HttpStatusCode.OK));
    }
}
