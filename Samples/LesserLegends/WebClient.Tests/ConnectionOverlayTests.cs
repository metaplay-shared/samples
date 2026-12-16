using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the connection overlay (WebClientBase's ConnectionOverlay, mounted once in App.razor) and the
/// connection loop behind it. Requires a running game server and web client: a hand-started pair, or the one
/// run_e2e.py starts.
/// </summary>
[TestFixture]
public class ConnectionOverlayTests : GamePageTest
{
    private static string BaseUrl => ClientUrl();

    private static ILocator Dialog(IPage page, string name) => page.GetByRole(AriaRole.Alertdialog, new() { Name = name });

    /// <summary>A local port that nothing listens on.</summary>
    private static int UnusedPort()
    {
        TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>Count the WebSockets <paramref name="page"/> opens to <paramref name="port"/>. The returned function reads the count.</summary>
    private static Func<int> CountConnections(IPage page, int port)
    {
        int count = 0;
        page.WebSocket += (_, webSocket) =>
        {
            if (new Uri(webSocket.Url).Port == port)
                Interlocked.Increment(ref count);
        };
        return () => Volatile.Read(ref count);
    }

    /// <summary>
    /// A second tab in the same browser shares the first one's credentials, so its session takes the first one's.
    /// The first tab must not reconnect on its own, or the two would take the session from each other for as long as
    /// both are open; it offers the player the choice instead.
    /// </summary>
    [Test]
    public async Task SecondTab_SupersedesTheFirst_WhichWaitsForThePlayerToPlayHere()
    {
        Func<int> firstTabConnections = CountConnections(Page, int.Parse(E2EStack.WebSocketPort));
        await Page.GotoAsync(BaseUrl);
        TestState first = await ExpectConnectedAsync(Page);

        // Same browser context, so the same stored credentials: the same player, logged in once more by the game server.
        IPage second = Watch(await Context.NewPageAsync());
        await second.GotoAsync(BaseUrl);
        TestState secondTab = await ExpectConnectedAsync(second);
        Assert.That(secondTab.PlayerId, Is.EqualTo(first.PlayerId));
        Assert.That(secondTab.TotalLogins, Is.EqualTo(first.TotalLogins + 1));

        // The first tab says the game is playing elsewhere, with its one choice focused.
        ILocator firstDialog = Dialog(Page, "Playing elsewhere");
        await Expect(firstDialog).ToBeVisibleAsync(new() { Timeout = 15000 });
        await Expect(firstDialog).ToHaveAccessibleDescriptionAsync(new Regex("playing somewhere else"));
        ILocator playHere = firstDialog.GetByRole(AriaRole.Button, new() { Name = "Play here" });
        await Page.BringToFrontAsync();
        await Expect(playHere).ToBeFocusedAsync();

        // Had the first tab reconnected on its own, it would have opened another connection to the game server, and
        // the second would have lost its session in turn. Its status is Error only while the connection loop waits
        // for the player (MetaplayClientServiceBase.WaitBeforeReconnectAsync); a reconnect on the client's own sets
        // Connecting. Only the player's Reconnect ends that wait, so the one connection counted so far stays the only one.
        Assert.That((await TestStateAsync(Page))?.ConnectionStatus, Is.EqualTo("Error"), "The first tab is not waiting for the player");
        Assert.That(firstTabConnections(), Is.EqualTo(1), "The first tab reconnected on its own");
        await Expect(firstDialog).ToBeVisibleAsync();
        await Expect(second.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0);
        Assert.That((await TestStateAsync(second))?.ConnectionStatus, Is.EqualTo("Connected"));

        // Playing here takes the session back, and now the second tab says the game is playing elsewhere.
        await playHere.ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0, new() { Timeout = 20000 });
        await ExpectTestStateAsync(Page, state => state.ConnectionStatus == "Connected" && state.TotalLogins == first.TotalLogins + 2, "a third login");
        await Expect(Dialog(second, "Playing elsewhere")).ToBeVisibleAsync(new() { Timeout = 15000 });
    }

    /// <summary>
    /// A first connection that fails shows the startup splash while it tries, then a dialog the player can retry from.
    /// Before the first session there is no game to show a "Reconnecting…" dialog over, so the retries stay behind the
    /// splash. When the page comes back, the client tries again without the player.
    /// <para>
    /// The client retries a refused connection every half second until its connect timeout, 10 seconds by default.
    /// <c>?connectTimeout=2</c> makes that 2 seconds, and the test counts the attempts, so the retries are seen rather
    /// than assumed. It asks for one retry, not more: a busy page spends part of the window on its first attempt. On a
    /// machine loaded past its core count the window held four.
    /// </para>
    /// </summary>
    [Test]
    public async Task FirstConnectionRefused_ShowsTheSplashThenADialog_AndRetriesOnReturn()
    {
        // No game server on that port, so the connection is refused. The asset CDN is the stack's own.
        int port = UnusedPort();
        Func<int> attempts = CountConnections(Page, port);
        await Page.GotoAsync($"{ClientOrigin}/?wsPort={port}&cdnPort={E2EStack.CdnPort}&connectTimeout=2");
        ILocator splash = Page.GetByTestId("startup-splash");
        await Expect(splash).ToBeVisibleAsync(new() { Timeout = 20000 });

        ILocator dialog = Dialog(Page, "Disconnected");
        ILocator reconnecting = Dialog(Page, "Reconnecting…");
        System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (!await dialog.IsVisibleAsync())
        {
            Assert.That(await reconnecting.CountAsync(), Is.EqualTo(0), "a reconnecting dialog showed before the first session");
            Assert.That(await splash.IsVisibleAsync(), Is.True, "the startup splash went away before the first session");
            Assert.That(elapsed.ElapsedMilliseconds, Is.LessThan(60000), "the client did not stop retrying and ask the player");
            await Task.Delay(100);
        }

        Assert.That(attempts(), Is.GreaterThanOrEqualTo(2), "the client retried the connection behind the splash before asking the player");
        await Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Reconnect" })).ToBeVisibleAsync();

        // The page hides, then comes back with resume alone, as on Android Chrome. The SDK must report it shown.
        Task<string> reconnectedAsShown = WaitForLog(Page, "Reconnecting as the page showed again");
        await HideAsync(Page);
        await ShowAsync(Page, "resume");
        await reconnectedAsShown.WaitAsync(TimeSpan.FromSeconds(5));
        await Expect(dialog).ToHaveCountAsync(0, new() { Timeout = 5000 });
        await Expect(splash).ToBeVisibleAsync();
    }

    /// <summary>
    /// The page comes back while the client is still connecting, and that attempt then fails, as when a phone wakes
    /// before its network. The client tries again at once if the page still shows, and otherwise when it shows again.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task PageBackWhileConnecting_RetriesOnceTheConnectionIsLost(bool hiddenAtTheLoss)
    {
        Task<string> retried = WaitForLog(Page, "Reconnecting after a loss soon after the page showed again");
        await Page.GotoAsync($"{ClientOrigin}/?wsPort={UnusedPort()}&cdnPort={E2EStack.CdnPort}&connectTimeout=2");
        await Expect(Page.GetByTestId("startup-splash")).ToBeVisibleAsync(new() { Timeout = 20000 });
        await ExpectTestStateAsync(Page, state => state.ConnectionStatus == "Connecting", "connecting");
        ILocator dialog = Dialog(Page, "Disconnected");
        await Expect(dialog).ToHaveCountAsync(0);

        await HideAsync(Page);
        await ShowAsync(Page);
        if (!hiddenAtTheLoss)
        {
            await retried.WaitAsync(TimeSpan.FromSeconds(60));
            return;
        }

        // A hidden page waits until it shows again. At the loss the client either retries or waits for the player, and logs
        // which, so once it logs the wait it has not retried.
        Task<string> waiting = WaitForLog(Page, "Waiting for the player to reconnect");
        await HideAsync(Page);
        await waiting.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.That(retried.IsCompleted, Is.False, "the client reconnected while the page was hidden");
        await Expect(dialog).ToBeVisibleAsync();

        Task<string> retriedAsShown = WaitForLog(Page, "Reconnecting as the page showed again");
        await ShowAsync(Page);
        await retriedAsShown.WaitAsync(TimeSpan.FromSeconds(5));
        await Expect(dialog).ToHaveCountAsync(0, new() { Timeout = 5000 });
    }

    /// <summary>Makes the page report itself hidden, as when the player switches away.</summary>
    private static Task HideAsync(IPage page) => RunOnPageAsync(page, """
        () => {
            Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'hidden' });
            Object.defineProperty(document, 'hidden', { configurable: true, get: () => true });
            document.dispatchEvent(new Event('visibilitychange'));
        }
        """);

    /// <summary>Undoes <see cref="HideAsync"/>, and fires <paramref name="eventName"/>.</summary>
    private static Task ShowAsync(IPage page, string eventName = "visibilitychange") =>
        RunOnPageAsync(page, $"() => {{ delete document.visibilityState; delete document.hidden; document.dispatchEvent(new Event('{eventName}')); }}");
}
