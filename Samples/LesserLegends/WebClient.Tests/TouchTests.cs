using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using WebClient.Testing;
using WebClient.Services;

namespace WebClient.Tests;

/// <summary>
/// The game on a tablet, in a browser context with a touch screen at a tablet's size: what a mouse reads by hovering, a
/// touch reads with a tap or a hold, a tap away closes a popover a tap opened, a card is raised by one tap and played by
/// the next, the battle's panels fit around the board, and the menu's Install shows where the browser can install the
/// game. On an iPad the tab also carries its guest into the installed app through a cookie (docs/design/installed-web-app.md).
/// </summary>
[TestFixture]
public class TouchTests : LegendsPageTest
{
    /// <summary>An iPad's landscape screen in CSS pixels.</summary>
    static readonly ViewportSize Landscape = new ViewportSize { Width = 1180, Height = 820 };

    public override BrowserNewContextOptions ContextOptions()
    {
        BrowserNewContextOptions options = base.ContextOptions();
        options.ViewportSize = Landscape;
        options.HasTouch = true;
        // A mobile browser, which reads the viewport tag that turns the page's zoom off.
        options.IsMobile = true;
        // A card raised by a tap stands still at once, so the tap that plays it waits for no transition to settle.
        options.ReducedMotion = ReducedMotion.Reduce;
        return options;
    }

    /// <summary>
    /// On a phone held sideways in a browser, whose toolbars leave a window shorter than any the screens are laid out
    /// for, the home screen and the battle are laid out at the smallest supported window and scaled to fit, with their
    /// controls in view.
    /// </summary>
    [Test]
    public async Task OnAPhoneInABrowser_TheScreensAreScaledToFit()
    {
        await OpenHomeAsync(Page);
        await ExpectScreenFitsPhoneAsync(Page, "play-coop", "hero-panel", "open-deck", "menu-open");
        await StartSoloAsync(Page);
        await ExpectScreenFitsPhoneAsync(Page, "end-turn", "menu-open", "plaque-0", "plaque-1", "draw-pile");
    }

    /// <summary>
    /// A tap on a foe in an island's window shows the foe's popover, and a tap anywhere else in the window hides it: a
    /// touch is not pointing, so the popover does not stay up as if the finger still hovered over the foe.
    /// </summary>
    [Test]
    public async Task AFoesPopover_ClosesOnATapElsewhereInTheIslandWindow()
    {
        await OpenHomeAsync(Page, ChartUrl);
        await Page.WaitForFunctionAsync("() => window.lesserLegendsChart?.pickPointOf('island', 'stair') != null", null, Polled);
        await RunOnPageAsync(Page, "() => window.lesserLegendsChart.pick('island', 'stair')");
        ILocator window = Page.GetByTestId("island-window");
        ILocator foes   = window.GetByTestId("island-foe");
        ILocator tip    = window.GetByTestId("island-foe-tip");

        await foes.First.TapAsync();
        await Expect(tip).ToContainTextAsync(await foes.First.InnerTextAsync());
        // A tap on the popover itself, as to read it, keeps it.
        await tip.TapAsync();
        await Expect(tip).ToBeVisibleAsync();
        await window.Locator(".ll-island__blurb").TapAsync();
        await Expect(tip).ToHaveCountAsync(0);

        // A tap on another foe moves the popover to it.
        await foes.First.TapAsync();
        await foes.Nth(1).TapAsync();
        await Expect(tip).ToContainTextAsync(await foes.Nth(1).InnerTextAsync());
        // At the touch text size, with the foe whose text is longest, the popover still shows whole in the window.
        double room = await ReadPageAsync<double>(Page, @"() => {
            const w = document.querySelector(""[data-testid='island-window']"");
            const tip = w.querySelector(""[data-testid='island-foe-tip']"").getBoundingClientRect();
            const column = w.querySelector('.ll-island__scroll');
            // A tap scrolls the column to its popover: a column that had to scroll did not have the room.
            return column.scrollTop > 0 ? -1 : column.getBoundingClientRect().bottom - tip.bottom;
        }");
        Assert.That(room, Is.GreaterThanOrEqualTo(0), "the foe popover ends inside the window's scrolling column");

        // On a phone held sideways the window is taller than the screen: a tapped foe's popover scrolls into view whole.
        await Page.SetViewportSizeAsync(844, 390);
        await foes.Nth(1).TapAsync();
        await foes.Nth(1).TapAsync();
        await Expect(tip).ToBeVisibleAsync();
        await Page.WaitForFunctionAsync(@"() => {
            const tip = document.querySelector(""[data-testid='island-foe-tip']"")?.getBoundingClientRect();
            return tip && tip.top >= 0 && tip.bottom <= innerHeight + 0.5;
        }", null, Polled);
    }

