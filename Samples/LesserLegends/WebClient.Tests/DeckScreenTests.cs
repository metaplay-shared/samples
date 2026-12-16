using System.Text.RegularExpressions;
using Microsoft.Playwright;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// The loadout screen (DeckScreen.razor), for Thessa. The card ids are Thessa's in <c>GameConfigSource/Cards.csv</c>: her
/// starting deck is ic1 to ic7, ic8 to ic10 are in the tray from level 1, ic11 unlocks at level 2 and ic12 at level 4,
/// and ic1a and ic3a are level 1 upgrades of ic1 and ic3. A new player's heroes are at level 1 with no upgrade points or
/// gold.
/// </summary>
[TestFixture]
public class DeckScreenTests : LegendsPageTest
{
    async Task OpenThessasDeckAsync()
    {
        TestState state = await OpenHomeAsync(Page);
        if (state.Hero != "thessa")
        {
            await Page.GetByTestId("hero-thessa").ClickAsync();
            await ExpectTestStateAsync(Page, s => s.Hero == "thessa", "Thessa selected");
        }
        await Page.GetByTestId("open-deck").ClickAsync();
        await ExpectTestStateAsync(Page, s => s.Screen == "deck", "the deck screen");
    }

    ILocator DeckCards => Page.GetByTestId("deck-row").Locator("[data-testid^='deck-card-']");

    /// <summary>The ids of the deck's cards, in order.</summary>
    async Task<string[]> ReadDeckAsync()
        => await ReadPageAsync<string[]>(Page,
            "() => [...document.querySelectorAll(\"[data-testid='deck-row'] [data-testid^='deck-card-']\")].map(card => card.dataset.testid.slice('deck-card-'.length))");

    [Test]
    public async Task ShowsDeckTrayAndLockedCards()
    {
        await OpenThessasDeckAsync();

        await Expect(DeckCards).ToHaveCountAsync(7);
        await Expect(Page.Locator("[data-testid^='pool-card-']")).ToHaveCountAsync(7);
        await Expect(Page.GetByTestId("lock-ic11")).ToHaveTextAsync("Level 2");
        await Expect(Page.GetByTestId("lock-ic12")).ToHaveTextAsync("Level 4");
        // The profile counts the starting deck's cards by their steps: all but Bronze Thunder move, and every one attacks
        // but No Wall Holds.
        await Expect(Page.GetByTestId("profile-attack")).ToHaveTextAsync("6");
        // The inspector opens on the first card of the deck, with its upgrade path.
        await Expect(Page.GetByTestId("detail-card")).ToContainTextAsync("Clear the Square");
        await Expect(Page.GetByTestId("path-ic1a")).ToBeVisibleAsync();
        await ExpectScreenFitsAsync(Page, "deck-back", "deck-points", "deck-card-ic1", "deck-card-ic7", "tab-deck", "tab-deeds");

        await Page.GetByTestId("deck-back").ClickAsync();
        await ExpectTestStateAsync(Page, s => s.Screen == "home", "the home screen");
    }

    [Test]
    public async Task DraggingATrayCardOntoTheDeck_TradesTheirPlaces()
    {
        await OpenThessasDeckAsync();

        // Swing the Gate (ic8) dropped on No Wall Holds (ic2) takes its place in the deck.
        await Page.GetByTestId("pool-card-ic8").DragToAsync(Page.GetByTestId("deck-card-ic2"));
        await Expect(Page.GetByTestId("deck-card-ic8")).ToBeVisibleAsync();
        Assert.That(await ReadDeckAsync(), Is.EqualTo(new[] { "ic1", "ic8", "ic3", "ic4", "ic5", "ic6", "ic7" }));
        await Expect(Page.GetByTestId("pool-card-ic2")).ToBeVisibleAsync();

        // Two deck cards dragged onto each other change places.
        await Page.GetByTestId("deck-card-ic1").DragToAsync(Page.GetByTestId("deck-card-ic7"));
        await Expect(DeckCards.First).ToHaveAttributeAsync("data-testid", "deck-card-ic7");
        Assert.That(await ReadDeckAsync(), Is.EqualTo(new[] { "ic7", "ic8", "ic3", "ic4", "ic5", "ic6", "ic1" }));

        // A locked card does not lift, and a drag that ends away from a card changes nothing.
        await Page.GetByTestId("pool-card-ic12").DragToAsync(Page.GetByTestId("deck-card-ic3"));
        await Page.GetByTestId("deck-card-ic3").DragToAsync(Page.GetByTestId("deck-points"));
        // A copy that is let go away from a card flies back to its slot, which then shows the card again.
        await Expect(Page.Locator("[data-lifted]")).ToHaveCountAsync(0);
        Assert.That(await ReadDeckAsync(), Is.EqualTo(new[] { "ic7", "ic8", "ic3", "ic4", "ic5", "ic6", "ic1" }));
        // The drag's release is not also a press: the inspector still shows the card picked before.
        await Expect(Page.GetByTestId("detail-card")).ToContainTextAsync("Clear the Square");
    }

