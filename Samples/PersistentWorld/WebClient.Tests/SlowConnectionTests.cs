using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests on a slow connection.
/// The page asks the client for simulated latency (<c>?latency=</c>, see <c>WebClient/Services/SimulatedLatency.cs</c>), so messages
/// between the client and the server cross in flight, as they do for a player on a real network.
/// A local server's sub-millisecond answers would hide that.
/// <para>
/// Each test checks that the player's session survives while the player's world actions (drops, pick-ups, purchases, a trade,
/// farming) are still on their way as the next ones are sent.
/// That is, the client and the server keep agreeing on the player's model and on the world's model, including the player's
/// belongings that the world has in custody.
/// A disagreement shows as a checksum mismatch, after which the client ends its session and reconnects, which the test sees in the
/// browser console.
/// </para>
/// Requires a running game server and web client.
/// </summary>
[TestFixture]
public class SlowConnectionTests : MultiplayerPageTest
{

    /// <summary>The hat a new player starts wearing, and its name, from the config (see <see cref="E2EConfig"/>).</summary>
    static readonly string StarterHat     = E2EConfig.RequireStarterWorn(E2EConfig.HeadSlot);
    static readonly string StarterHatName = E2EConfig.DisplayName(StarterHat);
    /// <summary>
    /// The simulated round trip, 800 ms.
    /// It is long enough that one drop's answer is still on its way while the next drop is tapped, and short enough to keep the test
    /// quick.
    /// </summary>
    const int LatencyMs = 800;

    private static readonly string SlowUrl = ClientUrl(query: $"latency={LatencyMs}");

    /// <summary>
    /// How long to watch for problems after the last answer has landed.
    /// The server compares checksums when it commits the client's flushes, which come at least every
    /// <see cref="E2ETimings.IdleFlushInterval"/> with the client's short timings.
    /// The flush then needs half a round trip to reach the server, and a mismatch needs the other half to come back.
    /// The rest of the time is room for a slow machine.
    /// </summary>
    static readonly int SettleMs = (int)E2ETimings.IdleFlushInterval.TotalMilliseconds + 2 * LatencyMs + 1500;

    // What the tests drop, trade and grow, and how many of each a new player starts with, from the config (see E2EConfig):
    // the seed that ripens soonest, which the tests also drop, and another seed, which the tests drop and trade.
    static readonly string Coin          = E2EConfig.Currency;
    static readonly string Seed          = E2EConfig.RequireStarterHeld(E2EConfig.StarterSeed, 4);
    static readonly string OtherSeed     = E2EConfig.RequireStarterHeld(E2EConfig.OtherStarterSeed(Seed), 2);
    static readonly string SeedName      = E2EConfig.DisplayName(Seed);
    static readonly string OtherSeedName = E2EConfig.DisplayName(OtherSeed);
    static readonly int    StarterCoins  = E2EConfig.StarterCoins;
    static readonly int    StarterSeeds  = E2EConfig.StarterHeld(Seed);
    static readonly int    StarterOther  = E2EConfig.StarterHeld(OtherSeed);
    static readonly string Produce       = E2EConfig.Produce(Seed);

    /// <summary>Long enough for the seed's crop to ripen after it was seen planted, with room for a slow machine.</summary>
    static readonly float RipenTimeoutMs = E2EConfig.RipenTimeoutMs(Seed);

    /// <summary>
    /// Collect the console lines that say the session went wrong: a checksum mismatch, an ended session, or the SDK's
    /// consistency check catching a server action that changed checksummed state out of step with the client.
    /// </summary>
    static List<string> WatchForSessionProblems(IPage page)
    {
        List<string> problems = new List<string>();
        page.Console += (_, message) =>
        {
            string text = message.Text;
            if (text.Contains("Received PlayerChecksumMismatch", StringComparison.Ordinal)
                || text.Contains("Checksum mismatch", StringComparison.Ordinal)
                || text.Contains("Session ended", StringComparison.Ordinal)
                || text.Contains("Illegal state modification", StringComparison.Ordinal))
            {
                lock (problems)
                    problems.Add(text);
            }
        };
        return problems;
    }