    /// <summary>
    /// On a phone held sideways, the partner search's panel shows whole on the screen, its status fits it, its Cancel is a
    /// finger's size, and it keeps its size as the search goes on. The search is cancelled well inside the queue's fill
    /// wait under run_e2e.py (6 seconds), as in CoopTests.Search_ShowsCountdown_AndCancelReturnsHome.
    /// </summary>
    [Test]
    public async Task TheSearchPanel_FitsAPhoneHeldSideways()
    {
        await Page.SetViewportSizeAsync(844, 390);
        await OpenHomeAsync(Page, GameUrlWith($"speed=0.1&{CoopLane.NewQuery()}"));
        await WatchSearchAsync(Page);

        TestState state;
        using (await CoopQueue.TakeAsync())
        {
            await Page.GetByTestId("play-coop").TapAsync();
            Stopwatch searching = Stopwatch.StartNew();
            int Remaining() => Math.Max(1, CancelWithinMs - (int)searching.ElapsedMilliseconds);
            await Expect(Page.GetByTestId("search-countdown")).ToBeVisibleAsync(new() { Timeout = Remaining() });
            JsonElement fit = await ReadPageAsync<JsonElement>(Page, @"() => {
                const panel = document.querySelector('[data-testid=search-panel]').getBoundingClientRect();
                const cancel = document.querySelector('[data-testid=search-cancel]').getBoundingClientRect();
                const status = document.querySelector('[data-testid=search-status]');
                return { whole: panel.left >= 0 && panel.top >= 0 && panel.right <= innerWidth && panel.bottom <= innerHeight,
                         cancel: cancel.height, statusFits: status.scrollHeight <= status.clientHeight + 1 };
            }");
            await Page.GetByTestId("search-cancel").TapAsync(new() { Timeout = Remaining() });
            state = await ExpectTestStateAsync(Page, s => s.Matchmaking == "Idle" || s.Screen == "battle", "the search cancelled");
            Assert.That(fit.GetProperty("whole").GetBoolean(), Is.True, "the search panel shows whole on the screen");
            Assert.That(fit.GetProperty("statusFits").GetBoolean(), Is.True, "the countdown fits the status line");
            Assert.That(fit.GetProperty("cancel").GetDouble(), Is.GreaterThanOrEqualTo(44), "Cancel is a finger's size");
        }
        Assert.That(state.Screen, Is.EqualTo("home"), "the cancel reached the queue before its fill wait ended");
        SearchSeen seen = await SearchSeenAsync(Page);
        Assert.That(seen.Sizes, Has.Count.EqualTo(1), $"the search panel kept its size through {string.Join(", ", seen.Stages)}");
    }

