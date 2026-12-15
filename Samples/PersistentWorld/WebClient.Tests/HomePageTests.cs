using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the WebClient home page (the start screen).
/// Requires a running game server and web client: a hand-started pair, or the one run_e2e.py starts.
/// </summary>
[TestFixture]
public class HomePageTests : GamePageTest
{
    private static readonly string BaseUrl = ClientUrl();

    [Test]
    public async Task HomePage_ConnectsToServer_AndWelcomesThePlayer()
    {
        await Page.GotoAsync(BaseUrl);
        await Expect(Page).ToHaveTitleAsync("Crops and Clearings");

        // Once a session has started, the game screen takes the startup splash's place.
        await ExpectConnectedAsync(Page, 20000);
        await Expect(Page.GetByTestId("game-screen")).ToBeVisibleAsync(new() { Timeout = 20000 });
        await Expect(Page.GetByTestId("startup-splash")).ToHaveCountAsync(0);

        // A fresh guest session gets a generated "Guest <number>" name from the server.
        ILocator playerName = Page.GetByTestId("player-name");
        await Expect(playerName).ToHaveTextAsync(new Regex(@"^Guest \d+$"), new() { Timeout = 20000 });
    }

    // Checks that the endpoints file that index.html preloads is there, and is used.
    // The client fetches the file on a local page too, where it is the empty one in wwwroot/.
    // Without the file, the browser logs a 404; and if nothing uses a preload, the browser logs a warning.
    [Test]
    public async Task UsesThePreloadedEndpointsFile()
    {
        ConcurrentQueue<string> problems = new ConcurrentQueue<string>();
        Page.Response += (_, response) =>
        {
            if (response.Url.EndsWith("/metaplay-endpoints.json") && !response.Ok)
                problems.Enqueue($"{response.Url}: HTTP {response.Status}");
        };
        Page.RequestFailed += (_, request) =>
        {
            if (request.Url.EndsWith("/metaplay-endpoints.json"))
                problems.Enqueue($"{request.Url}: {request.Failure}");
        };
        Page.Console += (_, message) =>
        {
            if (message.Text.Contains("metaplay-endpoints.json"))
                problems.Enqueue($"console.{message.Type}: {message.Text}");
        };

        await Page.GotoAsync(BaseUrl);

        // Chrome warns about an unused preload 3 seconds after the load event.
        await Page.WaitForTimeoutAsync(5000);

        Assert.That(problems, Is.Empty);
    }
}
