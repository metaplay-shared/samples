using System.Diagnostics;
using System.Text.Json;
using Microsoft.Playwright;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// The base of the Lesser Legends browser fixtures: pages for extra players, and the steps of a battle (a hero turn of
/// playing cards on the 3D board, switching heroes, leaving). Every wait is on the client's <see cref="TestState"/> or on the page, never
/// a fixed sleep. Pages open with <c>?speed=0.1</c>, so the board plays a battle's events back quickly.
/// </summary>
public abstract class LegendsPageTest : GamePageTest
{
    /// <summary>Where screenshots go, if <c>E2E_SHOTS_DIR</c> names a directory.</summary>
    static readonly string? ShotsDir = E2EStack.Setting("E2E_SHOTS_DIR");

    /// <summary>Save a screenshot of the page as <c>name.png</c>, when <c>E2E_SHOTS_DIR</c> is set. For pull request images.</summary>
    protected static async Task ShotAsync(IPage page, string name)
    {
        if (ShotsDir == null)
            return;
        Directory.CreateDirectory(ShotsDir);
        await page.ScreenshotAsync(new() { Path = Path.Combine(ShotsDir, $"{name}.png") });
    }

    /// <summary>A cold WebAssembly boot and a session start.</summary>
    protected const int BootTimeout = 60000;

    /// <summary>A battle step that includes the enemies' turns played back on the board.</summary>
    protected const int BattleTimeout = 60000;

    /// <summary>
    /// How long a test's steps from a co-op search to its cancel may take together. It stays well under the fill wait
    /// under <c>run_e2e.py</c> (6 seconds), so the cancel reaches the queue before a battle with the sidekick forms, and a
    /// slow step fails as a timeout.
    /// </summary>
    protected const int CancelWithinMs = 3000;

    /// <summary>
    /// The query that leaves out the battle's entrance (the chart's flight and the cover, Services/BattleEntry.cs), so a
    /// test does not wait it out. The partner's reveal still shows, as the co-op tests read it.
    /// </summary>
    protected const string NoEntrance = "transition=0";

    /// <summary>
    /// The game page against the harness's server, with the board's playback sped up and no battle entrance. Like every
    /// <see cref="GamePageTest.ClientUrl"/>, it draws the 3D views lite (<see cref="GamePageTest.LiteViews"/>).
    /// </summary>
    protected static string GameUrl => GameUrlWith("speed=0.1");

    /// <summary><see cref="GameUrl"/> with the Sea Chart on the home screen, for the tests of the chart.</summary>
    protected static string ChartUrl => GameUrlWith("speed=0.1", chart: true);

    /// <summary>The game page with <paramref name="query"/> and no battle entrance, as <see cref="GameUrl"/> is.</summary>
    protected static string GameUrlWith(string query, bool chart = false) => ClientUrl(query: $"{query}&{NoEntrance}", chart: chart);

    /// <summary>
    /// Options for <c>WaitForFunctionAsync</c> that poll on a timer. Its default polls on animation frames, which come
    /// once a second on the lite board, so a frame-polled wait can sit up to a second past the moment it came true.
    /// </summary>
    protected static PageWaitForFunctionOptions Polled => new() { PollingInterval = 50 };

    readonly List<IBrowser> _browsers = new List<IBrowser>();

    /// <summary>
    /// A page for another player, in a browser of its own: its own stored credentials, so its own guest player, and
    /// its own GPU process, so two boards do not share one. It is checked after the test like the
    /// fixture's page, and closed after that.
    /// </summary>
    protected async Task<IPage> NewPlayerPageAsync()
    {
        IBrowser browser = await BrowserType.LaunchAsync(new BrowserTypeLaunchOptions((await LaunchOptionsAsync())!) { Headless = true });
        lock (_browsers)
            _browsers.Add(browser);
        IBrowserContext context = await browser.NewContextAsync(ContextOptions());
        return Watch(await context.NewPageAsync());
    }