    [Test]
    public async Task ATapRaisesACard_AndTheNextPlaysIt_AndTapsAndHoldsShowWhatHoveringDoes()
    {
        await OpenHomeAsync(Page);
        ICDPSession touch = await Page.Context.NewCDPSessionAsync(Page);

        // The page does not zoom, so a pinch on the home screen's text leaves it at its scale.
        LocatorBoundingBoxResult about = (await Page.Locator(".ll-hero-panel__about").BoundingBoxAsync())!;
        await PinchAsync(touch, about.X + about.Width / 2, about.Y + about.Height / 2, spread: true);
        Assert.That(await ReadPageAsync<double>(Page, "() => visualViewport.scale"), Is.EqualTo(1.0), "a pinch on the home screen zoomed the page");
        await PressPlaySoloAsync(Page);
        await ExpectTestStateAsync(Page, s => s.Screen == "battle" && s.MySeat >= 0, "a solo battle", BattleTimeout);
        TestState start = await ExpectPartyTurnAsync(Page, 1);
        await ExpectBoardReadyAsync(Page);
        await ExpectPanelsFitAroundTheBoardAsync();
        ILocator raised = Page.Locator("[data-testid='hand'] .ll-fan__slot--raised");
        ILocator card   = Page.Locator("[data-testid='hand'] .ll-card--playable").First;
        string cardId   = (await card.GetAttributeAsync("data-testid"))!;

        // The first tap raises the card to be read and sends nothing. A finger taps the part of a resting card in view, by
        // its left edge: the next card in the fan covers the rest.
        await card.TapAsync(AtLeftEdge);
        await Expect(raised).ToHaveCountAsync(1);
        await Expect(raised.GetByTestId(cardId)).ToBeVisibleAsync();
        // A short drag of the raised card, within a tap's reach, puts it back: the tap the browser still sends after it
        // is the drag's, and does not play the card.
        LocatorBoundingBoxResult raisedBox = (await raised.BoundingBoxAsync())!;
        (float X, float Y) hold = (raisedBox.X + raisedBox.Width / 2, raisedBox.Y + raisedBox.Height / 2);
        await TouchAsync(touch, "touchStart", hold);
        await TouchAsync(touch, "touchMove", (hold.X + 6, hold.Y));
        await TouchAsync(touch, "touchMove", (hold.X + 12, hold.Y));
        await TouchAsync(touch, "touchEnd");
        await Expect(Page.Locator("[data-testid='hand'] [data-dragging]")).ToHaveCountAsync(0);
        Assert.That((await TestStateAsync(Page))!.IntentsSent, Is.EqualTo(start.IntentsSent), "a short drag of the raised card did not play it");

        // A tap on a label with a hint shows the hint, and being a tap outside the hand, lowers the card.
        ILocator hint = Page.Locator(".touch-hint");
        await Page.GetByTestId($"plaque-plays-{start.MySeat}").TapAsync();
        await Expect(hint).ToHaveTextAsync("Cards this hero may still play this turn");
        await Expect(raised).ToHaveCountAsync(0);
        Assert.That((await TestStateAsync(Page))!.IntentsSent, Is.EqualTo(start.IntentsSent), "reading a card and a hint sent no intent");

        // A tap on an enemy that is no choice of the current step shows its plaque, as hovering it does, until the next
        // touch.
        (float x, float y) = await FigureOnScreenAsync(Page, "f.side === 'enemy'", "a bandit");
        ILocator foe = Page.GetByTestId("foe-plaque");
        await Page.Touchscreen.TapAsync(x, y);
        await Expect(foe).ToBeVisibleAsync();
        await Expect(foe.GetByTestId("foe-hp")).ToHaveTextAsync(new Regex(@"^\d+ / \d+$"));
        await Expect(hint).ToBeHiddenAsync();
        await Page.GetByTestId("hud-round").TapAsync();
        await Expect(foe).ToBeHiddenAsync();

        // A finger held on a hero marks its plaque while the finger is still down, and its release is no tap. The
        // figure is the hero the player does not control, where a tap would switch control to that hero.
        int seat = (await TestStateAsync(Page))!.MySeat!.Value;
        (float hx, float hy) = await FigureOnScreenAsync(Page, $"f.side === 'hero' && f.id === {1 - seat}", "the other hero");
        string markedPlaque = $"[data-testid='plaque-{1 - seat}'].ll-plaque--inspected";
        await TouchAsync(touch, "touchStart", (hx, hy));
        // Polled, because the mark comes only once the hold's time is up, and Expect's own retries grow further apart.
        await Page.WaitForFunctionAsync("selector => !!document.querySelector(selector)", markedPlaque, Polled);
        await TouchAsync(touch, "touchEnd");
        // The test state is read through the same queue of calls into .NET that a click on the hex would have taken.
        Assert.That((await TestStateAsync(Page))!.MySeat, Is.EqualTo(seat), "releasing a hold switched no hero");
        await Expect(Page.Locator(markedPlaque)).ToHaveCountAsync(1);

        // Two taps on a card play it.
        await card.TapAsync(AtLeftEdge);
        await Expect(raised).ToHaveCountAsync(1);
        await card.TapAsync();
        await ExpectAnswerAsync(Page, start);
        await Expect(Page.GetByTestId($"active-{cardId.Substring("card-".Length)}")).ToBeVisibleAsync();
        await Expect(raised).ToHaveCountAsync(0);

        // A tap on a disabled button shows why it is disabled.
        ILocator endTurn = Page.GetByTestId("end-turn");
        await Expect(endTurn).ToBeDisabledAsync();
        LocatorBoundingBoxResult box = (await endTurn.BoundingBoxAsync())!;
        await Page.Touchscreen.TapAsync(box.X + box.Width / 2, box.Y + box.Height / 2);
        await Expect(hint).ToContainTextAsync("has a card in play");

        // A pinch that starts on a panel or on the board does not zoom the page: it belongs to the board.
        // Chromium keeps the page's zoom by touch-action alone. Safari on iOS needs the pinch's touch moves cancelled,
        // which the moves that bubble up to the window show. The board still gets both fingers' pointer moves.
        await RunOnPageAsync(Page, @"() => {
            window.__pinchMoves = { moves: 0, kept: 0, fingers: new Set() };
            window.__pinchWatch = ev => {
                if (ev.touches.length < 2) return;
                window.__pinchMoves.moves++;
                if (ev.defaultPrevented) window.__pinchMoves.kept++;
            };
            window.__boardFingers = ev => window.__pinchMoves.fingers.add(ev.pointerId);
            addEventListener('touchmove', window.__pinchWatch);
            document.querySelector('.ll-board canvas').addEventListener('pointermove', window.__boardFingers);
        }");
        LocatorBoundingBoxResult plaque = (await Page.GetByTestId($"plaque-{seat}").BoundingBoxAsync())!;
        await PinchAsync(touch, plaque.X + plaque.Width / 2, plaque.Y + plaque.Height / 2, spread: true);
        await PinchAsync(touch, Landscape.Width / 2f, Landscape.Height / 2f, spread: true);
        JsonElement pinchMoves = await ReadPageAsync<JsonElement>(Page, @"() => {
            removeEventListener('touchmove', window.__pinchWatch);
            document.querySelector('.ll-board canvas').removeEventListener('pointermove', window.__boardFingers);
            const { fingers, ...counts } = window.__pinchMoves;
            return { ...counts, fingers: fingers.size, scale: visualViewport.scale };
        }");
        int moves = pinchMoves.GetProperty("moves").GetInt32();
        Assert.That(pinchMoves.GetProperty("scale").GetDouble(), Is.EqualTo(1.0), "a pinch on a panel or the board left the page's zoom alone");
        Assert.That(moves, Is.GreaterThan(0), "the pinches sent two-finger touch moves");
        Assert.That(pinchMoves.GetProperty("kept").GetInt32(), Is.EqualTo(moves), "every two-finger touch move was cancelled, as Safari needs");
        Assert.That(pinchMoves.GetProperty("fingers").GetInt32(), Is.EqualTo(2), "the board got both fingers' pointer moves");

        // A finger drags a card as a mouse does, and a drag that ends over the hand sends nothing.
        // Chrome takes a tap soon after it for the second of a double tap, which sends no click, so no tap follows here.
        TestState beforeDrag = (await TestStateAsync(Page))!;
        LocatorBoundingBoxResult cardBox = (await Page.Locator("[data-testid='hand'] .ll-fan__slot[data-card]").First.BoundingBoxAsync())!;
        (float X, float Y) press = (cardBox.X + cardBox.Width / 2, cardBox.Y + 30);
        await TouchAsync(touch, "touchStart", press);
        foreach (int step in new[] { 1, 2, 3, 4 })
            await TouchAsync(touch, "touchMove", (press.X + step * 15, press.Y - step * 3));
        await Expect(Page.Locator(".ll-drag-ghost")).ToHaveCountAsync(1);
        await TouchAsync(touch, "touchEnd");
        await Expect(Page.Locator("[data-testid='hand'] [data-dragging]")).ToHaveCountAsync(0);
        Assert.That((await TestStateAsync(Page))!.IntentsSent, Is.EqualTo(beforeDrag.IntentsSent), "a drag back into the hand sent nothing");

        // Held upright, the game asks to be turned, and turned back it is where it was. The emulated screen turns with
        // the viewport.
        ILocator turn = Page.GetByTestId("turn-device");
        await Expect(turn).ToBeHiddenAsync();
        await Page.SetViewportSizeAsync(Landscape.Height, Landscape.Width);
        await Expect(turn).ToBeVisibleAsync();
        // A portrait-shaped window on a device held sideways, as Split View or Stage Manager gives an iPad, is not
        // covered: the prompt follows the screen's orientation, not the window's shape.
        await RunOnPageAsync(Page, @"() => {
            Object.defineProperty(screen.orientation, 'type', { value: 'landscape-primary', configurable: true });
            screen.orientation.dispatchEvent(new Event('change'));
        }");
        await Expect(turn).ToBeHiddenAsync();
        await RunOnPageAsync(Page, "() => { delete screen.orientation.type; }");
        await Page.SetViewportSizeAsync(Landscape.Width, Landscape.Height);
        await Expect(turn).ToBeHiddenAsync();
        await Expect(Page.GetByTestId("end-turn")).ToBeVisibleAsync();
    }

