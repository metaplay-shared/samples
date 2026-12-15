using Metaplay.Core.Math;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of coins through the real server.
/// What the client does for coins in particular: the top bar shows the player's count of them, and the inventory pins them to its
/// first slot.
/// They are dropped and picked up as any stack is.
/// Requires a running game server and web client: a hand-started pair, or the one <c>run_e2e.py</c> starts.
/// <para>
/// The coin is the Global sheet's <c>CoinItem</c>.
/// The tests read it from the config (<see cref="E2EConfig"/>), with its name, its icon, and how many coins a new player starts
/// with, which is the coin's row in the starter kit.
/// The tiles come from the world's layout (<see cref="E2EMap"/>): open ground a few steps from the spawn point, and the open
/// ground beside it.
/// </para>
/// </summary>
[TestFixture]
public class CoinsTests : MultiplayerPageTest
{
    static readonly string Coin         = E2EConfig.Currency;
    static readonly string CoinName     = E2EConfig.DisplayName(Coin);
    static readonly int    StarterCoins = E2EConfig.StarterCoins;

    /// <summary>How many coins Alice drops.</summary>
    const int Dropped = 5;

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    [Test]
    public async Task DroppedCoins_LieOnTheGround_AndTheOtherPlayerPicksThemUp()
    {
        (GamePlayer alice, _, GamePlayer bob, _, string worldId) = await TwoPlayersInAWorldAsync();
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bob.Coins).ToHaveAccessibleNameAsync($"{StarterCoins} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // Alice drops some of her coins where she stands.
        // They lie there as a stack with the coin's icon, and her count goes down.
        E2EMap map = await alice.WorldMapAsync();
        IntVector2 path = map.OpenGroundNear(map.Spawn, 3);
        await alice.WalkFarAsync(path);
        await alice.DropAsync(Coin, Dropped);
        IReadOnlyList<GamePlayer.SeenStack> seen = await alice.WaitForGroundItemsAsync(stacks => stacks.Count == 1, "Alice's coins on the ground");
        GamePlayer.SeenStack stack = seen.Single();
        Assert.That((stack.X, stack.Y, stack.Icon, stack.Count), Is.EqualTo((path.X, path.Y, E2EConfig.Icon(Coin), Dropped)));
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins - Dropped} coins");

        // Bob walks up to the coins, is offered them, and picks them up.
        // They leave the ground, and his count goes up.
        await bob.WaitForGroundItemsAsync(stacks => stacks.Count == 1, "Bob to see the coins");
        await bob.WalkFarAsync(map.BesideOnRow(path));
        await Expect(bob.ContextAction).ToHaveAccessibleNameAsync($"Pick up {CoinName} ×{Dropped}");
        await bob.ContextAction.ClickAsync();

        await bob.WaitForGroundItemsAsync(stacks => stacks.Count == 0, "the coins to leave Bob's map");
        await alice.WaitForGroundItemsAsync(stacks => stacks.Count == 0, "the coins to leave Alice's map");
        await Expect(bob.Coins).ToHaveAccessibleNameAsync($"{StarterCoins + Dropped} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins - Dropped} coins");
        await bob.OpenInventoryAsync();
        await Expect(bob.Slot(Coin)).ToHaveAccessibleNameAsync($"{CoinName}, {StarterCoins + Dropped}");
    }
}
