using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the operators' tools for worlds, through the game server's admin API, whose endpoints are behind the dashboard's
/// worlds pages: listing worlds, one world's details, creating a world, and which roles may do what.
/// Requires a running game server, and for the test with a player in the world the web client too: a hand-started pair, or the one
/// run_e2e.py starts.
/// </summary>
[TestFixture]
public class WorldsAdminApiTests : MultiplayerPageTest
{
    /// <summary>Every map layout in the config, by id.</summary>
    public static IEnumerable<string> LayoutIds => E2EConfig.LayoutIds;

    [Test]
    public async Task Create_WithAName_PutsTheWorldInTheList()
    {
        string name = AdminApi.UniqueWorldName();

        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(name);

        Assert.That(created.WorldId, Does.Match(@"^World:\w+$"));
        Assert.That(created.Name, Is.EqualTo(name));

        AdminApi.WorldListItem? listed = (await AdminApi.GetWorldsAsync()).SingleOrDefault(world => world.WorldId == created.WorldId);
        Assert.That(listed, Is.Not.Null, "The new world is not in the list.");
        Assert.That(listed!.Name, Is.EqualTo(name));
        Assert.That(listed.LayoutId, Is.Not.Null.And.Not.Empty);
        Assert.That(listed.PlayersOnline, Is.EqualTo(0));
        int allotments = E2EConfig.Map(listed.LayoutId!).AllotmentCount;
        Assert.That(listed.PlayerLimit, Is.EqualTo(E2EConfig.Global.MaxPlayersPerWorld));
        Assert.That(listed.PlayerLimitOverride, Is.EqualTo(0));
        Assert.That(listed.AllotmentCount, Is.EqualTo(allotments));
        Assert.That(listed.VacantAllotments, Is.EqualTo(allotments));
        Assert.That(listed.IsRunning, Is.True, "A world saves its row as it is created, so it counts as running.");
        Assert.That(listed.LastUpdatedAt, Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(1)));
    }

    [TestCaseSource(nameof(LayoutIds))]
    public async Task Create_WithALayout_GivesTheWorldThatLayout(string layoutId)
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName(), layoutId);

        Assert.That(created.LayoutId, Is.EqualTo(layoutId));
        AdminApi.WorldDetails details = await AdminApi.GetWorldAsync(created.WorldId);
        Assert.That(details.LayoutId, Is.EqualTo(layoutId));
        Assert.That(details.Allotments, Has.Count.EqualTo(E2EConfig.Map(layoutId).AllotmentCount));
        Assert.That((await AdminApi.GetAuditLogEventsAsync(created.WorldId))[0].Payload.EventDescription, Does.Contain(layoutId));
    }

    [Test]
    public async Task Create_WithoutALayout_PicksOneFromTheConfig()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());

        Assert.That(E2EConfig.LayoutIds, Does.Contain(created.LayoutId));
        Assert.That((await AdminApi.GetWorldAsync(created.WorldId)).LayoutId, Is.EqualTo(created.LayoutId));
    }

    [Test]
    public async Task Create_RefusesALayoutTheConfigDoesNotHave()
    {
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, "worlds", new { name = AdminApi.UniqueWorldName(), layoutId = "NoSuchLayout" }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, "worlds", new { name = AdminApi.UniqueWorldName(), layoutId = E2EConfig.LayoutIds[0].ToLowerInvariant() + "x" }), Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Create_WithABlankLayout_PicksOneFromTheConfig()
    {
        using HttpResponseMessage response = await AdminApi.SendAsync(HttpMethod.Post, "worlds", new { name = AdminApi.UniqueWorldName(), layoutId = "  " });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        AdminApi.CreateWorldResponse? created = await response.Content.ReadFromJsonAsync<AdminApi.CreateWorldResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.That(E2EConfig.LayoutIds, Does.Contain(created!.LayoutId));
    }

    [Test]
    public async Task Create_WritesAnAuditLogEvent_OnTheWorld()
    {
        string                       name    = AdminApi.UniqueWorldName();
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(name);

        List<AdminApi.AuditLogEvent> events = await AdminApi.GetAuditLogEventsAsync(created.WorldId);

        Assert.That(events.Select(logEvent => logEvent.Payload.EventTitle), Is.EqualTo(new[] { "World created" }));
        Assert.That(events[0].Payload.EventDescription, Does.Contain(name));
    }

    [Test]
    public async Task Create_WithoutAName_GeneratesOne()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync();

        Assert.That(created.Name, Does.Match(new Regex(@"^[A-Z][a-z]+( \d+)?$")));
        AdminApi.WorldDetails details = await AdminApi.GetWorldAsync(created.WorldId);
        Assert.That(details.Name, Is.EqualTo(created.Name));
    }

    [Test]
    public async Task Create_WithAWhitespaceOnlyName_GeneratesOne()
    {
        using HttpResponseMessage response = await AdminApi.SendAsync(HttpMethod.Post, "worlds", new { name = "  \t " });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        AdminApi.CreateWorldResponse? created = await response.Content.ReadFromJsonAsync<AdminApi.CreateWorldResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.That(created!.Name, Does.Match(new Regex(@"^[A-Z][a-z]+( \d+)?$")));
    }

    [Test]
    public async Task Create_TrimsAName()
    {
        string name = AdminApi.UniqueWorldName();

        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync($"  {name} ");

        Assert.That(created.Name, Is.EqualTo(name));
    }

    [Test]
    public async Task Create_RefusesATooLongName()
    {
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, "worlds", new { name = new string('a', Game.Logic.WorldNameGenerator.MaxNameLength + 1) }), Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Details_OfANewWorld_ShowItsSummaryAndNobodyInIt()
    {
        string                       name    = AdminApi.UniqueWorldName();
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(name);

        AdminApi.WorldDetails details = await AdminApi.GetWorldAsync(created.WorldId);

        Assert.That(details.WorldId, Is.EqualTo(created.WorldId));
        Assert.That(details.Name, Is.EqualTo(name));
        Assert.That(details.LayoutId, Is.Not.Null.And.Not.Empty);
        Assert.That(details.CreatedAt, Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(1)));
        Assert.That(details.LastSavedAt, Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(1)), "a world saves as it is created");
        Assert.That(details.PlayerLimit, Is.EqualTo(E2EConfig.Global.MaxPlayersPerWorld));
        Assert.That(details.PlayerLimitOverride, Is.EqualTo(0));
        Assert.That(details.Characters, Is.Empty);
        E2EMap map = E2EConfig.Map(details.LayoutId);
        Assert.That(details.Allotments.Select(allotment => (allotment.Label, allotment.NumTiles)),
            Is.EquivalentTo(map.Layout.AllotmentIds.Select(id => (id.ToString(), map.Layout.CountAllotmentTiles(id)))));
        Assert.That(details.Allotments.All(allotment => allotment.OwnerId == null && allotment.NumTiles > 0), Is.True, "all vacant");
    }

    [Test]
    public async Task Details_ShowThePlayersInTheWorld()
    {
        GamePlayer alice     = FirstPlayer;
        string     aliceName = await alice.OpenAsync(ClientUrl());
        string     worldId   = await alice.CreateWorldAsync();

        AdminApi.WorldDetails details = await AdminApi.GetWorldAsync(worldId);

        Assert.That(details.Characters.Select(character => character.Name), Is.EqualTo(new[] { aliceName }));
        Assert.That(details.Characters[0].PlayerId, Does.Match(@"^Player:\w+$"));
        await Expect(alice.WorldName).ToHaveTextAsync(details.Name);
    }

    /// <summary>
    /// The details of a world that has stopped come from the world too: asking for them starts it, from its last save.
    /// </summary>
    [Test]
    public async Task Details_OfAWorldThatStopped_StartIt()
    {
        GamePlayer alice      = FirstPlayer;
        await alice.OpenAsync(ClientUrl());
        string     worldId = await alice.CreateWorldAsync();
        await alice.LeaveWorldAsync();

        // With nobody in it, the world shuts down a few seconds later, and marks its last save final.
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while ((await AdminApi.GetWorldsAsync()).Single(world => world.WorldId == worldId).IsRunning)
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(deadline), "The world didn't stop after its last player left.");
            await Task.Delay(500);
        }

        AdminApi.WorldDetails details = await AdminApi.GetWorldAsync(worldId);

        Assert.That(details.Characters, Is.Empty);
        Assert.That(details.Allotments, Has.Count.EqualTo(E2EConfig.Map(details.LayoutId).AllotmentCount));
        Assert.That(details.CreatedAt, Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(2)));
        Assert.That(details.LastSavedAt, Is.InRange(details.CreatedAt, DateTime.UtcNow), "the last save, before it stopped or since it started");
    }

    [Test]
    public async Task Details_OfAWorldThatDoesNotExist_AreNotFound()
    {
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Get, "worlds/World:0000000000"), Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Details_WithAMalformedId_AreABadRequest()
    {
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Get, "worlds/not-an-id"), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Get, "worlds/Player:0000000001"), Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task TheCreateRules_GiveTheNameLimit()
    {
        using HttpResponseMessage response = await AdminApi.SendAsync(HttpMethod.Get, "worlds/createRules");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain($"\"maxNameLength\":{Game.Logic.WorldNameGenerator.MaxNameLength}"));
    }

    [Test]
    public async Task TheCreateRules_ListTheLayouts_InTheConfigsOrder()
    {
        AdminApi.CreateWorldRules rules = await AdminApi.GetCreateWorldRulesAsync();

        Assert.That(rules.LayoutIds, Is.EqualTo(E2EConfig.LayoutIds));
    }

    [Test]
    public async Task AViewer_CanSeeWorlds_ButNotCreateThem()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());

        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Get, "worlds", roles: "game-viewer"), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Get, $"worlds/{created.WorldId}", roles: "game-viewer"), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Post, "worlds", new { name = AdminApi.UniqueWorldName() }, roles: "game-viewer"), Is.EqualTo(HttpStatusCode.Forbidden));
    }
}
