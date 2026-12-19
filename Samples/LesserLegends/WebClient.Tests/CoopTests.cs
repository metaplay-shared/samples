using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// The co-op queue: two players paired into one battle, each shown who the other is before the battle opens, a lone
/// player's search panel, and a lone player given the sidekick after the queue's fill wait (<c>Matchmaking:FillWait</c>: 20 seconds, and 6 under <c>run_e2e.py</c>).
/// Two searches of one lane inside one fill wait are paired, so each test searches in a lane of its own
/// (<see cref="CoopLane"/>), and runs alongside the other tests. Each holds <see cref="CoopQueue"/> shared from its
/// search until it has left the queue.
/// </summary>
[TestFixture]
public class CoopTests : LegendsPageTest
{
    /// <summary>The queue's fill wait plus the time for a battle to be set up.</summary>
    const int FillTimeout = 60000;

    static readonly Stopwatch Clock = Stopwatch.StartNew();

    /// <summary>A progress line with the time, so a slow step shows in the test output.</summary>
    static void Step(string what) => TestContext.Out.WriteLine($"[{Clock.Elapsed.TotalSeconds,7:F1}s] {what}");

    /// <summary>
    /// Run in a page: wait until its board is playing back the partner's card, which its tray names, while its input is
    /// free and its hero acts, then click the first playable card at once. Resolves to JSON with the test state (as
    /// JSON) and the tray's prompt at the click.
    /// </summary>
    const string ClickWhileTheBoardPlaysTheOthersPlay =
        """
        () => new Promise(resolve => {
            const tick = async () => {
                const json = await DotNet.invokeMethodAsync('WebClient', 'GetTestState');
                const state = JSON.parse(json);
                const card = document.querySelector("[data-testid='hand'] .ll-card--playable");
                const prompt = document.querySelector("[data-testid='act-prompt']")?.textContent ?? "";
                if (state.Trailing && !state.InputHeld && state.Acting && card && prompt.includes(" plays ")) {
                    card.click();
                    resolve(JSON.stringify({ state: json, prompt }));
                    return;
                }
                setTimeout(tick, 10);
            };
            tick();
        })
        """;

    /// <summary>
    /// Both players search and are paired, and both reach round 1's party turn with both seats connected and the board
    /// caught up. Before the battle opens, each player's search panel shows the other: the open seat turns into the
    /// partner's hero and name, and the panel keeps its size throughout. Both pages search in one lane. The queue is
    /// held only until both are in the battle, not while their boards play its start.
    /// </summary>
    async Task<TestState[]> StartCoopAsync(IPage a, IPage b)
    {
        TestState?[] home = await Task.WhenAll(TestStateAsync(a), TestStateAsync(b));
        await Task.WhenAll(WatchSearchAsync(a), WatchSearchAsync(b));
        using (await CoopQueue.TakeAsync())
        {
            await Task.WhenAll(a.GetByTestId("play-coop").ClickAsync(), b.GetByTestId("play-coop").ClickAsync());
            Func<TestState, bool> paired = s => s.Screen == "battle" && s.MySeat >= 0;
            await Task.WhenAll(
                ExpectTestStateAsync(a, paired, "a battle", FillTimeout),
                ExpectTestStateAsync(b, paired, "a battle", FillTimeout));
        }
        SearchSeen[] seen = await Task.WhenAll(SearchSeenAsync(a), SearchSeenAsync(b));
        for (int index = 0; index < 2; index++)
        {
            string other = home[1 - index]!.PlayerName!;
            Assert.That((seen[index].Partner, seen[index].PartnerName), Is.EqualTo(("player", other)), $"player {index} was shown the partner before the battle opened");
            Assert.That(seen[index].Stages.Last(), Is.EqualTo("found"));
            Assert.That(seen[index].Sizes, Has.Count.EqualTo(1), $"the search panel kept its size through {string.Join(", ", seen[index].Stages)}");
        }
        Func<TestState, bool> started = s => s.BattlePhase == "Heroes" && s.Round == 1 && !s.Trailing
                                           && s.SeatStatus != null && s.SeatStatus.All(status => status == "connected");
        return await Task.WhenAll(
            ExpectTestStateAsync(a, started, "round 1 with both seats connected", BattleTimeout),
            ExpectTestStateAsync(b, started, "round 1 with both seats connected", BattleTimeout));
    }

