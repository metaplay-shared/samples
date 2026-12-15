using Metaplay.Core.Math;
using Microsoft.Playwright;
using System.Text.RegularExpressions;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for buried treasure, through the real server:
/// <list type="bullet">
/// <item>the Dig button without a shovel, and on an allotment, which can't be dug;</item>
/// <item>a treasure that an operator buries with the admin API, rather than the timer, being hinted, dug for in the wrong place, and
/// then dug up in the right one.
/// Its contents reach the finder's inventory, a line in the chat says who found it (in the admin API's view of the chat too), and
/// the hint goes away.</item>
/// </list>
/// The treasure's tile and contents come from the admin API, and the player's inventory before and after from the player's model,
/// so nothing depends on the config's values.
/// The shovel, which is the config's <c>ShovelItem</c>, is given with the development hook <c>?grant=</c>.
/// Requires a running game server and web client.
/// </summary>
[TestFixture]
public class TreasureTests : MultiplayerPageTest
{
    private static readonly string BaseUrl   = ClientUrl();
    private static readonly string ShovelUrl = ClientUrl(query: $"grant={E2EConfig.Shovel}:1");

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    static ILocator DigButton(GamePlayer player) => player.Page.GetByTestId("dig-button");
    static ILocator Hint(GamePlayer player)      => player.Page.GetByTestId("treasure-hint");
    static ILocator DigReason(GamePlayer player) => player.Page.GetByTestId("dig-button-reason");