    [Test]
    public async Task SwapByPresses_PicksTheCardToTradeWith()
    {
        await OpenThessasDeckAsync();

        await Page.GetByTestId("deck-card-ic2").ClickAsync();
        await Page.GetByTestId("swap-start").ClickAsync();
        await Expect(Page.GetByTestId("tray-status")).ToContainTextAsync("Pick a card to put in for No Wall Holds");
        await Page.GetByTestId("pool-card-ic9").ClickAsync();
        await Expect(Page.GetByTestId("deck-card-ic9")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("tray-status")).ToHaveTextAsync("");

        // From the tray the other way, and Escape gives up a swap.
        await Page.GetByTestId("pool-card-ic10").ClickAsync();
        await Page.GetByTestId("swap-start").ClickAsync();
        await Expect(Page.GetByTestId("tray-status")).ToContainTextAsync("Pick the deck card that Mason's Temper replaces");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.GetByTestId("tray-status")).ToHaveTextAsync("");
        await Page.GetByTestId("swap-start").ClickAsync();
        await Page.GetByTestId("deck-card-ic9").ClickAsync();
        await Expect(Page.GetByTestId("deck-card-ic10")).ToBeVisibleAsync();
        Assert.That(await ReadDeckAsync(), Is.EqualTo(new[] { "ic1", "ic10", "ic3", "ic4", "ic5", "ic6", "ic7" }));
    }

    /// <summary>
    /// Thessa's Deeds are in <c>GameConfigSource/Deeds.csv</c>: The Door Holds unlocks at level 1 and fills her one slot,
    /// and The Bell Cracked unlocks at level 3. Evadne starts with The West Wind Carries.
    /// </summary>
    [Test]
    public async Task Deeds_TakenOffOnTheDeckScreen_StayOffInBattle()
    {
        await OpenThessasDeckAsync();
        await Page.GetByTestId("tab-deeds").ClickAsync();
        await Expect(Page.GetByTestId("equipped-doorholds")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("deed-socket-locked")).ToContainTextAsync("Level 5");
        await Expect(Page.GetByTestId("deed-bellcracked")).ToBeDisabledAsync();
        await Expect(Page.GetByTestId("deed-tray")).ToContainTextAsync("Level 3");

        await Page.GetByTestId("deed-off-doorholds").ClickAsync();
        await Expect(Page.GetByTestId("deed-socket-0")).ToContainTextAsync("Empty slot");
        await Expect(Page.GetByTestId("deed-doorholds")).ToBeEnabledAsync();

        // Thessa leads the solo battle in seat 0, with no Deed, and Evadne brings hers.
        await Page.GetByTestId("deck-back").ClickAsync();
        await ExpectTestStateAsync(Page, s => s.Screen == "home", "the home screen");
        await StartSoloAsync(Page);
        await Expect(Page.GetByTestId("plaque-1").Locator(".ll-plaque__deed")).ToHaveTextAsync("The West Wind Carries");
        await Expect(Page.GetByTestId("plaque-0").Locator(".ll-plaque__deed")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task Deeds_DraggedBetweenTheSocketAndTheTray_ComeOffAndGoBackOn()
    {
        await OpenThessasDeckAsync();
        await Page.GetByTestId("tab-deeds").ClickAsync();
        await Expect(Page.GetByTestId("equipped-doorholds")).ToBeVisibleAsync();

        // A Deed dragged from its socket to the tray comes off.
        await Page.GetByTestId("deed-socket-0").DragToAsync(Page.GetByTestId("deed-tray"));
        await Expect(Page.GetByTestId("deed-socket-0")).ToContainTextAsync("Empty slot");

        // Dragged from the tray into the empty socket, it goes back on.
        await Page.GetByTestId("deed-doorholds").DragToAsync(Page.GetByTestId("deed-socket-0"));
        await Expect(Page.GetByTestId("equipped-doorholds")).ToBeVisibleAsync();
    }

    [Test]
    public async Task TestDrive_TogglesOnAnUpgrade()
    {
        await OpenThessasDeckAsync();

        await Page.GetByTestId("deck-card-ic3").ClickAsync();
        await Page.GetByTestId("path-ic3a").ClickAsync();
        await Expect(Page.GetByTestId("testdrive-ic3a")).ToHaveTextAsync("Test drive");
        await Page.GetByTestId("testdrive-ic3a").ClickAsync();
        await Expect(Page.GetByTestId("testdrive-ic3a")).ToHaveTextAsync("Stop test drive");
        await Expect(Page.GetByTestId("detail-card")).ToContainTextAsync("Test drive");
        // The deck card the upgrade stands in for says so.
        await Expect(Page.GetByTestId("deck-card-ic3")).ToContainTextAsync("Test drive");

        await Page.GetByTestId("testdrive-ic3a").ClickAsync();
        await Expect(Page.GetByTestId("testdrive-ic3a")).ToHaveTextAsync("Test drive");
        await Expect(Page.GetByTestId("deck-card-ic3")).Not.ToContainTextAsync("Test drive");
    }
}