    [Test]
    public async Task TwoPlayers_ShareABattle_AndOneLeaves()
    {
        IPage a = Page;
        IPage b = await NewPlayerPageAsync();
        string url = GameUrlWith($"speed=0.1&{CoopLane.NewQuery()}");
        TestState[] home = await Task.WhenAll(OpenHomeAsync(a, url), OpenHomeAsync(b, url));
        Assert.That(home[0].PlayerId, Is.Not.EqualTo(home[1].PlayerId));

        Step("home screens up");
        // Both search and land in the same battle, in seats 0 and 1. The battle starts as soon as both have arrived,
        // with nothing to choose, so both reach round 1 on one island with both seats connected.
        TestState[] turn = await StartCoopAsync(a, b);
        Assert.That(turn[0].SeatPlayers, Is.EqualTo(new[] { home[0].PlayerId, home[1].PlayerId }).Or.EqualTo(new[] { home[1].PlayerId, home[0].PlayerId }));
        Assert.That(turn[1].SeatPlayers, Is.EqualTo(turn[0].SeatPlayers), "both players see the same seats");
        Assert.That(new[] { turn[0].MySeat, turn[1].MySeat }, Is.EquivalentTo(new int?[] { 0, 1 }));
        TestState turnA = turn[0];
        TestState turnB = turn[1];
        Assert.That(turnA.Island, Is.Not.Null);
        Assert.That(turnB.Island, Is.EqualTo(turnA.Island));
        Assert.That((turnA.Acting, turnB.Acting), Is.EqualTo((true, true)), "both heroes act in the party turn");
        int seatA = turnA.MySeat!.Value;
        int seatB = turnB.MySeat!.Value;
        // The partner is acting with no card in play, so its plaque says it is choosing. Its hero carries a name tag with
        // its player's name, placed over the figure the board draws.
        await Expect(a.GetByTestId($"plaque-status-{seatB}")).ToHaveTextAsync("Choosing");
        await Expect(a.GetByTestId($"plaque-status-{seatA}")).ToHaveCountAsync(0);
        string nameB = await PlayerNameAsync(a, seatB);
        await ExpectNameTagOverHeroAsync(a, seatB, nameB);
        await Expect(a.GetByTestId($"board-tag-{seatA}")).ToHaveCountAsync(0);
        await ShotAsync(a, "coop-party-turn-a");
        await ShotAsync(b, "coop-party-turn-b");

        Step("round 1 party turn reached");
        await SignalEachOtherAsync(a, b, seatA, seatB);

        Step("signals seen");
        // A plays one card, a move when it has one, while B is still acting, and B's board shows A's hero where it
        // moved: the partner's play reaches the other board, and the card rules are unit-tested. A ends the turn, and
        // the round waits for B. In a hand with no move for A, B plays one, and A's board shows it.
        bool moveSeen = false;
        Func<IPage, int, Func<(int Q, int R), Task>> watchedBy = (watcher, seat) => async moved =>
        {
            await watcher.WaitForFunctionAsync(
                $"() => window.lesserLegendsBoard.figures().some(f => f.id === {seat} && f.side === 'hero' && f.q === {moved.Q} && f.r === {moved.R})",
                null, new PageWaitForFunctionOptions(Polled) { Timeout = 15000 });
            moveSeen = true;
            await ShotAsync(watcher, $"coop-partner-moved-seat{seat}");
        };
        await PlayMyTurnAsync(a, watchedBy(b, seatA), maxCards: 1);
        TestState waiting = await ExpectTestStateAsync(a, s => s.Acting == false && !s.Trailing, "A's turn ended");
        Assert.That(waiting.Round, Is.EqualTo(1), "the enemies wait for B");
        Assert.That(waiting.TurnsEnded![seatB], Is.False);
        await Expect(b.GetByTestId($"plaque-status-{seatA}")).ToHaveTextAsync("Ready", new() { Timeout = 15000 });
        await Expect(a.GetByTestId($"plaque-status-{seatA}")).ToHaveTextAsync("Turn ended");
        await ShotAsync(b, "coop-partner-ready-b");
        if (!moveSeen)
            await PlayMyTurnAsync(b, watchedBy(a, seatB), maxCards: 1, endTurn: false);
        Assert.That(moveSeen, Is.True, "a hero moved, and the partner's board shows it at the hex it moved to");

        Step("A ended the turn");
        // B leaves for good while the round waits for B: A sees B's seat covered by the sidekick.
        await LeaveBattleAsync(b);
        await ExpectTestStateAsync(a, s => s.SeatStatus != null && s.SeatStatus[seatB] == "covered", "B's seat covered");
        await Expect(a.GetByTestId($"plaque-presence-{seatB}")).ToHaveClassAsync(new Regex("ll-presence--off"));

        Step("B left");
        // From here the two players go their own ways at once: B's part never touches A's battle.
        await Task.WhenAll(ReloadAndPlaySoloAsync(), PlayOnWithTheSidekickAsync());

        // B reloads and is not attached to the battle again; B can start a new solo battle. A session attaches the
        // battles its player is seated in before it reports itself connected (Reload_ReattachesToTheSameBattle in
        // SoloBattleTests holds the client to that), so B's first connected state already says whether B is in one. B's state
        // is read once more when the home screen offers solo play, with no wait of its own: that catches a battle attached
        // later in the session only if it attached by then.
        async Task ReloadAndPlaySoloAsync()
        {
            await b.GotoAsync(GameUrl);
            TestState session = await ExpectTestStateAsync(b, s => s.ConnectionStatus == "Connected" && s.TotalLogins == 2, "B's second session", BootTimeout);
            Assert.That(session.BattlePhase, Is.Null, "B is not attached to the battle B left");
            await Expect(b.GetByTestId("play-coop")).ToBeVisibleAsync();
            Assert.That((await TestStateAsync(b))?.BattlePhase, Is.Null, "B was attached to the battle B left after the session started");
            TestState solo = await StartSoloAsync(b);
            Assert.That(solo.SeatPlayers, Is.Not.EqualTo(turnA.SeatPlayers), "a new battle");
            Assert.That(solo.MySeats, Is.EqualTo(new[] { 0, 1 }), "B plays both heroes");
            Step("B started a solo battle");
        }

        // A's battle goes on with the sidekick in B's seat: it ends B's turn, and the enemies' turn brings round 2.
        async Task PlayOnWithTheSidekickAsync()
        {
            await ExpectPartyTurnAsync(a, 2);
            await Expect(a.GetByTestId($"plaque-presence-{seatB}")).ToHaveClassAsync(new Regex("ll-presence--off"));
        }
    }

