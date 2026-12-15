using Game.Logic;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the wardrobe, through the real client against a live server:
/// <list type="bullet">
/// <item>a new player starting out in the starter kit's clothes;</item>
/// <item>taking a garment off and putting it on again from the wardrobe sheet, and another player seeing each change on the map
/// straight away;</item>
/// <item>an outfit changed before a join being what other players see after it;</item>
/// <item>worn clothes staying out of the trade picker.</item>
/// </list>
/// What each character wears is read from the map's data-characters (<see cref="GamePlayer.SeenCharacter.Outfit"/>).
/// Requires a running game server and web client.
/// <para>
/// A new player starts dressed in what the starter kit (<c>GameConfigSource/StarterKit.csv</c>) wears, which the tests read from the
/// config (<see cref="E2EConfig"/>) rather than restate.
/// The tests dress and undress with the kit's hat and bottom garment, so the kit must have both.
/// </para>
/// </summary>
[TestFixture]
public class WardrobeTests : MultiplayerPageTest
{
    /// <summary>
    /// What a new player wears in each slot, in the order of <see cref="E2EConfig.ClothingSlotsInOrder"/>, or null where they wear
    /// nothing.
    /// </summary>
    static readonly string?[] Worn = E2EConfig.ClothingSlotsInOrder.Select(E2EConfig.StarterWorn).ToArray();

    static readonly string Hat        = E2EConfig.RequireStarterWorn(E2EConfig.HeadSlot);
    static readonly string HatName    = E2EConfig.DisplayName(Hat);
    static readonly string Bottom     = E2EConfig.RequireStarterWorn(E2EConfig.BottomSlot);
    static readonly string BottomName = E2EConfig.DisplayName(Bottom);

    static readonly string StarterOutfit = OutfitWithout(null);
    static readonly string Hatless       = OutfitWithout(E2EConfig.HeadSlot);

    /// <summary>The starter outfit as <see cref="GamePlayer.SeenCharacter.Outfit"/> writes it, with nothing in <paramref name="emptySlot"/>.</summary>
    static string OutfitWithout(string? emptySlot)
        => GamePlayer.OutfitKey(E2EConfig.ClothingSlotsInOrder.Select((slot, index) => slot == emptySlot ? null : Worn[index]).ToList());

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    [Test]
    public async Task ANewPlayer_StartsWearingTheStarterClothes_NotHoldingThem()
    {
        GamePlayer alice = FirstPlayer;
        string aliceName = await alice.OpenAsync(ClientUrl());
        await alice.CreateWorldAsync();

        await alice.WaitForCharactersAsync(seen => seen.Any(c => c.Local && c.Outfit == StarterOutfit), "the player's own character in the starter clothes");

        await alice.OpenWardrobeAsync();
        for (int index = 0; index < Worn.Length; index++)
            await Expect(alice.WardrobeSlot(E2EConfig.ClothingSlotsInOrder[index])).ToHaveAttributeAsync("data-item-id", Worn[index] ?? "");
        // The wardrobe offers clothes to put on only if the starter kit's inventory holds some, besides what the kit wears.
        bool holdsOtherClothes = E2EConfig.GarmentTypes.Any(item => E2EConfig.StarterHeld(item) > 0);
        await Expect(alice.Page.GetByTestId("wardrobe-empty")).ToHaveCountAsync(holdsOtherClothes ? 0 : 1);
        await Expect(alice.WardrobePreview).ToHaveAttributeAsync("data-drawn", StarterOutfit);
        await Expect(alice.WardrobePreview).ToHaveAccessibleNameAsync($"Your character, wearing {string.Join(", ", Worn.OfType<string>().Select(E2EConfig.DisplayName))}");

        // The wardrobe sheet covers the bottom bar, and closing it uncovers the bar again.
        // The worn clothes aren't in the inventory.
        await alice.CloseWardrobeAsync();
        await alice.OpenInventoryAsync();
        foreach (string garment in Worn.OfType<string>().Where(garment => E2EConfig.StarterHeld(garment) == 0))
            await Expect(alice.Slot(garment)).ToHaveCountAsync(0);
        await Expect(alice.Slot(E2EConfig.StarterSeeds[0])).ToBeVisibleAsync();
        Assert.That(aliceName, Is.Not.Empty);
    }

    [Test]
    public async Task TakingOffAndPuttingOn_ShowsForTheOtherPlayerRightAway()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();
        await bob.WaitForCharactersAsync(seen => seen.Any(c => c.Name == aliceName && c.Outfit == StarterOutfit), $"{aliceName} in the starter clothes");

