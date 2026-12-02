using Game.ClientTesting;
using Microsoft.Playwright;
using WebClient.Tests.Autoplay;

namespace WebClient.Tests;

/// <summary>
/// E2E test that plays a match against the game server: the matchmaker singleton, the match entity, each player's
/// association with the match, and a launch through a tap on the globe. It holds <see cref="QueueLock"/> from the
/// first Play until its players are in a match.
/// </summary>
[TestFixture]
public class MatchTests : MegatonPageTest
{
    private IBrowserContext? _otherBrowser;

    protected override async Task CloseAfterTestAsync()
    {
        if (_otherBrowser != null)
            await _otherBrowser.CloseAsync();
    }

    /// <summary>
    /// Two players in separate browsers queue, one forces the start, and both land in the same match with CPU nations in
    /// the other seats. One launches by tapping a city on the globe, the other sees the missile in flight, and the
    /// first leaves the match back to the menu.
    /// </summary>
    [Test]
    public async Task TwoPlayers_AreMatchedTogether_AndSeeEachOthersMissile()
    {
        _otherBrowser = await Browser.NewContextAsync();
        IPage other = Watch(await _otherBrowser.NewPageAsync());
        await Task.WhenAll(OpenMenuAsync(Page), OpenMenuAsync(other));

        AutoplayState self;
        AutoplayState rival;
        await using (await HoldQueueAsync(Page, other))
        {
            await QueueAsync(Page);
            await PlayButton(other).ClickAsync();
            await ExpectStateAsync(other, state => state.IsInQueue || state.MatchId != null, "the second player in the queue");

            // Start now seats the presser and every other queued player, and fills the rest with CPU nations. The
            // matchmaker's fill wait forms the same match by itself if it runs out before the press on a slow host,
            // so a press that comes too late is not a failure.
            try
            {
                await PlaywrightAutoplayClient.FindButton(Page, AutoplayButton.StartNow).ClickAsync(new() { Timeout = 5000 });
            }
            catch (TimeoutException)
            {
            }
            self  = await ExpectStateAsync(Page, state => state.MatchId != null && state.Nations.Count == 4, "the first player in a full match", timeoutMs: 5000);
            rival = await ExpectStateAsync(other, state => state.MatchId != null, "the second player in a match", timeoutMs: 5000);
        }

        Assert.That(rival.MatchId, Is.EqualTo(self.MatchId), "both players are in the same match");
        Assert.That(self.Nations.Count(name => name.StartsWith("CPU ")), Is.EqualTo(2));

        // A tap on a target city launches the armed warhead, and the 10 MT warhead charges again.
        string selfName = self.Nations.Single(name => name.EndsWith(" (you)"))[..^" (you)".Length];
        IReadOnlyList<int> targets = await ArmTheSmallestWarheadAsync(Page);
        await TapCityAsync(Page, targets[0]);
        await ExpectStateAsync(Page, state => state.MissilesInFlight.Any(missile => missile.EndsWith($" from {selfName}")) && !state.ReadyWarheads.Contains(10),
            "the first player's missile in flight and the 10 MT charging");
        await Expect(Page.GetByText("SELECT TARGET CITY")).ToBeHiddenAsync();
        await ExpectStateAsync(other, state => state.MissilesInFlight.Any(missile => missile.EndsWith($" from {selfName}")), "the first player's missile on the second player's globe");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Leave match" }).ClickAsync();
        await Expect(PlayButton(Page)).ToBeVisibleAsync(new() { Timeout = 15000 });
        await ExpectStateAsync(Page, state => state.MatchId == null && !state.IsInQueue && state.UnansweredRequests == 0,
            "the player out of the match and out of the queue");
    }
}