    readonly List<IBrowserContext> _contexts = new List<IBrowserContext>();

    /// <summary>
    /// A browser context for another player in the fixture's browser: storage of its own, so its own guest player, to
    /// seed before a page opens in it. Its pages share the fixture's GPU process. It is closed after the test.
    /// </summary>
    protected async Task<IBrowserContext> NewPlayerContextAsync()
    {
        IBrowserContext context = await Page.Context.Browser!.NewContextAsync(ContextOptions());
        lock (_contexts)
            _contexts.Add(context);
        return context;
    }

    protected override async Task CloseAfterTestAsync()
    {
        IBrowser[]        browsers;
        IBrowserContext[] contexts;
        lock (_browsers)
        {
            browsers = _browsers.ToArray();
            _browsers.Clear();
        }
        lock (_contexts)
        {
            contexts = _contexts.ToArray();
            _contexts.Clear();
        }
        // Every context and browser is closed, even when another fails to close.
        try
        {
            await Task.WhenAll(contexts.Select(context => context.CloseAsync()));
        }
        finally
        {
            await Task.WhenAll(browsers.Select(browser => browser.CloseAsync()));
        }
    }

    public override BrowserNewContextOptions ContextOptions()
        => new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1440, Height = 900 } };

    #region Home

    /// <summary>
    /// What a page's search panel and the battle's entrance showed, as <see cref="WatchSearchAsync"/> recorded it: the
    /// panel's stages in order, each distinct size it had, the partner it revealed (<c>player</c> or <c>sidekick</c>)
    /// and that partner's name, and the cover's stages in order.
    /// </summary>
    protected sealed record SearchSeen(List<string> Stages, List<string> Sizes, string? Partner, string? PartnerName, List<string> Cover);

    /// <summary>
    /// Start recording, in the page itself, what its search panel and the battle's cover show from now on. The reveal
    /// lasts about a second and a half, which polling from the test can miss on a busy machine, so the page records it.
    /// The panel's size is its layout size, which leaves out its entrance's transform.
    /// </summary>
    protected static Task WatchSearchAsync(IPage page) => RunOnPageAsync(page, @"() => {
        const seen = window.__search = { stages: [], sizes: [], partner: null, partnerName: null, cover: [] };
        const note = () => {
            const panel = document.querySelector('[data-testid=search-panel]');
            if (panel) {
                if (seen.stages.at(-1) !== panel.dataset.stage) seen.stages.push(panel.dataset.stage);
                const size = panel.offsetWidth + 'x' + panel.offsetHeight;
                if (!seen.sizes.includes(size)) seen.sizes.push(size);
                const partner = panel.querySelector('[data-testid=search-partner]');
                if (partner && partner.dataset.partner !== 'open') {
                    seen.partner = partner.dataset.partner;
                    seen.partnerName = panel.querySelector('[data-testid=search-partner-name]')?.textContent ?? null;
                }
            }
            const cover = document.querySelector('[data-testid=battle-cover]')?.dataset.stage;
            if (cover && seen.cover.at(-1) !== cover) seen.cover.push(cover);
        };
        window.__searchWatch?.disconnect();
        window.__searchWatch = new MutationObserver(note);
        window.__searchWatch.observe(document.body, { childList: true, subtree: true, attributes: true, characterData: true });
    }");

    /// <summary>Stop recording and return what <see cref="WatchSearchAsync"/> recorded.</summary>
    protected static async Task<SearchSeen> SearchSeenAsync(IPage page)
    {
        JsonElement seen = await ReadPageAsync<JsonElement>(page, "() => { window.__searchWatch.disconnect(); return window.__search; }");
        static List<string> Strings(JsonElement list) => list.EnumerateArray().Select(item => item.GetString()!).ToList();
        return new SearchSeen(Strings(seen.GetProperty("stages")), Strings(seen.GetProperty("sizes")),
            seen.GetProperty("partner").GetString(), seen.GetProperty("partnerName").GetString(), Strings(seen.GetProperty("cover")));
    }

    /// <summary>Open the game on <paramref name="page"/> and wait for the home screen with a selected hero.</summary>
    protected async Task<TestState> OpenHomeAsync(IPage page, string? url = null)
    {
        await page.GotoAsync(url ?? GameUrl);
        TestState home = await ExpectTestStateAsync(page, s => s.ConnectionStatus == "Connected" && s.Screen == "home" && s.Hero != null, "the home screen", BootTimeout);
        if (Interlocked.Exchange(ref _rendererPrinted, 1) == 0)
            await PrintRendererAsync(page);
        return home;
    }

    static int _rendererPrinted;

    /// <summary>
    /// Report, once a run, what draws the pages' WebGL and whether the pages draw lite, so a run that fell back to
    /// software says so. The harness prints the run's summary file, because a passing run's console output is not shown.
    /// A report that fails is reported as such, and does not fail the test that opened the page.
    /// </summary>
    static async Task PrintRendererAsync(IPage page)
    {
        string line;
        try
        {
            string renderer = await ReadPageAsync<string>(page,
                "async () => { const m = await import('/board/board.js'); const fps = m.pageRenderConfig().board.fps; return (m.webglRenderer() || 'none') + (fps ? ', lite: the board at most ' + fps + ' fps' : ', full rate'); }");
            line = $"WebGL: {renderer}";
        }
        catch (Exception error) when (error is PlaywrightException or TimeoutException)
        {
            line = $"WebGL: not read ({error.Message.Split('\n')[0]})";
        }
        TestContext.Progress.WriteLine(line);
        try
        {
            if (E2EStack.Setting("E2E_OUTPUT_DIR") is string outputDir)
                await File.AppendAllTextAsync(Path.Combine(outputDir, "summary.txt"), line + Environment.NewLine);
        }
        catch (IOException)
        {
            // The line is in the test's own output too.
        }
    }

    /// <summary>
    /// Start a solo battle on the Agora, as Play solo on its card on the Sea Chart does, and wait for round 1's
    /// party turn with the board caught up. A solo battle starts as soon as the player arrives, so there is nothing to do
    /// at the muster. The co-op search panel must not show on the way, not even for the round trip to the server, and
    /// the home screen takes no input from the press until the battle shows, not even between the server's answer and
    /// the battle's arrival. With <paramref name="pickHero"/>, that hero is clicked on the shelf in the same task as
    /// Play solo, so the two reach the client service in one frame.
    /// </summary>
    protected async Task<TestState> StartSoloAsync(IPage page, string? pickHero = null)
    {
        await RunOnPageAsync(page, @"() => {
            const seen = window.__soloStart = { dialog: false, inert: false, inputAgain: false };
            window.__soloStartWatch = new MutationObserver(() => {
                if (document.querySelector('[data-testid=search-panel]')) seen.dialog = true;
                const home = document.querySelector('section.ll-home');
                if (home?.hasAttribute('inert')) seen.inert = true;
                else if (home && seen.inert) seen.inputAgain = true;
            });
            window.__soloStartWatch.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['inert'] });
        }");
        await PressPlaySoloAsync(page, pickHero);
        await ExpectTestStateAsync(page, s => s.Screen == "battle" && s.MySeat >= 0, "a solo battle", BattleTimeout);
        JsonElement seen = await ReadPageAsync<JsonElement>(page, @"() => {
            window.__soloStartWatch.disconnect();
            const seen = window.__soloStart;
            delete window.__soloStartWatch;
            delete window.__soloStart;
            return seen;
        }");
        Assert.That(seen.GetProperty("dialog").GetBoolean(), Is.False, "Play solo showed the co-op search panel");
        Assert.That(seen.GetProperty("inputAgain").GetBoolean(), Is.False, "the home screen took input again before the solo battle showed");
        return await ExpectPartyTurnAsync(page, 1);
    }

    /// <summary>
    /// Press Play solo on the Agora, which every hero's level opens, through the Sea Chart's hook: the chart's island
    /// cards are where solo play starts, and most tests leave the chart out (<c>?chart=off</c>), which keeps the hook.
    /// It presses once the home screen has mounted the chart and takes input. With <paramref name="pickHero"/>, that hero is clicked on
    /// the shelf in the same task as the press: a click on the hero already selected does nothing.
    /// </summary>
    protected async Task PressPlaySoloAsync(IPage page, string? pickHero = null)
    {
        string pick = pickHero == null ? "" : $"document.querySelector('[data-testid=hero-{pickHero}]').click();";
        await page.WaitForFunctionAsync($"() => {{ if (document.querySelector('section.ll-home[inert]')) return false; {pick} return window.lesserLegendsChart?.play('agora', true) === true; }}", null, Polled);
    }

    /// <summary>Open the list of past battles on the home screen, from the menu.</summary>
    protected async Task OpenHistoryAsync(IPage page)
    {
        await page.GetByTestId("menu-open").ClickAsync();
        await page.GetByTestId("open-history").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Dialog)).ToContainTextAsync("History");
    }

    /// <summary>Wait for the party turn of <paramref name="round"/> with the board caught up.</summary>
    protected Task<TestState> ExpectPartyTurnAsync(IPage page, int round)
        => ExpectTestStateAsync(page, s => IsPartyTurn(s, round), $"the party turn of round {round}", BattleTimeout);

    /// <summary>Whether the board shows the party turn of <paramref name="round"/>, with nothing left to play back.</summary>
    protected static bool IsPartyTurn(TestState s, int round) => s.BattlePhase == "Heroes" && s.Round == round && !s.Trailing;

    /// <summary>Control the hero of <paramref name="seat"/> in a solo battle, by clicking its plaque.</summary>
    protected async Task SelectSeatAsync(IPage page, int seat)
    {
        await page.GetByTestId($"plaque-{seat}").ClickAsync();
        await ExpectTestStateAsync(page, s => s.MySeat == seat, $"control of seat {seat}");
    }

    #endregion

    #region Act

    /// <summary>What one hero turn did: the cards played, the hexes the hero moved to and the number of attacks it made.</summary>
    protected sealed record TurnReport(List<string> Cards, List<(int Q, int R)> Moves, int Attacks);

    /// <summary>Wait until this player's hero is acting in the party turn and the board has caught up.</summary>
    protected Task<TestState> ExpectMyTurnAsync(IPage page, int timeoutMs = BattleTimeout)
        => ExpectTestStateAsync(page, s => s.BattlePhase == "Heroes" && s.Acting == true && !s.Trailing, "this player's hero acting", timeoutMs);

    /// <summary>
    /// Play this player's hero turn: play up to <paramref name="maxCards"/> cards the hero may play, preferring one that
    /// moves; click a highlighted hex for each move or attack step (moving toward the nearest bandit), skip a step with
    /// nothing to choose. Then end the turn, unless <paramref name="endTurn"/> is
    /// false. Returns once the turn has ended, or with <paramref name="endTurn"/> false, once the last card is done. In a
    /// solo battle ending the turn ends it for both heroes.
    /// <paramref name="afterMove"/> runs after each move the battle has accepted, while the turn is still going.
    /// </summary>
    protected async Task<TurnReport> PlayMyTurnAsync(IPage page, Func<(int Q, int R), Task>? afterMove = null, int maxCards = 2, bool endTurn = true)
    {
        List<string> cards = new List<string>();
        List<(int, int)> moves = new List<(int, int)>();
        int attacks = 0;
        // Each card can be a move and an attack played back on a board drawn in software, on a machine that may be
        // running other suites: a budget per card, and one for ending the turn.
        int budget = BattleTimeout * (maxCards + 1);
        Stopwatch elapsed = Stopwatch.StartNew();
        TestState start = await ExpectMyTurnAsync(page);
        while (true)
        {
            // Every intent sent is answered first, so a click handled after the wait below gave up on it is not mistaken
            // for one that sent nothing.
            TestState state = await ExpectTestStateAsync(page, s => !s.Trailing && s.LastAnswered >= s.IntentsSent,
                "the board catching up, with every intent answered", BattleTimeout);
            if (state.BattlePhase != "Heroes" || state.Acting != true || state.Round != start.Round || state.MySeat != start.MySeat)
                return new TurnReport(cards, moves, attacks);
            if (elapsed.ElapsedMilliseconds > budget)
                Assert.Fail($"The hero turn did not finish within {budget} ms. Its last state: {state}.");

            if (state.StepOp != null)
            {
                if (state.StepChoices > 0)
                {
                    (int q, int r) = await PickHexAsync(page, state);
                    await ClickHexAsync(page, q, r);
                    // The partner's or the sidekick's action can take the hex or the target picked from the choices
                    // read, and then the click sends nothing: read the state again.
                    // The click is handled within milliseconds, so a few seconds tell a click that sent nothing.
                    if (await WaitForStateAsync(page, s => s.IntentsSent > state.IntentsSent || s.BattlePhase != "Heroes", 3000) == null)
                        continue;
                    if (state.StepOp == "Move")
                        moves.Add((q, r));
                    else if (state.StepOp == "Attack")
                        attacks++;
                }
                else
                {
                    ILocator skip = page.GetByTestId("skip-step");
                    await Expect(skip).ToBeEnabledAsync(new() { Timeout = 10000 });
                    await skip.ClickAsync();
                }
            }
            else
            {
                ILocator playable = page.Locator("[data-testid='hand'] .ll-card--playable");
                int count = 0;
                if (cards.Count < maxCards && state.PlayableCards > 0)
                {
                    // The hand is drawn after the state read above: wait for a busy page to mark the cards playable.
                    await Expect(playable.First).ToBeAttachedAsync(new() { Timeout = 10000 });
                    count = await playable.CountAsync();
                }
                if (count == 0)
                {
                    if (!endTurn)
                        return new TurnReport(cards, moves, attacks);
                    ILocator end = page.GetByTestId("end-turn");
                    await Expect(end).ToBeEnabledAsync(new() { Timeout = 10000 });
                    await end.ClickAsync();
                }
                else
                {
                    ILocator choice = playable.First;
                    for (int ndx = 0; ndx < count; ndx++)
                    {
                        if ((await playable.Nth(ndx).InnerTextAsync()).Contains("Move", StringComparison.OrdinalIgnoreCase))
                        {
                            choice = playable.Nth(ndx);
                            break;
                        }
                    }
                    string testId = (await choice.GetAttributeAsync("data-testid"))!;
                    cards.Add(testId.Substring("card-".Length));
                    await choice.ClickAsync();
                }
            }

            // Every click above sends one intent: wait for its answer.
            await ExpectAnswerAsync(page, state);
            if (afterMove != null && state.StepOp == "Move" && moves.Count > 0 && state.StepChoices > 0)
                await afterMove(moves[^1]);
        }
    }

    /// <summary>
    /// Wait for the answer to the one intent sent since <paramref name="before"/> was read: the action it became, or a
    /// refusal. The end of the party turn ends the wait too, because a click then may have sent nothing.
    /// </summary>
    protected Task<TestState> ExpectAnswerAsync(IPage page, TestState before)
        => ExpectTestStateAsync(page, s => s.LastAnswered > before.IntentsSent || s.BattlePhase != "Heroes", "the answer to the intent", 15000);

    /// <summary>End this player's turn at once, without playing a card. In a solo battle that ends both heroes' turns.</summary>
    protected async Task EndMyTurnAsync(IPage page)
    {
        TestState state = await ExpectMyTurnAsync(page);
        ILocator end = page.GetByTestId("end-turn");
        await Expect(end).ToBeEnabledAsync(new() { Timeout = 10000 });
        await end.ClickAsync();
        await ExpectAnswerAsync(page, state);
    }

    /// <summary>The highlighted hex to click: for a move, the one nearest a living bandit; otherwise the first.</summary>
    async Task<(int Q, int R)> PickHexAsync(IPage page, TestState state)
    {
        JsonElement highlights = await ExpectHighlightsAsync(page, state.StepChoices ?? 0);
        List<(int Q, int R)> choices = highlights.EnumerateArray().Select(h => (h.GetProperty("q").GetInt32(), h.GetProperty("r").GetInt32())).ToList();
        if (state.StepOp != "Move")
            return choices[0];

        JsonElement figures = await ReadPageAsync<JsonElement>(page, "() => window.lesserLegendsBoard.figures()");
        List<(int Q, int R)> enemies = figures.EnumerateArray()
            .Where(f => f.GetProperty("side").GetString() == "enemy" && f.GetProperty("alive").GetBoolean())
            .Select(f => (f.GetProperty("q").GetInt32(), f.GetProperty("r").GetInt32()))
            .ToList();
        if (enemies.Count == 0)
            return choices[0];
        return choices.OrderBy(c => enemies.Min(e => HexDistance(c, e))).First();
    }

    protected static int HexDistance((int Q, int R) a, (int Q, int R) b)
        => Game.Logic.Hex.Distance(new Game.Logic.Hex(a.Q, a.R), new Game.Logic.Hex(b.Q, b.R));

    /// <summary>Wait until the board highlights as many choices as the step offers, and return them.</summary>
    protected async Task<JsonElement> ExpectHighlightsAsync(IPage page, int count)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        JsonElement highlights;
        while (true)
        {
            highlights = await ReadPageAsync<JsonElement>(page, "() => window.lesserLegendsBoard.highlights()");
            if (highlights.GetArrayLength() == count && count > 0)
                return highlights;
            if (elapsed.ElapsedMilliseconds > 10000)
                Assert.Fail($"The board highlighted {highlights.GetArrayLength()} hexes, not the {count} the step offers.");
            await Task.Delay(100);
        }
    }

    /// <summary>Wait until the battle's board has loaded and has its first state from the presenter.</summary>
    protected static Task ExpectBoardReadyAsync(IPage page) =>
        page.WaitForFunctionAsync("() => window.lesserLegendsBoard && window.lesserLegendsBoard.isReady()", null, Polled);

    /// <summary>Move the mouse onto hex (<paramref name="q"/>, <paramref name="r"/>) on the 3D board, where the board draws it. Returns where that is.</summary>
    protected async Task<(float X, float Y)> HoverHexAsync(IPage page, int q, int r)
    {
        await ExpectBoardReadyAsync(page);
        JsonElement at = await ReadPageAsync<JsonElement>(page, $"() => window.lesserLegendsBoard.screenOf({q}, {r})");
        Assert.That(at.ValueKind, Is.EqualTo(JsonValueKind.Object), $"hex {q},{r} is on the board");
        float x = (float)at.GetProperty("x").GetDouble();
        float y = (float)at.GetProperty("y").GetDouble();
        await page.Mouse.MoveAsync(x, y);
        return (x, y);
    }

    /// <summary>Click hex (<paramref name="q"/>, <paramref name="r"/>) on the 3D board, where the board draws it.</summary>
    protected async Task ClickHexAsync(IPage page, int q, int r)
    {
        (float x, float y) = await HoverHexAsync(page, q, r);
        await page.Mouse.ClickAsync(x, y);
    }

    /// <summary>
    /// Where on the screen a living figure that passes <paramref name="filter"/>, a JavaScript expression of the board
    /// figure <c>f</c>, stands, clear of the panels around the board and of anything drawn over it there.
    /// </summary>
    protected static async Task<(float X, float Y)> FigureOnScreenAsync(IPage page, string filter, string what)
    {
        // Once the board is ready, the spot, or "none" when no such figure stands in the open.
        IJSHandle found = await page.WaitForFunctionAsync($@"() => {{
            const board = window.lesserLegendsBoard;
            if (!board || !board.isReady()) return null;
            const spots = board.figures().filter(f => f.alive && ({filter})).map(f => board.screenOf(f.q, f.r));
            const inset = board.inset();
            return spots.find(s => s && s.x > inset.left + 30 && s.x < innerWidth - inset.right - 30 && s.y > inset.top + 30 && s.y < innerHeight - inset.bottom - 30
                                   && document.elementFromPoint(s.x, s.y)?.tagName === 'CANVAS') ?? 'none';
        }}", null, Polled);
        JsonElement at = await found.JsonValueAsync<JsonElement>();
        Assert.That(at.ValueKind, Is.EqualTo(JsonValueKind.Object), $"{what} stands in the open part of the board");
        return ((float)at.GetProperty("x").GetDouble(), (float)at.GetProperty("y").GetDouble());
    }

    /// <summary>Where the board shows the hero of <paramref name="seat"/>.</summary>
    protected async Task<(int Q, int R)?> HeroOnBoardAsync(IPage page, int seat)
    {
        JsonElement figures = await ReadPageAsync<JsonElement>(page, "() => window.lesserLegendsBoard.figures()");
        foreach (JsonElement figure in figures.EnumerateArray())
        {
            // A hero's figure id is its seat.
            if (figure.GetProperty("id").GetInt32() == seat && figure.GetProperty("side").GetString() == "hero")
                return (figure.GetProperty("q").GetInt32(), figure.GetProperty("r").GetInt32());
        }
        return null;
    }

    #endregion

    #region Leaving

    /// <summary>Choose Leave battle in the menu and confirm, and wait for the home screen.</summary>
    protected async Task LeaveBattleAsync(IPage page)
    {
        await page.GetByTestId("menu-open").ClickAsync();
        await page.GetByTestId("menu-leave").ClickAsync();
        await page.GetByTestId("leave-confirm").ClickAsync();
        await ExpectTestStateAsync(page, s => s.Screen == "home", "the home screen after leaving", BattleTimeout);
    }

    /// <summary>
    /// End the battle and go home: call a retreat if the battle allows one and it ends the battle (a sidekick partner),
    /// otherwise leave. Holds whether or not a retreat needs the partner's agreement.
    /// </summary>
    protected async Task EndBattleAsync(IPage page)
    {
        ILocator retreat = page.GetByTestId("retreat-call");
        if (await retreat.IsVisibleAsync() && await retreat.IsEnabledAsync())
        {
            await retreat.ClickAsync();
            // A call that waits for a human partner leaves the battle running: then the player leaves instead.
            TestState? state = await WaitForStateAsync(page, s => s.BattleEnded || s.Screen != "battle", 15000);
            if (state is { BattleEnded: true, Screen: "battle" })
            {
                await page.GetByTestId("return-home").ClickAsync();
                await ExpectTestStateAsync(page, s => s.Screen == "home", "the home screen after the result", BattleTimeout);
                return;
            }
            if (state != null)
                return;
        }
        await LeaveBattleAsync(page);
    }

    /// <summary>The first state that satisfies <paramref name="condition"/>, or null if none does in time.</summary>
    protected async Task<TestState?> WaitForStateAsync(IPage page, Func<TestState, bool> condition, int timeoutMs)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        while (elapsed.ElapsedMilliseconds < timeoutMs)
        {
            TestState? state = await TestStateAsync(page);
            if (state != null && condition(state))
                return state;
            await Task.Delay(100);
        }
        return null;
    }

    #endregion
}
