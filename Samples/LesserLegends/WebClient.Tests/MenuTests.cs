using Microsoft.Playwright;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the game menu (GameMenu.razor): the profile it shows, and Reset, against the game server and in
/// offline mode. Leaving a battle through the menu is in the tests that go on after a battle
/// (LegendsPageTest.LeaveBattleAsync), such as those in SeaChartTests and CoopTests.
/// Requires a running game server and web client: a hand-started pair, or the one run_e2e.py starts.
/// </summary>
[TestFixture]
public class MenuTests : GamePageTest
{
    private static string BaseUrl => ClientUrl();

    /// <summary>
    /// Escape closes the menu. The menu shows the player's id. Reset asks first, and Cancel keeps the player. Reset starts a new player and reloads the client at its start page, with the query the page was loaded with, so
    /// a client the harness pointed at its own game server stays on it.
    /// </summary>
    [Test]
    public async Task Reset_StartsANewPlayer_OnTheSameServer()
    {
        await Page.GotoAsync(BaseUrl);
        TestState first = await ExpectConnectedAsync(Page);

        // What a link to another page of a larger game leaves in the address bar: another route, without the query.
        await RunOnPageAsync(Page, "history.replaceState(null, '', 'elsewhere')");

        // Escape closes the menu.
        await Page.GetByTestId("menu-open").ClickAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.GetByTestId("menu")).ToHaveCountAsync(0);

        await Page.GetByTestId("menu-open").ClickAsync();
        await Expect(Page.GetByTestId("menu-player-id")).ToHaveTextAsync(first.PlayerId!);
        await Page.GetByTestId("menu-reset").ClickAsync();
        await Page.GetByTestId("reset-cancel").ClickAsync();
        await Expect(Page.GetByTestId("reset-dialog")).ToHaveCountAsync(0);

        await ResetAsync();

        await ExpectTestStateAsync(Page, state => state.ConnectionStatus == "Connected" && state.PlayerId != first.PlayerId, "a session as a new player");
        Assert.That(Page.Url, Is.EqualTo(BaseUrl));
    }

    [Test]
    public async Task OfflineMode_Reset_StartsAFreshPlayer_StillOffline()
    {
        ExpectNoGameServerConnections();
        await Page.GotoAsync(OfflineUrl);
        await ExpectConnectedAsync(Page);

        // The offline server gives every player the same id, so the login count is what tells two players apart: a
        // reload logs the player in a second time from the saved offline state, and a new player starts again from one.
        await Page.ReloadAsync();
        await ExpectTestStateAsync(Page, state => state.ConnectionStatus == "Connected" && state.TotalLogins == 2, "a second login");

        // The offline player lives in the saved offline state, not under the credentials, so Reset deletes both.
        // Otherwise the reload would bring back the old player.
        await ResetAsync();

        // The reload goes to the start page with the query the page was loaded with, so it is offline mode again,
        // with a new player.
        await ExpectTestStateAsync(Page, state => state.ConnectionStatus == "Connected" && state.TotalLogins == 1, "a session as a new player");
        Assert.That(Page.Url, Is.EqualTo(OfflineUrl));
    }

    async Task ResetAsync()
    {
        await Page.GetByTestId("menu-open").ClickAsync();
        await Page.GetByTestId("menu-reset").ClickAsync();
        await Page.GetByTestId("reset-confirm").ClickAsync();
    }
}
