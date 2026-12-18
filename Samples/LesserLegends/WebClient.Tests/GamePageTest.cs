using Microsoft.Playwright;
using NUnit.Framework.Interfaces;
using System.Diagnostics;
using System.Text.Json;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// The base of the browser fixtures: where the client under test is, a check that it is this build, and a check after
/// each test that it did not stop with an error.
/// </summary>
public abstract class GamePageTest : PageTestBase
{
    /// <summary>
    /// The client under test's origin: the dev server's port from <c>WebClient/Properties/launchSettings.json</c>, or
    /// the harness's from <c>E2E_CLIENT_URL</c>.
    /// </summary>
    protected static readonly string ClientOrigin = E2EStack.Setting("E2E_CLIENT_URL") ?? "http://localhost:5290";

    /// <summary>
    /// The query that draws the 3D views lite. The home screen's Sea Chart draws only when it changes, without its
    /// costliest effects. Where WebGL draws in software, the battle board draws without its effects, and the board and the
    /// hero standees at one frame a second; on a GPU they draw in full (<c>board/render-config.ts</c>, and
    /// <c>board/stage.ts</c> for the check). Headless browsers usually draw WebGL in
    /// software, and the full views would leave the page too little time to answer the tests.
    /// </summary>
    protected const string LiteViews = "renderer=lite";

    /// <summary>
    /// The query that leaves the home screen's Sea Chart out. Building it costs a page about two seconds of work in
    /// software WebGL, so only the tests of the chart show it.
    /// </summary>
    protected const string NoChart = "chart=off";

    /// <summary>
    /// A page URL on the client under test, with the query that points it at the harness's game server and draws the
    /// 3D views lite (<see cref="LiteViews"/>), without the Sea Chart unless <paramref name="chart"/> is set. The client
    /// reads that query only when it starts, so a test that reloads after in-app navigation goes to a
    /// <see cref="ClientUrl"/> again.
    /// </summary>
    protected static string ClientUrl(string route = "/", string? query = null, bool chart = false)
    {
        string full = string.Join('&', new[] { LiteViews, chart ? null : NoChart, query, E2EStack.EndpointQuery }.Where(part => !string.IsNullOrEmpty(part)));
        return $"{ClientOrigin}{route}?{full}";
    }

    /// <summary>
    /// The state of the client on <paramref name="page"/>, read from the client itself rather than from the screen
    /// (<c>WebClient/Testing/TestStateHook.cs</c>). Null while the page has no running client, such as during a reload.
    /// Fails the test if the page does not answer within <see cref="PageReadLimit"/>.
    /// </summary>
    protected static async Task<TestState?> TestStateAsync(IPage page)
    {
        try
        {
            return (await ReadTestStateAsync(page, PageReadLimit)).State;
        }
        catch (TimeoutException e)
        {
            Assert.Fail($"The client's state could not be read: {e.Message}.");
            return null;
        }
    }

