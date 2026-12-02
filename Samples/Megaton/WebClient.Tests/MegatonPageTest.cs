using Game.ClientTesting;
using Microsoft.Playwright;
using WebClient.Tests.Autoplay;

namespace WebClient.Tests;

/// <summary>What Megaton's browser tests share: the menu's controls, and arming and launching a warhead in a match.</summary>
public abstract class MegatonPageTest : GamePageTest
{
    protected static readonly string BaseUrl = ClientUrl();

    protected static ILocator PlayButton(IPage page) => PlaywrightAutoplayClient.FindButton(page, AutoplayButton.Play);

    /// <summary>Open the main menu on <paramref name="page"/> and wait for Play.</summary>
    protected async Task OpenMenuAsync(IPage page)
    {
        await page.GotoAsync(BaseUrl);
        await Expect(PlayButton(page)).ToBeEnabledAsync(new() { Timeout = 30000 });
    }

    /// <summary>
    /// The matchmaker's fill wait on the server under test, in milliseconds. The harness passes the server's arguments
    /// in <c>E2E_SERVER_ARGS</c> (<c>testArgs</c> in <c>e2e.toml</c>). When they set no fill wait, the server runs the
    /// shipped default, which <c>Backend/Server.Tests</c> asserts.
    /// </summary>
    protected static readonly int FillWaitMs =
        MegatonStack.FindServerArgument("E2E_SERVER_ARGS", "Matchmaking:FillWait") is string fillWait
            ? (int)Math.Round(TimeSpan.Parse(fillWait, System.Globalization.CultureInfo.InvariantCulture).TotalMilliseconds)
            : 10000;

    /// <summary>
    /// Take <see cref="QueueLock"/> for a test that queues the players on <paramref name="pages"/>. Releasing it first
    /// takes any of them that is still queued, as after a failed step, out of the queue.
    /// </summary>
    protected static Task<IAsyncDisposable> HoldQueueAsync(params IPage[] pages) =>
        QueueLock.AcquireAsync(() => LeaveQueueIfQueuedAsync(pages));

    private static async Task LeaveQueueIfQueuedAsync(IPage[] pages)
    {
        foreach (IPage page in pages)
        {
            try
            {
                if (!(await ReadStateAsync(page)).IsInQueue)
                    continue;

                await PlaywrightAutoplayClient.FindButton(page, AutoplayButton.LeaveQueue).ClickAsync(new() { Timeout = 5000 });
                for (int attempt = 0; attempt < 100 && (await ReadStateAsync(page)).IsInQueue; attempt++)
                    await Task.Delay(100);
            }
            catch (Exception e) when (e is PlaywrightException or TimeoutException)
            {
                // The page is gone, or the matchmaker has already picked the player for a match. The test has failed
                // already, and its own failure is the one to report.
            }
        }
    }

    /// <summary>Press Play on <paramref name="page"/> and wait until the server has queued the player.</summary>
    protected async Task QueueAsync(IPage page)
    {
        await PlayButton(page).ClickAsync();
        await Expect(page.GetByText("FINDING A MATCH")).ToBeVisibleAsync(new() { Timeout = 10000 });
        await ExpectStateAsync(page, state => state.IsInQueue && state.CanActInQueue, "the player in the queue");
    }

    /// <summary>
    /// Wait for the round and a charged 10 MT warhead on <paramref name="page"/>, and arm it. Returns the ids of the
    /// cities the globe then offers as targets.
    /// </summary>
    protected async Task<IReadOnlyList<int>> ArmTheSmallestWarheadAsync(IPage page)
    {
        await Expect(page.GetByTestId("round-timer")).ToBeVisibleAsync(new() { Timeout = 30000 });
        await ExpectStateAsync(page, state => state.ReadyWarheads.Contains(10), "a charged 10 MT warhead", timeoutMs: 30000);

        await page.GetByRole(AriaRole.Button, new() { Name = "10 MT warhead, LAUNCH" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "10 MT warhead, ARMED" })).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(page.GetByText("SELECT TARGET CITY")).ToBeVisibleAsync();

        AutoplayState armed = await ExpectStateAsync(page, state => state.TargetableCities.Count > 0, "target cities on the globe");
        return armed.TargetableCities;
    }

    /// <summary>
    /// Turn the globe on <paramref name="page"/> to face the city and click it where the page draws it, so the launch
    /// goes through the same hit test as a player's tap.
    /// </summary>
    protected static Task TapCityAsync(IPage page, int cityId) => PlaywrightAutoplayClient.TapCityAsync(page, cityId);
}
