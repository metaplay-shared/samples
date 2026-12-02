using Game.ClientTesting;
using Microsoft.Playwright;
using WebClient.Tests.Autoplay;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the main menu and the matchmaking queue: Play in offline mode, two Play requests in a row, Leave
/// queue, and the match a lone player gets when the fill wait runs out. A test that queues its player holds
/// <see cref="QueueLock"/> meanwhile.
/// </summary>
[TestFixture]
public class MatchmakingTests : MegatonPageTest
{
    [Test]
    public async Task DoublePlay_KeepsThePlayerQueued_UntilLeaveQueue()
    {
        await OpenMenuAsync(Page);

        await using (await HoldQueueAsync(Page))
        {
            // A second Play request from a queued player must leave them queued. The first press disables the
            // button, so the second request goes through the test hook. The player must still be queued once the
            // server has answered both requests.
            await PlayButton(Page).ClickAsync();
            await Page.EvaluateAsync("() => DotNet.invokeMethodAsync('WebClient', 'SendPlayRequest')");
            await Expect(Page.GetByText("FINDING A MATCH")).ToBeVisibleAsync(new() { Timeout = 10000 });
            await ExpectStateAsync(Page, state => state.UnansweredRequests == 0 && state.IsInQueue, "the player in the queue after the server's answers to both presses");

            await PlaywrightAutoplayClient.FindButton(Page, AutoplayButton.LeaveQueue).ClickAsync();
            await Expect(PlayButton(Page)).ToBeEnabledAsync(new() { Timeout = 10000 });
            await ExpectStateAsync(Page, state => !state.IsInQueue && state.UnansweredRequests == 0, "the player out of the queue");
        }
    }

    /// <summary>
    /// A lone player who presses Play and nothing else gets a match when the matchmaker's fill wait runs out, with CPU
    /// nations in the other three seats. The dialog counts the wait down meanwhile.
    /// </summary>
    [Test]
    public async Task LonePlayer_GetsAMatchOfCpuNations_WhenTheFillWaitRunsOut()
    {
        await OpenMenuAsync(Page);

        await using (await HoldQueueAsync(Page))
        {
            await QueueAsync(Page);
            await Expect(Page.GetByText(new System.Text.RegularExpressions.Regex(@"Starting in \d+…"))).ToBeVisibleAsync();

            AutoplayState state = await ExpectStateAsync(Page, s => s.MatchId != null && s.Nations.Count == 4,
                "a match after the fill wait", timeoutMs: FillWaitMs + 15000);

            Assert.That(state.Nations.Count(name => name.StartsWith("CPU ")), Is.EqualTo(3));
            Assert.That(state.IsInQueue, Is.False);
        }
    }

    [Test]
    public async Task OfflineMode_DisablesPlay()
    {
        // The matchmaker and the match are server entities that offline mode does not host, so Play is disabled and
        // says why. Reaching the menu also shows that the built-in config archive loaded: the offline server has
        // nothing else to load the config from.
        ExpectNoGameServerConnections();
        await Page.GotoAsync(OfflineUrl);

        await Expect(PlayButton(Page)).ToBeDisabledAsync(new() { Timeout = 30000 });
        await Expect(Page.GetByText("Matches need the game server")).ToBeVisibleAsync();
    }
}
