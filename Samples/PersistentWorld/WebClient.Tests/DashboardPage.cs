using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace WebClient.Tests;

/// <summary>
/// What the dashboard tests share: how long to wait for the dashboard, how to press its buttons, and how to find a row in one of its
/// list cards.
/// </summary>
internal static class DashboardPage
{
    /// <summary>
    /// How long to wait for the dashboard.
    /// It loads a good deal before it shows a page, and more so on a server that has just started.
    /// </summary>
    public const float TimeoutMs = 30000;

    /// <summary>
    /// Returns the row of a list card's table (MetaUiNext's <c>MItemTable</c>) that holds the element with <paramref name="testId"/>.
    /// The table can't give its rows test ids of their own, so a card puts one on an element in the row's first cell.
    /// </summary>
    public static ILocator TableRow(ILocator card, string testId)
        => card.GetByRole(AriaRole.Row).Filter(new() { Has = card.Page.GetByTestId(testId) });

    /// <summary>
    /// Hovers over <paramref name="trigger"/>, an element with a tooltip (MetaUiNext's <c>MTooltip</c>), until the tooltip shows, and
    /// returns the tooltip.
    /// A hover first scrolls the trigger into view if it isn't, and the tooltip closes when the page scrolls under it, so the first
    /// hover on a trigger lower down the page shows no tooltip, and this hovers again.
    /// </summary>
    public static async Task<ILocator> HoverForTooltipAsync(ILocator trigger)
    {
        ILocator tooltip  = trigger.Page.GetByRole(AriaRole.Tooltip);
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(TimeoutMs);
        while (true)
        {
            // Move off the trigger first, so that the hover moves onto it again.
            await trigger.Page.Mouse.MoveAsync(0, 0);
            await trigger.HoverAsync();
            try
            {
                await tooltip.WaitForAsync(new() { Timeout = 2000 });
                return tooltip;
            }
            catch (TimeoutException) when (DateTime.UtcNow < giveUpAt)
            {
            }
        }
    }

    /// <summary>
    /// Types <paramref name="text"/> into the search box of a list card (MetaUiNext's <c>MListCard</c>), once the card has loaded.
    /// The card draws only the rows that are in view or near it, so a test searches for a row before it looks for it, unless the
    /// list is short.
    /// </summary>
    public static async Task SearchListCardAsync(ILocator card, string text)
    {
        ILocator search = card.GetByPlaceholder("Search...");
        await Expect(search).ToBeVisibleAsync(new() { Timeout = TimeoutMs });
        await search.FillAsync(text);
    }

    /// <summary>
    /// Clicks one of the dashboard's buttons (MetaUiNext's <c>MButton</c>), once it is visible.
    /// A button that acts on something important has a safety lock, which has to be opened first, so this opens it if it is locked.
    /// </summary>
    public static async Task ClickMButtonAsync(ILocator button)
    {
        await Expect(button).ToBeVisibleAsync();
        await OpenSafetyLockAsync(button);
        await button.ClickAsync();
    }

    /// <summary>
    /// Clicks one of the dashboard's buttons as <see cref="ClickMButtonAsync"/> does, but waits for it for up to
    /// <see cref="TimeoutMs"/>, and also waits until it is enabled.
    /// This is for a card whose buttons stay disabled until what they act on has loaded, such as the treasure card, which waits for
    /// the treasure's status.
    /// </summary>
    public static async Task ClickMButtonOnceEnabledAsync(ILocator button)
    {
        await Expect(button).ToBeVisibleAsync(new() { Timeout = TimeoutMs });
        await OpenSafetyLockAsync(button);
        await Expect(button).ToBeEnabledAsync(new() { Timeout = TimeoutMs });
        await button.ClickAsync();
    }

    static async Task OpenSafetyLockAsync(ILocator button)
    {
        if (await button.GetAttributeAsync("safety-lock-active") == "yes")
            await button.Locator("..").GetByTestId("safety-lock-button").ClickAsync();
    }
}