    /// <summary>
    /// The prompt to turn the device covers an open dialog, which is in the browser's top layer under it, and a tap on the
    /// prompt does not reach the dialog's buttons.
    /// </summary>
    [Test]
    public async Task TheTurnPrompt_TakesATapOverAnOpenDialog()
    {
        await OpenHomeAsync(Page);
        await Page.GetByTestId("menu-open").TapAsync();
        await Page.GetByTestId("menu-reset").TapAsync();
        ILocator dialog = Page.GetByTestId("reset-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        await Page.SetViewportSizeAsync(Landscape.Height, Landscape.Width);
        await Expect(Page.GetByTestId("turn-device")).ToBeVisibleAsync();
        LocatorBoundingBoxResult cancel = (await Page.GetByTestId("reset-cancel").BoundingBoxAsync())!;
        await Page.Touchscreen.TapAsync(cancel.X + cancel.Width / 2, cancel.Y + cancel.Height / 2);

        // Turned back, by which time a tap that reached Cancel would have closed the dialog.
        await Page.SetViewportSizeAsync(Landscape.Width, Landscape.Height);
        await Expect(Page.GetByTestId("turn-device")).ToBeHiddenAsync();
        Assert.That(await dialog.CountAsync(), Is.EqualTo(1), "a tap on the turn prompt reached the dialog under it");
        await Page.GetByTestId("reset-cancel").TapAsync();
        await Expect(dialog).ToHaveCountAsync(0);
    }

    /// <summary>An iPad in its default mode: Safari's desktop user agent, told from a Mac by its touch points.</summary>
    const string IpadScript = $@"
        Object.defineProperty(Navigator.prototype, 'userAgent', {{ get: () => '{PwaPlatformTests.DesktopClassSafari}' }});
        Object.defineProperty(Navigator.prototype, 'maxTouchPoints', {{ get: () => 5 }});";

    /// <summary>The same iPad running the game installed, which no test browser can be: its display mode says standalone.</summary>
    const string InstalledScript = @"
        const matchMedia = window.matchMedia.bind(window);
        window.matchMedia = (query) => query.includes('display-mode: standalone') ? { matches: true } : matchMedia(query);";

    /// <summary>
    /// <see cref="GameUrl"/>, naming the harness's public web API, which the installed app sends its handover code to. A
    /// hand-started stack's is on the client's default port.
    /// </summary>
    static readonly string HandoverUrl = E2EStack.Setting("E2E_SERVER_PUBLIC_URL") is string api
        ? ClientUrl(query: $"speed=0.1&publicApiPort={new Uri(api).Port}")
        : GameUrl;

    [Test]
    public async Task TheMenusInstallShowsSafarisCommandOnAnIpad_AndTheInstalledAppContinuesAsTheSameGuest()
    {
        await Page.AddInitScriptAsync(IpadScript);
        TestState tab = await OpenHomeAsync(Page, HandoverUrl);
        TestState answered = await ExpectTestStateAsync(Page, state => state.InstallRoute != null && state.Handover != null,
            "the browser's answer on how it installs, and the handover armed");
        Assert.That(answered.InstallRoute, Is.EqualTo("HomeScreen"), "the iPad's install route");
        Assert.That(answered.Handover, Is.EqualTo("Armed"), "the session armed the handover");
        string? sessionCode = await HandoverCodeAsync(Page.Context);
        Assert.That(sessionCode, Is.Not.Null, "the tab wrote the handover cookie");

        // Opening the instructions mints a new code, since an install from this tab may have spent the one it held. The
        // cookie is the page's own, so the page sees the new code.
        await Page.GetByTestId("menu-open").TapAsync();
        await Page.GetByTestId("open-install").TapAsync();
        await Expect(Page.GetByTestId("install-help")).ToContainTextAsync("Add to Home Screen");
        await Page.GetByTestId("close-install").TapAsync();
        await Expect(Page.GetByTestId("install-help")).ToBeHiddenAsync();
        await Page.WaitForFunctionAsync("([name, old]) => document.cookie.includes(name + '=') && !document.cookie.includes(old)",
            new object[] { GuestHandoverRules.CookieName, sessionCode! }, Polled);

        // Safari copies the tab's cookies into the app it installs, and nothing else. Two installed apps get the same
        // cookie and start at once: the code is single use, so one continues as the tab's guest and the other starts as
        // a new guest.
        BrowserContextCookiesResult held = (await Page.Context.CookiesAsync()).Single(cookie => cookie.Name == GuestHandoverRules.CookieName);
        Cookie copied = new Cookie
        {
            Name = held.Name, Value = held.Value, Domain = held.Domain, Path = held.Path, Expires = held.Expires,
            Secure = held.Secure, HttpOnly = held.HttpOnly, SameSite = held.SameSite,
        };
        IPage[] apps = await Task.WhenAll(InstalledAppAsync(copied), InstalledAppAsync(copied));
        TestState[] launched = await Task.WhenAll(apps.Select(app => ExpectTestStateAsync(app,
            state => state.ConnectionStatus == "Connected" && state.Screen == "home" && state.Handover != null && state.InstallRoute != null,
            "the installed app's home screen", BootTimeout)));
        Assert.That(launched.Select(state => state.InstallRoute), Is.All.EqualTo("Installed"));
        Assert.That(launched.Select(state => state.Handover), Is.EquivalentTo(new[] { "Adopted", "NoCode" }), "who spent the code");
        TestState adopted = launched.Single(state => state.Handover == "Adopted");
        TestState fresh   = launched.Single(state => state.Handover == "NoCode");
        Assert.That(adopted.PlayerId, Is.EqualTo(tab.PlayerId), "the app that spent the code is the tab's guest");
        Assert.That(fresh.PlayerId, Is.Not.EqualTo(tab.PlayerId), "the other app is a new guest");
        foreach (IPage app in apps)
            Assert.That(await HandoverCodeAsync(app.Context), Is.Null, "the installed app deleted the cookie");

        await apps[0].GetByTestId("menu-open").TapAsync();
        await Expect(apps[0].GetByTestId("menu-profile")).ToBeVisibleAsync();
        await Expect(apps[0].GetByTestId("open-install")).ToHaveCountAsync(0);

        // The tab, once the game is installed from it: the browser says the install changed, and the page reads the
        // browser's answers again, the same read it made at boot. The menu offers Install by this route. The installed
        // app has taken the tab's guest, so the tab's connection dialog covers the menu button and the route is checked.
        await RunOnPageAsync(Page, "() => {" + InstalledScript + " window.dispatchEvent(new Event('appinstalled')); }");
        await ExpectTestStateAsync(Page, state => state.InstallRoute == "Installed", "the installed app's install route");
    }

    /// <summary>The handover cookie's code in <paramref name="context"/>, or null.</summary>
    static async Task<string?> HandoverCodeAsync(IBrowserContext context) =>
        (await context.CookiesAsync()).FirstOrDefault(cookie => cookie.Name == GuestHandoverRules.CookieName)?.Value;

    /// <summary>
    /// The game opened as an installed app on a new iPad, which holds only <paramref name="cookie"/>: a browser context of
    /// its own, so storage of its own, closed after the test.
    /// </summary>
    async Task<IPage> InstalledAppAsync(Cookie cookie)
    {
        IBrowserContext context = await NewPlayerContextAsync();
        await context.AddCookiesAsync(new[] { cookie });
        await context.AddInitScriptAsync(IpadScript + InstalledScript);
        IPage app = Watch(await context.NewPageAsync());
        await app.GotoAsync(HandoverUrl);
        return app;
    }

    /// <summary>Where a finger taps a card resting in the fan: by its left edge, in the part the next card leaves in view.</summary>
    static readonly LocatorTapOptions AtLeftEdge = new() { Position = new Position { X = 20, Y = 60 } };

    /// <summary>
    /// The battle's controls overlap neither each other nor the panels, and the board frames the island inside the space
    /// the panels leave: the inset it was told is the one their boxes cover. The left panel runs down beside the hand, so
    /// it shares the tray's band but not the hand's place in it.
    /// </summary>
    async Task ExpectPanelsFitAroundTheBoardAsync()
    {
        string[] overlaps = await ReadPageAsync<string[]>(Page, @"() => {
            const boxes = Object.entries({ 'left panel': '.ll-side--left', 'piles': '.ll-piles',
                                           'hand': '.ll-tray__hand', 'step banner': '.ll-step', 'turn controls': '.ll-tray__controls' })
                .map(([name, selector]) => [name, document.querySelector(selector)?.getBoundingClientRect()])
                .filter(([, box]) => box);
            const overlap = (a, b) => a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;
            return boxes.flatMap(([a, boxA], i) => boxes.slice(i + 1).filter(([, boxB]) => overlap(boxA, boxB)).map(([b]) => `${a} and ${b}`));
        }");
        Assert.That(overlaps, Is.Empty, "panels that overlap");
        // The board follows the panels as they settle, through layout callbacks.
        await Page.WaitForFunctionAsync(@"() => {
            const box = (s) => document.querySelector(s).getBoundingClientRect();
            const measured = { left: Math.round(box('.ll-side--left').right), right: 0,
                               top: 0, bottom: Math.round(innerHeight - box('.ll-tray').top) };
            const told = window.lesserLegendsBoard.inset();
            return ['left', 'right', 'top', 'bottom'].every(side => told[side] === measured[side]);
        }", null, Polled);
    }

    [Test]
    public async Task OnTheDeckScreen_AHeldCardIsDraggedIntoTheDeck_AndASwipeLiftsNothing()
    {
        await OpenHomeAsync(Page);
        await Page.GetByTestId("open-deck").TapAsync();
        await ExpectTestStateAsync(Page, s => s.Screen == "deck", "the deck screen");
        ICDPSession touch = await Page.Context.NewCDPSessionAsync(Page);
        ILocator lifting = Page.Locator(".ll-deck[data-dragging]");

        // A finger held on a tray card lifts it, and the card goes where it is let go.
        (float X, float Y) start = await CentreAsync(Page.GetByTestId("pool-card-ic8"));
        (float X, float Y) end   = await CentreAsync(Page.GetByTestId("deck-card-ic2"));
        await TouchAsync(touch, "touchStart", start);
        await Expect(lifting).ToHaveCountAsync(1);
        await TouchAsync(touch, "touchMove", (start.X + 10, start.Y - 60));
        await TouchAsync(touch, "touchMove", end);
        await TouchAsync(touch, "touchEnd");
        await Expect(lifting).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("deck-card-ic8")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("pool-card-ic2")).ToBeVisibleAsync();

        // On a tablet the inspector opens over the screen for a tapped card, and closes again.
        ILocator inspector = Page.GetByTestId("inspector");
        await Expect(inspector).ToBeHiddenAsync();
        await Page.GetByTestId("deck-card-ic8").TapAsync();
        await Expect(inspector).ToBeVisibleAsync();
        await Page.GetByTestId("inspect-close").TapAsync();
        await Expect(inspector).ToBeHiddenAsync();

        // A finger that moves at once is swiping the tray, and lifts nothing.
        start = await CentreAsync(Page.GetByTestId("pool-card-ic9"));
        end   = await CentreAsync(Page.GetByTestId("deck-card-ic3"));
        await TouchAsync(touch, "touchStart", start);
        await TouchAsync(touch, "touchMove", (start.X + 30, start.Y - 40));
        await TouchAsync(touch, "touchMove", end);
        await TouchAsync(touch, "touchEnd");
        await Expect(lifting).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("deck-card-ic3")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("pool-card-ic9")).ToBeVisibleAsync();
    }

    static async Task<(float X, float Y)> CentreAsync(ILocator element)
    {
        LocatorBoundingBoxResult box = (await element.BoundingBoxAsync())!;
        return (box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    /// <summary>
    /// Send one touch event through the browser's input, with a finger at each point, numbered in order. A touchEnd
    /// with no points lifts every finger.
    /// </summary>
    static Task TouchAsync(ICDPSession touch, string type, params (float X, float Y)[] points) =>
        touch.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object>
        {
            ["type"]        = type,
            ["touchPoints"] = points.Select((point, id) => new Dictionary<string, object> { ["x"] = point.X, ["y"] = point.Y, ["id"] = id }).ToArray(),
        });

    /// <summary>Spread two fingers apart around a point, or with <paramref name="spread"/> false, bring them together.</summary>
    static async Task PinchAsync(ICDPSession touch, float x, float y, bool spread)
    {
        float[] gaps = spread ? new float[] { 10, 40, 70, 100 } : new float[] { 100, 70, 40, 10 };
        await TouchAsync(touch, "touchStart", (x - gaps[0], y), (x + gaps[0], y));
        foreach (float gap in gaps.Skip(1))
            await TouchAsync(touch, "touchMove", (x - gap, y), (x + gap, y));
        await TouchAsync(touch, "touchEnd");
    }
}
