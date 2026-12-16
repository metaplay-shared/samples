using System.Diagnostics;
using Microsoft.Playwright;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// Android's back button on the home screen's dialogs and search, inside the store app (WebClient/scripts/native-shell.ts). The page
/// is given <see cref="StoreAppTests.Bridge"/>, and the test presses back through the listener the client registered.
/// </summary>
[TestFixture]
public class BackButtonTests : LegendsPageTest
{
    [Test]
    public async Task Back_OpensNothingOnTheHomeScreen_AndCancelsASearch()
    {
        await Page.AddInitScriptAsync(StoreAppTests.Bridge);
        await OpenHomeAsync(Page, GameUrlWith($"speed=0.1&{CoopLane.NewQuery()}"));

        // On the home screen itself, back opens nothing.
        await PressBackAsync();
        await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await ExpectTestStateAsync(Page, s => s.Screen == "home" && s.Matchmaking == "Idle", "the home screen after back");

        // Back closes a dialog the player may dismiss, through the dialog's own Close.
        await Page.GetByTestId("menu-open").ClickAsync();
        await Page.GetByTestId("open-history").ClickAsync();
        await Expect(Page.GetByTestId("close-history")).ToBeVisibleAsync();
        await PressBackAsync();
        await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);

        // Back cancels a search.
        TestState state;
        using (await CoopQueue.TakeAsync())
        {
            await Page.GetByTestId("play-coop").ClickAsync();
            Stopwatch searching = Stopwatch.StartNew();
            int Remaining() => Math.Max(1, CancelWithinMs - (int)searching.ElapsedMilliseconds);
            await ExpectTestStateAsync(Page, s => s.Matchmaking == "Queued", "a search", Remaining());
            await Expect(Page.GetByTestId("search-panel")).ToBeVisibleAsync(new() { Timeout = Remaining() });
            await PressBackAsync();

            state = await ExpectTestStateAsync(Page, s => s.Matchmaking == "Idle" || s.Screen == "battle", "the search cancelled");
        }
        Assert.That(state.Screen, Is.EqualTo("home"),
            $"the search became a battle with the sidekick: the back press, within {CancelWithinMs} ms, did not cancel it before its fill wait (Matchmaking:FillWait in e2e.toml) ended");
        await Expect(Page.GetByTestId("search-panel")).ToBeHiddenAsync();
    }

    Task PressBackAsync() => RunOnPageAsync(Page, "() => window.__pressBack()");
}
