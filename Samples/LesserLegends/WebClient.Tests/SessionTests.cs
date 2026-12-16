using System.Collections.Concurrent;
using Microsoft.Playwright;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the player's session, whatever game the client shows: it starts against the game server or in offline
/// mode (<c>?offline</c>, the in-process offline server with the built-in game config archive). That a reload brings
/// the same player back is proven where the reload matters: against the game server by
/// <see cref="HomeScreenTests.SelectedHero_PersistsAcrossReload"/>, and in offline mode by
/// <see cref="MenuTests.OfflineMode_Reset_StartsAFreshPlayer_StillOffline"/>.
/// Requires a running game server and web client: a hand-started pair, or the one run_e2e.py starts. The offline cases
/// need only the web client.
/// <para>
/// The player's credentials and offline state persist in the browser, so these rely on each test getting a fresh
/// browser context (which Playwright's <c>PageTest</c>, under <see cref="GamePageTest"/>, provides) to start from a
/// new player.
/// </para>
/// </summary>
[TestFixture]
public class SessionTests : GamePageTest
{
    [TestCase("")]
    [TestCase("offline")]
    public async Task StartsASession(string query)
    {
        if (query.Length > 0)
            ExpectNoGameServerConnections();
        await Page.GotoAsync(ClientUrl(query: query));

        await ExpectConnectedAsync(Page);
    }

    // index.html preloads the endpoints file, and the client fetches it on a local page too, where it is the empty one
    // in wwwroot/. Without the file the browser logs a 404, and with a preload that nothing uses, a warning.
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

        // Chrome warns about every unused preload at once, about 3 seconds after the load event. A preload of the
        // page's own that nothing uses shows when that moment has come: any warning about the endpoints file has come by
        // then too.
        await Page.AddInitScriptAsync($$"""
            document.addEventListener('DOMContentLoaded', () => {
                const probe = document.createElement('link');
                Object.assign(probe, { rel: 'preload', href: '{{UnusedPreload}}', as: 'image' });
                document.head.append(probe);
            });
            """);
        Task<IConsoleMessage> checkedPreloads = Page.WaitForConsoleMessageAsync(new() { Predicate = message => message.Text.Contains(UnusedPreload), Timeout = 15_000 });

        await Page.GotoAsync(ClientUrl());
        try
        {
            await checkedPreloads;
        }
        catch (TimeoutException)
        {
            Assert.Fail($"Chrome logged no unused-preload warning for {UnusedPreload} within 15 s, so the test cannot tell when it has checked the preloads");
        }

        Assert.That(problems, Is.Empty);
    }

    /// <summary>A file of the client's that the page preloads in <see cref="UsesThePreloadedEndpointsFile"/> and never uses.</summary>
    const string UnusedPreload = "favicon.png?unused-preload";
}
