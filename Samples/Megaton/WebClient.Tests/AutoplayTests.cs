using Game.ClientTesting;
using WebClient.Tests.Autoplay;

namespace WebClient.Tests;

/// <summary>
/// E2E tests that play the autoplay scenarios of <c>ClientTesting/</c> on each of Megaton's clients, against the
/// game server: one test case for each scenario and client (<see cref="ClientLauncher"/>), and one match with every
/// client in it. A client that cannot run on this machine is skipped, unless <c>E2E_REQUIRE_CLIENTS</c> lists it.
/// The scenario that stops the game server is in <see cref="AutoplayReconnectTests"/>.
/// </summary>
[TestFixture]
public class AutoplayTests : AutoplayTestBase
{
    /// <summary>A round lasts five minutes, and a client needs up to a minute to start.</summary>
    const double MatchTimeoutSeconds = 8 * 60;

    /// <summary>One player plays a round against CPU nations, from the menu and back to it.</summary>
    [TestCaseSource(typeof(ClientLauncher), nameof(ClientLauncher.AllNames))]
    public async Task Match(string client)
    {
        ClientLauncher launcher = ClientLauncher.GetOrSkipTest(client);

        AutoplayReport report = (await PlayQueueingAsync("match", new[] { launcher }, releaseQueueAtSeat: true,
            new AutoplayOptions { Scenario = "match", TimeoutSeconds = MatchTimeoutSeconds })).Single();

        Assert.That(report.Passed, Is.True, report.Describe());
    }

    /// <summary>One player queues and leaves the queue.</summary>
    [TestCaseSource(typeof(ClientLauncher), nameof(ClientLauncher.AllNames))]
    public async Task Queue(string client)
    {
        ClientLauncher launcher = ClientLauncher.GetOrSkipTest(client);

        AutoplayReport report = (await PlayQueueingAsync("queue", new[] { launcher }, releaseQueueAtSeat: false,
            new AutoplayOptions { Scenario = "queue", TimeoutSeconds = 5 * 60 })).Single();

        Assert.That(report.Passed, Is.True, report.Describe());
    }

    /// <summary>
    /// Every client that can run here plays the same match: they all press Play once every one of them is on the
    /// menu, one presses Start now once they are all queued, and each plays the round against the others to its end.
    /// </summary>
    [Test]
    public async Task MixedMatch()
    {
        List<ClientLauncher> launchers = ClientLauncher.All.Where(launcher => launcher.CheckAvailable(out _)).ToList();
        if (launchers.Count < 2)
            Assert.Ignore($"A mixed match needs two clients that can run here, and only {string.Join(", ", launchers)} can.");

        IReadOnlyList<AutoplayReport> reports = await PlayQueueingAsync("mixed-match", launchers, releaseQueueAtSeat: true,
            new AutoplayOptions { Scenario = "match", TimeoutSeconds = MatchTimeoutSeconds });

        Assert.Multiple(() =>
        {
            foreach (AutoplayReport report in reports)
                Assert.That(report.Passed, Is.True, report.Describe());
            Assert.That(reports.Select(report => report.FindFact(AutoplayLog.MatchFact)).Distinct().Count(), Is.EqualTo(1),
                "every client played the same match: " + string.Join(", ", reports.Select(report => $"{report.ClientName} in {report.FindFact(AutoplayLog.MatchFact) ?? "none"}")));
        });
    }
}
