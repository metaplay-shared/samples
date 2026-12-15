using Game.Logic;
using Metaplay.Core.Math;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of "custody" through the real server and client.
/// While a player is in a world, the world has the player's inventory in custody, and the rest of the belongings that in-world features
/// touch.
/// The tests check that:
/// <list type="bullet">
/// <item>the inventory is checked in to the world as the player joins it;</item>
/// <item>while the world has the inventory in custody, the player's drops and pick-ups change only the world's copy;</item>
/// <item>the inventory is checked out as the player leaves the world, goes to another one, or ends their session;</item>
/// <item>until the world accepts the check-in, the player sees the entering screen, a loading screen, and their character isn't in
/// the world;</item>
/// <item>the player's model keeps a "mirror" of what the world has in custody, updated after the world's saves, which the dashboard's
/// player page shows;</item>
/// <item>a connection that stalls and recovers leaves the inventory where it is;</item>
/// <item>the debug check of the player's private copy of its belongings in custody finds no difference from the world's copy.</item>
/// </list>
/// The tests read what the player has at home, and the mirror, through the admin API
/// (<see cref="AdminApi.GetInventoryAtHomeAsync"/>, <see cref="AdminApi.GetCustodyMirrorAsync"/>).
/// What reaches home during a visit, which waits there until the player leaves, is unit-tested (<c>CustodyTests</c> and
/// <c>MailTests</c> in <c>Backend/SharedCode.Tests</c>, and <c>CustodyCrashTests</c> in <c>Backend/Server.Tests</c>).
/// <para>
/// A session that resumes within the SDK's linger changes nothing on the server, so the inventory stays in the world.
/// The harness's linger is one second, which is too short to resume a session in, so these tests don't cover that case.
/// </para>
/// </summary>
[TestFixture]
public class CustodyTests : MultiplayerPageTest
{
    private static readonly string BaseUrl = ClientUrl();

    /// <summary>The URL of a page whose connection the test can stall (<c>WebClient/Services/SimulatedStall.cs</c>).</summary>
    private static readonly string StallableUrl = ClientUrl(query: "stall=1");

    /// <summary>A seed that a new player holds at least two of (see <see cref="E2EConfig"/>).</summary>
    static readonly string Seed         = E2EConfig.RequireStarterHeld(E2EConfig.StarterSeeds[0], 2);
    static readonly int    StarterSeeds = E2EConfig.StarterHeld(Seed);
    static readonly string SeedName     = E2EConfig.DisplayName(Seed);
    static readonly string Coin         = E2EConfig.Currency;
    static readonly int    StarterCoins = E2EConfig.StarterCoins;

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    [Test]
    public async Task JoiningAWorld_ChecksTheInventoryIn_AndLeavingIt_BringsItHome()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        string worldId = await alice.CreateWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        string aliceId = await alice.OwnIdAsync();