    /// <summary>
    /// A Alt-clicks B's hero, which pings it and does nothing else: B's board marks the hex, and A's hero says "Help!" in
    /// a speech balloon over it, in place of its name tag, on both screens. A's pings of an enemy and of an empty hex
    /// say "Attack!" and "Here!" and mark their hexes the same way. A's mouse comes to rest on B's hero, and B's board marks that hex as
    /// A's pointer. The rules of signals are unit-tested, and the balloons' placement too; this proves the gesture, the
    /// relay and the partner's board.
    /// </summary>
    async Task SignalEachOtherAsync(IPage a, IPage b, int seatA, int seatB)
    {
        await Expect(a.GetByTestId("signal")).ToBeVisibleAsync();
        TestState before = (await TestStateAsync(a))!;
        Assert.That(before.CanSignal, Is.True);
        await ExpectBoardReadyAsync(a);
        await a.WaitForFunctionAsync("() => window.lesserLegendsBoard.figures().filter(f => f.side === 'hero').length === 2", null, Polled);
        (int Q, int R) heroA = (await HeroOnBoardAsync(a, seatA))!.Value;
        (int Q, int R) heroB = (await HeroOnBoardAsync(a, seatB))!.Value;

        // A Alt-clicks B's hero on its standee's upper body, which no figure in front of it covers.
        await AltClickAsync(a, await StandeeAtAsync(a, seatB, heroB, 0.35));
        // The balloons show for as long as the ping, 3.5 s, so they are looked for first, on both screens at once.
        await Task.WhenAll(
            Expect(a.GetByTestId($"speech-{seatA}")).ToHaveTextAsync("Help!"),
            ExpectSpeechAsync(b, seatA, heroA, heroB, "Help!"));
        await Expect(b.GetByTestId($"board-tag-{seatA}")).ToBeHiddenAsync();
        await ShotAsync(b, "coop-partner-ping-b");
        await ExpectTestStateAsync(b, s => s.LastPingReceived == $"Help {heroB.Q},{heroB.R}", "B's board shows A's ping on B's hero");

        // Every kind marks its hex, by each way to ping. A Alt-clicks an enemy on its standee's upper body, which stands
        // over the hexes behind its own, and the ping goes to the enemy's hex. Then A arms the signal button, as a touch
        // player does, and clicks the empty hex beside A's hero nearest the bottom of the screen, which no standee
        // covers. Each ping replaces A's balloon.
        JsonElement targets = await ReadPageAsync<JsonElement>(a,
            $$"""
            () => {
                const b = window.lesserLegendsBoard, figs = b.figures();
                const foe = figs.find(f => f.side !== 'hero' && b.figureTop(f.id));
                const empty = [[1, 0], [1, -1], [0, -1], [-1, 0], [-1, 1], [0, 1]]
                    .map(([dq, dr]) => ({ q: {{heroA.Q}} + dq, r: {{heroA.R}} + dr }))
                    .filter(h => b.screenOf(h.q, h.r) && !figs.some(f => f.q === h.q && f.r === h.r))
                    .sort((x, y) => b.screenOf(y.q, y.r).y - b.screenOf(x.q, x.r).y)[0];
                return { foe: foe ? [foe.id, foe.q, foe.r] : null, empty: empty ? [empty.q, empty.r] : null };
            }
            """);
        JsonElement foeAt = targets.GetProperty("foe");
        JsonElement emptyAt = targets.GetProperty("empty");
        Assert.That(foeAt.ValueKind, Is.EqualTo(JsonValueKind.Array), "an enemy is drawn on A's board");
        Assert.That(emptyAt.ValueKind, Is.EqualTo(JsonValueKind.Array), "A's hero has an empty hex beside it on screen");
        (int Q, int R) foe = (foeAt[1].GetInt32(), foeAt[2].GetInt32());
        await AltClickAsync(a, await StandeeAtAsync(a, foeAt[0].GetInt32(), foe, 0.35));
        await ExpectSpeechAsync(b, seatA, heroA, foe, "Attack!");

        (int Q, int R) empty = (emptyAt[0].GetInt32(), emptyAt[1].GetInt32());
        await a.GetByTestId("signal").ClickAsync();
        await ClickHexAsync(a, empty.Q, empty.R);
        await ExpectSpeechAsync(b, seatA, heroA, empty, "Here!");
        TestState pinged = (await TestStateAsync(a))!;
        Assert.That((pinged.PingsSent, pinged.IntentsSent), Is.EqualTo((before.PingsSent + 3, before.IntentsSent)), "the pings sent no intent");

        await HoverHexAsync(a, heroB.Q, heroB.R);
        await ExpectTestStateAsync(b, s => s.PointerShown == $"{heroB.Q},{heroB.R}", "B's board marks where A's mouse rests");
        await ShotAsync(b, "coop-partner-pointer-b");

        // A's mouse rests on a card in A's hand: B sees that card beside A's plaque, and it goes when the mouse leaves
        // the hand.
        ILocator card = a.Locator("[data-testid='hand'] .ll-fan__slot[data-card]").Last;
        string raised = (await card.GetAttributeAsync("data-card"))!;
        await card.HoverAsync();
        await Expect(b.GetByTestId($"raised-card-{seatA}")).ToHaveAttributeAsync("data-card", raised);
        await ShotAsync(b, "coop-partner-raised-b");
        await HoverHexAsync(a, heroB.Q, heroB.R);
        await Expect(b.GetByTestId($"raised-card-{seatA}")).ToHaveCountAsync(0);
    }

