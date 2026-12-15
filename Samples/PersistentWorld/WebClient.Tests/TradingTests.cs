using System.Globalization;
using Metaplay.Core.Math;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using WebClient.Components;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for trading between two players, through the real client against a live server:
/// <list type="bullet">
/// <item>proposing a trade to the player alongside, accepting it, putting items and coins in, confirming, and the resolution that
/// swaps them;</item>
/// <item>a change of goods cancelling the other side's confirmation;</item>
/// <item>walking away cancelling the trade;</item>
/// <item>a trade whose items are gone failing, and exchanging nothing;</item>
/// <item>declining a proposal;</item>
/// <item>a proposal closing the sheet that is open over the other player's map, so that its prompt can be answered.</item>
/// </list>
/// Two players who arrive one after the other both stand on the spawn point, so they can trade at once.
/// Requires a running game server and web client.
/// </summary>
[TestFixture]
public class TradingTests : MultiplayerPageTest
{
    /// <summary>What the tests trade: the coin and two of the starter kit's seeds, and how many of each the starter kit holds.</summary>
    static readonly string Coin          = E2EConfig.Currency;
    static readonly string Seed          = E2EConfig.RequireStarterHeld(E2EConfig.StarterSeeds[0], 2);
    static readonly string OtherSeed     = E2EConfig.OtherStarterSeed(Seed);
    static readonly string SeedName      = E2EConfig.DisplayName(Seed);
    static readonly string OtherSeedName = E2EConfig.DisplayName(OtherSeed);
    static readonly int    StarterCoins  = E2EConfig.StarterCoins;
    static readonly int    StarterSeeds  = E2EConfig.StarterHeld(Seed);
    static readonly int    StarterOther  = E2EConfig.StarterHeld(OtherSeed);

