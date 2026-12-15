using Game.Logic;
using Microsoft.Playwright;
using WebClient.Components.Items;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the player's things at home, which the home screen shows under the clearing list (<c>HomeBelongingsView</c>):
/// <list type="bullet">
/// <item>what a new player's character starts wearing, slot by slot, with the picture of the character dressed in it;</item>
/// <item>a new player's starter items, in the inventory's order and with their counts;</item>
/// <item>items that reach home while the home screen shows: an operator's mail, which the player claims.</item>
/// </list>
/// Offline mode shows them too (<see cref="OfflineModeTests"/>).
/// Changing clothes at home is tested in <see cref="HomeWardrobeTests"/>.
/// The order of the items and of the clothes is unit-tested in <see cref="HomeInventoryTests"/> and <see cref="WardrobeContentsTests"/>.
/// Requires a running game server and web client: a hand-started pair, or the one run_e2e.py starts.
/// </summary>
[TestFixture]
public class HomeBelongingsViewTests : MultiplayerPageTest
{
    static readonly string Coin = E2EConfig.Currency;

    /// <summary>Produce that a new player doesn't have, so that a mail with it adds a slot.</summary>
    static readonly string NewProduce = E2EConfig.ProduceTypes.First(item => E2EConfig.StarterHeld(item) == 0);

    [Test]
    public async Task TheHomeScreen_ShowsTheStarterOutfitAndItems_AndAMailsItemsAsTheyArrive()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(ClientUrl());

        // A new player wears what the starter kit wears, and holds the rest of the kit, with the coins first.
        await alice.ExpectStarterOutfitAtHomeAsync();
        await alice.ExpectItemsAtHomeAsync(E2EConfig.InInventoryOrder(E2EConfig.StarterHeld));
        Assert.That(await alice.ItemAtHome(Coin).Locator(".item-icon").CountAsync(), Is.EqualTo(1), "the coins have their icon");
        await Expect(alice.ItemAtHome(Coin).Locator(".item-count")).ToHaveTextAsync(ItemCounts.Compact(E2EConfig.StarterCoins));
        await Expect(alice.ItemsAtHomeEmpty).ToHaveCountAsync(0);

        // An operator's mail reaches the player while the home screen shows, and the player claims it.
        // The inventory shows the mail's items as they arrive: more coins, and a slot for the new produce in its place in the order.
        string playerId = (await TestStateAsync(alice.Page))!.PlayerId!;
        await AdminApi.SendMailAsync(playerId, "A gift", "Something for your clearing.", (Coin, 25), (NewProduce, 3));
        await alice.Mail("A gift").GetByRole(AriaRole.Button, new() { Name = "Claim" }).ClickAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        Dictionary<string, int> claimed = new Dictionary<string, int> { [Coin] = 25, [NewProduce] = 3 };
        await alice.ExpectItemsAtHomeAsync(E2EConfig.InInventoryOrder(item => E2EConfig.StarterHeld(item) + claimed.GetValueOrDefault(item)));
    }
}
