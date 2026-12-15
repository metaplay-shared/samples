using Game.Logic;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for changing clothes at home, in the wardrobe on the home screen's card of the player's things
/// (<c>HomeBelongingsView</c>, <c>WardrobePanel</c>):
/// <list type="bullet">
/// <item>taking a garment off and putting another one on, with the slots, the clothes offered, the inventory and the picture of the
/// character following at once;</item>
/// <item>the character entering a clearing in the outfit changed at home, which the check-in carries there.</item>
/// </list>
/// Offline mode lets the player change clothes at home too (<see cref="OfflineModeTests"/>).
/// What the wardrobe shows is unit-tested in <see cref="WardrobeContentsTests"/>, and the rules of a change, its refusals included,
/// in the shared code's <c>AppearanceTests</c>.
/// Requires a running game server and web client.
/// <para>
/// The garments come from the config (<see cref="E2EConfig"/>): the starter kit's hat and top, and a top that the kit doesn't give,
/// which the page URL grants (<c>?grant=</c>).
/// </para>
/// </summary>
[TestFixture]
public class HomeWardrobeTests : GamePageTest
{
    static readonly string Hat      = E2EConfig.RequireStarterWorn(E2EConfig.HeadSlot);
    static readonly string Top      = E2EConfig.RequireStarterWorn(E2EConfig.TopSlot);
    static readonly string OtherTop = E2EConfig.GarmentTypes.FirstOrDefault(item => E2EConfig.SlotOf(item) == E2EConfig.TopSlot && E2EConfig.StarterCount(item) == 0)
        ?? throw new InvalidOperationException("The config has no top that the starter kit doesn't give, which the test puts on.");

    /// <summary>
    /// What the character wears after the test's changes, from head to feet: no hat, the other top, and the starter kit's garments in
    /// the other slots.
    /// </summary>
    static readonly IReadOnlyList<string?> Changed = E2EConfig.ClothingSlotsInOrder
        .Select(slot => slot == E2EConfig.HeadSlot ? null : slot == E2EConfig.TopSlot ? OtherTop : E2EConfig.StarterWorn(slot))
        .ToList();

    [Test]
    public async Task ChangingClothesAtHome_ShowsAtOnce_AndTheCharacterEntersAClearingInIt()
    {
        GamePlayer alice = new GamePlayer(Page);
        await alice.OpenAsync(ClientUrl(query: $"grant={OtherTop}:1"));
        await alice.ExpectStarterOutfitAtHomeAsync();
        await Expect(alice.GarmentAtHome(OtherTop)).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });

        await alice.TakeOffAtHomeAsync(E2EConfig.DisplayName(Hat));
        await alice.WearAtHomeAsync(E2EConfig.DisplayName(OtherTop));

        // The slots and the picture show the new outfit.
        // The garments taken off are in the inventory, and offered to wear; the one put on is neither.
        await alice.ExpectOutfitAtHomeAsync(Changed);
        await Expect(alice.GarmentAtHome(Hat)).ToBeVisibleAsync();
        await Expect(alice.GarmentAtHome(Top)).ToBeVisibleAsync();
        await Expect(alice.GarmentAtHome(OtherTop)).ToHaveCountAsync(0);
        await Expect(alice.ItemAtHome(Hat)).ToBeVisibleAsync();
        await Expect(alice.ItemAtHome(Top)).ToBeVisibleAsync();
        await Expect(alice.ItemAtHome(OtherTop)).ToHaveCountAsync(0);
        // The client ran the changes at once, so no slot shows as changing, and no change was refused.
        await Expect(alice.ThingsAtHome.Locator("[data-testid='wardrobe-slot'][data-pending='true']")).ToHaveCountAsync(0);
        await Expect(alice.WardrobeNoteAtHome).ToBeEmptyAsync();

        // In a clearing, the character arrives wearing the outfit changed at home, and the wardrobe there has it.
        await alice.CreateWorldAsync();
        string drawn = GamePlayer.OutfitKey(Changed);
        await alice.WaitForCharactersAsync(seen => seen.Any(c => c.Local && c.Outfit == drawn), "her own character in the outfit changed at home");
        await alice.OpenWardrobeAsync();
        await Expect(alice.WardrobeSlot(E2EConfig.HeadSlot)).ToHaveAttributeAsync("data-item-id", "");
        await Expect(alice.WardrobeSlot(E2EConfig.TopSlot)).ToHaveAttributeAsync("data-item-id", OtherTop);
        await Expect(alice.WardrobeGarment(Hat)).ToBeVisibleAsync();
        await Expect(alice.WardrobeGarment(Top)).ToBeVisibleAsync();
    }
}