    /// <summary>The player name on a seat's plaque, without the marks after it.</summary>
    static async Task<string> PlayerNameAsync(IPage page, int seat)
        => (await page.GetByTestId($"plaque-{seat}").Locator(".ll-plaque__player").InnerTextAsync()).Split('(', '·')[0].Trim();

    /// <summary>
    /// Where on the screen the standee of figure <paramref name="id"/>, standing on <paramref name="hex"/>, is, the share
    /// <paramref name="down"/> of the way from the top of its head to its base.
    /// </summary>
    static async Task<(float X, float Y)> StandeeAtAsync(IPage page, int id, (int Q, int R) hex, double down)
    {
        JsonElement at = await ReadPageAsync<JsonElement>(page,
            $$"""
            () => {
                const b = window.lesserLegendsBoard, base = b.screenOf({{hex.Q}}, {{hex.R}}), top = b.figureTop({{id}});
                return [top.x, top.y + {{down.ToString(System.Globalization.CultureInfo.InvariantCulture)}} * (base.y - top.y)];
            }
            """);
        return (at[0].GetSingle(), at[1].GetSingle());
    }

    /// <summary>Alt-click the screen at <paramref name="at"/>, which pings.</summary>
    static async Task AltClickAsync(IPage page, (float X, float Y) at)
    {
        await page.Keyboard.DownAsync("Alt");
        await page.Mouse.ClickAsync(at.X, at.Y);
        await page.Keyboard.UpAsync("Alt");
    }

