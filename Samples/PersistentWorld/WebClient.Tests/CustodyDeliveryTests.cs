using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of how "custody" delivers a player's belongings between the player's actor and a world's actor.
/// As the player joins a world, the player's actor sends the belongings there in a "check-in"; as the player leaves, the world's actor
/// sends them back home in a "check-out".
/// Each giver delivers again at its periodic retries until the receiver answers, and saves before it delivers.
/// The tests check that:
/// <list type="bullet">
/// <item>a check-in that the world refuses is delivered again until the world accepts it;</item>
/// <item>a check-out that the player's actor refuses is delivered again until the player takes it;</item>
/// <item>a world that everyone has left, and that stops with a check-out undelivered, is woken by the player's actor, which asks it for
/// the belongings with no session;</item>
/// <item>a player whose actor crashes right after it has delivered the check-in gets the belongings back once, not twice;</item>
/// <item>a world that stops with the belongings in custody after the player has left it is woken by the player's actor, which asks it
/// for them.</item>
/// </list>
/// <para>
/// The failures come from the admin API's development hooks: a world that refuses the next check-ins delivered to it
/// (<see cref="AdminApi.RefuseCheckInsAsync"/>), a player's actor that refuses the next check-outs
/// (<see cref="AdminApi.RefuseCheckOutsAsync"/>), and a crash of a player's or a world's actor (<see cref="AdminApi.CrashPlayerAsync"/>,
/// <see cref="AdminApi.CrashWorldAsync"/>).
/// A refused delivery fails at once, where one to an actor that can't be reached would fail only after its 10-second timeout.
/// So the delivery after it comes at the giver's next periodic retry, within custody's retry interval
/// (<see cref="Game.Logic.CustodyRules.RetryIntervalSeconds"/>).
/// The tests refuse a single delivery wherever one shows the retry, because each further refusal would only add another interval's
/// wait.
/// What a crash at each step of a delivery does is unit-tested without a server (<c>Game.Logic.Tests.CustodyCrashTests</c>).
/// </para>
/// </summary>
[TestFixture]
public class CustodyDeliveryTests : MultiplayerPageTest
{
    private static readonly string BaseUrl = ClientUrl();

