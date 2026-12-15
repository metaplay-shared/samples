using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of leaving a world.
/// <list type="bullet">
/// <item>The home view (the world list, and everything shown outside a world) shows only once the world has given the player's
/// belongings back, meaning that "custody" has ended.
/// This way, the home view always shows the player's belongings at home, never the mirror of those in a world's custody.</item>
/// <item>Until then, the player is shown as leaving, however long that takes, and the player's actor keeps asking the world for the
/// belongings.</item>
/// <item>A world that no longer exists can never give the belongings back.
/// The player stays on the leaving screen while the player's actor keeps asking the world, as it would any world.
/// The home view comes back once an operator has released them.</item>
/// <item>A player goes into a world only when all of their belongings are at home: a join while the belongings are in a world, or on
/// their way back from one, is refused.</item>
/// </list>
/// <para>
/// A "check-out" (the world sending the belongings home) normally lands a moment after the player leaves, which is too soon to look at.
/// So the tests that look at the leaving state hold the world's check-outs back through the admin API's development hook
/// (<see cref="AdminApi.HoldCheckOutsAsync"/>).
/// That stands in for a world that can't start, which doesn't give the belongings back either.
/// The tests let the check-outs go once they have seen what they look for.
/// </para>
/// <para>
/// A world that no longer exists is one whose database row another development hook removed, together with the belongings it had in
/// custody (<see cref="AdminApi.RemoveWorldRowAsync"/>).
/// A join that the UI doesn't offer, from inside a world or while the belongings are on their way back, is sent through the page's
/// hook (<c>WebClient/Services/PageHooks.cs</c>).
/// </para>
/// </summary>
[TestFixture]
public class LeavingTests : MultiplayerPageTest
{
    private static readonly string BaseUrl = ClientUrl();

    /// <summary>
    /// A seed type that a new player holds, how many of it they hold, and the coins they start with (see <see cref="E2EConfig"/>).
    /// </summary>
    static readonly string Seed         = E2EConfig.RequireStarterHeld(E2EConfig.StarterSeeds[0], 1);
    static readonly int    StarterSeeds = E2EConfig.StarterHeld(Seed);
    static readonly int    StarterCoins = E2EConfig.StarterCoins;

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    /// <summary>
    /// Create and enter a new world from the list, and wait until the inventory is checked in to it.
    /// Returns the world's id, and its name as the world view shows it.
    /// </summary>
    async Task<(string Id, string Name)> EnterNewWorldAsync(GamePlayer player)
    {
        string worldId = await player.CreateWorldAsync();
        await player.WaitForInventoryInCustodyAsync(StarterCoins);
        return (worldId, (await player.WorldName.TextContentAsync())!.Trim());
    }

    /// <summary>
    /// Wait until the player's belongings are home, as the admin API sees them.
    /// Then check that the home inventory has the starter seeds again, and that no world has anything of the player's in custody.
    /// </summary>
    static async Task WaitForBelongingsHomeAsync(string playerId)
    {
        (Dictionary<string, int> inventory, List<AdminApi.OwnedAllotment> _) = await AdminApi.WaitForHomeAsync(playerId, GamePlayer.ServerTimeoutMs);
        Assert.That(inventory.GetValueOrDefault(Seed), Is.EqualTo(StarterSeeds));
        Assert.That((await AdminApi.GetCustodyMirrorAsync(playerId)).WorldId, Is.Null, "nothing is in custody");
    }

    [Test]
    public async Task Leaving_ShowsTheLeavingState_ThenTheHomeView_OnceTheBelongingsAreHome()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        (string worldId, string worldName) = await EnterNewWorldAsync(alice);
        string aliceId = await alice.OwnIdAsync();

        await AdminApi.HoldCheckOutsAsync(worldId, hold: true);
        await alice.RecordScreensAsync();
        await alice.LeaveButton.ClickAsync();

        // Alice is out of the world, but her belongings are still in it.
        // So she sees the leaving state, which names the world, and no home view.
        await alice.WaitForScreenAsync("Leaving");
        await Expect(alice.LeavingText).ToHaveTextAsync($"Leaving {worldName}…");
        await Expect(alice.WorldListView).ToHaveCountAsync(0);
        await AdminApi.HoldCheckOutsAsync(worldId, hold: false);