        await alice.OpenWardrobeAsync();
        await alice.Page.GetByRole(AriaRole.Button, new() { Name = $"Take off {HatName}", Exact = true }).ClickAsync();

        // Her own wardrobe and map show the change at once.
        // The hat is back in her inventory, offered to wear again.
        await Expect(alice.WardrobeSlot(E2EConfig.HeadSlot)).ToHaveAttributeAsync("data-item-id", "");
        await Expect(alice.WardrobeGarment(Hat)).ToBeVisibleAsync();
        await Expect(alice.WardrobePreview).ToHaveAttributeAsync("data-drawn", Hatless);
        await alice.WaitForCharactersAsync(seen => seen.Any(c => c.Local && c.Outfit == Hatless), "her own character without the hat");
        await bob.WaitForCharactersAsync(seen => seen.Any(c => c.Name == aliceName && c.Outfit == Hatless), $"{aliceName} without the hat, on Bob's map");

        await alice.Page.GetByRole(AriaRole.Button, new() { Name = $"Wear {HatName}", Exact = true }).ClickAsync();

        await Expect(alice.WardrobeSlot(E2EConfig.HeadSlot)).ToHaveAttributeAsync("data-item-id", Hat);
        await Expect(alice.WardrobeGarment(Hat)).ToHaveCountAsync(0);
        await bob.WaitForCharactersAsync(seen => seen.Any(c => c.Name == aliceName && c.Outfit == StarterOutfit), $"{aliceName} in her hat again, on Bob's map");

        // Escape closes the sheet.
        await alice.WardrobeSheet.PressAsync("Escape");
        await Expect(alice.WardrobeSheet).ToHaveCountAsync(0);
    }

    [Test]
    public async Task AnOutfitChangedBeforeJoining_IsWhatOthersSee()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();
        string worldId = await alice.CurrentWorldIdAsync();

        // Alice takes off her bottom garment, leaves, and comes back.
        // The world gets her outfit with her join.
        await alice.OpenWardrobeAsync();
        await alice.Page.GetByRole(AriaRole.Button, new() { Name = $"Take off {BottomName}", Exact = true }).ClickAsync();
        await Expect(alice.WardrobeSlot(E2EConfig.BottomSlot)).ToHaveAttributeAsync("data-item-id", "");
        await alice.CloseWardrobeAsync();
        await alice.LeaveButton.ClickAsync();
        await bob.WaitForOnMapAsync(aliceName, count: 0);

        await alice.JoinWorldAsync(worldId);
        string withoutBottom = OutfitWithout(E2EConfig.BottomSlot);
        await bob.WaitForCharactersAsync(seen => seen.Any(c => c.Name == aliceName && c.Outfit == withoutBottom), $"{aliceName} back, without {BottomName}");
        await alice.WaitForCharactersAsync(seen => seen.Any(c => c.Local && c.Outfit == withoutBottom), $"her own character without {BottomName}");
    }

    [Test]
    public async Task WornClothes_AreNotOfferedInTheTradePicker_UntilTakenOff()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, string bobName, _) = await TwoPlayersInAWorldAsync();
        await Trading.StartAsync(alice, bob, aliceName, bobName);

        ILocator add            = alice.Page.GetByTestId("trade-add");
        ILocator inventorySlot  = alice.Page.Locator("[data-testid='trade-inventory-slot']");
        ILocator hatInInventory = alice.Page.Locator($"[data-testid='trade-inventory-slot'][data-item-id='{Hat}']");
        await add.ClickAsync();
        await Expect(alice.Page.Locator($"[data-testid='trade-inventory-slot'][data-item-id='{E2EConfig.StarterSeeds[0]}']")).ToBeVisibleAsync();
        await Expect(hatInInventory).ToHaveCountAsync(0);
        await Expect(alice.Page.Locator($"[data-testid='trade-inventory-slot'][data-item-id='{Bottom}']")).ToHaveCountAsync(0);
        Assert.That(await inventorySlot.CountAsync(), Is.GreaterThan(0));

        // Once taken off, the hat is in the inventory, and so it is offered for trade.
        // The trade sheet covers the bottom bar, including the Wardrobe button, so Alice takes the hat off between trades.
        // She cancels this trade, and Bob proposes the next one, because her own proposal to him again would have to wait out the
        // cooldown of a cancelled trade.
        await alice.Page.GetByTestId("trade-cancel").ClickAsync();
        await Expect(Trading.Sheet(alice, bobName)).ToHaveCountAsync(0, new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.TakeOffAsync(HatName);
        await Trading.StartAsync(bob, alice, bobName, aliceName);
        await add.ClickAsync();
        await Expect(hatInInventory).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
    }
}