    /// <summary>
    /// On <paramref name="page"/>, the hero of <paramref name="seat"/>, standing on <paramref name="speaker"/>, says
    /// <paramref name="word"/> in a balloon over that hex, and the board marks the pinged hex <paramref name="pinged"/>.
    /// </summary>
    async Task ExpectSpeechAsync(IPage page, int seat, (int Q, int R) speaker, (int Q, int R) pinged, string word)
    {
        ILocator balloon = page.GetByTestId($"speech-{seat}");
        await Expect(balloon).ToHaveTextAsync(word);
        await Expect(balloon).ToBeVisibleAsync();
        // Popped in: its opacity runs on the ping's age (speech.js).
        await page.WaitForFunctionAsync(
            $"() => +getComputedStyle(document.querySelector(\"[data-testid='speech-{seat}']\")).opacity > 0.5", null, Polled);
        JsonElement at = await ReadPageAsync<JsonElement>(page,
            $$"""
            () => {
                const box = document.querySelector("[data-testid='speech-{{seat}}']").getBoundingClientRect();
                const hex = window.lesserLegendsBoard.screenOf({{speaker.Q}}, {{speaker.R}});
                const marked = window.lesserLegendsBoard.pings().some(p => p.q === {{pinged.Q}} && p.r === {{pinged.R}});
                return { dx: box.left + box.width / 2 - hex.x, dy: hex.y - box.bottom, marked };
            }
            """);
        Assert.That(Math.Abs(at.GetProperty("dx").GetDouble()), Is.LessThan(90), "the balloon is over the speaker's hex");
        Assert.That(at.GetProperty("dy").GetDouble(), Is.InRange(0, 400), "the balloon is above the speaker's hex");
        Assert.That(at.GetProperty("marked").GetBoolean(), Is.True, "the board marks the pinged hex");
    }

    /// <summary>The name tag over a seat's hero says <paramref name="name"/>, and the board has placed it over the hero's hex.</summary>
    async Task ExpectNameTagOverHeroAsync(IPage page, int seat, string name)
    {
        ILocator tag = page.GetByTestId($"board-tag-{seat}");
        await Expect(tag).ToHaveTextAsync(name);
        // The tag shows once the board has drawn the hero (board-bridge.js placeTags). On a loaded machine the board
        // can be built and draw its first frames seconds after the client's state is in round 1, so the wait is on the
        // board, with a battle's time, and the tag is visible from that frame on.
        await page.WaitForFunctionAsync($"() => window.lesserLegendsBoard?.isReady() && window.lesserLegendsBoard.figureTop({seat}) !== null",
            null, new PageWaitForFunctionOptions(Polled) { Timeout = BattleTimeout });
        await Expect(tag).ToBeVisibleAsync();
        (int Q, int R) hero = (await HeroOnBoardAsync(page, seat))!.Value;
        JsonElement at = await ReadPageAsync<JsonElement>(page,
            $$"""
            () => {
                const tag = document.querySelector("[data-testid='board-tag-{{seat}}']").getBoundingClientRect();
                const hex = window.lesserLegendsBoard.screenOf({{hero.Q}}, {{hero.R}});
                return { dx: tag.left + tag.width / 2 - hex.x, dy: hex.y - tag.bottom };
            }
            """);
        Assert.That(Math.Abs(at.GetProperty("dx").GetDouble()), Is.LessThan(60), "the tag is over the hero's hex");
        Assert.That(at.GetProperty("dy").GetDouble(), Is.InRange(0, 300), "the tag is above the hero's hex");
    }

