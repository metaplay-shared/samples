using Microsoft.Playwright;
using NUnit.Framework.Interfaces;
using System.Diagnostics;
using System.Text.Json;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// The base class of every browser fixture that drives the web client.
/// It knows where the client is served, checks that the client answering there is the one built from this working tree, and
/// checks after each test that the client didn't stop with an error, and that its private copy of its belongings in custody didn't drift
/// from the world's.
/// <para>
/// Where the stack is depends on who started it.
/// By default, the client is on the port that a hand-started <c>dotnet run --project WebClient/WebClient.csproj</c> binds.
/// The E2E harness (<c>run_e2e.py</c>) gives its stack free ports instead, and names them in the environment
/// (<see cref="E2EStack"/>), so every page URL comes from <see cref="ClientUrl"/> rather than from a constant.
/// </para>
/// </summary>
public abstract class GamePageTest : PageTestBase
{
    /// <summary>
    /// The address where the web client is served, with no path and no query.
    /// This is the port that <c>WebClient/Properties/launchSettings.json</c> pins, unless the harness sets <c>E2E_CLIENT_URL</c>.
    /// </summary>
    protected static readonly string ClientOrigin = E2EStack.Setting("E2E_CLIENT_URL") ?? "http://localhost:5290";

    /// <summary>
    /// Returns a page URL on the client under test.
    /// It has the origin, the route, the test's own query, the client's short timings (<see cref="E2ETimings.Query"/>), and, when
    /// the harness put the game server somewhere other than the default ports, the parameters that tell the client where to connect.
    /// <para>
    /// The client reads those parameters at boot, so every URL that a test navigates to carries them.
    /// In-app navigation drops them, which does no harm, because it doesn't reboot the client.
    /// But a test that reloads after in-app navigation has to navigate to a <see cref="ClientUrl"/> again, rather than reload the
    /// address that the app left in the address bar.
    /// </para>
    /// </summary>
    protected static string ClientUrl(string route = "/", string? query = null)
    {
        string full = string.Join('&', new[] { query, E2ETimings.Query, E2EStack.EndpointQuery }.Where(part => !string.IsNullOrEmpty(part)));
        return $"{ClientOrigin}{route}?{full}";
    }

