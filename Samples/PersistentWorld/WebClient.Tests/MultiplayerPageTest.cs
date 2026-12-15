using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// A fixture for tests with more than one player.
/// The test's own page is the first player.
/// Each call to <see cref="NewPlayerAsync"/> adds another player in a browser context of its own, so that player has their own
/// stored credentials, and so their own guest account.
/// After the test, each player's page is checked as the test's own page is, and then the extra contexts are closed.
/// </summary>
public abstract class MultiplayerPageTest : GamePageTest
{
    private readonly List<IBrowserContext> _extraContexts = new List<IBrowserContext>();

    /// <summary>The player driving the test's own page.</summary>
    internal GamePlayer FirstPlayer => new GamePlayer(Page);

    /// <summary>Another player, in a fresh browser context with the same options as the test's own.</summary>
    internal async Task<GamePlayer> NewPlayerAsync()
    {
        IBrowserContext context = await Browser.NewContextAsync(ContextOptions());
        _extraContexts.Add(context);
        IPage page = Watch(await context.NewPageAsync());
        return new GamePlayer(page);
    }

    /// <summary>
    /// Brings two players into one world: Alice, on the test's own page, creates it, and Bob, a new player, joins it.
    /// Both clients start at the same time, and this returns once each player sees both characters on the map.
    /// Returns both players with their names, and the world's id.
    /// </summary>
    internal async Task<(GamePlayer Alice, string AliceName, GamePlayer Bob, string BobName, string WorldId)> TwoPlayersInAWorldAsync()
    {
        GamePlayer   alice        = FirstPlayer;
        GamePlayer   bob          = await NewPlayerAsync();
        Task<string> aliceOpening = alice.OpenAsync(ClientUrl());
        Task<string> bobOpening   = bob.OpenAsync(ClientUrl());
        string       aliceName    = await aliceOpening;
        string       bobName      = await bobOpening;
        string       worldId      = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        await alice.WaitForNumberOnMapAsync(2);
        await bob.WaitForNumberOnMapAsync(2);
        return (alice, aliceName, bob, bobName, worldId);
    }

    protected override async Task CloseAfterTestAsync()
    {
        foreach (IBrowserContext context in _extraContexts)
            await context.CloseAsync();
        _extraContexts.Clear();
    }
}