    [Test]
    public async Task TwoPlayers_TradeItemsAndCoins()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, string bobName, _) = await TwoPlayersInAWorldAsync();
        await Trading.StartAsync(alice, bob, aliceName, bobName);

        await Trading.AddToGoodsAsync(alice, Seed, 2);
        await Trading.AddToGoodsAsync(alice, Coin, 5);
        await Trading.AddToGoodsAsync(bob, OtherSeed, 1);

        // Each player sees the other's goods as they are.
        await Trading.ExpectGoodsAsync(bob, theirs: true, Seed, 2);
        await Trading.ExpectGoodsAsync(bob, theirs: true, Coin, 5);
        await Trading.ExpectGoodsAsync(alice, theirs: true, OtherSeed, 1);

        await Trading.ConfirmAsync(alice);
        await Expect(Trading.TheirStatus(bob)).ToHaveTextAsync("Confirmed ✓", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Trading.MyStatus(bob)).ToHaveTextAsync("Not ready");
        await Trading.ConfirmAsync(bob, resolves: true);

        await Expect(Trading.Note(alice)).ToContainTextAsync("Trade complete", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Trading.Note(bob)).ToContainTextAsync("Trade complete", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Trading.Sheet(alice, bobName)).ToHaveCountAsync(0);

        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins - 5} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bob.Coins).ToHaveAccessibleNameAsync($"{StarterCoins + 5} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds - 2}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Slot(OtherSeed)).ToHaveAccessibleNameAsync($"{OtherSeedName}, {StarterOther + 1}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await bob.OpenInventoryAsync();
        await Expect(bob.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds + 2}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bob.Slot(OtherSeed)).ToHaveAccessibleNameAsync($"{OtherSeedName}, {StarterOther - 1}", new() { Timeout = GamePlayer.ServerTimeoutMs });
    }

    [Test]
    public async Task ChangingTheGoods_AfterTheOtherConfirmed_CancelsTheirConfirmation()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, string bobName, _) = await TwoPlayersInAWorldAsync();
        await Trading.StartAsync(alice, bob, aliceName, bobName);
        await Trading.AddToGoodsAsync(alice, Seed, 2);
        await Trading.ExpectGoodsAsync(bob, theirs: true, Seed, 2);

        await Trading.ConfirmAsync(bob);
        await Expect(Trading.TheirStatus(alice)).ToHaveTextAsync("Confirmed ✓", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // Alice changes her goods after Bob confirmed them: his confirmation no longer counts, and both are told.
        await Trading.AddToGoodsAsync(alice, Seed, 1);
        await Expect(Trading.TheirStatus(alice)).ToHaveTextAsync("Not ready", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Trading.SheetNote(alice)).ToHaveTextAsync($"Your goods changed — {bobName} needs to confirm again.");
        await Trading.ExpectGoodsAsync(bob, theirs: true, Seed, 1);
        await Expect(Trading.MyStatus(bob)).ToHaveTextAsync("Not ready");
        await Expect(Trading.SheetNote(bob)).ToHaveTextAsync($"{aliceName} changed their goods. Check them and confirm again.");

        // Confirm is held off for a moment after the change, and then Bob can confirm again.
        await Expect(Trading.ConfirmButton(bob)).ToBeEnabledAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Trading.ConfirmAsync(bob);
        await Expect(Trading.TheirStatus(alice)).ToHaveTextAsync("Confirmed ✓", new() { Timeout = GamePlayer.ServerTimeoutMs });
    }

    [Test]
    public async Task WalkingAway_CancelsTheTrade()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, string bobName, _) = await TwoPlayersInAWorldAsync();
        await Trading.StartAsync(alice, bob, aliceName, bobName);
        await Trading.AddToGoodsAsync(alice, Seed, 2);

        // With the sheet open, Bob walks off out of reach, to the north, where the tile is clear of the sheet over the map.
        E2EMap map = await bob.WorldMapAsync();
        IntVector2 away = map.OpenGroundNear(map.Spawn, 4, northOf: true);
        await bob.TapTileAsync(away);

        await Expect(Trading.Note(alice)).ToHaveTextAsync($"Trade cancelled — {bobName} walked away.", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Trading.Note(bob)).ToHaveTextAsync("Trade cancelled — you walked away.", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Trading.Sheet(alice, bobName)).ToHaveCountAsync(0);
        await Expect(Trading.Sheet(bob, aliceName)).ToHaveCountAsync(0);

        // Nothing moved.
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins} coins");
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds}");
    }

    [Test]
    public async Task ATrade_WhoseItemsAreGone_Fails_AndExchangesNothing()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, string bobName, _) = await TwoPlayersInAWorldAsync();
        await Trading.StartAsync(alice, bob, aliceName, bobName);
        await Trading.AddToGoodsAsync(alice, Seed, 2);
        await Trading.AddToGoodsAsync(bob, OtherSeed, 1);
        await Trading.ExpectGoodsAsync(alice, theirs: true, OtherSeed, 1);
        await Trading.ConfirmAsync(alice);

        // Alice drops most of her goods after confirming, so she no longer has them when Bob's confirmation resolves the trade.
        // The trade sheet covers the bottom bar, so she opens her inventory from the keyboard.
        await alice.OpenInventoryFromKeyboardAsync();
        await alice.DropAsync(Seed, StarterSeeds - 1);
        await Expect(Trading.TheirStatus(bob)).ToHaveTextAsync("Confirmed ✓", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Trading.ConfirmAsync(bob, resolves: true);

        await Expect(Trading.Note(alice)).ToContainTextAsync("didn't go through", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Trading.Note(bob)).ToContainTextAsync($"{aliceName} no longer had all of their goods", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // Nothing changed hands: Bob keeps his seeds, and Alice what she had left.
        await bob.OpenInventoryAsync();
        await Expect(bob.Slot(OtherSeed)).ToHaveAccessibleNameAsync($"{OtherSeedName}, {StarterOther}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bob.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds}");
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, 1");
        await Expect(alice.Slot(OtherSeed)).ToHaveAccessibleNameAsync($"{OtherSeedName}, {StarterOther}");
    }

    [Test]
    public async Task DecliningAProposal_TellsTheProposer()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, string bobName, _) = await TwoPlayersInAWorldAsync();
        await Trading.ProposeButton(alice, bobName).ClickAsync();
        await Expect(Trading.Waiting(alice)).ToContainTextAsync($"Waiting for {bobName}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Trading.Prompt(bob)).ToContainTextAsync($"{aliceName} wants to trade", new() { Timeout = GamePlayer.ServerTimeoutMs });

        await Trading.Prompt(bob).GetByRole(AriaRole.Button, new() { Name = "Decline", Exact = true }).ClickAsync();
        await Expect(Trading.Note(alice)).ToHaveTextAsync($"{bobName} declined the trade.", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Trading.Waiting(alice)).ToHaveCountAsync(0);
        await Expect(Trading.ProposeButton(alice, bobName)).ToBeVisibleAsync();
    }

    [Test]
    public async Task AProposal_ClosesTheSheetOpenOverTheMap_SoItCanBeAnswered()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, string bobName, _) = await TwoPlayersInAWorldAsync();

        // Bob has his wardrobe open, which covers the lane over the bottom bar where the prompt shows.
        // So the prompt closes the wardrobe.
        await bob.OpenWardrobeAsync();
        await Expect(Trading.ProposeButton(alice, bobName)).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Trading.ProposeButton(alice, bobName).ClickAsync();
        await Expect(Trading.Prompt(bob)).ToContainTextAsync($"{aliceName} wants to trade", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bob.WardrobeSheet).ToHaveCountAsync(0);

        await Trading.Prompt(bob).GetByRole(AriaRole.Button, new() { Name = "Accept", Exact = true }).ClickAsync();
        await Expect(Trading.Sheet(bob, aliceName)).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
    }
}