    /// <summary>Dig where the player stands, once the button is ready, and wait for the cooldown to have started.</summary>
    async Task DigAsync(GamePlayer player)
    {
        await Expect(DigButton(player)).ToHaveAttributeAsync("data-state", "ready", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(DigButton(player)).ToHaveAccessibleNameAsync("Dig");
        await DigButton(player).ClickAsync();
        await Expect(DigButton(player)).ToHaveAttributeAsync("data-state", "cooldown");
        await Expect(DigButton(player)).ToBeDisabledAsync();
        await Expect(DigButton(player)).ToHaveAccessibleNameAsync(new Regex(@"^Dig, in \d+ s$"));
        await Expect(DigReason(player)).ToHaveTextAsync(new Regex(@"^in \d+ s$"));
    }

    [Test]
    public async Task WithoutAShovel_TheDigButtonSaysDig_AndThatAShovelIsNeeded()
    {
        GamePlayer player = FirstPlayer;
        await player.OpenAsync(BaseUrl);
        await player.CreateWorldAsync();

        await Expect(DigButton(player)).ToBeVisibleAsync();
        await Expect(DigButton(player)).ToBeDisabledAsync();
        await Expect(DigButton(player)).ToHaveAccessibleNameAsync("Dig, you need a shovel");
        await Expect(DigButton(player)).ToContainTextAsync("Dig");
        await Expect(DigReason(player)).ToHaveTextAsync("You need a shovel");
        await Expect(Hint(player)).ToHaveCountAsync(0, new() { Timeout = 1000 });
    }

    [Test]
    public async Task OnAnAllotment_TheDigButtonSaysThatDiggingIsntAllowedThere()
    {
        GamePlayer player = FirstPlayer;
        await player.OpenAsync(ShovelUrl);
        await player.CreateWorldAsync();
        await Expect(DigButton(player)).ToHaveAttributeAsync("data-state", "ready", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // The nearest allotment is vacant in a new world, and a vacant allotment can't be dug either.
        await player.WalkToAllotmentAsync();
        await Expect(DigButton(player)).ToHaveAttributeAsync("data-state", "cant-dig-here");
        await Expect(DigButton(player)).ToBeDisabledAsync();
        await Expect(DigButton(player)).ToHaveAccessibleNameAsync("Dig, not on an allotment");
        await Expect(DigReason(player)).ToHaveTextAsync("Not on an allotment");

        // On the open ground beside it, the player can dig again.
        await player.WalkToAllotmentAsync(beside: true);
        await Expect(DigButton(player)).ToHaveAttributeAsync("data-state", "ready");
        await Expect(DigReason(player)).ToHaveCountAsync(0);
    }

    [Test]
    public async Task ABuriedTreasure_IsHinted_ThenDugUpInTheRightPlace_AndGoesToTheFinder()
    {
        GamePlayer player = FirstPlayer;
        string     name   = await player.OpenAsync(ShovelUrl);
        string     worldId = await player.CreateWorldAsync();
        string     playerId = await player.OwnIdAsync();
        GamePlayer.SeenCharacter me = await player.OnMapAsync(name);
        await Expect(DigButton(player)).ToHaveAttributeAsync("data-state", "ready", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // An operator buries a treasure, as near the player as the map allows.
        // Only the admin API is told where.
        TreasureAdminApi.Treasure treasure = await TreasureAdminApi.BuryAsync(worldId, new TreasureAdminApi.Tile(me.X, me.Y));
        Assert.That(treasure.IsBuried, Is.True);
        Assert.That(treasure.Tile, Is.Not.Null);
        (int X, int Y) spot = (treasure.Tile!.X, treasure.Tile.Y);
        Assert.That(spot, Is.Not.EqualTo((me.X, me.Y)), "a treasure is never buried where someone stands");
        Assert.That(treasure.Contents, Is.Not.Empty);

        await Expect(Hint(player)).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Hint(player)).ToContainTextAsync($"They say there's a treasure buried {treasure.HintText} in the ");
        await Expect(Hint(player)).ToContainTextAsync(" part of the clearing");

        // Dig in the wrong place: where the player stands.
        await DigAsync(player);
        await Expect(player.ItemNote).ToHaveTextAsync("Nothing here.", new() { Timeout = GamePlayer.ServerTimeoutMs });
        Assert.That((await AdminApi.GetWorldAsync(worldId)).Treasure.IsBuried, Is.True, "a miss leaves the treasure where it is");

        // Dig in the right place.
        // The player's belongings in custody are what the player's mirror showed at the check-in, shovel included.
        await player.WalkFarAsync(new IntVector2(spot.X, spot.Y));
        Dictionary<string, int> before = (await AdminApi.GetCustodyMirrorAsync(playerId)).Items;
        await DigAsync(player);

        // The finder is told what was in the treasure.
        // The contents are now in the finder's inventory in custody, and go home with them when they leave.
        await Expect(player.ItemNote).ToContainTextAsync("Found in the treasure", new() { Timeout = GamePlayer.ServerTimeoutMs });
        foreach (TreasureAdminApi.ContentItem item in treasure.Contents)
            await Expect(player.ItemNote).ToContainTextAsync($"{item.Name} ×{item.Count}");
        await Expect(Hint(player)).ToHaveCountAsync(0, new() { Timeout = GamePlayer.ServerTimeoutMs });

        await player.OpenChatAsync();
        await Expect(player.Page.Locator("[data-testid='chat-message'][data-system='true']")).ToHaveTextAsync($"{name} found the treasure!");
        await player.CloseChatAsync();

        // The operators' view of the chat has it as a line the world said itself, with no sender.
        ChatAdminApi.Message line = (await AdminApi.GetWorldAsync(worldId)).Chat.Messages.Last();
        Assert.That((line.IsSystemLine, line.SenderId, line.SenderName, line.Text), Is.EqualTo((true, (string?)null, (string?)null, $"{name} found the treasure!")));

        TreasureAdminApi.Treasure after = (await AdminApi.GetWorldAsync(worldId)).Treasure;
        Assert.That(after.IsBuried, Is.False);
        Assert.That(after.NextBurialAt, Is.Not.Null, "the timer for the next one has started");

        await player.LeaveWorldAsync();
        Dictionary<string, int> home = (await AdminApi.WaitForHomeAsync(playerId, GamePlayer.ServerTimeoutMs)).Inventory;
        foreach (TreasureAdminApi.ContentItem item in treasure.Contents)
            Assert.That(home.GetValueOrDefault(item.ItemId), Is.EqualTo(before.GetValueOrDefault(item.ItemId) + item.Count), item.ItemId);
    }
}