    static void AssertNoSessionProblems(List<string> problems, string who)
    {
        lock (problems)
            Assert.That(problems, Is.Empty, $"{who}'s session went wrong:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
    }

    [Test]
    public async Task DroppingOneItemAfterAnother_KeepsTheSession()
    {
        GamePlayer alice    = FirstPlayer;
        List<string> problems = WatchForSessionProblems(alice.Page);
        await alice.OpenAsync(SlowUrl);
        await alice.CreateWorldAsync();

        // Each drop is answered while the next is on its way to the server.
        for (int ndx = 0; ndx < 4; ndx++)
            await alice.DropAsync(Seed, 1);

        await alice.WaitForGroundItemsAsync(seen => seen.Count == 4, "all four drops on the ground");
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds - 4}");
        await Expect(alice.Page.GetByTestId("inventory-dropping")).ToHaveCountAsync(0, new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.CloseInventoryAsync();

        await alice.Page.WaitForTimeoutAsync(SettleMs);
        AssertNoSessionProblems(problems, "Alice");
    }

    [Test]
    public async Task PickingUpWhileDropping_KeepsTheSession()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        List<string> aliceProblems = WatchForSessionProblems(alice.Page);
        List<string> bobProblems   = WatchForSessionProblems(bob.Page);
        // Both clients boot at the same time.
        await Task.WhenAll(alice.OpenAsync(SlowUrl), bob.OpenAsync(SlowUrl));
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        await alice.WaitForNumberOnMapAsync(2);
        await bob.WaitForNumberOnMapAsync(2);

        // Alice drops two stacks where both players stand.
        // Bob picks the first one up, and drops seeds of his own while the pick-up is being answered.
        await alice.DropAsync(OtherSeed, 1);
        await alice.DropAsync(OtherSeed, 1);
        await bob.WaitForGroundItemsAsync(seen => seen.Count == 2, "Bob to see both stacks");
        await Expect(bob.ContextAction).ToHaveAccessibleNameAsync(new System.Text.RegularExpressions.Regex($"^Pick up {System.Text.RegularExpressions.Regex.Escape(OtherSeedName)}"));
        await bob.ContextAction.ClickAsync();
        await bob.DropAsync(Seed, 1);
        await bob.DropAsync(Seed, 1);

        await bob.WaitForGroundItemsAsync(seen => seen.Count == 3, "one stack picked up and Bob's two drops");
        await bob.OpenInventoryAsync();
        await Expect(bob.Slot(OtherSeed)).ToHaveAccessibleNameAsync($"{OtherSeedName}, {StarterOther + 1}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bob.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds - 2}");
        await bob.CloseInventoryAsync();

        await bob.Page.WaitForTimeoutAsync(SettleMs);
        AssertNoSessionProblems(aliceProblems, "Alice");
        AssertNoSessionProblems(bobProblems, "Bob");
    }

    [Test]
    public async Task ATradeCommit_KeepsBothSessions()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        List<string> aliceProblems = WatchForSessionProblems(alice.Page);
        List<string> bobProblems   = WatchForSessionProblems(bob.Page);
        // Both clients boot at the same time.
        Task<string> aliceOpening = alice.OpenAsync(SlowUrl);
        Task<string> bobOpening   = bob.OpenAsync(SlowUrl);
        string aliceName = await aliceOpening;
        string bobName = await bobOpening;
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        await alice.WaitForNumberOnMapAsync(2);
        await bob.WaitForNumberOnMapAsync(2);