    /// <summary>
    /// How long a read of the page waits for an answer. Playwright puts no limit on an evaluation, and a page whose main
    /// thread never returns never answers. A responsive page answers in milliseconds.
    /// </summary>
    protected static readonly TimeSpan PageReadLimit = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Evaluates <paramref name="script"/> in <paramref name="page"/>, and throws a <see cref="TimeoutException"/> that
    /// says so if the page does not answer within <paramref name="limit"/>, or <see cref="PageReadLimit"/> if none is given.
    /// </summary>
    protected static async Task<T> ReadPageAsync<T>(IPage page, string script, TimeSpan? limit = null)
    {
        TimeSpan wait = limit ?? PageReadLimit;
        try
        {
#pragma warning disable RS0030 // The tests evaluate scripts through here, which bounds them.
            return await page.EvaluateAsync<T>(script).WaitAsync(wait);
#pragma warning restore RS0030
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"the page did not answer within {wait.TotalSeconds:F1} s, so its main thread is busy or the script never finished");
        }
    }

    /// <summary>
    /// Runs <paramref name="script"/> in <paramref name="page"/> for its effect, with the same limit as
    /// <see cref="ReadPageAsync"/>.
    /// </summary>
    protected static Task RunOnPageAsync(IPage page, string script, TimeSpan? limit = null)
        => ReadPageAsync<JsonElement?>(page, script, limit);

    /// <summary>
    /// Asks the page for its client's test state. An error comes back as the reason there is no state rather than being
    /// swallowed, so a test that times out waiting for a state says why it never got one.
    /// </summary>
    private const string ReadTestStateScript =
        """
        async () => {
            if (typeof DotNet === 'undefined')
                return { state: null, error: 'the page has no .NET runtime yet' };
            try {
                return { state: await DotNet.invokeMethodAsync('WebClient', 'GetTestState'), error: null };
            } catch (e) {
                return { state: null, error: String(e) };
            }
        }
        """;

    /// <summary>
    /// The state of the client on <paramref name="page"/>, or null and the reason there is none. Throws a
    /// <see cref="TimeoutException"/> if the page does not answer within <paramref name="limit"/>.
    /// </summary>
    private static async Task<(TestState? State, string? Reason)> ReadTestStateAsync(IPage page, TimeSpan limit)
    {
        JsonElement result;
        try
        {
            result = await ReadPageAsync<JsonElement>(page, ReadTestStateScript, limit);
        }
        catch (PlaywrightException e)
        {
            // The page navigated away while it was asked, which a reload does.
            return (null, e.Message);
        }

        string? error = result.GetProperty("error").GetString();
        if (error != null)
            return (null, error);

        string? json = result.GetProperty("state").GetString();
        if (json == null)
            return (null, "the client service has not been created yet");

        return (JsonSerializer.Deserialize(json, TestStateJson.Default.TestState), null);
    }

    /// <summary>
    /// Wait until the state of the client on <paramref name="page"/> satisfies <paramref name="condition"/>, and fail
    /// with the last state seen if it does not get there in time. Returns the state that satisfied it.
    /// </summary>
    protected static async Task<TestState> ExpectTestStateAsync(IPage page, Func<TestState, bool> condition, string what, int timeoutMs = 30000)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        while (true)
        {
            // A read may take the time left, and at least a second, so a page that does not answer ends the wait near
            // its deadline as a missing state.
            TimeSpan limit = TimeSpan.FromMilliseconds(Math.Clamp(timeoutMs - elapsed.ElapsedMilliseconds, 1000, PageReadLimit.TotalMilliseconds));
            TestState? state;
            string? reason;
            try
            {
                (state, reason) = await ReadTestStateAsync(page, limit);
            }
            catch (TimeoutException e)
            {
                (state, reason) = (null, e.Message);
            }
            if (state != null && condition(state))
                return state;
            if (elapsed.ElapsedMilliseconds >= timeoutMs)
                Assert.Fail($"The client did not get to {what} within {timeoutMs} ms. Its last state: {state?.ToString() ?? "none, " + reason}.");
            await Task.Delay(100);
        }
    }

    /// <summary>Wait until the client on <paramref name="page"/> has a started session.</summary>
    protected static Task<TestState> ExpectConnectedAsync(IPage page, int timeoutMs = 30000)
        => ExpectTestStateAsync(page, state => state.ConnectionStatus == "Connected", "a started session", timeoutMs);

    /// <summary>The client in offline mode. A test that opens it calls <see cref="ExpectNoGameServerConnections"/>.</summary>
    protected static string OfflineUrl => ClientUrl(query: "offline");

    /// <summary>
    /// Wait until the number <paramref name="counter"/> shows is at least <paramref name="atLeast"/>, and fail with
    /// the last value seen if it does not get there in time.
    /// </summary>
    protected static async Task ExpectCountToReachAsync(ILocator counter, int atLeast, int timeoutMs)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        string last = "";
        while (elapsed.ElapsedMilliseconds < timeoutMs)
        {
            last = (await counter.InnerTextAsync()).Trim();
            if (int.TryParse(last, out int value) && value >= atLeast)
                return;
            await Task.Delay(100);
        }

        Assert.Fail($"The count did not reach {atLeast} within {timeoutMs} ms; it last showed '{last}'.");
    }

    /// <summary>Fail the fixture before its first test if the client under test is not this build.</summary>
    [OneTimeSetUp]
    public static Task VerifyClientUnderTestIsThisBuild() => ClientUnderTest.VerifyIsThisBuildAsync(ClientOrigin);

    private readonly List<ClientHealth> _clients = new List<ClientHealth>();

    private int _gameServerConnections;

    [SetUp]
    public void WatchThePage() => Watch(Page);

    /// <summary>
    /// Fail the test if <c>Page</c> connects to the game server, for a test of offline mode. The URLs also carry the
    /// harness's game server ports, so a client that ignored <c>?offline</c> would connect to that server and pass
    /// every other check.
    /// </summary>
    protected void ExpectNoGameServerConnections()
    {
        Page.WebSocket += (_, webSocket) =>
        {
            if (new Uri(webSocket.Url).Port.ToString() == E2EStack.WebSocketPort)
                Interlocked.Increment(ref _gameServerConnections);
        };
    }

    /// <summary>
    /// Check <paramref name="page"/> after the test, as the fixture's own <c>Page</c> is checked. A test that opens
    /// another page passes it through here.
    /// </summary>
    protected IPage Watch(IPage page)
    {
        lock (_clients)
            _clients.Add(ClientHealth.Watch(page));
        return page;
    }

    /// <summary>
    /// Fail a passing test if Blazor's error bar showed on a page it opened, and print what the pages' clients logged
    /// when the test fails.
    /// </summary>
    [TearDown]
    public async Task CheckTheClients()
    {
        try
        {
            ClientHealth[] clients;
            lock (_clients)
                clients = _clients.ToArray();

            // A test whose assertions ran before the client threw would pass, and a later test would fail with an
            // unrelated timeout instead.
            // A page that does not answer has a client that froze, which the test may not have noticed either.
            bool errorBarShown = false, frozen = false;
            foreach (ClientHealth client in clients.Where(client => !client.ErrorBarExpected))
            {
                try
                {
                    errorBarShown |= await client.ErrorBarShownAsync().WaitAsync(PageReadLimit);
                }
                catch (TimeoutException)
                {
                    frozen = true;
                }
            }

            // What the clients logged often explains a failure of any kind.
            bool failed = TestContext.CurrentContext.Result.Outcome.Status == TestStatus.Failed;
            if (failed || errorBarShown || frozen)
                PrintClientOutput(clients);

            if (frozen && !failed)
            {
                Assert.Fail(
                    $"A page did not answer within {PageReadLimit.TotalSeconds:F0} s after the test: its client's main " +
                    "thread is busy. What it logged is in the [client] lines above.");
            }

            if (errorBarShown && !failed)
            {
                Assert.Fail(
                    "Blazor's error bar showed: the client threw during this test and stopped rendering. What it " +
                    "logged is in the [client] lines above.");
            }

            if (_gameServerConnections > 0 && !failed)
                Assert.Fail("The client connected to the game server in offline mode.");
        }
        finally
        {
            await CloseAfterTestAsync();
        }
    }

    /// <summary>
    /// Expect Blazor's error bar on <paramref name="page"/>, for a test of a client that is meant to stop, and leave
    /// that page out of the check after the test.
    /// </summary>
    protected async Task ExpectErrorBarAsync(IPage page)
    {
        await Expect(page.Locator("#blazor-error-ui")).ToBeVisibleAsync();
        lock (_clients)
        {
            foreach (ClientHealth client in _clients.Where(client => client.Page == page))
                client.ErrorBarExpected = true;
        }
    }

    /// <summary>
    /// Close what the test opened besides the fixture's own page, such as a browser of its own. A <c>[TearDown]</c> in
    /// the fixture would run before <see cref="CheckTheClients"/> and close the pages before they are checked.
    /// </summary>
    protected virtual Task CloseAfterTestAsync() => Task.CompletedTask;

    private static void PrintClientOutput(ClientHealth[] clients)
    {
        for (int ndx = 0; ndx < clients.Length; ndx++)
        {
            IReadOnlyList<string> entries = clients[ndx].Entries;
            if (entries.Count == 0)
                continue;

            TestContext.Out.WriteLine($"[client] page {ndx + 1} logged:");
            foreach (string entry in entries)
                TestContext.Out.WriteLine("[client]   " + entry);
        }
    }

    /// <summary>
    /// The window sizes the game supports, which <see cref="ExpectScreenFitsAsync"/> checks a screen at: the desktop and
    /// tablet windows of docs/design/ui-style-guide.md, and a phone held sideways.
    /// </summary>
    private static readonly (int Width, int Height)[] SupportedWindowSizes = [(1600, 900), (1440, 900), (1180, 820), (1024, 768), (844, 390)];

    /// <summary>
    /// Phones held sideways in a browser, whose toolbars leave a window smaller than any of
    /// <see cref="SupportedWindowSizes"/>: an iPhone 16 Pro in Safari with its tab bar, an iPhone SE in Safari, and an
    /// Android phone in Chrome. The page lays them out at the smallest supported size and the browser scales it to fit
    /// (index.html's viewport tag), which only a mobile browser context does. <see cref="ExpectScreenFitsPhoneAsync"/>
    /// checks a screen at these.
    /// </summary>
    private static readonly (int Width, int Height)[] PhoneBrowserWindowSizes = [(874, 292), (667, 258), (915, 340)];

    /// <summary>
    /// The script that lists what does not fit: <c>.mp-screen</c> or the page taller or wider than it shows, and each
    /// control marked with one of the test ids that is missing, or cut off by the window or by an element around it that
    /// clips its content. A screen clips its own content (overflow hidden or clip), so a control pushed out of view shows
    /// only in the second check.
    /// </summary>
    private static string ComputeOverflowsScript(string[] controls) =>
        $$"""
        () => {
            const found = [];
            const screen = document.querySelector('.mp-screen');
            const page = document.scrollingElement;
            // The page is measured against the window's exact size: a page scaled to fit a phone (index.html's
            // viewport tag) is a fraction of a pixel larger or smaller than the whole pixels its scroll size rounds to.
            const view = window.visualViewport ?? { width: page.clientWidth, height: page.clientHeight };
            const over = Math.max(
                screen.scrollHeight - screen.clientHeight, screen.scrollWidth - screen.clientWidth,
                Math.floor(page.scrollHeight - view.height), Math.floor(page.scrollWidth - view.width));
            if (over > 0) found.push(`the screen by ${over} px`);
            for (const id of {{System.Text.Json.JsonSerializer.Serialize(controls)}}) {
                const el = document.querySelector(`[data-testid="${id}"]`);
                if (!el) { found.push(`${id} missing`); continue; }
                const box = el.getBoundingClientRect();
                const clips = [{ left: 0, top: 0, right: innerWidth, bottom: innerHeight, name: 'the window' }];
                for (let up = el.parentElement; up; up = up.parentElement) {
                    const style = getComputedStyle(up);
                    if (style.overflowX !== 'visible' || style.overflowY !== 'visible') {
                        const r = up.getBoundingClientRect();
                        clips.push({ left: r.left, top: r.top, right: r.right, bottom: r.bottom, name: up.className || up.tagName });
                    }
                }
                const clip = clips.find(c => box.left < c.left - 1 || box.top < c.top - 1 || box.right > c.right + 1 || box.bottom > c.bottom + 1);
                if (clip) found.push(`${id} cut off by ${clip.name}`);
            }
            return found;
        }
        """;

    /// <summary>
    /// Checks that the screen <paramref name="page"/> shows fits each of <see cref="SupportedWindowSizes"/>, with each of
    /// <paramref name="controls"/> (test ids) in view, then gives the page its window size back. Call it from each
    /// screen's test once the screen is up.
    /// </summary>
    protected static Task ExpectScreenFitsAsync(IPage page, params string[] controls)
        => ExpectScreenFitsAtAsync(page, SupportedWindowSizes, controls);

    /// <summary>
    /// Checks that the screen <paramref name="page"/> shows fits each of <see cref="PhoneBrowserWindowSizes"/> as
    /// <see cref="ExpectScreenFitsAsync"/> does, and that the page is laid out there at no less than the smallest of
    /// <see cref="SupportedWindowSizes"/>, scaled to fit. The page must be in a mobile browser context
    /// (<c>IsMobile</c>), which reads the viewport tag.
    /// </summary>
    protected static async Task ExpectScreenFitsPhoneAsync(IPage page, params string[] controls)
    {
        int minWidth  = SupportedWindowSizes.Min(size => size.Width);
        int minHeight = SupportedWindowSizes.Min(size => size.Height);
        await ExpectScreenFitsAtAsync(page, PhoneBrowserWindowSizes, controls, async (width, height) =>
        {
            // The page asks for its size when the window changes, and the browser lays it out again at that size.
            try
            {
                await page.WaitForFunctionAsync($"() => innerWidth >= {minWidth} - 1 && innerHeight >= {minHeight} - 1", null,
                    new PageWaitForFunctionOptions { PollingInterval = 50, Timeout = 5000 });
                return null;
            }
            catch (TimeoutException)
            {
                int[] laidOut = await ReadPageAsync<int[]>(page, "() => [innerWidth, innerHeight]");
                return $"laid out at {laidOut[0]}x{laidOut[1]}, not scaled up to at least {minWidth}x{minHeight}";
            }
        });
    }

    private static async Task ExpectScreenFitsAtAsync(IPage page, (int Width, int Height)[] sizes, string[] controls,
        Func<int, int, Task<string?>>? settle = null)
    {
        PageViewportSizeResult? before = page.ViewportSize;
        string script = ComputeOverflowsScript(controls);
        List<string> overflows = [];
        foreach ((int width, int height) in sizes)
        {
            await page.SetViewportSizeAsync(width, height);
            if (settle != null && await settle(width, height) is string unsettled)
            {
                overflows.Add($"{width}x{height}: {unsettled}");
                continue;
            }
            foreach (string overflow in await ReadPageAsync<string[]>(page, script))
                overflows.Add($"{width}x{height}: {overflow}");
        }
        if (before != null)
            await page.SetViewportSizeAsync(before.Width, before.Height);

        Assert.That(overflows, Is.Empty, $"The screen does not fit the window: {string.Join("; ", overflows)}.");
    }

    /// <summary>Completes with the first console line containing <paramref name="text"/>.</summary>
    protected static Task<string> WaitForLog(IPage page, string text)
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
