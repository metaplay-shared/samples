using System.Text.RegularExpressions;
using Microsoft.Playwright;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// The home screen of a new guest: the Play button, the saved hero, and the battle history. Nothing has to be chosen
/// before Play: the hero and the deck are saved in the account, and Play asks for any island. The Sea Chart on it, where
/// an island is picked and solo play starts, is tested in <see cref="SeaChartTests"/>.
/// </summary>
[TestFixture]
public class HomeScreenTests : LegendsPageTest
{
    /// <summary>
    /// Offline mode has no battles: the offline server turns a press of Play down, and the home screen takes input again
    /// once the player has read why.
    /// </summary>
    [Test]
    public async Task Offline_Play_IsTurnedDown()
    {
        ExpectNoGameServerConnections();
        await Page.GotoAsync(OfflineUrl);
        await ExpectConnectedAsync(Page);

        await Page.GetByTestId("play-coop").ClickAsync();
        await Page.GetByTestId("search-failed-ok").ClickAsync();
        await Expect(Page.Locator("section.ll-home[inert]")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task NewGuest_SeesHeroesLevelAndPlay()
    {
        TestState state = await OpenHomeAsync(Page);

        await Expect(Page.GetByTestId("hero-thessa")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("hero-evadne")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId($"hero-{state.Hero}")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(Page.GetByTestId("hero-level")).ToHaveTextAsync("1");
        // The panel says who the hero is and what their power does, in plain words, their health, shown as a heart and a
        // number and named for a screen reader, and the gear into the deck.
        await Expect(Page.GetByTestId("hero-panel").Locator(".ll-hero-panel__blurb")).Not.ToBeEmptyAsync();
        await Expect(Page.GetByTestId("hero-power")).Not.ToBeEmptyAsync();
        await Expect(Page.GetByTestId("hero-panel").GetByRole(AriaRole.Img, new() { NameRegex = new Regex(@"^Health \d+$") })).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("hero-panel").GetByTestId("open-deck")).ToBeVisibleAsync();
        // Each hero is drawn as a 3D standee, which marks its canvas once it has drawn.
        await Expect(Page.Locator("canvas.ll-hero__canvas[data-ready]")).ToHaveCountAsync(2, new() { Timeout = BootTimeout });
        Assert.That(state.Level, Is.EqualTo(1));
        await Expect(Page.GetByTestId("play-coop")).ToBeEnabledAsync();
        await Expect(Page.GetByTestId("play-coop")).ToHaveTextAsync("Play");
        await ExpectScreenFitsAsync(Page, "play-coop", "hero-panel", "open-deck", "menu-open");

        await OpenHistoryAsync(Page);
        await Expect(Page.GetByText("No battles yet.")).ToBeVisibleAsync();
        await Page.GetByTestId("close-history").ClickAsync();
        await Expect(Page.GetByText("No battles yet.")).ToBeHiddenAsync();

        // The panel fits a screen as short as the home screen goes, without scrolling: the shelf gives up its height.
        // Play stays whole on the screen, clear of the panel.
        await Page.SetViewportSizeAsync(1280, 560);
        await ExpectPanelFitsAsync();
    }

    async Task ExpectPanelFitsAsync()
    {
        await Page.WaitForFunctionAsync(@"() => {
            const side = document.querySelector('.ll-home__side');
            const panel = side.getBoundingClientRect();
            const details = document.querySelector('[data-testid=hero-panel]').getBoundingClientRect();
            const play = document.querySelector('[data-testid=play-coop]').getBoundingClientRect();
            return side.scrollHeight <= side.clientHeight && details.bottom <= panel.bottom
                && play.left >= panel.right && play.bottom <= innerHeight && play.right <= innerWidth;
        }", null, Polled);
    }

    [Test]
    public async Task SelectedHero_PersistsAcrossReload()
    {
        TestState state = await OpenHomeAsync(Page);
        Assert.That(state.TotalLogins, Is.EqualTo(1), "a new player's first session");
        string other = state.Hero == "thessa" ? "evadne" : "thessa";

        await Page.GetByTestId($"hero-{other}").ClickAsync();
        await ExpectTestStateAsync(Page, s => s.Hero == other, $"{other} selected");
        await Expect(Page.GetByTestId($"hero-{other}")).ToHaveAttributeAsync("aria-pressed", "true");
        // One panel shows the selected hero, with the one button that opens the deck screen.
        await Expect(Page.GetByTestId("open-deck")).ToHaveCountAsync(1);
        string otherName = await Page.GetByTestId($"hero-{other}").Locator(".ll-hero__name").InnerTextAsync();
        await Expect(Page.GetByTestId("hero-panel")).ToHaveAttributeAsync("aria-label", otherName);

        // The arrow keys move along the shelf of heroes.
        await Page.GetByTestId($"hero-{other}").FocusAsync();
        await Page.Keyboard.PressAsync(other == "thessa" ? "ArrowRight" : "ArrowLeft");
        await ExpectTestStateAsync(Page, s => s.Hero == state.Hero, "the arrow key picked the other hero");
        await Page.Keyboard.PressAsync(other == "thessa" ? "ArrowLeft" : "ArrowRight");
        await ExpectTestStateAsync(Page, s => s.Hero == other, "the arrow key picked the hero back");

        // A reload logs the same player in again, from the stored credentials, with the hero it chose.
        await Page.GotoAsync(GameUrl);
        TestState reloaded = await ExpectTestStateAsync(Page, s => s.ConnectionStatus == "Connected" && s.Screen == "home" && s.TotalLogins == 2, "a second login", BootTimeout);
        Assert.That(reloaded.PlayerId, Is.EqualTo(state.PlayerId), "the reload kept the player");
        Assert.That(reloaded.Hero, Is.EqualTo(other));
        await Expect(Page.GetByTestId($"hero-{other}")).ToHaveAttributeAsync("aria-pressed", "true");
    }

    [Test]
    public async Task ShelfDrag_FlickCarriesOn_SlowDragSettlesBack_AndTheEndGivesWayOnlyPartly()
    {
        TestState state = await OpenHomeAsync(Page);
        string other = state.Hero == "thessa" ? "evadne" : "thessa";
        ILocator shelf = Page.GetByTestId("hero-shelf");
        LocatorBoundingBoxResult box = (await shelf.BoundingBoxAsync())!;
        float y = box.Y + box.Height / 2;
        float mid = box.X + box.Width / 2;
        // Every hero has a slot of the same width on the shelf. The drags below are measured in slots.
        float slot = (await Page.GetByTestId($"hero-{state.Hero}").BoundingBoxAsync())!.Width;
        // Dragging toward the other hero's side moves the shelf away from it, so the drag goes the opposite way.
        LocatorBoundingBoxResult otherBox = (await Page.GetByTestId($"hero-{other}").BoundingBoxAsync())!;
        float toOther = otherBox.X > mid ? -1 : 1;

        // A slow drag of a third of a slot, held still before letting go, is too short to reach the next hero.
        await Page.Mouse.MoveAsync(mid, y);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(mid + toOther * slot / 3, y, new() { Steps = 10 });
        await LetGoWithoutAPickAsync("a slow short drag");

        // The same drag let go while still moving carries the shelf on to the next hero. From the release on, the
        // track's style is recorded: it never shows the old hero with the drag cleared, so the shelf goes from where it
        // was let go straight to the new hero, without sliding back first.
        string atPress = await ReadPageAsync<string>(Page, "() => document.querySelector('.ll-home__track').getAttribute('style')");
        await RunOnPageAsync(Page, """
            () => {
                const track = document.querySelector('.ll-home__track');
                window.__trackStyles = [];
                window.addEventListener('pointerup', () => {
                    window.__trackStyles.push(track.getAttribute('style'));
                    new MutationObserver(() => window.__trackStyles.push(track.getAttribute('style')))
                        .observe(track, { attributes: true, attributeFilter: ['style'] });
                }, { once: true });
            }
            """);
        await FlickAsync(mid, mid + toOther * slot / 3, y);
        await ExpectTestStateAsync(Page, s => s.Hero == other, "a flick picked the next hero");
        string[] styles = await ReadPageAsync<string[]>(Page, "() => window.__trackStyles");
        string oldIndex = atPress.Split(';')[0].Trim();
        Assert.That(styles, Has.None.Matches<string>(style => style.Contains(oldIndex) && style.Contains("--drag: 0px")),
            $"the track did not slide back to the old hero after the release: {string.Join(" | ", styles)}");

        // Past the last hero the shelf gives way less than the pointer moves, and settles back on the same hero. The
        // arrow keys bring the last hero to the middle, and a drag across the whole shelf pulls on toward the right end.
        ILocator heroes = Page.Locator(".ll-home__track > .ll-hero");
        string last = (await heroes.Last.GetAttributeAsync("data-testid"))!["hero-".Length..];
        int heroCount = await heroes.CountAsync();
        for (int press = heroCount; press > 0; press--)
        {
            await Page.Locator(".ll-hero--selected").FocusAsync();
            await Page.Keyboard.PressAsync("ArrowRight");
        }
        await ExpectTestStateAsync(Page, s => s.Hero == last, "the last hero selected");
        await Page.WaitForFunctionAsync($$"""
            () => {
                const track = document.querySelector('.ll-home__track');
                return getComputedStyle(track).getPropertyValue('--index').trim() === '{{heroCount - 1}}' && track.getAnimations().length === 0;
            }
            """, null, Polled);
        float across = box.Width - 20;
        await Page.Mouse.MoveAsync(box.X + box.Width - 10, y);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(box.X + 10, y, new() { Steps = 20 });
        string drag = await TrackDragAsync();
        float shift = Math.Abs(float.Parse(drag.Replace("px", ""), System.Globalization.CultureInfo.InvariantCulture));
        Assert.That(shift, Is.GreaterThan(0).And.LessThan(across / 2), $"the shelf moved, but less than half the {across} px the pointer did");
        await LetGoWithoutAPickAsync("pulling past the end");
    }

    /// <summary>
    /// End a drag of the shelf with no speed, and check that it picked no hero. The pointer holds still for longer than
    /// the shelf measures the speed over (<c>SPEED_WINDOW_MS</c> in showcase-bridge.js) before letting go: the hold is
    /// part of the gesture, not a wait for the page. A release that picks no hero sets the drag offset to 0px in its own
    /// handler. One that picks leaves the shelf where it was let go until the new hero renders, which drops the offset.
    /// So 0px, read right after the release, shows that no hero was picked.
    /// </summary>
    async Task LetGoWithoutAPickAsync(string what)
    {
        await Page.WaitForTimeoutAsync(150);
        await Page.Mouse.UpAsync();
        Assert.That(await TrackDragAsync(), Is.EqualTo("0px"), $"{what} picks no hero: the shelf settles back at once");
    }

    /// <summary>
    /// Flick the shelf: press at <paramref name="fromX"/>, move to <paramref name="toX"/> in 4 steps, and let go. The
    /// events go through the browser's input with timestamps 16 ms apart, which the page's pointer events carry as
    /// their <c>timeStamp</c>. So the shelf measures the speed of the gesture as sent, however long the page takes to
    /// handle each event.
    /// </summary>
    async Task FlickAsync(float fromX, float toX, float y)
    {
        ICDPSession input = await Page.Context.NewCDPSessionAsync(Page);
        double start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        Task SendAsync(string type, float x, int step) => input.SendAsync("Input.dispatchMouseEvent", new Dictionary<string, object>
        {
            ["type"]       = type,
            ["x"]          = x,
            ["y"]          = y,
            ["button"]     = "left",
            ["buttons"]    = type == "mouseReleased" ? 0 : 1,
            ["clickCount"] = 1,
            ["timestamp"]  = start + step * 0.016,
        });
        const int Steps = 4;
        await SendAsync("mousePressed", fromX, 0);
        for (int step = 1; step <= Steps; step++)
            await SendAsync("mouseMoved", fromX + (toX - fromX) * step / Steps, step);
        await SendAsync("mouseReleased", toX, Steps + 1);
        await input.DetachAsync();
    }

    /// <summary>The shelf's drag offset.</summary>
    Task<string> TrackDragAsync()
        => ReadPageAsync<string>(Page, "() => document.querySelector('.ll-home__track').style.getPropertyValue('--drag')");
}