        // Each side's items leave its inventory and the other side's items arrive, and Alice drops something while the answers land.
        // Her trade sheet, which covers the bottom bar, may still be up, so she opens her inventory from the keyboard.
        await Trading.StartAsync(alice, bob, aliceName, bobName);
        await Trading.AddToGoodsAsync(alice, Coin, 5);
        await Trading.AddToGoodsAsync(bob, OtherSeed, 1);
        await Trading.ExpectGoodsAsync(alice, theirs: true, OtherSeed, 1);
        await Trading.ExpectGoodsAsync(bob, theirs: true, Coin, 5);
        await Trading.ConfirmAsync(alice);
        await Expect(Trading.TheirStatus(bob)).ToHaveTextAsync("Confirmed ✓", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Trading.ConfirmAsync(bob, resolves: true);
        await alice.OpenInventoryFromKeyboardAsync();
        await alice.DropAsync(Seed, 1);

        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins - 5} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bob.Coins).ToHaveAccessibleNameAsync($"{StarterCoins + 5} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(OtherSeed)).ToHaveAccessibleNameAsync($"{OtherSeedName}, {StarterOther + 1}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.CloseInventoryAsync();

        await alice.Page.WaitForTimeoutAsync(SettleMs);
        AssertNoSessionProblems(aliceProblems, "Alice");
        AssertNoSessionProblems(bobProblems, "Bob");
    }

    [Test]
    public async Task BuyingAnAllotmentWhileDropping_KeepsTheSession()
    {
        GamePlayer alice = FirstPlayer;
        List<string> problems = WatchForSessionProblems(alice.Page);
        await alice.OpenAsync(SlowUrl);
        await alice.CreateWorldAsync();
        await alice.WalkToAllotmentAsync();

        // The purchase is answered while the drop after it is on its way.
        await alice.BuyAllotmentAsync();
        await alice.CloseAllotmentAsync();
        await alice.TakeOffAsync(StarterHatName);
        await alice.DropAsync(StarterHat, 1);
        await alice.DropAsync(Seed, 1);

        await alice.WaitForGroundItemsAsync(seen => seen.Count == 2, "both drops on the ground");
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins - E2EConfig.Global.AllotmentPrice} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });

        await alice.Page.WaitForTimeoutAsync(SettleMs);
        AssertNoSessionProblems(problems, "Alice");
    }

    /// <summary>
    /// Each planting is answered while the next one is on its way, and each harvest's produce arrives while the next harvest and a
    /// drop are on their way.
    /// Plantings and harvests are world actions on the player's belongings in custody, so their answers and the produce arrive on
    /// the world's timeline.
    /// </summary>
    [Test]
    public async Task PlantingAndHarvesting_KeepsTheSession()
    {
        GamePlayer alice = FirstPlayer;
        List<string> problems = WatchForSessionProblems(alice.Page);
        await alice.OpenAsync(SlowUrl);
        await alice.CreateWorldAsync();
        await alice.WalkToAllotmentAsync();
        await alice.BuyAllotmentAsync();

        await alice.PlantAsync(Seed);
        await alice.PlantButton.ClickAsync();
        await alice.CloseInventoryAsync();
        await alice.WaitForCropsAsync(seen => seen.Count == 2, "both crops planted");

        // Each harvest is sent while the one before is being answered.
        await alice.WaitForCropsAsync(seen => seen.Count == 2 && seen.All(c => c.Ripe), "both crops ripe", RipenTimeoutMs);
        await alice.HarvestAction.ClickAsync();
        await alice.WaitForCropsAsync(seen => seen.Count == 1, "one crop harvested");
        await alice.HarvestAction.ClickAsync();
        await alice.TakeOffAsync(StarterHatName);
        await alice.DropAsync(StarterHat, 1);
        await alice.WaitForCropsAsync(seen => seen.Count == 0, "both crops harvested");

        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Produce)).ToHaveAccessibleNameAsync($"{E2EConfig.DisplayName(Produce)}, {E2EConfig.StarterHeld(Produce) + 2 * E2EConfig.ProduceCount(Seed)}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds - 2}");
        await alice.CloseInventoryAsync();

        await alice.Page.WaitForTimeoutAsync(SettleMs);
        AssertNoSessionProblems(problems, "Alice");
    }
}