/// <summary>What a player sees and does while trading, for the tests that trade.</summary>
internal static class Trading
{
    public static ILocator ProposeButton(GamePlayer player, string otherName) =>
        player.Page.GetByRole(AriaRole.Button, new() { Name = $"Trade with {otherName}", Exact = true });

    public static ILocator Prompt(GamePlayer player)  => player.Page.GetByTestId("trade-prompt");
    public static ILocator Waiting(GamePlayer player) => player.Page.GetByTestId("trade-waiting");
    public static ILocator Note(GamePlayer player)    => player.NotesFrom(MapNoteSource.Trade).Last;

    public static ILocator Sheet(GamePlayer player, string otherName) =>
        player.Page.GetByRole(AriaRole.Dialog, new() { Name = $"Trading with {otherName}", Exact = true });

    public static ILocator MyStatus(GamePlayer player)      => player.Page.GetByTestId("trade-my-status");
    public static ILocator TheirStatus(GamePlayer player)   => player.Page.GetByTestId("trade-their-status");
    public static ILocator SheetNote(GamePlayer player)     => player.Page.GetByTestId("trade-sheet-note");
    public static ILocator ConfirmButton(GamePlayer player) => player.Page.GetByTestId("trade-confirm");

    /// <summary>One item in one side's goods.</summary>
    public static ILocator GoodsSlot(GamePlayer player, bool theirs, string itemId) =>
        player.Page.Locator($"[data-testid='{(theirs ? "trade-their-goods" : "trade-my-goods")}'] [data-testid='trade-goods-slot'][data-item-id='{itemId}']");

    /// <summary>
    /// The proposer proposes a trade to the partner from the pill, and the partner accepts from their prompt.
    /// Then both have the trade sheet open.
    /// </summary>
    public static async Task StartAsync(GamePlayer proposer, GamePlayer partner, string proposerName, string partnerName)
    {
        await Expect(ProposeButton(proposer, partnerName)).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await ProposeButton(proposer, partnerName).ClickAsync();
        await Expect(Prompt(partner)).ToContainTextAsync($"{proposerName} wants to trade", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Prompt(partner).GetByRole(AriaRole.Button, new() { Name = "Accept", Exact = true }).ClickAsync();
        await Expect(Sheet(proposer, partnerName)).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(Sheet(partner, proposerName)).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
    }

    /// <summary>Put <paramref name="count"/> of the item type in the player's goods, and wait until the world has it there.</summary>
    public static async Task AddToGoodsAsync(GamePlayer player, string itemId, int count)
    {
        ILocator add = player.Page.GetByTestId("trade-add");
        if (await add.GetAttributeAsync("aria-expanded") != "true")
            await add.ClickAsync();
        await player.Page.Locator($"[data-testid='trade-inventory-slot'][data-item-id='{itemId}']").ClickAsync();
        ILocator quantity = player.Page.GetByRole(AriaRole.Spinbutton, new() { Name = "How many to add" });
        if (await quantity.CountAsync() > 0)
        {
            await quantity.FillAsync(count.ToString(CultureInfo.InvariantCulture));
            await quantity.PressAsync("Tab");
        }
        else
            Assert.That(count, Is.EqualTo(1), "a single item has no quantity to choose");
        await player.Page.GetByTestId("trade-add-item").ClickAsync();
        await ExpectGoodsAsync(player, theirs: false, itemId, count);
    }

    /// <summary>Wait until one side's goods, as the player sees them, have <paramref name="count"/> of the item type.</summary>
    public static Task ExpectGoodsAsync(GamePlayer player, bool theirs, string itemId, int count) =>
        Expect(GoodsSlot(player, theirs, itemId)).ToHaveAttributeAsync("data-count", count.ToString(CultureInfo.InvariantCulture), new() { Timeout = GamePlayer.ServerTimeoutMs });

    /// <summary>
    /// Press Confirm once it is enabled (it is held off for a moment after each change), and wait until the world has the confirmation.
    /// </summary>
    /// <param name="resolves">
    /// True when the other side has confirmed already.
    /// Then this confirmation resolves the trade, and the sheet soon goes, so nothing is waited for.
    /// </param>
    public static async Task ConfirmAsync(GamePlayer player, bool resolves = false)
    {
        await Expect(ConfirmButton(player)).ToBeEnabledAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await ConfirmButton(player).ClickAsync();
        if (!resolves)
            await Expect(MyStatus(player)).ToHaveTextAsync("Confirmed ✓", new() { Timeout = GamePlayer.ServerTimeoutMs });
    }
}
