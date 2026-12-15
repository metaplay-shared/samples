using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of what the player sees when the connection to the game server falters:
/// <list type="bullet">
/// <item>the connection warning while the connection is unhealthy (WebClientBase's <c>ConnectionWarning</c>);</item>
/// <item>the connection overlay over the game once the session is lost (WebClientBase's <c>ConnectionOverlay</c>, mounted once in
/// <c>App.razor</c>), and the connection loop behind it;</item>
/// <item>a fetch of the world list that the session didn't answer before it ended.</item>
/// </list>
/// The client reconnects on its own only when the SDK recommends it; otherwise it waits for the player.
/// <para>
/// The tests stall the connection, or take the game server away, for one page at a time (the page's <c>?stall=1</c> hook, and
/// <see cref="ServerOutage"/>), so the server that the other tests share keeps running.
/// Requires a running game server and web client.
/// </para>
/// </summary>
[TestFixture]
public class ConnectionOverlayTests : MultiplayerPageTest
{
    private static readonly string BaseUrl = ClientUrl();

    /// <summary>The URL of a page whose connection the test can stall (<c>WebClient/Services/SimulatedStall.cs</c>).</summary>
    private static readonly string StallableUrl = ClientUrl(query: "stall=1");

    /// <summary>
    /// How long the SDK tries to resume a session whose connection was lost, before it ends the session
    /// (<c>ConnectionConfig.MaxReconnectingForegroundDuration</c>, 20 s by default).
    /// </summary>
    static readonly TimeSpan SessionResumeBudget = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long the SDK keeps trying to start a session before it gives up (<c>ConnectionConfig.SessionConnectTimeout</c>,
    /// 10 s by default).
    /// </summary>
    static readonly TimeSpan SessionConnectTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long the overlay may take to say that the session is lost, once the server is gone mid-session.
    /// It is the sum of:
    /// <list type="bullet">
    /// <item>the time that the SDK tries to resume the session (<see cref="SessionResumeBudget"/>);</item>
    /// <item>the client's own reconnects, if the SDK recommends any: up to three in a row, each of which makes the SDK try to
    /// start a session (<see cref="SessionConnectTimeout"/>), after a delay that doubles each time (1, 2 and 4 seconds, so 7 in
    /// all);</item>
    /// <item>20 seconds of margin for a slow machine.</item>
    /// </list>
    /// </summary>
    static readonly float LostAfterOutageTimeoutMs = (float)(SessionResumeBudget + 3 * SessionConnectTimeout + TimeSpan.FromSeconds(7 + 20)).TotalMilliseconds;

    /// <summary>
    /// How long the overlay may take to say that a new connection couldn't be made: the SDK's connect timeout, and 20 seconds of
    /// margin.
    /// </summary>
    static readonly float LostAfterConnectTimeoutMs = (float)(SessionConnectTimeout + TimeSpan.FromSeconds(20)).TotalMilliseconds;

    /// <summary>Stalls the page's connection to the server, or resumes it (<c>WebClient/Services/SimulatedStall.cs</c>).</summary>
    Task SetStalledAsync(bool stalled) =>
        Page.EvaluateAsync("stalled => DotNet.invokeMethodAsync('WebClient', 'SetConnectionStalled', stalled)", stalled);

    /// <summary>A local port that nothing listens on.</summary>
    static int UnusedPort()
    {
        TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>
    /// Starts counting the connections that <paramref name="page"/> opens to the game server, and returns a function that reads
    /// the count.
    /// </summary>
    static Func<int> CountGameServerConnections(IPage page)
    {
        int connections = 0;
        page.WebSocket += (_, webSocket) =>
        {
            if (new Uri(webSocket.Url).Port.ToString() == E2EStack.WebSocketPort)
                Interlocked.Increment(ref connections);
        };
        return () => Volatile.Read(ref connections);
    }

    async Task ScreenshotAsync(string fileName, string description)
    {
        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, fileName);
        await Page.ScreenshotAsync(new() { Path = path });
        TestContext.AddTestAttachment(path, description);
    }

    /// <summary>
    /// While the connection is stalled, the SDK reports it as unhealthy, and the connection warning shows over the world, in the
    /// browser's top layer.
    /// It goes away once the server's messages arrive again.
    /// </summary>
    [Test]
    public async Task StalledConnection_ShowsTheConnectionWarning_KeepsTheWorld_AndRecovers()
    {
        GamePlayer player = FirstPlayer;
        await player.OpenAsync(StallableUrl);
        string worldId = await player.CreateWorldAsync();
        int     entries = (await ExpectConnectedAsync(player.Page)).WorldActivations;
        await Expect(player.ConnectionWarning).ToHaveCountAsync(0);

        // With nothing arriving from the server, the SDK reports the connection as unhealthy.
        // The session goes on, so the player stays in their world, with no dialog over it.
        await SetStalledAsync(true);
        await Expect(player.ConnectionWarning).ToBeVisibleAsync();
        await Expect(player.ConnectionWarning).ToHaveTextAsync("Connection unhealthy");
        Assert.That(await player.ConnectionWarning.EvaluateAsync<bool>("e => e.matches(':popover-open')"), Is.True, "the warning is not in the top layer");
        await Expect(player.WorldView).ToHaveAttributeAsync("data-world-id", worldId);
        await Expect(Page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0);
        await ScreenshotAsync("connection-unhealthy.png", "The connection warning while the connection is unhealthy, over the player's world");

        // Once the server's messages arrive again, the connection is healthy again.
        // It is still the same session, so the client doesn't enter the world again.
        await SetStalledAsync(false);
        await Expect(player.ConnectionWarning).ToHaveCountAsync(0);
        await ExpectConnectedAsync(player.Page);
        await Expect(player.WorldView).ToHaveAttributeAsync("data-world-id", worldId);
        Assert.That((await TestStateAsync(player.Page))!.WorldActivations, Is.EqualTo(entries), "the client entered the world again");
    }

    /// <summary>
    /// When the server is gone for longer than the SDK tries to resume the session, the session is lost, and the overlay says so
    /// over the world.
    /// The world stays on screen as it was, because the page, and the map's canvas with it, aren't torn down.
    /// <para>
    /// After a lost connection, the SDK doesn't recommend that the client reconnect automatically, so the client waits for the player.
    /// <list type="bullet">
    /// <item>Reconnect while the server is still away tries again, and says again that the session is lost.</item>
    /// <item>Reconnect once the server is back starts a new session, which starts outside any world.
    /// The client shows the "rejoin" state, and takes the player back into the world once the world has given the player's
    /// belongings back.</item>
    /// </list>
    /// </para>
    /// </summary>
    [Test]
    public async Task LostSession_ShowsTheOverlayOverTheWorld_AndReconnectTakesThePlayerBackIntoIt()
    {
        ServerOutage outage = await ServerOutage.InstallAsync(Page);
        GamePlayer player = FirstPlayer;
        await player.OpenAsync(BaseUrl);
        string worldId = await player.CreateWorldAsync();
        // Put a mark on the map's element.
        // Only the same element still has the mark later, so the mark shows whether the map was torn down.
        await Expect(player.Map).ToHaveAttributeAsync("data-ready", "true", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await player.Map.EvaluateAsync("map => { map.__e2eKept = true; }");

        await outage.GoDownAsync();
        ILocator lost = player.ConnectionDialog("Disconnected");
        await Expect(lost).ToBeVisibleAsync(new() { Timeout = LostAfterOutageTimeoutMs });
        await Expect(lost).ToHaveAccessibleDescriptionAsync(new Regex(".+"));
        await Expect(player.WorldView).ToHaveAttributeAsync("data-world-id", worldId);
        Assert.That(await player.Map.EvaluateAsync<bool>("map => map.__e2eKept === true"), Is.True, "the map was torn down");
        await ScreenshotAsync("connection-lost.png", "The connection overlay over the player's world, after the server went away");

        // Reconnecting while the server is still away tries again, and says again that the session is lost.
        // The dialog stays open throughout. Its title says "Reconnecting…" while the client reconnects, and when that fails, a new
        // title says that the session is lost.
        await lost.Locator("h2").EvaluateAsync("title => { title.__e2eFirst = true; }");
        await lost.GetByRole(AriaRole.Button, new() { Name = "Reconnect", Exact = true }).ClickAsync();
        await Page.WaitForFunctionAsync(
            "() => [...document.querySelectorAll('dialog[open] h2')].some(title => !title.__e2eFirst && title.textContent === 'Disconnected')",
            null, new() { Timeout = LostAfterConnectTimeoutMs });
        await Expect(lost).ToHaveAccessibleDescriptionAsync(new Regex(".+"));
        await Expect(player.WorldView).ToHaveAttributeAsync("data-world-id", worldId);

        // With the server back, Reconnect starts a new session, which takes the player back into the world.
        // On the way, the client shows the rejoin state, and never the home view.
        outage.ComeBack();
        int entries = await player.WorldEntriesAsync();
        await player.RecordScreensAsync();
        await lost.GetByRole(AriaRole.Button, new() { Name = "Reconnect", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0, new() { Timeout = GamePlayer.ServerTimeoutMs });
        await ExpectConnectedAsync(player.Page, (int)GamePlayer.ServerTimeoutMs);
        await player.WaitForRejoinAsync(worldId, entries);
        string[] seen = await player.ScreensSeenAsync();
        Assert.That(seen.Select(entry => entry.Split('|')[0]).Distinct(), Is.EqualTo(new[] { "World", "Rejoining" }), string.Join(", ", seen));
    }

    /// <summary>
    /// A fetch of the world list that is still waiting when the session ends never gets its list, because the list would have come in
    /// that session.
    /// The next session fetches the list afresh, rather than waiting for the old fetch.
    /// <para>
    /// To make the fetch wait, the test stalls the connection, so that the client doesn't hear of the session ending, and crashes the
    /// player's actor, which ends the session on the server.
    /// Only then does the player ask for the list, so the action reaches no session, and no list comes.
    /// </para>
    /// </summary>
    [Test]
    public async Task AWorldListFetch_StillWaitingWhenTheSessionEnds_IsMadeAfreshByTheNextSession()
    {
        GamePlayer player = FirstPlayer;
        await player.OpenAsync(StallableUrl);
        await Expect(player.WorldListView).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(player.RefreshButton).ToBeEnabledAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        string playerId = (await ExpectTestStateAsync(player.Page, state => state.PlayerId != null, "the player's id")).PlayerId!;

        await SetStalledAsync(true);
        await AdminApi.CrashPlayerAsync(playerId);
        // The server answers as the actor crashes, and the session ends a moment later.
        await Page.WaitForTimeoutAsync(1000);
        await player.RefreshButton.ClickAsync();
        await Expect(player.RefreshButton).ToBeDisabledAsync();

        await SetStalledAsync(false);
        ILocator lost = player.ConnectionDialog("Disconnected");
        await Expect(lost).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        Assert.That(await player.RefreshButton.IsDisabledAsync(), Is.True, "the fetch is still waiting as the session ends");
        await lost.GetByRole(AriaRole.Button, new() { Name = "Reconnect", Exact = true }).ClickAsync();
        await ExpectConnectedAsync(player.Page, (int)GamePlayer.ServerTimeoutMs);

        await Expect(player.RefreshButton).ToBeEnabledAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Page.GetByTestId("worlds-list-error")).ToHaveCountAsync(0);
    }

    /// <summary>
    /// A second tab in the same browser shares the first one's credentials, so its session takes the first one's. The first tab
    /// must not reconnect on its own, or the two would take the session from each other for as long as both are open; it offers
    /// the player the choice instead.
    /// </summary>
    [Test]
    public async Task SecondTab_SupersedesTheFirst_WhichWaitsForThePlayerToPlayHere()
    {
        Func<int> firstTabConnections = CountGameServerConnections(Page);
        GamePlayer first = FirstPlayer;
        string name = await first.OpenAsync(BaseUrl);

        // Same browser context, so the same stored credentials: the same player, logged in once more by the game server.
        GamePlayer second = new GamePlayer(Watch(await Context.NewPageAsync()));
        Assert.That(await second.OpenAsync(BaseUrl), Is.EqualTo(name));

        // The first tab says the game is playing elsewhere, with its one choice focused.
        ILocator firstDialog = first.ConnectionDialog("Playing elsewhere");
        await Expect(firstDialog).ToBeVisibleAsync(new() { Timeout = 15000 });
        await Expect(firstDialog).ToHaveAccessibleDescriptionAsync(new Regex("playing somewhere else"));
        ILocator playHere = firstDialog.GetByRole(AriaRole.Button, new() { Name = "Play here" });
        await Page.BringToFrontAsync();
        await Expect(playHere).ToBeFocusedAsync();

        // Had the first tab reconnected on its own, it would have opened another connection to the game server, and the second
        // would have lost its session in turn.
        await Page.WaitForTimeoutAsync(5000);
        Assert.That(firstTabConnections(), Is.EqualTo(1), "The first tab reconnected on its own");
        await Expect(firstDialog).ToBeVisibleAsync();
        await Expect(second.Page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0);
        await ExpectConnectedAsync(second.Page, 5000);

        // Playing here takes the session back, and now the second tab says the game is playing elsewhere.
        await playHere.ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0, new() { Timeout = 20000 });
        await ExpectConnectedAsync(first.Page, (int)GamePlayer.ServerTimeoutMs);
        await Expect(second.ConnectionDialog("Playing elsewhere")).ToBeVisibleAsync(new() { Timeout = 15000 });
    }

    /// <summary>
    /// A first connection that fails shows the startup splash while it tries, then a dialog the player can retry from. Before the
    /// first session there is no game to show a "Reconnecting…" dialog over, so the retries stay behind the splash.
    /// When the page comes back from being hidden, the client tries again without the player.
    /// </summary>
    [Test]
    public async Task FirstConnectionRefused_ShowsTheSplashThenADialog_AndRetriesOnReturn()
    {
        // No game server on that port, so the connection is refused. The asset CDN is the stack's own.
        await Page.GotoAsync($"{ClientOrigin}/?{E2ETimings.Query}&wsPort={UnusedPort()}&cdnPort={E2EStack.CdnPort}");
        ILocator splash = Page.GetByTestId("startup-splash");
        await Expect(splash).ToBeVisibleAsync(new() { Timeout = 20000 });

        GamePlayer player = FirstPlayer;
        ILocator dialog = player.ConnectionDialog("Disconnected");
        ILocator reconnecting = player.ConnectionDialog("Reconnecting…");
        System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (!await dialog.IsVisibleAsync())
        {
            Assert.That(await reconnecting.CountAsync(), Is.EqualTo(0), "a reconnecting dialog showed before the first session");
            Assert.That(await splash.IsVisibleAsync(), Is.True, "the startup splash went away before the first session");
            Assert.That(elapsed.ElapsedMilliseconds, Is.LessThan(60000), "the client did not stop retrying and ask the player");
            await Task.Delay(100);
        }

        await Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Reconnect" })).ToBeVisibleAsync();

        // The page hides, then comes back with the document's resume event alone, as Android Chrome can bring back a page.
        // The client tries again at once, behind the splash.
        Task<string> reconnectedAsShown = WaitForLog(Page, "Reconnecting as the page showed again");
        await HideAsync(Page);
        await ShowAsync(Page, "resume");
        await reconnectedAsShown.WaitAsync(TimeSpan.FromSeconds(5));
        await Expect(dialog).ToHaveCountAsync(0, new() { Timeout = 5000 });
        await Expect(splash).ToBeVisibleAsync();
    }

    /// <summary>
    /// Makes the page report itself hidden, as when the player switches away.
    /// Unlike <see cref="HiddenTab"/>, it needs nothing installed before the page loads, and it leaves the page's frames running.
    /// </summary>
    private static Task HideAsync(IPage page) => page.EvaluateAsync("""
        () => {
            Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'hidden' });
            Object.defineProperty(document, 'hidden', { configurable: true, get: () => true });
            document.dispatchEvent(new Event('visibilitychange'));
        }
        """);

    /// <summary>Undoes <see cref="HideAsync"/>, and fires <paramref name="eventName"/>.</summary>
    private static Task ShowAsync(IPage page, string eventName = "visibilitychange") =>
        page.EvaluateAsync($"() => {{ delete document.visibilityState; delete document.hidden; document.dispatchEvent(new Event('{eventName}')); }}");

    /// <summary>Completes with the first console line containing <paramref name="text"/>.</summary>
    private static Task<string> WaitForLog(IPage page, string text)
    {
        TaskCompletionSource<string> logged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Console += (_, message) =>
        {
            if (message.Text.Contains(text))
                logged.TrySetResult(message.Text);
        };
        return logged.Task;
    }
}