    [Test]
    public async Task Search_ShowsCountdown_AndCancelReturnsHome()
    {
        await OpenHomeAsync(Page, GameUrlWith($"speed=0.1&{CoopLane.NewQuery()}"));
        await WatchSearchAsync(Page);

        TestState state;
        using (await CoopQueue.TakeAsync())
        {
            // The search, its countdown in the panel and the cancel share one deadline.
            await Page.GetByTestId("play-coop").ClickAsync();
            Stopwatch searching = Stopwatch.StartNew();
            int Remaining() => Math.Max(1, CancelWithinMs - (int)searching.ElapsedMilliseconds);
            await ExpectTestStateAsync(Page, s => s.Matchmaking == "Queued", "a search", Remaining());
            await Expect(Page.GetByTestId("search-countdown")).ToHaveTextAsync(new Regex(@"\d"), new() { Timeout = Remaining() });
            // The hero, the island and the deck hold still while the search is up, for the keyboard too.
            await Expect(Page.Locator("section.ll-home[inert]")).ToHaveCountAsync(1, new() { Timeout = Remaining() });
            await Page.GetByTestId("search-cancel").ClickAsync(new() { Timeout = Remaining() });

            state = await ExpectTestStateAsync(Page, s => s.Matchmaking == "Idle" || s.Screen == "battle", "the search cancelled");
        }
        Assert.That(state.Screen, Is.EqualTo("home"),
            $"the search became a battle with the sidekick: the cancel, sent within {CancelWithinMs} ms, did not reach the queue before its fill wait (Matchmaking:FillWait in e2e.toml) ended");
        await Expect(Page.GetByTestId("search-panel")).ToBeHiddenAsync();
        await Expect(Page.Locator("section.ll-home[inert]")).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("play-coop")).ToBeEnabledAsync();
        SearchSeen seen = await SearchSeenAsync(Page);
        Assert.That(seen.Stages, Does.Contain("searching").And.Contain("cancelling"));
        Assert.That(seen.Sizes, Has.Count.EqualTo(1), $"the search panel kept its size through {string.Join(", ", seen.Stages)}");
    }

    [Test]
    public async Task ThePlayerKeepsActing_WhileThePartnersPlayPlaysBack()
    {
        IPage a = Page;
        IPage b = await NewPlayerPageAsync();
        string url = GameUrlWith($"speed=0.1&{CoopLane.NewQuery()}");
        await Task.WhenAll(OpenHomeAsync(a, url), OpenHomeAsync(b, url));

        TestState[] turn = await StartCoopAsync(a, b);
        string nameB = await PlayerNameAsync(a, turn[1].MySeat!.Value);
        // A's board plays the beats at three times their full length from here on, so B's card plays back on A's board
        // for a few seconds, long enough to act in the middle of it on a busy machine.
        await RunOnPageAsync(a, PlaybackSpeed.Slow);

        // B plays a card. While A's board plays it back, A's input is not held, and A plays a card of its own. The
        // playback is short enough that polling from the test can miss it on a loaded machine, so A's page watches
        // for it and clicks the card itself, and reports the state it clicked in. The script waits for the playback, so
        // it gets a battle's time. B's failure, if B's play fails first, is the test's failure.
        Task<JsonElement> clicked = ReadPageAsync<JsonElement>(a, ClickWhileTheBoardPlaysTheOthersPlay, TimeSpan.FromMilliseconds(BattleTimeout));
        Task bPlays = PlayMyTurnAsync(b, maxCards: 1, endTurn: false);
        if (await Task.WhenAny(clicked, bPlays) == bPlays && bPlays.IsFaulted)
            await bPlays;
        JsonElement clickedIn = default;
        try
        {
            clickedIn = await clicked;
        }
        catch (TimeoutException)
        {
            Assert.Fail("A's board never played B's card back with A's input free and B's card named in A's tray");
        }
        using JsonDocument clickedAt = JsonDocument.Parse(clickedIn.GetString()!);
        TestState during = JsonSerializer.Deserialize(clickedAt.RootElement.GetProperty("state").GetString()!, TestStateJson.Default.TestState)!;
        Assert.That((during.Trailing, during.InputHeld, during.ActiveCard), Is.EqualTo((true, false, (string?)null)), "A clicked while B's play played back");
        Assert.That(clickedAt.RootElement.GetProperty("prompt").GetString(), Does.StartWith($"{nameB} plays "), "the tray names the partner by player name");
        await ExpectTestStateAsync(a, s => s.CardsLeft < during.CardsLeft, "A's card played");
        await bPlays;
    }

    /// <summary>
    /// Start now on the search panel forms the battle with the sidekick at once, without waiting out the fill wait.
    /// </summary>
    [Test]
    public async Task StartNow_FormsTheBattleWithTheSidekick_WithoutTheWait()
    {
        await OpenHomeAsync(Page, GameUrlWith($"speed=0.1&{CoopLane.NewQuery()}"));
        await WatchSearchAsync(Page);

        using (await CoopQueue.TakeAsync())
        {
            await Page.GetByTestId("play-coop").ClickAsync();
            await Expect(Page.GetByTestId("search-countdown")).ToBeVisibleAsync(new() { Timeout = 5000 });
            Stopwatch pressed = Stopwatch.StartNew();
            await Page.GetByTestId("search-start-now").ClickAsync();
            await Expect(Page.GetByTestId("search-start-now")).ToBeDisabledAsync();
            TestState battle = await ExpectTestStateAsync(Page, s => s.Screen == "battle" && s.MySeat >= 0, "a battle after Start now", FillTimeout);
            Assert.That(pressed.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)), "sooner than the 6 second fill wait from the press of Play");
            Assert.That(battle.SeatStatus![1 - battle.MySeat!.Value], Is.EqualTo("sidekick"));
        }
        SearchSeen seen = await SearchSeenAsync(Page);
        Assert.That(seen.Partner, Is.EqualTo("sidekick"));
    }

    /// <summary>
    /// A player whose connection closes while searching leaves the queue, although the server keeps their session for a
    /// resume: B searches and closes the game, A then searches in the same lane, and A's battle is formed with the
    /// sidekick after the fill wait. Paired with B, A would wait in a battle for a player who is not there.
    /// </summary>
    [Test]
    public async Task APlayerWhoClosesTheGameWhileSearching_IsNotPaired()
    {
        IPage a = Page;
        IPage b = await NewPlayerPageAsync();
        string url = GameUrlWith($"speed=0.1&{CoopLane.NewQuery()}");
        await Task.WhenAll(OpenHomeAsync(a, url), OpenHomeAsync(b, url));
        await WatchSearchAsync(a);

        TestState battle;
        using (await CoopQueue.TakeAsync())
        {
            await b.GetByTestId("play-coop").ClickAsync();
            await ExpectTestStateAsync(b, s => s.Matchmaking == "Queued", "B's search", CancelWithinMs);
            await b.CloseAsync();
            // The server hears of the closed connection within milliseconds on this machine. The second gives it time to
            // take B's ticket out, so that a failure here means it was not taken out, not that A searched first.
            await Task.Delay(1000);
            await a.GetByTestId("play-coop").ClickAsync();
            battle = await ExpectTestStateAsync(a, s => s.Screen == "battle" && s.MySeat >= 0, "A's battle", FillTimeout);
        }
        Assert.That(battle.SeatStatus![1 - battle.MySeat!.Value], Is.EqualTo("sidekick"), "A was paired with B, whose connection had closed");
        SearchSeen seen = await SearchSeenAsync(a);
        Assert.That(seen.Partner, Is.EqualTo("sidekick"));
    }

    /// <summary>
    /// What a lone player sees: the countdown, the sidekick revealed as the partner, and the sidekick's pings in the battle.
    /// When the queue forms the battle is proven by MatchQueueTests; this test waits out the fill wait only because a
    /// lone player in the queue gets the sidekick no sooner.
    /// </summary>
    [Test]
    public async Task LonePlayer_GetsTheSidekickAfterTheWait()
    {
        await OpenHomeAsync(Page, GameUrlWith($"speed=0.1&{CoopLane.NewQuery()}"));
        await WatchSearchAsync(Page);

        TestState battle;
        using (await CoopQueue.TakeAsync())
        {
            await Page.GetByTestId("play-coop").ClickAsync();
            await Expect(Page.GetByTestId("search-countdown")).ToBeVisibleAsync(new() { Timeout = 5000 });
            battle = await ExpectTestStateAsync(Page, s => s.Screen == "battle" && s.MySeat >= 0, "a battle after the fill wait", FillTimeout);
        }
        // The sidekick is revealed as the partner before the battle opens.
        SearchSeen seen = await SearchSeenAsync(Page);
        Assert.That((seen.Partner, seen.PartnerName), Is.EqualTo(("sidekick", "Sidekick")));

        int other = 1 - battle.MySeat!.Value;
        Assert.That(battle.SeatStatus![other], Is.EqualTo("sidekick"));
        await ExpectPartyTurnAsync(Page, 1);
        // The sidekick announces its moves and targets with pings, as a partner would. It plays its first turn as soon as
        // the battle forms, often before the page has joined the battle, too late for those pings. Unless they came, the
        // player ends the turn at once, and the sidekick's pings of round 2 come to a page in the battle. The player has
        // nobody to signal.
        if ((await TestStateAsync(Page))?.LastPingReceived == null)
            await EndMyTurnAsync(Page);
        await ExpectTestStateAsync(Page, s => s.LastPingReceived != null && s.LastCardRaised != null, "the sidekick's ping and raised card", BattleTimeout);
        Assert.That((await TestStateAsync(Page))!.CanSignal, Is.False);
        await Expect(Page.GetByTestId($"board-tag-{other}")).ToHaveTextAsync("Sidekick");
        await Expect(Page.GetByTestId("signal")).ToHaveCountAsync(0);
    }
}

