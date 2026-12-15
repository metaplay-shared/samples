using Microsoft.Playwright;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of the "rejoin": a session that starts after the last session ended in a world takes the player back into that world.
/// Here the last session ends with a reload or a closed page; <see cref="ConnectionOverlayTests"/>, <see cref="HiddenTabTests"/> and
/// <see cref="WorldCrashTests"/> cover a reconnect, a hidden tab and a crashed world.
/// <list type="bullet">
/// <item>The client shows the rejoin state, which names the world, through the wait for the belongings that the world had in custody and
/// through the join, which is an ordinary one.
/// It never shows the home view meanwhile.</item>
/// <item>A player who left the world themselves starts the next session at home.</item>
/// <item>If the world refuses the rejoin, the home view says why, and the rejoin isn't tried again, in that session or the next,
/// because the join forgot the world as it ran.</item>
/// </list>
/// <para>
/// The belongings normally come home within a moment, which is too soon to look at.
/// So the test that looks at the rejoin state during that wait holds the world's check-outs back through the admin API's development
/// hook (<see cref="AdminApi.HoldCheckOutsAsync"/>).
/// </para>
/// <para>
/// The world refuses a rejoin either because it is full, with the development create's player limit from the page's
/// <c>devPlayerLimit</c> parameter, or because it is gone, with its row removed through another hook
/// (<see cref="AdminApi.RemoveWorldRowAsync"/>).
/// </para>
/// </summary>
[TestFixture]
public class RejoinTests : MultiplayerPageTest
{
    private static readonly string BaseUrl       = ClientUrl();
    private static readonly string SmallLimitUrl = ClientUrl(query: "devPlayerLimit=2");