        // The world has the inventory in custody: nothing is at home, and the mirror shows what was checked in.
        AdminApi.CustodyMirror mirror = await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId, "the mirror to name the world");
        Assert.That(mirror.Items.GetValueOrDefault(Seed), Is.EqualTo(StarterSeeds));
        Assert.That(await AdminApi.GetInventoryAtHomeAsync(aliceId), Is.Empty);

        // A drop changes only what the world has in custody.
        await alice.DropAsync(Seed, 2);
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 1, "Alice's drop on the ground");
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds - 2}");
        await alice.CloseInventoryAsync();
        Assert.That(await AdminApi.GetInventoryAtHomeAsync(aliceId), Is.Empty);

        // Leaving checks the inventory out: it is all home again, as the world had it, and the mirror is empty.
        await alice.LeaveWorldAsync();
        Dictionary<string, int> home = await AdminApi.WaitForInventoryAtHomeAsync(aliceId, items => items.GetValueOrDefault(Seed) == StarterSeeds - 2, "the inventory to come home");
        Assert.That(home.GetValueOrDefault(Coin), Is.EqualTo(StarterCoins));
        Assert.That((await AdminApi.GetCustodyMirrorAsync(aliceId)).WorldId, Is.Null);
    }

    /// <summary>
    /// A player's character arrives in a world only once the world accepts the player's check-in.
    /// The world refuses Alice's check-in for as long as the test asks it to (its check-in refusal hook), with her session already in the
    /// world.
    /// Meanwhile she sees the entering screen, which says that she is heading to the world and has nothing else on it (no world
    /// list, no name), and Bob, who is in the world, doesn't see her.
    /// Once the world accepts her check-in, she sees the world, with her coins there from its first frame, and Bob sees her.
    /// </summary>
    [Test]
    public async Task UntilTheWorldAcceptsTheCheckIn_ThePlayerStaysOnTheLoadingScreen_AndIsNotInTheWorld()
    {
        GamePlayer bob = FirstPlayer;
        await bob.OpenAsync(BaseUrl);
        string worldId = await bob.CreateWorldAsync();
        await bob.WaitForNumberOnMapAsync(1);

        GamePlayer alice = await NewPlayerAsync();
        await alice.OpenAsync(BaseUrl);
        // Record the coins that the top bar shows when it is first drawn.
        await alice.Page.EvaluateAsync(@"() => {
            window.__firstCoins = null;
            const note = () => {
                const coins = document.querySelector('[data-testid=""world-coins""]');
                if (coins && window.__firstCoins === null)
                    window.__firstCoins = coins.getAttribute('aria-label');
            };
            new MutationObserver(note).observe(document.body, { subtree: true, childList: true, attributes: true });
        }");
        await alice.RecordScreensAsync();

        Assert.That(await AdminApi.RefuseCheckInsAsync(worldId, 1000), Is.EqualTo(new AdminApi.DeliveryRefusal(Remaining: 1000, NumRefused: 0)));
        try
        {
            ILocator row           = await alice.FindEnabledRowAsync(worldId);
            int      entriesBefore = (await ExpectTestStateAsync(alice.Page, _ => true, "a running client")).WorldActivations;
            await row.ClickAsync();

            // Alice's session enters the world, and the world turns her check-in away.
            await ExpectTestStateAsync(alice.Page, state => state.WorldActivations != entriesBefore, "Alice's session entering the world", (int)GamePlayer.ServerTimeoutMs);
            await WaitUntilAsync(async () => (await AdminApi.GetCheckInRefusalAsync(worldId)).NumRefused >= 1, "the world to refuse Alice's check-in");

            await Expect(alice.Screen).ToHaveAttributeAsync("data-screen", "Entering");
            await Expect(alice.LeavingView).ToHaveAttributeAsync("data-state", "entering");
            await Expect(alice.Page.GetByTestId("leaving-text")).ToContainTextAsync("Heading to");
            await Expect(alice.Page.GetByTestId("world-list")).ToHaveCountAsync(0);
            await Expect(alice.Page.GetByTestId("player-name")).ToHaveCountAsync(0);
            await Expect(alice.WorldView).ToHaveCountAsync(0);
            Assert.That((await bob.CharactersOnMapAsync()).Count, Is.EqualTo(1), "Alice isn't in the world");

            // The player's actor delivers the check-in again at its next periodic retry, and the world accepts it then.
            await AdminApi.RefuseCheckInsAsync(worldId, 0);
            await alice.WaitForScreenAsync("World", GamePlayer.CustodyRetryTimeoutMs);
            await alice.WaitForInventoryInCustodyAsync(StarterCoins);
            await bob.WaitForNumberOnMapAsync(2);
        }
        finally
        {
            await AdminApi.RefuseCheckInsAsync(worldId, 0);
        }

        Assert.That(await alice.Page.EvaluateAsync<string>("() => window.__firstCoins"), Is.EqualTo($"{StarterCoins} coins"), "the coins, from the first frame");
        string[] seen = await alice.ScreensSeenAsync();
        Assert.That(GamePlayer.ScreensOnly(seen), Is.EqualTo(new[] { "Home", "Entering", "World" }), string.Join(", ", seen));
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds}");
    }

    [Test]
    public async Task LeavingAndEnteringAnotherWorld_BringsTheInventoryAlong()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        string first = await alice.CreateWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        string aliceId = await alice.OwnIdAsync();
        await alice.DropAsync(Seed, 2);
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 1, "Alice's drop on the ground");

        await alice.LeaveWorldAsync();
        string second = await alice.CreateWorldAsync();

        // The first world's check-out brings the inventory home, and then it is checked in to the second world, as the first world
        // had it.
        Assert.That(second, Is.Not.EqualTo(first));
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds - 2}");
        await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == second, "the mirror to name the second world");
        Assert.That(await AdminApi.GetInventoryAtHomeAsync(aliceId), Is.Empty);
    }

    [Test]
    public async Task TheSessionEnding_BringsTheInventoryHome()
    {
        GamePlayer bob = await NewPlayerAsync();
        await bob.OpenAsync(BaseUrl);
        string worldId = await bob.CreateWorldAsync();
        await bob.WaitForInventoryInCustodyAsync(StarterCoins);
        string bobId = await bob.OwnIdAsync();
        await AdminApi.WaitForMirrorAsync(bobId, m => m.WorldId == worldId, "the mirror to name the world");

        // Closing the page loses the connection.
        // The session ends once the SDK's linger after that has run out, and the world checks the inventory out then.
        await bob.Page.CloseAsync();

        Dictionary<string, int> home = await AdminApi.WaitForInventoryAtHomeAsync(bobId, items => items.GetValueOrDefault(Seed) == StarterSeeds, "the inventory to come home",
            timeoutMs: ServerUnderTest.SessionEndTimeoutMs);
        Assert.That(home.GetValueOrDefault(Coin), Is.EqualTo(StarterCoins));
        Assert.That((await AdminApi.GetCustodyMirrorAsync(bobId)).WorldId, Is.Null);
    }

    [Test]
    public async Task AConnectionThatStallsAndRecovers_KeepsTheInventoryInTheWorld()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(StallableUrl);
        string worldId = await alice.CreateWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        string aliceId = await alice.OwnIdAsync();
        AdminApi.CustodyMirror before = await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId, "the mirror to name the world");

        // With nothing arriving from the server for a while, the connection is unhealthy, but the session goes on.
        await alice.Page.EvaluateAsync("stalled => DotNet.invokeMethodAsync('WebClient', 'SetConnectionStalled', stalled)", true);
        await Expect(alice.ConnectionWarning).ToBeVisibleAsync();
        await alice.Page.EvaluateAsync("stalled => DotNet.invokeMethodAsync('WebClient', 'SetConnectionStalled', stalled)", false);
        await Expect(alice.ConnectionWarning).ToHaveCountAsync(0);
        await ExpectConnectedAsync(alice.Page);

        // The custody token is the same, so the inventory was never checked out and in again, and it is still there.
        Assert.That((await AdminApi.GetCustodyMirrorAsync(aliceId)).Token, Is.EqualTo(before.Token));
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds}");
    }

    [Test]
    public async Task TheMirror_FollowsTheWorldsSaves()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        await Task.WhenAll(alice.OpenAsync(BaseUrl), bob.OpenAsync(BaseUrl));
        string worldId = await alice.CreateWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        string aliceId = await alice.OwnIdAsync();
        AdminApi.CustodyMirror atCheckIn = await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId, "the mirror to name the world");

        // The drop doesn't make the world save.
        // The world saves soon after a player arrives, which Bob's join brings about, and then updates Alice's mirror.
        await alice.DropAsync(Seed, 2);
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 1, "Alice's drop on the ground");
        await bob.JoinWorldAsync(worldId);

        AdminApi.CustodyMirror saved = await AdminApi.WaitForMirrorAsync(aliceId, m => m.Items.GetValueOrDefault(Seed) == StarterSeeds - 2, "the mirror to show the drop");
        Assert.That(saved.Token, Is.EqualTo(atCheckIn.Token), "the same custody");
        Assert.That(saved.AsOf!.Value, Is.GreaterThan(atCheckIn.AsOf!.Value));
    }

    /// <summary>
    /// An operator can "release" a player's belongings that a world has in custody, giving them back to the player, but only when that
    /// world is gone.
    /// While the world exists, the server refuses the release with the reason, and nothing moves.
    /// A user without the permission (a <c>game-viewer</c>) is refused outright, and customer support has it.
    /// The dashboard's player page offers the release on its World card, which names the world.
    /// <para>
    /// The release itself is tested in <see cref="LeavingTests"/>, on a world whose row a development hook removed, and in unit tests
    /// (<c>Game.Logic.Tests.CustodyTests</c>).
    /// </para>
    /// </summary>
    [Test]
    public async Task AnOperatorsRelease_IsRefused_WhileTheWorldExists()
    {
        await DashboardUnderTest.VerifyIsThisBuildAsync(AdminApi.Origin);
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        string worldId = await alice.CreateWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        string aliceId = await alice.OwnIdAsync();
        AdminApi.CustodyMirror before = await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId, "the mirror to name the world");

        Assert.That((await AdminApi.ReleaseFromCustodyAsync(aliceId, roles: "game-viewer")).Status, Is.EqualTo(System.Net.HttpStatusCode.Forbidden));
        Assert.That((await AdminApi.ReleaseFromCustodyAsync(aliceId, roles: "customer-support-agent")).Status, Is.EqualTo(System.Net.HttpStatusCode.Conflict),
            "support may release, and is refused only because the world exists");
        (System.Net.HttpStatusCode status, string body) = await AdminApi.ReleaseFromCustodyAsync(aliceId);
        Assert.That(status, Is.EqualTo(System.Net.HttpStatusCode.Conflict));
        Assert.That(body, Does.Contain($"The world {worldId} still exists"));

        Assert.That((await AdminApi.GetCustodyMirrorAsync(aliceId)).Token, Is.EqualTo(before.Token), "the same custody");
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds}");

        IPage dashboard = await Page.Context.NewPageAsync();
        await dashboard.GotoAsync($"{AdminApi.Origin}/players/{aliceId}");
        await Expect(dashboard.GetByTestId("player-world").GetByTestId("player-world-release-button")).ToBeVisibleAsync(new() { Timeout = 30000 });
        await dashboard.CloseAsync();
    }

    /// <summary>
    /// The dashboard's player page while a world has the player's belongings in custody, and after they come home: the World card names
    /// the world, the Inventory card counts what the player has, and the Outfit card shows what the player wears, wherever the
    /// belongings are.
    /// </summary>
    [Test]
    public async Task TheDashboardsPlayerPage_ShowsWhatAWorldHasInCustody_AndWhichWorld()
    {
        await DashboardUnderTest.VerifyIsThisBuildAsync(AdminApi.Origin);
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        string worldId = await alice.CreateWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        string aliceId = await alice.OwnIdAsync();
        await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId, "the mirror to name the world");

        string worldName = (await AdminApi.GetWorldAsync(worldId)).Name;
        string hat       = E2EConfig.RequireStarterWorn(E2EConfig.HeadSlot);

        // The World card links to the world, by its name and id, says that the belongings are stored there, and says when the
        // belongings shown were last updated.
        // The Inventory card counts the seeds that the world has, with no asterisk, as nothing is at home, and the Outfit card shows
        // what the player wears in the world.
        IPage dashboard = await Page.Context.NewPageAsync();
        await dashboard.GotoAsync($"{AdminApi.Origin}/players/{aliceId}");
        ILocator world     = dashboard.GetByTestId("player-world");
        ILocator worldLink = world.GetByTestId("player-world-link");
        await Expect(worldLink).ToHaveTextAsync($"{worldName} ({worldId})", new() { Timeout = DashboardPage.TimeoutMs });
        await Expect(worldLink).ToHaveAttributeAsync("href", $"/worlds/{worldId}");
        await Expect(world.GetByTestId("player-world-storage")).ToContainTextAsync(
            "The player's belongings are stored in that world until the player leaves it or the session ends. "
            + "Until then, the belongings shown here lag slightly behind the world state. Last updated ");
        await Expect(world.GetByTestId("player-world-as-of")).Not.ToBeEmptyAsync();
        ILocator inventory = dashboard.GetByTestId("player-inventory");
        ILocator seeds     = DashboardPage.TableRow(inventory, $"player-inventory-item-{Seed}");
        await Expect(seeds.GetByTestId("player-inventory-count")).ToHaveTextAsync($"{StarterSeeds}");
        await Expect(inventory.GetByTestId("player-inventory-split")).ToHaveCountAsync(0);
        ILocator headWorn = dashboard.GetByTestId("player-outfit").GetByTestId($"player-outfit-slot-{E2EConfig.HeadSlot}").GetByTestId("player-outfit-worn");
        await Expect(headWorn).ToContainTextAsync(E2EConfig.DisplayName(hat));

        // Once the belongings are home, the player is in no world, and the seeds are counted the same.
        await alice.LeaveWorldAsync();
        await Expect(world.GetByTestId("player-world-none")).ToBeVisibleAsync(new() { Timeout = DashboardPage.TimeoutMs });
        await Expect(world.GetByTestId("player-world-storage")).ToHaveCountAsync(0);
        await Expect(world.GetByTestId("player-world-release-button")).ToHaveCountAsync(0);
        await Expect(seeds.GetByTestId("player-inventory-count")).ToHaveTextAsync($"{StarterSeeds}");

        // A garment taken off at home leaves its slot empty on the Outfit card, and joins the inventory.
        await alice.TakeOffAtHomeAsync(E2EConfig.DisplayName(hat));
        await Expect(headWorn).ToHaveTextAsync("Nothing", new() { Timeout = DashboardPage.TimeoutMs });
        await Expect(DashboardPage.TableRow(inventory, $"player-inventory-item-{hat}").GetByTestId("player-inventory-count"))
            .ToHaveTextAsync($"{E2EConfig.StarterHeld(hat) + 1}");
        await dashboard.CloseAsync();
    }

    /// <summary>
    /// What reaches home while a world has the player's belongings in custody waits there, and the dashboard's Inventory card counts it
    /// with what the world has, marking such a total with an asterisk whose tooltip says how it splits.
    /// Here the world holds back Alice's check-out as she leaves, and a reload of her page grants her seeds (<c>?grant=</c>), which go
    /// home while the world still has her belongings.
    /// Once the world lets the belongings go, the total stays the same, with no asterisk.
    /// </summary>
    [Test]
    public async Task TheDashboardsInventory_MarksATotalThatIsPartlyAtHome_WhileAWorldHasTheRest()
    {
        const int Granted = 2;
        await DashboardUnderTest.VerifyIsThisBuildAsync(AdminApi.Origin);
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        string worldId = await alice.CreateWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        string aliceId = await alice.OwnIdAsync();
        await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId, "the mirror to name the world");

        IPage    dashboard = await Page.Context.NewPageAsync();
        ILocator inventory = dashboard.GetByTestId("player-inventory");
        ILocator seeds     = DashboardPage.TableRow(inventory, $"player-inventory-item-{Seed}");
        ILocator split     = seeds.GetByTestId("player-inventory-split");
        await AdminApi.HoldCheckOutsAsync(worldId, hold: true);
        try
        {
            await alice.LeaveButton.ClickAsync();
            await alice.WaitForScreenAsync("Leaving");
            await alice.Page.GotoAsync(ClientUrl(query: $"grant={Seed}:{Granted}"));
            await alice.WaitForScreenAsync("Leaving");
            await AdminApi.WaitForInventoryAtHomeAsync(aliceId, home => home.GetValueOrDefault(Seed) == Granted, "the granted seeds to wait at home");

            await dashboard.GotoAsync($"{AdminApi.Origin}/players/{aliceId}");
            await Expect(seeds.GetByTestId("player-inventory-count")).ToHaveTextAsync($"{StarterSeeds + Granted}", new() { Timeout = DashboardPage.TimeoutMs });
            ILocator tooltip = await DashboardPage.HoverForTooltipAsync(split);
            await Expect(tooltip).ToHaveTextAsync($"Of these, {Granted} are at home and {StarterSeeds} in the world.");
            // The coins are all in the world, so their total has no asterisk.
            await Expect(DashboardPage.TableRow(inventory, $"player-inventory-item-{Coin}").GetByTestId("player-inventory-split")).ToHaveCountAsync(0);
        }
        finally
        {
            await AdminApi.HoldCheckOutsAsync(worldId, hold: false);
        }

        await Expect(dashboard.GetByTestId("player-world").GetByTestId("player-world-none")).ToBeVisibleAsync(new() { Timeout = DashboardPage.TimeoutMs });
        await Expect(seeds.GetByTestId("player-inventory-count")).ToHaveTextAsync($"{StarterSeeds + Granted}");
        await Expect(split).ToHaveCountAsync(0);
        await dashboard.CloseAsync();
    }

    [Test]
    public async Task ThePrivateCopyOfTheInventory_StaysTheWorlds_ThroughDropsAndPickUps()
    {
        GamePlayer   alice    = FirstPlayer;
        GamePlayer   bob      = await NewPlayerAsync();
        List<string> problems = new List<string>();
        foreach (GamePlayer player in new[] { alice, bob })
        {
            player.Page.Console += (_, message) =>
            {
                if (message.Text.Contains("drifted", StringComparison.Ordinal) || message.Text.Contains("Checksum mismatch", StringComparison.OrdinalIgnoreCase))
                {
                    lock (problems)
                        problems.Add(message.Text);
                }
            };
        }
        await Task.WhenAll(alice.OpenAsync(BaseUrl), bob.OpenAsync(BaseUrl));
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        await bob.WaitForInventoryInCustodyAsync(StarterCoins);
        E2EMap     map  = await alice.WorldMapAsync();
        IntVector2 tile = map.OpenGroundNear(map.Spawn, 3);
        await alice.WalkFarAsync(tile);
        await bob.WalkFarAsync(map.BesideOnRow(tile));

        // Alice drops seeds, Bob picks them up, Bob drops coins, and Alice picks them up.
        // Each step changes an inventory in custody on the server's copy of the world and on its owner's copy, and the debug check
        // compares the two after each step.
        await alice.DropAsync(Seed, 2);
        await bob.WaitForGroundItemsAsync(seen => seen.Count == 1, "Bob to see Alice's drop");
        await Expect(bob.ContextAction).ToHaveAccessibleNameAsync($"Pick up {SeedName} ×2", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await bob.ContextAction.ClickAsync();
        await bob.WaitForGroundItemsAsync(seen => seen.Count == 0, "the stack to leave Bob's map");
        await bob.WaitForInventoryInCustodyAsync(StarterCoins);
        await bob.DropAsync(Coin, 5);
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 1, "Alice to see Bob's coins");
        await Expect(alice.ContextAction).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.ContextAction.ClickAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins + 5);
        await bob.WaitForInventoryInCustodyAsync(StarterCoins - 5);

        Assert.That((await TestStateAsync(alice.Page))!.CustodyDrifts, Is.Zero, "Alice's belongings in custody drifted from the world's");
        Assert.That((await TestStateAsync(bob.Page))!.CustodyDrifts, Is.Zero, "Bob's belongings in custody drifted from the world's");
        await bob.OpenInventoryAsync();
        await Expect(bob.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds + 2}");
        lock (problems)
            Assert.That(problems, Is.Empty, string.Join(Environment.NewLine, problems));
    }
}
