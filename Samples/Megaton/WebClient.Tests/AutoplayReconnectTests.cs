using Game.ClientTesting;
using WebClient.Tests.Autoplay;

namespace WebClient.Tests;

/// <summary>
/// E2E tests that play the reconnect scenario of <c>ClientTesting/</c> on each of Megaton's clients: the client
/// loses the game server on the menu, and gets back to the menu once the server is up again.
/// <para>
/// The fixture owns its game server (<see cref="GameServerProcess"/>), which it stops and starts when the scenario
/// says so, so the harness runs it in a phase of its own after stopping the shared server (<c>e2e.toml</c>, the
/// <c>OwnServer</c> category). Its tests run one at a time.
/// </para>
/// </summary>
[TestFixture]
[Category("OwnServer")]
[NonParallelizable]
public class AutoplayReconnectTests : AutoplayTestBase
{
    static GameServerProcess? _server;

    [OneTimeSetUp]
    public static async Task StartServer() => _server = await GameServerProcess.StartAsync();

    [OneTimeTearDown]
    public static async Task StopServer()
    {
        if (_server != null)
            await _server.DisposeAsync();
    }

    [TestCaseSource(typeof(ClientLauncher), nameof(ClientLauncher.AllNames))]
    public async Task Reconnect(string client)
    {
        ClientLauncher launcher = ClientLauncher.GetOrSkipTest(client);
        GameServerProcess server = _server!;

        AutoplayReport report = new AutoplayReport(launcher.Name);
        try
        {
            Task run = StartAsync("reconnect", launcher, new AutoplayOptions { Scenario = "reconnect", TimeoutSeconds = 6 * 60 }, report);
            if (await report.WaitForMilestoneAsync(AutoplayLog.ServerMayStopMilestone))
            {
                await server.StopAsync();
                if (await report.WaitForMilestoneAsync(AutoplayLog.ServerMayStartMilestone))
                    await server.StartAgainAsync();
            }
            await run;
        }
        finally
        {
            // The next test's client needs a server, whatever happened to this one's.
            await server.StartAgainAsync();
        }

        Assert.That(report.Passed, Is.True, report.Describe());
    }
}
