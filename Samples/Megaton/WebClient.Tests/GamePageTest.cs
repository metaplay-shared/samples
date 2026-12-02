using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using NUnit.Framework.Interfaces;
using Game.ClientTesting;
using System.Diagnostics;
using WebClient.Tests.Autoplay;

namespace WebClient.Tests;

/// <summary>
/// The base of the browser fixtures: where the client under test is, a check that it is this build, and a check after
/// each test that it did not stop with an error.
/// </summary>
public abstract class GamePageTest : PageTest
{
    /// <summary>The web client under test's origin (<see cref="MegatonStack.ClientOrigin"/>).</summary>
    protected static readonly string ClientOrigin = MegatonStack.ClientOrigin;

    /// <summary>A page URL on the client under test (<see cref="MegatonStack.ClientUrl"/>).</summary>
    protected static string ClientUrl(string route = "/", string? query = null) => MegatonStack.ClientUrl(route, query);

    /// <summary>
    /// The state of the client on <paramref name="page"/>, read from the client itself rather than from the screen
    /// (<c>WebClient/Testing/TestStateHook.cs</c>). It is the state the autoplay scenarios read
    /// (<c>ClientTesting/Autoplay/AutoplayState.cs</c>).
    /// </summary>
    protected static Task<AutoplayState> ReadStateAsync(IPage page) => PlaywrightAutoplayClient.ReadStateAsync(page);

    /// <summary>
    /// Wait until the state of the client on <paramref name="page"/> satisfies <paramref name="condition"/>, and fail
    /// with the last state seen if it does not get there in time. Returns the state that satisfied it.
    /// </summary>
    protected static async Task<AutoplayState> ExpectStateAsync(IPage page, Func<AutoplayState, bool> condition, string what, int timeoutMs = 30000)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        while (true)
        {
            (AutoplayState state, string? unreadReason) = await PlaywrightAutoplayClient.ReadStateOrReasonAsync(page);
            if (condition(state))
                return state;
            if (elapsed.ElapsedMilliseconds >= timeoutMs)
                Assert.Fail($"The client did not get to {what} within {timeoutMs} ms. Its last state: {(unreadReason == null ? state.Describe() : "none, " + unreadReason)}.");
            await Task.Delay(100);
        }
    }

    /// <summary>The client in offline mode. A test that opens it calls <see cref="ExpectNoGameServerConnections"/>.</summary>
    protected static readonly string OfflineUrl = ClientUrl(query: "offline");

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
            bool errorBarShown = false;
            foreach (ClientHealth client in clients.Where(client => !client.ErrorBarExpected))
                errorBarShown |= await client.ErrorBarShownAsync();

            // What the clients logged often explains a failure of any kind.
            bool failed = TestContext.CurrentContext.Result.Outcome.Status == TestStatus.Failed;
            if (failed || errorBarShown)
                PrintClientOutput(clients);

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
}