    /// <summary>
    /// A seed type that a new player holds at least two of, so that dropping one leaves some in the inventory, and how many they hold.
    /// Also the coins that a new player starts with (see <see cref="E2EConfig"/>).
    /// </summary>
    static readonly string Seed         = E2EConfig.RequireStarterHeld(E2EConfig.StarterSeeds[0], 2);
    static readonly int    StarterSeeds = E2EConfig.StarterHeld(Seed);
    static readonly string SeedName     = E2EConfig.DisplayName(Seed);
    static readonly int    StarterCoins = E2EConfig.StarterCoins;

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    /// <summary>
    /// After a reload in a world, the new session shows the rejoin state, naming the world, for as long as the world keeps the
    /// belongings (here, because its check-outs are held back), and never the home view.
    /// Once the belongings are home, the client joins, and the player is back in the world with their belongings as they were: one
    /// seed fewer, because one was dropped before the reload.
    /// The world has them in custody under a new custody token, and is named again as the world for the next session to rejoin.
    /// </summary>
    [Test]
    public async Task Reloading_ShowsTheRejoinState_WhileTheBelongingsComeHome_AndTakesThePlayerBackIn_WithThem()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        string worldId = await alice.CreateWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        string worldName = (await alice.WorldName.TextContentAsync())!.Trim();
        string aliceId   = await alice.OwnIdAsync();
        await alice.DropAsync(Seed, 1);
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 1, "Alice's drop on the ground");
        AdminApi.CustodyMirror mirror = await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId, "the mirror to name the world");
        await ExpectTestStateAsync(alice.Page, state => state.WorldToRejoin == worldId, "the world named for the next session");

        await AdminApi.HoldCheckOutsAsync(worldId, hold: true);
        try
        {
            await alice.RecordScreensFromLoadAsync();
            await alice.OpenAsync(BaseUrl);

            await Expect(alice.LeavingView).ToHaveAttributeAsync("data-state", "rejoining", new() { Timeout = GamePlayer.ServerTimeoutMs });
            await Expect(alice.LeavingText).ToHaveTextAsync($"Rejoining {worldName}…");
            await Expect(alice.WorldListView).ToHaveCountAsync(0);
            TestState waiting = (await TestStateAsync(alice.Page))!;
            Assert.That((waiting.Rejoining, waiting.WorldActivations), Is.EqualTo((worldId, 0)), "rejoining, and not in the world yet");
        }
        finally
        {
            await AdminApi.HoldCheckOutsAsync(worldId, hold: false);
        }

        await alice.WaitForRejoinAsync(worldId);
        string[] seen = await alice.ScreensSeenAsync();
        Assert.That(GamePlayer.ScreensOnlyWithoutNone(seen), Is.EqualTo(new[] { "Rejoining", "World" }), string.Join(", ", seen));

        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds - 1}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        // The mirror of the new check-in shows what went into the world.
        // The mirror of the first check-in was as of that check-in or of the world's last save, which may have come before the drop.
        AdminApi.CustodyMirror again = await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId && m.Token != mirror.Token,
            "the mirror to name the world again, in a new custody");
        Dictionary<string, int> expected = new Dictionary<string, int>(mirror.Items) { [Seed] = StarterSeeds - 1 };
        Assert.That(again.Items, Is.EqualTo(expected));
        TestState after = await ExpectTestStateAsync(alice.Page, state => state.Rejoining == null, "the rejoin over");
        Assert.That(after.WorldToRejoin, Is.EqualTo(worldId), "named again by the check-in");
    }

    /// <summary>Leaving a world forgets it, so a reload after leaving starts at home, with no rejoin.</summary>
    [Test]
    public async Task Leaving_ThenReloading_StartsAtHome_WithNoRejoin()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        await alice.LeaveWorldAsync();
        await ExpectTestStateAsync(alice.Page, state => state.WorldToRejoin == null, "the world forgotten");

        await alice.RecordScreensFromLoadAsync();
        await alice.OpenAsync(BaseUrl);

        await Expect(alice.WorldListView).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        // Long enough for a rejoin's join to have been answered, had there been one.
        await Task.Delay(1000);
        TestState state = (await TestStateAsync(alice.Page))!;
        Assert.That((state.Rejoining, state.WorldToRejoin, state.WorldActivations), Is.EqualTo(((string?)null, (string?)null, 0)));
        string[] seen = await alice.ScreensSeenAsync();
        Assert.That(GamePlayer.ScreensOnlyWithoutNone(seen), Is.EqualTo(new[] { "Home" }), string.Join(", ", seen));
        await Expect(alice.Note).ToHaveCountAsync(0);
    }

    /// <summary>
    /// A rejoin that the world refuses because it filled up while the player was away.
    /// The world has a limit of two players, and the player is a visitor there.
    /// The client shows the rejoin state, and then the home view, which says why, with the world forgotten.
    /// The next session starts at home, and tries nothing.
    /// </summary>
    [Test]
    public async Task ARejoinOfAWorldThatFilledUp_SaysSoAtHome_AndTheNextSessionDoesntTryAgain()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        GamePlayer carol = await NewPlayerAsync();
        // The clients boot at the same time.
        Task<string> aliceOpening = alice.OpenAsync(SmallLimitUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        Task<string> carolOpening = carol.OpenAsync(BaseUrl);
        await aliceOpening;
        string bobName = await bobOpening;
        await carolOpening;
        string worldId   = await alice.CreateWorldAsync();
        string worldName = (await alice.WorldName.TextContentAsync())!.Trim();
        await bob.JoinWorldAsync(worldId);
        await bob.WaitForInventoryInCustodyAsync(StarterCoins);

        // Bob's session ends in the world, because his page closed and the server's linger ran out, and Carol takes his place.
        IBrowserContext bobContext = bob.Page.Context;
        await bob.Page.CloseAsync();
        await alice.WaitForOnMapAsync(bobName, count: 0, timeoutMs: ServerUnderTest.SessionEndTimeoutMs);
        await carol.JoinWorldAsync(worldId);

        GamePlayer bobAgain = new GamePlayer(Watch(await bobContext.NewPageAsync()));
        await bobAgain.RecordScreensFromLoadAsync();
        await bobAgain.OpenAsync(BaseUrl);

        await Expect(bobAgain.Note).ToHaveTextAsync($"You couldn't go back to {worldName}: it's full.", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bobAgain.WorldListView).ToBeVisibleAsync();
        TestState refused = (await TestStateAsync(bobAgain.Page))!;
        Assert.That((refused.WorldJoinFailure, refused.Rejoining, refused.WorldToRejoin, refused.WorldActivations),
            Is.EqualTo(("Full", (string?)null, (string?)null, 0)));
        string[] seen = await bobAgain.ScreensSeenAsync();
        Assert.That(GamePlayer.ScreensOnlyWithoutNone(seen), Is.EqualTo(new[] { "Rejoining", "Home" }), string.Join(", ", seen));
        await Expect(bobAgain.LeavingText).ToHaveCountAsync(0);
        Assert.That(seen.Where(entry => entry.StartsWith("Rejoining|")), Is.All.EqualTo($"Rejoining|Rejoining {worldName}…"));

        // The next session doesn't try again: it shows the home view at once, with no note.
        await bobAgain.RecordScreensFromLoadAsync();
        await bobAgain.OpenAsync(BaseUrl);
        await Expect(bobAgain.WorldListView).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Task.Delay(1000);
        TestState next = (await TestStateAsync(bobAgain.Page))!;
        Assert.That((next.WorldJoinFailure, next.Rejoining, next.WorldActivations), Is.EqualTo(((string?)null, (string?)null, 0)));
        seen = await bobAgain.ScreensSeenAsync();
        Assert.That(GamePlayer.ScreensOnlyWithoutNone(seen), Is.EqualTo(new[] { "Home" }), string.Join(", ", seen));
        await Expect(bobAgain.Note).ToHaveCountAsync(0);
    }

    /// <summary>
    /// A rejoin of a world that no longer exists, because its row was removed after it had given the player's belongings back.
    /// The home view says so, and the world is forgotten.
    /// </summary>
    [Test]
    public async Task ARejoinOfAWorldThatNoLongerExists_SaysSoAtHome()
    {
        GamePlayer bob = await NewPlayerAsync();
        await bob.OpenAsync(BaseUrl);
        string worldId   = await bob.CreateWorldAsync();
        await bob.WaitForInventoryInCustodyAsync(StarterCoins);
        string worldName = (await bob.WorldName.TextContentAsync())!.Trim();
        string bobId     = await bob.OwnIdAsync();

        IBrowserContext bobContext = bob.Page.Context;
        await bob.Page.CloseAsync();
        await AdminApi.WaitForHomeAsync(bobId, ServerUnderTest.SessionEndTimeoutMs);
        await AdminApi.RemoveWorldRowAsync(worldId);

        GamePlayer bobAgain = new GamePlayer(Watch(await bobContext.NewPageAsync()));
        await bobAgain.OpenAsync(BaseUrl);

        await Expect(bobAgain.Note).ToHaveTextAsync($"You couldn't go back to {worldName}: it no longer exists.", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bobAgain.WorldListView).ToBeVisibleAsync();
        TestState refused = (await TestStateAsync(bobAgain.Page))!;
        Assert.That((refused.WorldJoinFailure, refused.Rejoining, refused.WorldToRejoin), Is.EqualTo(("NotFound", (string?)null, (string?)null)));
        Assert.That((await AdminApi.GetInventoryAtHomeAsync(bobId)).GetValueOrDefault(Seed), Is.EqualTo(StarterSeeds), "the belongings are home");
    }
}