/// <summary>
/// A lane of the co-op queue for one test (<c>?lane=</c>): the queue pairs only searches of the same lane, so a test that
/// searches in a lane of its own is paired only with its own players, and a lone player in it gets the sidekick.
/// </summary>
static class CoopLane
{
    /// <summary>The query that names a new lane, to add to the page's address.</summary>
    public static string NewQuery() => $"lane={Guid.NewGuid():N}";
}

/// <summary>
/// The tests' co-op searches, which every player's Sea Chart shows whatever their lane: its flare names the player who
/// has waited longest. A test that reads the flare searches alone (<see cref="TakeAloneAsync"/>). Every other test
/// takes the queue shared (<see cref="TakeAsync"/>), alongside the others, from its search until it has left the queue.
/// NUnit runs parallel tests as threads of one process, so static semaphores cover them all.
/// </summary>
static class CoopQueue
{
    /// <summary>Held by the test searching alone, or for all the tests holding the queue shared.</summary>
    static readonly SemaphoreSlim Alone = new SemaphoreSlim(1, 1);
    /// <summary>Guards <see cref="_shared"/>.</summary>
    static readonly SemaphoreSlim Count = new SemaphoreSlim(1, 1);
    static int _shared;

    /// <summary>Wait until no test searches alone, and hold the queue shared until the returned handle is disposed.</summary>
    public static async Task<IDisposable> TakeAsync()
    {
        await Count.WaitAsync();
        try
        {
            if (++_shared == 1)
                await Alone.WaitAsync();
        }
        finally
        {
            Count.Release();
        }
        return new Held(() =>
        {
            Count.Wait();
            try
            {
                if (--_shared == 0)
                    Alone.Release();
            }
            finally
            {
                Count.Release();
            }
        });
    }

    /// <summary>Wait until no other test holds the queue, and hold it alone until the returned handle is disposed.</summary>
    public static async Task<IDisposable> TakeAloneAsync()
    {
        await Alone.WaitAsync();
        return new Held(() => Alone.Release());
    }

    sealed class Held(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}
