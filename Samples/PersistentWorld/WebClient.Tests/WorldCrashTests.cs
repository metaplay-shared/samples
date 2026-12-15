using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E test of a world that stops while a player is in it.
/// The world's actor crashes, with no final save, through the admin API's development hook (<see cref="AdminApi.CrashWorldAsync"/>).
/// <list type="number">
/// <item>The player's session loses the world, and the SDK ends the session with an internal error.
/// That is the default of <c>EntityChannelManager.OnSubscriptionTerminated</c>, which the game keeps, so a session never stays in a
/// world that has restarted.</item>
/// <item>The client shows the connection dialog over the world, which stays on screen as it was.
/// The client waits for the player, because the SDK doesn't recommend reconnecting after an internal error.</item>
/// <item>Reconnecting starts a new session.
/// The new session starts outside any world, with the player's belongings still in the world, and takes the player back into that
/// world, because the player's last session ended there.</item>
/// <item>The client shows the rejoin state, naming the world.
/// Meanwhile, the new session's start wakes the world, which starts from its last save, finds nobody in it, and checks out
/// everything it had in custody.</item>
/// <item>Once the belongings are home, as the world saved them, the client joins the world again, and the belongings go back in with
/// the player.</item>
/// </list>
/// </summary>
[TestFixture]
public class WorldCrashTests : MultiplayerPageTest
{
    private static readonly string BaseUrl = ClientUrl();

    /// <summary>
    /// A seed type that a new player holds, how many of it they hold, and the coins they start with (see <see cref="E2EConfig"/>).
    /// </summary>
    static readonly string Seed         = E2EConfig.RequireStarterHeld(E2EConfig.StarterSeeds[0], 1);
    static readonly int    StarterSeeds = E2EConfig.StarterHeld(Seed);
    static readonly string SeedName     = E2EConfig.DisplayName(Seed);
    static readonly int    StarterCoins = E2EConfig.StarterCoins;

    /// <summary>
    /// How long the test watches for a reconnect that the client makes on its own.
    /// Such a reconnect would come a second after the loss (<c>MetaplayClientServiceBase.AutoReconnectDelayMs</c>), so this waits three
    /// times as long.
    /// </summary>
    static readonly TimeSpan NoReconnectWait = TimeSpan.FromSeconds(3);

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    [Test]
    public async Task AWorldCrashing_EndsThePlayersSession_AndReconnecting_TakesThePlayerBackIn_WithTheBelongingsAsSaved()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        string worldId = await alice.CreateWorldAsync();
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        string worldName = (await alice.WorldName.TextContentAsync())!.Trim();
        string aliceId   = await alice.OwnIdAsync();

        // The world has Alice's belongings in custody, and has saved them.
        // The mirror, which follows the world's saves, names the world, and nothing is at home.
        AdminApi.CustodyMirror mirror = await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId, "the mirror to name the world");
        Assert.That(mirror.Items.GetValueOrDefault(Seed), Is.EqualTo(StarterSeeds));
        Assert.That(await AdminApi.GetInventoryAtHomeAsync(aliceId), Is.Empty);

        await alice.RecordScreensAsync();
        Assert.That(await AdminApi.CrashWorldAsync(worldId), Is.EqualTo(new AdminApi.CrashedWorld(NumPlayers: 1, NumInCustody: 1)));

        // The session ends.
        // The dialog says so over the world, which stays on screen, and the client doesn't reconnect by itself.
        ILocator lost = alice.ConnectionDialog("Disconnected");
        await Expect(lost).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(lost).ToHaveAccessibleDescriptionAsync(new Regex("internal error"));
        await Expect(alice.WorldView).ToHaveAttributeAsync("data-world-id", worldId);
        int logins = (await TestStateAsync(alice.Page))!.TotalLogins!.Value;
        await Task.Delay(NoReconnectWait);
        await Expect(lost).ToBeVisibleAsync();
        Assert.That((await TestStateAsync(alice.Page))!.TotalLogins, Is.EqualTo(logins), "the client reconnected by itself");

        // Reconnecting starts a new session, which takes Alice back into the world.
        // She sees the rejoin state, naming the world, until she is in it again, and never the home view.
        int entries = await alice.WorldEntriesAsync();
        await lost.GetByRole(AriaRole.Button, new() { Name = "Reconnect", Exact = true }).ClickAsync();
        await Expect(alice.Page.GetByRole(AriaRole.Alertdialog)).ToHaveCountAsync(0, new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.WaitForRejoinAsync(worldId, entries);
        Assert.That((await TestStateAsync(alice.Page))!.TotalLogins, Is.EqualTo(logins + 1), "one new session");
        string[] seen = await alice.ScreensSeenAsync();
        Assert.That(seen.First(), Is.EqualTo("World|"), string.Join(", ", seen));
        Assert.That(seen.Last(), Is.EqualTo("World|"), string.Join(", ", seen));
        Assert.That(seen.Skip(1).SkipLast(1), Is.Not.Empty.And.All.EqualTo($"Rejoining|Rejoining {worldName}…"), string.Join(", ", seen));

        // The world started again from its last save, and gave back what it had in custody as of that save.
        // The belongings came home and went back in with Alice: the world has them in custody under a new custody token, with the same
        // items, and nothing is left at home.
        await alice.WaitForInventoryInCustodyAsync(StarterCoins);
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds}");
        AdminApi.CustodyMirror again = await AdminApi.WaitForMirrorAsync(aliceId, m => m.WorldId == worldId && m.Token != mirror.Token,
            "the mirror to name the world again, in a new custody");
        Assert.That(again.Items, Is.EqualTo(mirror.Items));
        Assert.That(await AdminApi.GetInventoryAtHomeAsync(aliceId), Is.Empty);
    }
}
