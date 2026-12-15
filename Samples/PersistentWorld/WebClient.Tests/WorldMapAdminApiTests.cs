using System.Net;
using Game.Logic;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for what is on a world's map, through the game server's admin API, which returns it with the rest of the world's
/// details (<c>GET /api/worlds/{id}</c>), behind the map card on the dashboard's world page:
/// <list type="bullet">
/// <item>a new world has nothing on its map;</item>
/// <item>a dropped stack and a character are on their tiles;</item>
/// <item>which roles may see the map, with the treasure on it.</item>
/// </list>
/// The layout's tiles come from the game config, as the dashboard reads them (<see cref="E2EConfig.MapOfWorldAsync"/>).
/// Requires a running game server, and for the test with a player in the world the web client too.
/// </summary>
[TestFixture]
public class WorldMapAdminApiTests : MultiplayerPageTest
{
    /// <summary>A role with no permissions at all.</summary>
    private const string NoPermissionsRole = "e2e-no-permissions";

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize = new ViewportSize { Width = 390, Height = 844 },
    };

    [Test]
    public async Task TheMap_OfANewWorld_HasNothingOnIt_AndEveryAllotmentVacant()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());

        AdminApi.WorldDetails details = await AdminApi.GetWorldAsync(created.WorldId);

        Assert.That(details.GroundStacks, Is.Empty);
        Assert.That(details.Crops, Is.Empty);
        Assert.That(details.Characters, Is.Empty);
        Assert.That(details.Treasure.IsBuried, Is.False);
        MapLayoutInfo layout = (await E2EConfig.MapOfWorldAsync(created.WorldId)).Layout;
        Assert.That(details.Allotments.Select(allotment => allotment.Label), Is.EqualTo(layout.AllotmentIds.Select(id => id.Value)));
        Assert.That(details.Allotments.All(allotment => allotment.OwnerId == null), Is.True, "all vacant");
    }

    [Test]
    public async Task TheMap_ShowsADroppedStack_AndTheCharacterOnTheirTile()
    {
        string     item      = E2EConfig.StarterSeeds.First(seed => E2EConfig.StarterHeld(seed) >= 2);
        GamePlayer alice     = FirstPlayer;
        string     aliceName = await alice.OpenAsync(ClientUrl());
        string     worldId   = await alice.CreateWorldAsync();

        await alice.DropAsync(item, 2);
        GamePlayer.SeenStack seen = (await alice.WaitForGroundItemsAsync(stacks => stacks.Count == 1, "Alice's drop on the ground")).Single();

        AdminApi.WorldDetails map = await AdminApi.WaitForWorldAsync(worldId, candidate => candidate.GroundStacks.Count == 1, "the dropped stack");

        MapAdminApi.Stack stack = map.GroundStacks.Single();
        Assert.That((stack.X, stack.Y, stack.ItemId, stack.Count), Is.EqualTo((seen.X, seen.Y, item, 2)));
        Assert.That(stack.Name, Is.EqualTo(E2EConfig.DisplayName(item)));
        Assert.That(stack.DroppedByName, Is.EqualTo(aliceName));
        Assert.That(stack.DroppedBy, Is.EqualTo(await alice.OwnIdAsync()));

        MapAdminApi.Character character = map.Characters.Single();
        Assert.That((character.Name, character.PlayerId), Is.EqualTo((aliceName, stack.DroppedBy)));
        Assert.That((character.X, character.Y), Is.EqualTo((seen.X, seen.Y)), "she stands where she dropped it");
        Assert.That(character.IsAway, Is.False);
    }

    [Test]
    public async Task TheMap_NeedsTheViewPermission_AndShowsTheTreasure()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());
        TreasureAdminApi.Treasure    buried  = await TreasureAdminApi.BuryAsync(created.WorldId);
        Assert.That(buried.IsBuried, Is.True);

        AdminApi.WorldDetails admin = await AdminApi.GetWorldAsync(created.WorldId);
        Assert.That((admin.Treasure.TreasureId, admin.Treasure.Tile), Is.EqualTo((buried.TreasureId, buried.Tile)));
        // It lies on one of the tiles where the layout lets a treasure be buried.
        MapLayoutInfo layout = (await E2EConfig.MapOfWorldAsync(created.WorldId)).Layout;
        Assert.That(layout.TreasureSpots, Has.Count.EqualTo(buried.NumCandidates));
        Assert.That(layout.TreasureSpots.Select(spot => (spot.Tile.X, spot.Tile.Y)), Does.Contain((buried.Tile!.X, buried.Tile.Y)));

        // Support may see the world's map as an admin does, with where the treasure is.
        AdminApi.WorldDetails support = await AdminApi.GetWorldAsync(created.WorldId, roles: "customer-support-agent");
        Assert.That(support.Treasure.Tile, Is.EqualTo(admin.Treasure.Tile));

        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Get, $"worlds/{created.WorldId}", roles: NoPermissionsRole), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Get, "worlds/World:0000000000"), Is.EqualTo(HttpStatusCode.NotFound));
    }
}