    /// <summary>A seed that a new player holds at least two of (see <see cref="E2EConfig"/>).</summary>
    static readonly string Seed         = E2EConfig.RequireStarterHeld(E2EConfig.StarterSeeds[0], 2);
    static readonly int    StarterSeeds = E2EConfig.StarterHeld(Seed);
    static readonly int    StarterCoins = E2EConfig.StarterCoins;

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    /// <summary>
    /// The world refuses the first delivery of the player's check-in.
    /// The player's actor delivers it again at its next periodic retry, and the world accepts it then.
    /// The player enters the world once it does, and in the end the world has the belongings in custody once, with nothing left at home.
    /// </summary>
    [Test]
    public async Task ACheckInThatTheWorldRefuses_IsDeliveredAgain_UntilTheWorldAcceptsIt()
    {
        string worldId = (await AdminApi.CreateWorldAsync()).WorldId;
        Assert.That(await AdminApi.RefuseCheckInsAsync(worldId, 1), Is.EqualTo(new AdminApi.DeliveryRefusal(Remaining: 1, NumRefused: 0)));
        try
        {
            GamePlayer alice = FirstPlayer;
            await alice.OpenAsync(BaseUrl);
            // Alice is in the world only once the check-in is delivered again, at custody's next retry.
            await alice.JoinWorldAsync(worldId, GamePlayer.CustodyRetryTimeoutMs);
            string aliceId = await alice.OwnIdAsync();

            await alice.WaitForInventoryInCustodyAsync(StarterCoins, GamePlayer.CustodyRetryTimeoutMs);
            Assert.That(await AdminApi.GetCheckInRefusalAsync(worldId), Is.EqualTo(new AdminApi.DeliveryRefusal(Remaining: 0, NumRefused: 1)),
                "refused once, then accepted");
            AdminApi.CustodyMirror mirror = await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId, "the mirror to name the world");
            Assert.That(mirror.Items.GetValueOrDefault(Seed), Is.EqualTo(StarterSeeds));
            Assert.That(await AdminApi.GetInventoryAtHomeAsync(aliceId), Is.Empty);
        }
        finally
        {
            await AdminApi.RefuseCheckInsAsync(worldId, 0);
        }
    }

    /// <summary>
    /// The player's actor refuses the first delivery of the world's check-out, and the player takes the second.
    /// The world delivers again at its next periodic retry, or sooner if Bob's actor asks it for the belongings first, which it also
    /// does periodically once his session has ended.
    /// Alice stays in the world, which keeps it running.
    /// Bob's page is closed, so his session ends in the world, and the world checks his belongings out.
    /// </summary>
    [Test]
    public async Task ACheckOutThatThePlayerRefuses_IsDeliveredAgain_UntilThePlayerTakesIt()
    {
        (_, _, GamePlayer bob, _, string worldId) = await TwoPlayersInAWorldAsync();
        await bob.WaitForInventoryInCustodyAsync(StarterCoins);
        string bobId = await bob.OwnIdAsync();
        await AdminApi.WaitForMirrorAsync(bobId, m => m.WorldId == worldId, "the mirror to name the world");
        Assert.That(await AdminApi.RefuseCheckOutsAsync(bobId, 1), Is.EqualTo(new AdminApi.DeliveryRefusal(Remaining: 1, NumRefused: 0)));
        try
        {
            // Closing the page loses the connection.
            // The session ends once the SDK's linger after that has run out, and the world checks the belongings out then.
            await bob.Page.CloseAsync();
            await WaitUntilAsync(async () => (await AdminApi.GetCheckOutRefusalAsync(bobId)).NumRefused > 0,
                "the world to deliver the check-out as Bob's session ends", ServerUnderTest.SessionEndTimeoutMs);

            (Dictionary<string, int> home, _) = await AdminApi.WaitForHomeAsync(bobId, GamePlayer.CustodyRetryTimeoutMs);
            Assert.That(home.GetValueOrDefault(Seed), Is.EqualTo(StarterSeeds));
            Assert.That(await AdminApi.GetCheckOutRefusalAsync(bobId), Is.EqualTo(new AdminApi.DeliveryRefusal(Remaining: 0, NumRefused: 1)),
                "refused once, then taken");
        }
        finally
        {
            await AdminApi.RefuseCheckOutsAsync(bobId, 0);
        }
    }

    /// <summary>
    /// The player's actor refuses every delivery of the world's check-out, and the player's page is closed, so the world has nobody in
    /// it.
    /// The world stops a second after its last player leaves (the harness's <c>GameTimings:WorldEmptyLinger</c>), with the check-out
    /// undelivered.
    /// The player's actor, which the request to refuse keeps running, asks the world for the belongings periodically with no session,
    /// and so wakes it.
    /// The world delivers its check-outs as it starts, so the check-out is refused again.
    /// Once the refusals end, the belongings come home, and the player's next session takes the player back into the world, with the
    /// belongings checked in again, once.
    /// </summary>
    [Test]
    public async Task AWorldThatStopsWithACheckOutUndelivered_IsWokenByThePlayersActor_WithNoSession()
    {
        GamePlayer bob = await NewPlayerAsync();
        await bob.OpenAsync(BaseUrl);
        string worldId = await bob.CreateWorldAsync();
        await bob.WaitForInventoryInCustodyAsync(StarterCoins);
        string bobId = await bob.OwnIdAsync();
        await AdminApi.WaitForMirrorAsync(bobId, m => m.WorldId == worldId, "the mirror to name the world");
        await AdminApi.RefuseCheckOutsAsync(bobId, 1000);
        IBrowserContext bobContext = bob.Page.Context;
        try
        {
            await bob.Page.CloseAsync();
            await WaitUntilAsync(async () => (await AdminApi.GetCheckOutRefusalAsync(bobId)).NumRefused > 0,
                "the world to deliver the check-out as Bob's session ends", ServerUnderTest.SessionEndTimeoutMs);
            await WaitUntilAsync(async () => !(await AdminApi.GetWorldsAsync()).Single(world => world.WorldId == worldId).IsRunning,
                "the world to stop after its last player left");

            // Nothing else wakes a world that has stopped with nobody in it, so a new refusal shows that the player's actor asked it.
            int refused = (await AdminApi.GetCheckOutRefusalAsync(bobId)).NumRefused;
            await WaitUntilAsync(async () => (await AdminApi.GetCheckOutRefusalAsync(bobId)).NumRefused > refused,
                "the player's actor to wake the world, which delivers the check-out again", GamePlayer.CustodyRetryTimeoutMs);
        }
        finally
        {
            await AdminApi.RefuseCheckOutsAsync(bobId, 0);
        }

        GamePlayer bobAgain = new GamePlayer(Watch(await bobContext.NewPageAsync()));
        await bobAgain.OpenAsync(BaseUrl);
        await bobAgain.WaitForInventoryInCustodyAsync(StarterCoins);
        AdminApi.CustodyMirror mirror = await AdminApi.WaitForMirrorAsync(bobId, m => m.WorldId == worldId, "the mirror to name the world again");
        Assert.That(mirror.Items.GetValueOrDefault(Seed), Is.EqualTo(StarterSeeds), "the belongings came back once, and went in again");
    }

    /// <summary>
    /// The player's actor crashes, with no final save, after it has delivered the check-in and the player has dropped two seeds in the
    /// world.
    /// The crash ends the player's session, so the world checks the belongings out, and its delivery starts the player's actor again,
    /// from its last save.
    /// The actor saved the check-in before it delivered it, so in that save the world has the belongings in custody: they come home once,
    /// as the world gave them back, without the two seeds on its ground.
    /// Had the actor delivered the check-in unsaved, its last save would have the belongings at home, and the dropped seeds would exist
    /// twice: at home and on the ground.
    /// </summary>
    [Test]
    public async Task APlayerWhoseActorCrashesInAWorld_GetsTheirBelongingsBack_Once()
    {
        GamePlayer bob = await NewPlayerAsync();
        await bob.OpenAsync(BaseUrl);
        string worldId = await bob.CreateWorldAsync();
        await bob.WaitForInventoryInCustodyAsync(StarterCoins);
        string bobId = await bob.OwnIdAsync();
        await bob.DropAsync(Seed, 2);
        await bob.WaitForGroundItemsAsync(seen => seen.Count == 1, "Bob's drop on the ground");

        await AdminApi.CrashPlayerAsync(bobId);
        await Expect(bob.ConnectionDialog("Disconnected")).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });

        (Dictionary<string, int> home, _) = await AdminApi.WaitForHomeAsync(bobId, ServerUnderTest.SessionEndTimeoutMs);
        AdminApi.WorldDetails world = await AdminApi.GetWorldAsync(worldId);
        Assert.That(world.GroundStacks.Where(stack => stack.ItemId == Seed).Sum(stack => stack.Count), Is.EqualTo(2), "the dropped seeds are on the ground");
        Assert.That(home.GetValueOrDefault(Seed), Is.EqualTo(StarterSeeds - 2), "the seeds that weren't dropped came home, once");
    }

    /// <summary>
    /// The custodian world stops after the player has left it, before it gives the player's belongings back: its check-outs are held
    /// back, and it crashes.
    /// Nothing else wakes it: the player's session and actor go on as they were.
    /// The player's actor's next periodic ask for the belongings, within the retry interval of the player leaving, wakes it.
    /// The world checks out what it had in custody as it starts, and the home view shows.
    /// </summary>
    [Test]
    public async Task ThePlayersActorAskingForTheBelongings_WakesAWorldThatStoppedWithThemInCustody()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        string worldId = await alice.CreateWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        string aliceId = await alice.OwnIdAsync();

        await AdminApi.HoldCheckOutsAsync(worldId, hold: true);
        await alice.RecordScreensAsync();
        await alice.LeaveButton.ClickAsync();
        await WaitUntilAsync(async () => (await AdminApi.GetCheckOutHoldAsync(worldId)).NumHeldBack > 0, "the world to hold back Alice's check-out as she left");
        Assert.That(await AdminApi.CrashWorldAsync(worldId), Is.EqualTo(new AdminApi.CrashedWorld(NumPlayers: 0, NumInCustody: 1)));

        await Expect(alice.WorldListView).ToBeVisibleAsync(new() { Timeout = GamePlayer.CustodyRetryTimeoutMs });
        string[] seen = await alice.ScreensSeenAsync();
        Assert.That(GamePlayer.ScreensOnly(seen), Is.EqualTo(new[] { "World", "Leaving", "Home" }), string.Join(", ", seen));
        (Dictionary<string, int> home, _) = await AdminApi.WaitForHomeAsync(aliceId, GamePlayer.ServerTimeoutMs);
        Assert.That(home.GetValueOrDefault(Seed), Is.EqualTo(StarterSeeds));
    }
}
