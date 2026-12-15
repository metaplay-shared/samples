using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// Tests what happens when the player hides the game's tab.
/// A hidden tab is the game pausing, like a mobile game going to the background.
/// The SDK's frame loop (<c>BrowserFrameLoop</c>) runs no frames while the page is hidden, and tells the server.
/// The server's session then waits for the client, and meanwhile the world shows the player as away.
/// <list type="bullet">
/// <item>If the tab is shown again within the server's session "linger" (how long the server keeps a session whose connection is
/// lost), the session goes on.</item>
/// <item>If the tab is shown again after the linger, the client ends the session and reconnects on its own.
/// The new session starts outside any world, so the client shows the rejoin state, and takes the player back into the world once
/// the world has given the player's belongings back.</item>
/// </list>
/// The test covers the second case: it keeps the tab hidden for longer than the linger, which is a second on the harness's stack.
/// The tab is hidden by emulation (<see cref="HiddenTab"/>), because a headless browser never hides one.
/// Requires a running game server and web client.
/// </summary>
[TestFixture]
public class HiddenTabTests : MultiplayerPageTest
{
    private static readonly string BaseUrl = ClientUrl();

    [Test]
    public async Task HidingTheTab_ShowsThePlayerAway_AndShowingItReconnectsThem_BackIntoTheWorld()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        await HiddenTab.InstallAsync(bob.Page);
        // Both clients boot at the same time.
        Task<string> aliceOpening = alice.OpenAsync(BaseUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        string aliceName = await aliceOpening;
        string bobName   = await bobOpening;
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        Assert.That((await alice.OnMapAsync(bobName)).Away, Is.False);
        int entries = await bob.WorldEntriesAsync();
        await bob.RecordScreensAsync();

        // While Bob's tab is hidden, his game pauses, and the world shows him as away. Alice isn't away.
        await HiddenTab.SetHiddenAsync(bob.Page, true);
        DateTime hiddenAt = DateTime.UtcNow;
        IReadOnlyList<GamePlayer.SeenCharacter> seen = await alice.WaitForCharactersAsync(
            characters => characters.Any(c => c.Name == bobName && c.Away), $"{bobName} away");
        Assert.That(seen.Single(c => c.Name == aliceName).Away, Is.False);

        // Bob's tab is shown again after the linger has passed.
        // His client starts a new session by itself, with nothing for him to press, and the session takes him back into the world.
        // On the way, he sees the rejoin state, never the home view.
        // Then he is on Alice's map exactly once, and no longer away.
        TimeSpan pastTheLinger = hiddenAt + ServerUnderTest.SessionLinger + TimeSpan.FromSeconds(1) - DateTime.UtcNow;
        if (pastTheLinger > TimeSpan.Zero)
            await Task.Delay(pastTheLinger);
        await HiddenTab.SetHiddenAsync(bob.Page, false);
        await bob.WaitForRejoinAsync(worldId, entries);
        await ExpectConnectedAsync(bob.Page, (int)GamePlayer.ServerTimeoutMs);
        await Expect(bob.Page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0);
        string[] screens = await bob.ScreensSeenAsync();
        Assert.That(screens.Select(entry => entry.Split('|')[0]).Distinct(), Is.EqualTo(new[] { "World", "Rejoining" }), string.Join(", ", screens));
        await alice.WaitForCharactersAsync(characters => characters.Count(c => c.Name == bobName) == 1 && !characters.Single(c => c.Name == bobName).Away,
            $"{bobName} back, once, and not away");
    }
}