        await Expect(alice.WorldListView).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        string[] seen = await alice.ScreensSeenAsync();
        Assert.That(GamePlayer.ScreensOnly(seen), Is.EqualTo(new[] { "World", "Leaving", "Home" }), string.Join(", ", seen));
        await WaitForBelongingsHomeAsync(aliceId);
        await Expect(alice.ChangeNameButton).ToBeVisibleAsync();
    }

    /// <summary>
    /// An allotment bought in a world after the world's last save is in the check-out, but not in the player's "mirror" of what the world
    /// had in custody, because the mirror is as of that save.
    /// The first world list after leaving still pins that world's row and marks it "Yours", without a Refresh.
    /// That works because the server builds the list from the allotments at home, never from the mirror.
    /// The client asks for the list with an action that it can run only once the check-out has brought the belongings home, and the
    /// server runs the two actions in the same order, so the server's model has the allotments at home by then.
    /// </summary>
    [Test]
    public async Task AnAllotmentBoughtSinceTheWorldsLastSave_ShowsAsYours_OnTheFirstListAfterLeaving()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        (string worldId, string _) = await EnterNewWorldAsync(alice);
        string aliceId = await alice.OwnIdAsync();

        // The world saves when a player arrives, and then about every half a minute, so the purchase comes after its last save.
        await WaitForAsync(() => AdminApi.GetCustodyMirrorAsync(aliceId), m => m.WorldId == worldId, "the mirror to name the world");
        E2EAllotment bought = await alice.BuyNearestAllotmentAsync();
        AdminApi.CustodyMirror mirror = await AdminApi.GetCustodyMirrorAsync(aliceId);
        Assert.That(mirror.Allotments, Does.Not.Contain(new AdminApi.OwnedAllotment(worldId, bought.Label)), "the mirror is as of the world's last save, before the purchase");

        await alice.RecordScreensAsync();
        await alice.LeaveButton.ClickAsync();
        await Expect(alice.WorldListView).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });

        // The list fetched when the home view showed has the world's row, pinned because of the allotment in it, and marked as the
        // player's.
        ILocator row = alice.Row(worldId);
        await Expect(row).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(row.GetByText("Yours", new() { Exact = true })).ToBeVisibleAsync();
        string[] seen = await alice.ScreensSeenAsync();
        Assert.That(GamePlayer.ScreensOnly(seen).Last(), Is.EqualTo("Home"));
    }

    /// <summary>
    /// When the game is opened again while a world still has the player's belongings in custody, the new session starts outside any world,
    /// but the home view doesn't show until the belongings are back.
    /// The session's start asks the world for them, and the player's actor asks again until they are home.
    /// </summary>
    [Test]
    public async Task OpeningTheGame_WhileAWorldStillHasTheBelongingsInCustody_ShowsNoHomeView_UntilTheyAreBack()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        (string worldId, string worldName) = await EnterNewWorldAsync(alice);
        string aliceId = await alice.OwnIdAsync();

        await AdminApi.HoldCheckOutsAsync(worldId, hold: true);
        try
        {
            await alice.LeaveButton.ClickAsync();
            await alice.WaitForScreenAsync("Leaving");
            await WaitUntilAsync(async () => (await AdminApi.GetCheckOutHoldAsync(worldId)).NumHeldBack > 0, "the world to hold back Alice's check-out as she left");
            int heldBack = (await AdminApi.GetCheckOutHoldAsync(worldId)).NumHeldBack;

            await alice.RecordScreensFromLoadAsync();
            await alice.Page.GotoAsync(BaseUrl);
            await alice.WaitForScreenAsync("Leaving");
            await WaitUntilAsync(async () => (await AdminApi.GetCheckOutHoldAsync(worldId)).NumHeldBack > heldBack, "the world to hold the check-out back again");
            await Expect(alice.LeavingText).ToHaveTextAsync($"Leaving {worldName}…");
            await Expect(alice.WorldListView).ToHaveCountAsync(0);
        }
        finally
        {
            await AdminApi.HoldCheckOutsAsync(worldId, hold: false);
        }

        await Expect(alice.WorldListView).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        string[] seen = await alice.ScreensSeenAsync();
        Assert.That(GamePlayer.ScreensOnlyWithoutNone(seen), Is.EqualTo(new[] { "Leaving", "Home" }), string.Join(", ", seen));
        await WaitForBelongingsHomeAsync(aliceId);
    }

    /// <summary>
    /// When the custodian world no longer exists (its database row is gone), it can never give the belongings back.
    /// The player stays on the leaving screen, which names the world, while the player's actor keeps asking the world for them at its
    /// periodic retries.
    /// An operator's release gives the belongings back from the mirror, and the home view comes back by itself.
    /// </summary>
    [Test]
    public async Task BelongingsInAWorldThatNoLongerExists_KeepTheLeavingScreen_UntilAnOperatorReleasesThem()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        (string worldId, string worldName) = await EnterNewWorldAsync(alice);
        string aliceId = await alice.OwnIdAsync();

        await AdminApi.HoldCheckOutsAsync(worldId, hold: true);
        await alice.RecordScreensAsync();
        await alice.LeaveButton.ClickAsync();
        await alice.WaitForScreenAsync("Leaving");
        Assert.That((await AdminApi.RemoveWorldRowAsync(worldId)).NumInCustody, Is.EqualTo(1), "Alice's belongings went with the row");

        // Long enough for the player's actor to have asked the gone world at least once at its periodic retries.
        await Task.Delay(TimeSpan.FromSeconds(Game.Logic.CustodyRules.RetryIntervalSeconds + 2));
        await Expect(alice.LeavingView).ToHaveAttributeAsync("data-state", "leaving");
        await Expect(alice.LeavingText).ToHaveTextAsync($"Leaving {worldName}…");
        await Expect(alice.WorldListView).ToHaveCountAsync(0);

        (System.Net.HttpStatusCode status, string body) = await AdminApi.ReleaseFromCustodyAsync(aliceId);
        Assert.That(status, Is.EqualTo(System.Net.HttpStatusCode.OK), body);
        await Expect(alice.WorldListView).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await WaitForBelongingsHomeAsync(aliceId);
        string[] seen = await alice.ScreensSeenAsync();
        Assert.That(GamePlayer.ScreensOnly(seen), Is.EqualTo(new[] { "World", "Leaving", "Home" }), string.Join(", ", seen));
    }

    /// <summary>
    /// Belongings that don't come back keep the leaving screen up, with no time limit, while the game keeps trying to bring them home.
    /// Once the world lets the check-out go, the home view shows.
    /// </summary>
    [Test]
    public async Task BelongingsThatDontComeBack_KeepTheLeavingScreen_WhileTheyAreHeld_AndGiveWayToTheHomeViewOnceTheyCome()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        (string worldId, string worldName) = await EnterNewWorldAsync(alice);
        string aliceId = await alice.OwnIdAsync();

        await AdminApi.HoldCheckOutsAsync(worldId, hold: true);
        await alice.RecordScreensAsync();
        try
        {
            await alice.LeaveButton.ClickAsync();
            await alice.WaitForScreenAsync("Leaving");
            await WaitUntilAsync(async () => (await AdminApi.GetCheckOutHoldAsync(worldId)).NumHeldBack > 0, "the world to hold back Alice's check-out as she left");

            // The world tries to check the belongings out again, at its own periodic retries and at the player's actor's asks, and holds
            // the check-out back each time.
            int heldBack = (await AdminApi.GetCheckOutHoldAsync(worldId)).NumHeldBack;
            await WaitUntilAsync(async () => (await AdminApi.GetCheckOutHoldAsync(worldId)).NumHeldBack > heldBack, "the world to try again",
                GamePlayer.CustodyRetryTimeoutMs);
            await Expect(alice.LeavingView).ToHaveAttributeAsync("data-state", "leaving");
            await Expect(alice.LeavingText).ToHaveTextAsync($"Leaving {worldName}…");
            await Expect(alice.WorldListView).ToHaveCountAsync(0);
        }
        finally
        {
            await AdminApi.HoldCheckOutsAsync(worldId, hold: false);
        }

        await Expect(alice.WorldListView).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        string[] seen = await alice.ScreensSeenAsync();
        Assert.That(GamePlayer.ScreensOnly(seen), Is.EqualTo(new[] { "World", "Leaving", "Home" }), string.Join(", ", seen));
        await WaitForBelongingsHomeAsync(aliceId);
    }

    /// <summary>
    /// A player goes into a world only when all of their belongings are at home.
    /// A join from inside a world (a direct switch, which only the page's hook can send) is refused at once, because the belongings are
    /// in the current world.
    /// The player stays where they are, with their belongings.
    /// </summary>
    [Test]
    public async Task AJoinFromInsideAWorld_IsRefused_AndThePlayerStaysInIt()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        (string first, string _) = await EnterNewWorldAsync(alice);
        string aliceId = await alice.OwnIdAsync();
        AdminApi.CustodyMirror mirror = await WaitForAsync(() => AdminApi.GetCustodyMirrorAsync(aliceId), m => m.WorldId == first, "the mirror to name the world");
        string second  = (await AdminApi.CreateWorldAsync()).WorldId;
        int    entries = (await TestStateAsync(alice.Page))!.WorldActivations;

        await alice.Page.EvaluateAsync("worldId => DotNet.invokeMethodAsync('WebClient', 'JoinWorldFromPage', worldId)", second);

        await ExpectTestStateAsync(alice.Page, state => state.WorldJoinFailure == "BelongingsAway", "the join refused");
        await Task.Delay(1000);
        await Expect(alice.WorldView).ToHaveAttributeAsync("data-world-id", first);
        Assert.That((await TestStateAsync(alice.Page))!.WorldActivations, Is.EqualTo(entries), "the client entered a world");
        Assert.That((await AdminApi.GetCustodyMirrorAsync(aliceId)).Token, Is.EqualTo(mirror.Token), "the same custody, never checked out");
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
    }

    /// <summary>
    /// A join while the belongings are on their way back from a world that the player left is refused, and the player stays in the
    /// leaving state.
    /// The home view with its list isn't shown at that point, so only the page's hook can send such a join.
    /// Once the belongings are home, the join goes through, and the belongings go with the player into the next world.
    /// </summary>
    [Test]
    public async Task AJoinWhileTheBelongingsAreOnTheirWayBack_IsRefused_AndOneOnceTheyAreHome_GoesThrough()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        (string first, string _) = await EnterNewWorldAsync(alice);
        string aliceId = await alice.OwnIdAsync();
        string second  = (await AdminApi.CreateWorldAsync()).WorldId;

        await AdminApi.HoldCheckOutsAsync(first, hold: true);
        try
        {
            await alice.LeaveButton.ClickAsync();
            await alice.WaitForScreenAsync("Leaving");
            int entries = (await TestStateAsync(alice.Page))!.WorldActivations;

            await alice.Page.EvaluateAsync("worldId => DotNet.invokeMethodAsync('WebClient', 'JoinWorldFromPage', worldId)", second);

            await ExpectTestStateAsync(alice.Page, state => state.WorldJoinFailure == "BelongingsAway", "the join refused");
            await Task.Delay(1000);
            Assert.That((await TestStateAsync(alice.Page))!.WorldActivations, Is.EqualTo(entries), "the client entered a world");
            await Expect(alice.LeavingView).ToBeVisibleAsync();
        }
        finally
        {
            await AdminApi.HoldCheckOutsAsync(first, hold: false);
        }

        await Expect(alice.WorldListView).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.JoinWorldAsync(second);
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        await WaitForAsync(() => AdminApi.GetCustodyMirrorAsync(aliceId), m => m.WorldId == second, "the mirror to name the second world");
    }

    static async Task<T> WaitForAsync<T>(Func<Task<T>> read, Func<T, bool> condition, string what, float timeoutMs = GamePlayer.ServerTimeoutMs)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        T value = await read();
        while (!condition(value))
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"Waited {timeoutMs} ms for {what}; last {value}");
            await Task.Delay(200);
            value = await read();
        }
        return value;
    }
}
