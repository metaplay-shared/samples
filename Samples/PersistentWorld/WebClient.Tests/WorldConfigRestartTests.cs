using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E test of a world that restarts onto a new game config while players are in it.
/// <list type="number">
/// <item>An operator publishes a new config. The test publishes the active one again (<see cref="AdminApi.PublishTheActiveConfigAgainAsync"/>),
/// which makes a new config with the same content, so that the rest of the suite runs on the same values.</item>
/// <item>The world checks for a new config every few seconds (<c>WorldActor.CheckConfig</c>), and finds that it runs with another one than
/// the active one.
/// It ends the players' sessions with the SDK's "game config updated" reason, which checks out their belongings, and then saves and
/// stops.</item>
/// <item>The client shows the connection dialog over the world, with the SDK's maintenance title and text for that reason (WebClientBase's
/// <c>ConnectionOverlay</c>).
/// The SDK doesn't recommend reconnecting after that reason, so the client waits for the player.</item>
/// <item>Reconnecting starts a new session, which takes the player back into the world.
/// The world starts again, with the new config, and takes the belongings back in with the player.</item>
/// </list>
/// <para>
/// Publishing a config restarts every running world on the server, so the test doesn't run in parallel with other
/// tests.
/// </para>
/// </summary>
[TestFixture]
[NonParallelizable]
public class WorldConfigRestartTests : MultiplayerPageTest
{
    /// <summary>A seed type that a new player holds, and how many of it they hold (see <see cref="E2EConfig"/>).</summary>
    static readonly string Seed         = E2EConfig.RequireStarterHeld(E2EConfig.StarterSeeds[0], 1);
    static readonly int    StarterSeeds = E2EConfig.StarterHeld(Seed);
    static readonly string SeedName     = E2EConfig.DisplayName(Seed);
    static readonly int    StarterCoins = E2EConfig.StarterCoins;

    /// <summary>
    /// The connection dialog's title for a session that the server ended because of a new game config.
    /// The SDK gives that end the reason and text of maintenance, and the dialog shows them as they are.
    /// </summary>
    const string ConfigUpdateTitle = "Down for maintenance";

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    [Test]
    public async Task ANewConfig_RestartsAWorldWithPlayersInIt_AndReconnecting_TakesThemBackIn_WithTheirBelongings()
    {
        (GamePlayer alice, _, GamePlayer bob, _, string worldId) = await TwoPlayersInAWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        await bob.WaitForInventoryInCustodyAsync(StarterCoins);
        string aliceId = await alice.OwnIdAsync();
        AdminApi.CustodyMirror mirror = await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId, "the mirror to name the world");

        (string before, string after) = await AdminApi.PublishTheActiveConfigAgainAsync();
        Assert.That(after, Is.Not.EqualTo(before), "a new active config");

        // The world restarts, and ends both sessions as it does.
        // The dialog shows the SDK's text for the end, over the world, which stays on screen.
        foreach (GamePlayer player in new[] { alice, bob })
        {
            ILocator lost = player.ConnectionDialog(ConfigUpdateTitle);
            await Expect(lost).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
            await Expect(lost).ToHaveAccessibleDescriptionAsync(new Regex("under maintenance"));
            await Expect(player.WorldView).ToHaveAttributeAsync("data-world-id", worldId);
        }

        // Reconnecting takes each player back into the world, which runs with the new config.
        foreach (GamePlayer player in new[] { alice, bob })
        {
            int entries = await player.WorldEntriesAsync();
            await player.ConnectionDialog(ConfigUpdateTitle).GetByRole(AriaRole.Button, new() { Name = "Reconnect", Exact = true }).ClickAsync();
            await Expect(player.Page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0, new() { Timeout = GamePlayer.ServerTimeoutMs });
            await player.WaitForRejoinAsync(worldId, entries);
        }
        await alice.WaitForNumberOnMapAsync(2);
        await bob.WaitForNumberOnMapAsync(2);

        // The belongings came home as the sessions ended, and went back in with the players, under a new custody token.
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds}");
        AdminApi.CustodyMirror again = await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId && m.Token != mirror.Token,
            "the mirror to name the world again, in a new custody");
        Assert.That(again.Items, Is.EqualTo(mirror.Items));
        Assert.That(await AdminApi.GetInventoryAtHomeAsync(aliceId), Is.Empty);
    }
}
