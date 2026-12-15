using Game.Logic;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for offline mode, which <c>?offline</c> selects.
/// In offline mode, the session runs against the in-process offline server, with the built-in game config archive.
/// Unlike <see cref="HomePageTests"/>, these tests need only the WebClient server running, with no game server.
/// <para>
/// Offline state persists in IndexedDB, so these tests rely on each test getting a fresh browser context to start from a clean
/// player.
/// Playwright's <c>PageTest</c>, under <see cref="GamePageTest"/>, provides that.
/// </para>
/// </summary>
[TestFixture]
public class OfflineModeTests : GamePageTest
{
    [Test]
    public async Task OfflineMode_WelcomesThePlayer()
    {
        ExpectNoGameServerConnections();
        await Page.GotoAsync(OfflineUrl);

        // The offline server creates the player in-process, with the built-in game config archive.
        // So a welcomed player shows that the whole path worked with no game server at all.
        ILocator playerName = Page.GetByTestId("player-name");
        await Expect(playerName).Not.ToBeEmptyAsync(new() { Timeout = 30000 });
    }

    [Test]
    public async Task OfflineMode_ShowsWorldsAsUnavailable()
    {
        ExpectNoGameServerConnections();
        await Page.GotoAsync(OfflineUrl);

        // A world is a server-side entity, so offline mode says so instead of listing worlds.
        ILocator unavailable = Page.GetByTestId("worlds-unavailable");
        await Expect(unavailable).ToHaveTextAsync("Clearings need a connection", new() { Timeout = 30000 });
        await Expect(Page.GetByTestId("create-world")).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("refresh-worlds")).ToHaveCountAsync(0);
    }

    /// <summary>
    /// The player's things at home show offline as they do online (<see cref="HomeBelongingsViewTests"/>).
    /// Offline mode runs on the built-in config, and the test reads its expectations from the server's (<see cref="E2EConfig"/>).
    /// The two have the same items and starter kit, because the harness's overrides change neither.
    /// </summary>
    [Test]
    public async Task OfflineMode_ShowsThePlayersThings()
    {
        ExpectNoGameServerConnections();
        GamePlayer player = new GamePlayer(Page);
        await Page.GotoAsync(OfflineUrl);

        await player.ExpectStarterOutfitAtHomeAsync(timeoutMs: 30000);
        await player.ExpectItemsAtHomeAsync(E2EConfig.InInventoryOrder(E2EConfig.StarterHeld));
    }

    /// <summary>
    /// Offline, the player changes clothes at home as online (<see cref="HomeWardrobeTests"/>).
    /// The offline server runs the player's actions as the player's actor would.
    /// </summary>
    [Test]
    public async Task OfflineMode_ChangesClothesAtHome()
    {
        ExpectNoGameServerConnections();
        GamePlayer player = new GamePlayer(Page);
        await Page.GotoAsync(OfflineUrl);
        await player.ExpectStarterOutfitAtHomeAsync(timeoutMs: 30000);

        string hat = E2EConfig.RequireStarterWorn(E2EConfig.HeadSlot);
        await player.TakeOffAtHomeAsync(E2EConfig.DisplayName(hat));

        await player.ExpectOutfitAtHomeAsync(E2EConfig.ClothingSlotsInOrder.Select(slot => slot == E2EConfig.HeadSlot ? null : E2EConfig.StarterWorn(slot)).ToList());
        await Expect(player.GarmentAtHome(hat)).ToBeVisibleAsync();
        await Expect(player.ItemAtHome(hat)).ToBeVisibleAsync();
    }

    /// <summary>
    /// Offline, only the page's script hook can send a join.
    /// The offline server refuses it as a join to a world that can't be reached (<c>WebClient/Integration/GameOfflineServer.cs</c>),
    /// and the player goes on playing offline.
    /// </summary>
    [Test]
    public async Task OfflineMode_RefusesAJoin_AsAWorldThatCantBeReached()
    {
        ExpectNoGameServerConnections();
        await Page.GotoAsync(OfflineUrl);
        await ExpectConnectedAsync(Page);

        await Page.EvaluateAsync("() => DotNet.invokeMethodAsync('WebClient', 'JoinWorldFromPage', 'World:0000000002')");

        await ExpectTestStateAsync(Page, state => state.WorldJoinFailure == "Unavailable", "a refused join");
        await Expect(Page.GetByTestId("worlds-unavailable")).ToBeVisibleAsync();
        Assert.That((await TestStateAsync(Page))!.ConnectionStatus, Is.EqualTo("Connected"));
    }
}