    /// <summary>
    /// Returns the state of the client on <paramref name="page"/>, read from the client itself rather than from the screen
    /// (<c>WebClient/Services/PageHooks.cs</c>), for the things a test checks that the player doesn't see.
    /// Returns null while the page has no running client, such as during a reload.
    /// </summary>
    internal static async Task<TestState?> TestStateAsync(IPage page) => (await ReadTestStateAsync(page)).State;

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
                return { state: await DotNet.invokeMethodAsync('WebClient', 'TryGetTestState'), error: null };
            } catch (e) {
                return { state: null, error: String(e) };
            }
        }
        """;

    /// <summary>The state of the client on <paramref name="page"/>, or null and the reason there is none.</summary>
    private static async Task<(TestState? State, string? Reason)> ReadTestStateAsync(IPage page)
    {
        JsonElement result;
        try
        {
            result = await page.EvaluateAsync<JsonElement>(ReadTestStateScript);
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
    internal static async Task<TestState> ExpectTestStateAsync(IPage page, Func<TestState, bool> condition, string what, int timeoutMs = 30000)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        while (true)
        {
            (TestState? state, string? reason) = await ReadTestStateAsync(page);
            if (state != null && condition(state))
                return state;
            if (elapsed.ElapsedMilliseconds >= timeoutMs)
                Assert.Fail($"The client did not get to {what} within {timeoutMs} ms. Its last state: {state?.ToString() ?? "none, " + reason}.");
            await Task.Delay(100);
        }
    }

    /// <summary>
    /// Poll <paramref name="condition"/> until it holds, such as a count read from the admin API, and fail the test, saying what it
    /// waited for (<paramref name="what"/>), if it doesn't within <paramref name="timeoutMs"/>.
    /// </summary>
    internal static async Task WaitUntilAsync(Func<Task<bool>> condition, string what, float timeoutMs = GamePlayer.ServerTimeoutMs)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"Waited {timeoutMs} ms for {what}");
            await Task.Delay(200);
        }
    }

    /// <summary>Wait until the client on <paramref name="page"/> has a started session.</summary>
    internal static Task<TestState> ExpectConnectedAsync(IPage page, int timeoutMs = 30000)
        => ExpectTestStateAsync(page, state => state.ConnectionStatus == "Connected", "a started session", timeoutMs);

    /// <summary>
    /// The URL of the client in offline mode (<c>?offline</c>), which runs with no game server.
    /// A test that opens it calls <see cref="ExpectNoGameServerConnections"/>.
    /// </summary>
    protected static readonly string OfflineUrl = ClientUrl(query: "offline");

    /// <summary>
    /// Fails the fixture before its first test if the client under test isn't this build, rather than letting every assertion in
    /// it report the feature as broken.
    /// </summary>
    [OneTimeSetUp]
    public static Task VerifyClientUnderTestIsThisBuild() => ClientUnderTest.VerifyIsThisBuildAsync(ClientOrigin);

    private readonly List<ClientHealth> _clients = new List<ClientHealth>();

    private int _gameServerConnections;

    // What watched clients logged each time the debug check found their private copy of their belongings in custody differing from the
    // world's.
    private readonly List<string> _custodyDrifts = new List<string>();

    [SetUp]
    public void WatchThePage() => Watch(Page);

    /// <summary>
    /// For a test of offline mode: fails the test if <paramref name="page"/>, or the fixture's own <c>Page</c>, connects to the game
    /// server.
    /// The URLs also carry the harness's game server ports, so a client that ignored <c>?offline</c> would connect to that server and
    /// pass every other check.
    /// </summary>
    protected void ExpectNoGameServerConnections(IPage? page = null)
    {
        (page ?? Page).WebSocket += (_, webSocket) =>
        {
            if (new Uri(webSocket.Url).Port.ToString() == E2EStack.WebSocketPort)
                Interlocked.Increment(ref _gameServerConnections);
        };
    }

    /// <summary>
    /// Checks <paramref name="page"/> after the test, as the fixture's own <c>Page</c> is checked.
    /// A test that opens another page of the client passes it through here.
    /// </summary>
    protected IPage Watch(IPage page)
    {
        lock (_clients)
            _clients.Add(ClientHealth.Watch(page));

        // The client counts its drifts in its test state too, but a reload starts that count again, so the console lines are
        // collected instead.
        page.Console += (_, message) =>
        {
            if (message.Text.Contains(TestState.CustodyDriftLog, StringComparison.Ordinal))
            {
                lock (_custodyDrifts)
                    _custodyDrifts.Add(message.Text);
            }
        };
        return page;
    }

    /// <summary>
    /// Fail a passing test if Blazor's error bar showed on a page it opened, or if a client's private copy of its belongings in custody
    /// drifted from the world's, and print what the pages' clients logged when the test fails.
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
            bool errorBarShown = false;
            foreach (ClientHealth client in clients.Where(client => !client.ErrorBarExpected))
                errorBarShown |= await client.ErrorBarShownAsync();

            // A drift that the debug check of belongings in custody finds is a bug. It ends the client's session, but a test whose own
            // assertions ran before that would still pass.
            string[] drifts;
            lock (_custodyDrifts)
                drifts = _custodyDrifts.ToArray();

            // What the clients logged often explains a failure of any kind.
            bool failed = TestContext.CurrentContext.Result.Outcome.Status == TestStatus.Failed;
            if (failed || errorBarShown || drifts.Length > 0)
                PrintClientOutput(clients);

            if (errorBarShown && !failed)
            {
                Assert.Fail(
                    "Blazor's error bar showed: the client threw during this test and stopped rendering. What it " +
                    "logged is in the [client] lines above.");
            }

            if (drifts.Length > 0 && !failed)
            {
                Assert.Fail(
                    "The debug check found a client's private copy of its belongings in custody differing from the world's: something " +
                    "changed one copy and not the other (WorldClient.OnCustodyDrift). Each line names the player. " +
                    "The client logged:" + Environment.NewLine + string.Join(Environment.NewLine, drifts));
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
    /// Closes what the test opened besides the fixture's own page, such as a browser context of its own.
    /// This can't be done in a <c>[TearDown]</c> of the fixture, because that would run before <see cref="CheckTheClients"/> and
    /// close the pages before they are checked.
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
}
