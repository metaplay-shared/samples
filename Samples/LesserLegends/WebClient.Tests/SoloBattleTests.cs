using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// A solo battle, where the player controls both heroes: switching between them, a full round, a card's play shown on
/// the plaque and its flight to its pile, the keys that move the camera, and a reload in the middle of a battle.
/// </summary>
[TestFixture]
public class SoloBattleTests : LegendsPageTest
{
    [Test]
    public async Task PlaysARoundWithBothHeroes_ThenEndsAndRecordsTheBattle()
    {
        TestState home = await OpenHomeAsync(Page);
        // The heroes' names as the shelf shows them: the selected hero leads the battle's record. The other hero is
        // picked in the same frame as Play solo, and the server reads the pick before the request, so it leads.
        string selectedName = await Page.Locator(".ll-hero--selected .ll-hero__name").InnerTextAsync();
        string otherName = await Page.Locator(".ll-hero:not(.ll-hero--selected) .ll-hero__name").InnerTextAsync();
        string otherId = home.Hero == "thessa" ? "evadne" : "thessa";
        TestState start = await StartSoloAsync(Page, pickHero: otherId);
        Assert.That(start.MySeats, Is.EqualTo(new[] { 0, 1 }), "the player holds both seats");
        Assert.That(start.SeatPlayers, Is.EqualTo(new[] { home.PlayerId, home.PlayerId }));
        Assert.That(start.SeatStatus, Is.EqualTo(new[] { "connected", "connected" }), "no sidekick");
        await Expect(Page.GetByTestId("hud-round")).ToHaveTextAsync("1");

        // Tab and the plaques switch the hero the player controls.
        int first = start.MySeat!.Value;
        await Expect(Page.GetByTestId("battle")).ToHaveAttributeAsync("data-tab-switches", "true");
        await Page.Keyboard.PressAsync("Tab");
        await ExpectTestStateAsync(Page, s => s.MySeat == 1 - first, "Tab switched hero");
        // Each hero plays its cards. The plaque of the hero controlled is marked, and the hand shown follows it.
        int moved = 0;
        foreach (int seat in new[] { first, 1 - first })
        {
            await SelectSeatAsync(Page, seat);
            await Expect(Page.GetByTestId($"plaque-{seat}")).ToHaveClassAsync(new Regex("ll-plaque--me"));
            await Expect(Page.GetByTestId("hand")).ToHaveAttributeAsync("data-seat", seat.ToString());
            await PlayMyTurnAsync(Page, async hex =>
            {
                // The board shows the hero where it moved, once it has played the move back.
                await ExpectTestStateAsync(Page, s => !s.Trailing, "the move played back");
                Assert.That(await HeroOnBoardAsync(Page, seat), Is.EqualTo(((int, int)?)hex));
                moved++;
            }, endTurn: false);
        }
        Assert.That(moved, Is.GreaterThan(0), "a hero moved to a highlighted hex");

        // With no card play left, End turn calls for the press. It stays on screen through the enemies' turn, disabled.
        await Expect(Page.Locator(".ll-endturn--ready")).ToHaveCountAsync(1);
        await RunOnPageAsync(Page, @"() => {
            const seen = window.__endTurn = { missing: false, enemies: false, enabledForEnemies: false };
            const look = () => {
                const button = document.querySelector('[data-testid=end-turn]');
                if (!button || getComputedStyle(button).visibility !== 'visible') seen.missing = true;
                else if (document.querySelector('[data-testid=battle]')?.dataset.phase !== 'Heroes') {
                    seen.enemies = true;
                    if (!button.disabled) seen.enabledForEnemies = true;
                }
            };
            window.__endTurnWatch = new MutationObserver(look);
            window.__endTurnWatch.observe(document.body, { childList: true, subtree: true, attributes: true });
        }");
        // One End turn ends the turn of both heroes.
        await EndMyTurnAsync(Page);

        await ExpectPartyTurnAsync(Page, 2);
        JsonElement endTurn = await ReadPageAsync<JsonElement>(Page, @"() => {
            window.__endTurnWatch.disconnect();
            const seen = window.__endTurn;
            delete window.__endTurnWatch;
            delete window.__endTurn;
            return seen;
        }");
        Assert.That(endTurn.GetProperty("missing").GetBoolean(), Is.False, "End turn left the screen between turns");
        Assert.That(endTurn.GetProperty("enemies").GetBoolean(), Is.True, "the enemies' turn was shown");
        Assert.That(endTurn.GetProperty("enabledForEnemies").GetBoolean(), Is.False, "End turn is disabled while the enemies act");
        await Expect(Page.GetByTestId("hud-round")).ToHaveTextAsync("2");
        // The plaques show the card plays back, once the round's start has played back.
        foreach (int seat in new[] { 0, 1 })
            await Expect(Page.GetByTestId($"plaque-plays-{seat}")).ToHaveAttributeAsync("data-left", "2");

        // The battle is recorded once, naming both heroes.
        await EndBattleAsync(Page);
        await OpenHistoryAsync(Page);
        await Expect(Page.Locator("[data-testid='history'] li")).ToHaveCountAsync(1, new() { Timeout = BattleTimeout });
        await Expect(Page.Locator("[data-testid='history'] li")).ToContainTextAsync($"{otherName} and {selectedName}");
    }

    [Test]
    public async Task ClickingThePartner_ControlsIt_OnlyOnceTheScreenTakesInput()
    {
        // Once the battle has started, beats three times their full length, so the move's playback outlasts the round
        // trip of the second click, and a banner that waited out a beat is told apart from one a busy page drew late.
        const double Beat = 320 * 3;
        await OpenHomeAsync(Page);
        TestState start = await StartSoloAsync(Page);
        int first = start.MySeat!.Value;
        await RunOnPageAsync(Page, PlaybackSpeed.Slow);

        // Play a card with a move. The partner's hex is not one of the move's choices.
        ILocator moveCards = Page.Locator("[data-testid='hand'] .ll-card--playable", new() { HasText = "Move" });
        Assert.That(await moveCards.CountAsync(), Is.GreaterThan(0), "the opening hand of the leading hero has a card with a move");
        // The step banner over the hand names the move as soon as the card is in play, without waiting out a beat of
        // playback. The page measures from the card in play appearing to the banner appearing.
        await RunOnPageAsync(Page, @"() => {
            window.__stepShown = new Promise(resolve => {
                let inPlayAt = null;
                const watch = new MutationObserver(() => {
                    if (inPlayAt === null && document.querySelector(""[data-testid='in-play']"")) inPlayAt = performance.now();
                    if (inPlayAt === null || !document.querySelector('.ll-step--choose')) return;
                    watch.disconnect();
                    resolve(performance.now() - inPlayAt);
                });
                watch.observe(document.querySelector(""[data-testid='battle']""), { childList: true, subtree: true });
                setTimeout(() => { watch.disconnect(); resolve(-1); }, 8000);
            });
        }");
        await moveCards.First.ClickAsync();
        double bannerAfter = await ReadPageAsync<double>(Page, "() => window.__stepShown.finally(() => delete window.__stepShown)");
        TestContext.Out.WriteLine($"Step banner {bannerAfter:F0} ms after the card in play");
        Assert.That(bannerAfter, Is.InRange(0, Beat / 2), "ms from the card in play to the step banner, under half a beat (-1: neither showed)");
        TestState moving = await ExpectTestStateAsync(Page, s => s.StepOp == "Move" && s.StepChoices > 0 && !s.Trailing, "the move step");
        JsonElement highlights = await ExpectHighlightsAsync(Page, moving.StepChoices!.Value);
        await ExpectBoardReadyAsync(Page);
        HeroesOnBoard board = await ReadPageAsync<HeroesOnBoard>(Page, $@"() => {{
            const b = window.lesserLegendsBoard;
            const hex = id => {{ const f = b.figures().find(f => f.id === id && f.side === 'hero'); return [f.q, f.r]; }};
            const partner = hex({1 - first});
            const at = b.screenOf(partner[0], partner[1]);
            return {{ hero: hex({first}), partner, partnerAt: at ? [at.x, at.y] : null }};
        }}");
        Assert.That(board.PartnerAt, Is.Not.Null, "the partner is on screen");
        (int Q, int R) hero = (board.Hero[0], board.Hero[1]);
        (int Q, int R) partner = (board.Partner[0], board.Partner[1]);
        // The destination furthest from the hero, for the longest playback.
        (int Q, int R) far = highlights.EnumerateArray()
            .Select(h => (Q: h.GetProperty("q").GetInt32(), R: h.GetProperty("r").GetInt32()))
            .OrderByDescending(h => HexDistance(h, hero))
            .First();
        await ClickHexAsync(Page, far.Q, far.R);

        // Until the move is answered and played back, the next step's choices are not listed: clicking the partner at
        // once must not switch heroes.
        await Page.Mouse.ClickAsync((float)board.PartnerAt![0], (float)board.PartnerAt[1]);
        TestState moved = await ExpectTestStateAsync(Page, s => s.LastAnswered > moving.IntentsSent && !s.InputHeld, "the move answered and played back");
        Assert.That(moved.MySeat, Is.EqualTo(first), "a click before the screen takes input keeps the controls");

        // Once it takes input, clicking the partner, which the step does not offer, controls the partner.
        await ClickHexAsync(Page, partner.Q, partner.R);
        await ExpectTestStateAsync(Page, s => s.MySeat == 1 - first, "control of the partner");
    }

    /// <summary>Where the board shows both heroes, and where the partner is on screen, or null when it is off screen.</summary>
    class HeroesOnBoard
    {
        public int[] Hero { get; set; } = [];
        public int[] Partner { get; set; } = [];
        public double[]? PartnerAt { get; set; }
    }

    [Test]
    public async Task AtTheBattlesEnd_TalliesEachHerosRenownAndGold()
    {
        // With no playback delay, as the battle runs to its end.
        TestState home = await OpenHomeAsync(Page, GameUrlWith("speed=0"));
        int goldBefore = home.Gold!.Value;
        string selected = home.Hero!;
        await StartSoloAsync(Page);
        await ExpectScreenFitsAsync(Page, "end-turn", "menu-open");
        // The party passes each round until the battle ends, at the round cap or on a wipe, and the tally plays.
        for (int round = 1; ; round++)
        {
            Assert.That(round, Is.LessThanOrEqualTo(20), "the battle ends at the round cap");
            // Round 3 is the first a retreat could be called in, were it switched on.
            if (round == 3)
                await Expect(Page.GetByTestId("retreat")).ToHaveCountAsync(0);
            await EndMyTurnAsync(Page);
            TestState next = await ExpectTestStateAsync(Page, s => s.BattleEnded || IsPartyTurn(s, round + 1),
                $"the party turn of round {round + 1} or the battle's end", BattleTimeout);
            if (next.BattleEnded)
                break;
        }
        // Skip shows the end at once: the score, and each hero's Renown and gold. The tally plays for a few seconds of
        // wall time, and Skip is hidden and disabled once it ends, so the page presses Skip itself as soon as it is
        // there: a click from the test, which waits for the button to be visible and enabled, can come after the end
        // on a busy machine. The press comes as the tally opens, when the final score is laid out but not yet shown.
        bool scoreWaited = await ReadPageAsync<bool>(Page, @"() => new Promise(resolve => {
            const press = () => {
                const skip = document.querySelector(""[data-testid='tally-skip']"");
                if (!skip) return false;
                const score = document.querySelector(""[data-testid='result-score']"");
                const waited = !!score && getComputedStyle(score).visibility === 'hidden';
                skip.click();
                resolve(waited);
                return true;
            };
            if (press()) return;
            const watch = new MutationObserver(() => press() && watch.disconnect());
            watch.observe(document.body, { childList: true, subtree: true });
        })", TimeSpan.FromMilliseconds(BattleTimeout));
        Assert.That(scoreWaited, Is.True, "the final score is laid out, hidden, before its moment");
        await Expect(Page.GetByTestId("result")).ToHaveAttributeAsync("data-done", "true");
        // A solo battle pays both heroes, each in its own strip.
        await Expect(Page.GetByTestId("tally-thessa")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("tally-evadne")).ToBeVisibleAsync();
        // The battle's end banner goes when the tally covers the board: its tag says the same.
        await Expect(Page.GetByTestId("banner")).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("tally-skip")).ToBeHiddenAsync();
        await Expect(Page.GetByTestId("tally-skip")).ToBeDisabledAsync();
        await Expect(Page.GetByTestId("result-renown")).ToHaveCountAsync(2);
        await Expect(Page.GetByTestId("result-renown").First).ToHaveTextAsync(new Regex(@"^\+\d+ Renown$"));
        await Expect(Page.Locator("[data-testid^='purse-']")).ToHaveCountAsync(2);
        int purse = int.Parse(await Page.GetByTestId($"purse-{selected}").InnerTextAsync());
        Assert.That(purse, Is.GreaterThanOrEqualTo(goldBefore));

        // The purse the selected hero's strip ends on is that hero's gold once the battle is recorded.
        await Page.GetByTestId("return-home").ClickAsync();
        TestState after = await ExpectTestStateAsync(Page, s => s.Screen == "home" && s.Gold == purse, $"the home screen with {purse} gold", BattleTimeout);
        await Expect(Page.GetByTestId("hero-gold")).ToHaveTextAsync(purse.ToString());
        Assert.That(after.Level, Is.GreaterThanOrEqualTo(home.Level!.Value));
    }

    [Test]
    public async Task AStepThatResolvesByItself_IsNamedOverTheHero()
    {
        await OpenHomeAsync(Page);
        TestState start = await StartSoloAsync(Page);
        // Starting cards whose move is followed by a step that needs no pick: Clear the Square and Cold Horizon end in
        // an area attack, No Wall Holds in a draw. The player holds both heroes, so the card comes from either opening
        // hand. Two opening hands without one of them get the rest of their decks after one round of plays.
        HashSet<string> automatic = new HashSet<string> { "ic1", "ic2", "ew2" };
        (TestState before, string? card) = await FindInEitherHandAsync(start);
        if (card == null)
        {
            await PlayMyTurnAsync(Page, maxCards: 2);
            (before, card) = await FindInEitherHandAsync(await ExpectPartyTurnAsync(Page, 2));
            Assert.That(card, Is.Not.Null, $"the hands of round 2 hold one of {string.Join(", ", automatic)}");
        }

        // Skip the card's move: the step after it resolves by itself, and is named over the hero before its effects.
        await Page.GetByTestId($"card-{card}").ClickAsync();
        await ExpectAnswerAsync(Page, before);
        TestState moving = await ExpectTestStateAsync(Page, s => s.StepOp == "Move" && !s.Trailing && s.LastAnswered >= s.IntentsSent, "the move step");
        await Page.GetByTestId("skip-step").ClickAsync();
        await ExpectAnswerAsync(Page, moving);
        await Page.WaitForFunctionAsync("() => window.lesserLegendsBoard.fx().some(fx => fx.type === 'float' && fx.cls === 'step')", null, Polled);

        // The state with the hero controlled whose hand holds one of the cards, and the card, or null when neither does.
        async Task<(TestState, string?)> FindInEitherHandAsync(TestState state)
        {
            string? found = state.Hand!.FirstOrDefault(automatic.Contains);
            if (found != null)
                return (state, found);
            await SelectSeatAsync(Page, 1 - state.MySeat!.Value);
            state = (await TestStateAsync(Page))!;
            return (state, state.Hand!.FirstOrDefault(automatic.Contains));
        }
    }

    [Test]
    public async Task PlayingACard_UsesOneOfThePlaquesPlays_AndFliesToItsPile()
    {
        await OpenHomeAsync(Page);
        TestState start = await StartSoloAsync(Page);
        int first = start.MySeat!.Value;
        await Expect(Page.GetByTestId($"plaque-plays-{first}")).ToHaveAttributeAsync("data-left", "2");

        // The three piles stand side by side in one row at the bottom, left of the hand: draw, discard, exhausted.
        string[] misplaced = await ReadPageAsync<string[]>(Page, @"() => {
            const box = (s) => document.querySelector(s).getBoundingClientRect();
            const piles = ['draw-pile', 'discard-pile', 'exhausted-pile'].map(id => box(`[data-testid=${id}]`));
            const hand = box('.ll-tray__hand');
            return [
                ...(piles.every(p => Math.abs(p.top - piles[0].top) < 1) ? [] : ['the piles are not in one row']),
                ...(piles[0].right < piles[1].left && piles[1].right < piles[2].left ? [] : ['the piles are not side by side in order']),
                ...(piles[2].right <= hand.left ? [] : ['the piles reach into the hand']),
                ...(piles[0].bottom >= innerHeight - 40 ? [] : ['the piles are not at the bottom']),
            ];
        }");
        Assert.That(misplaced, Is.Empty);
        // Each card that leaves play is watched for the pile it flies to.
        await RunOnPageAsync(Page, @"() => {
            const root = document.querySelector('[data-testid=battle]');
            const flown = window.__flown = [];
            window.__flownWatch = new MutationObserver(records => {
                for (const node of records.flatMap(record => [...record.addedNodes]))
                    for (const pile of ['discard', 'exhausted'])
                        if (node.classList?.contains(`ll-flight--${pile}`)) flown.push(pile);
            });
            window.__flownWatch.observe(root, { childList: true });
        }");

        // The first hero plays one card.
        TurnReport turn = await PlayMyTurnAsync(Page, maxCards: 1, endTurn: false);
        Assert.That(turn.Cards, Has.Count.EqualTo(1));
        TestState played = await ExpectTestStateAsync(Page, s => s.ActiveCard == null && !s.Trailing, "the card done");
        // The played card flew to the pile it went to: the discard pile, unless it exhausts.
        await Page.WaitForFunctionAsync("() => window.__flown.length > 0", null, Polled);
        string[] flown = await ReadPageAsync<string[]>(Page, "() => { window.__flownWatch.disconnect(); return window.__flown; }");
        Assert.That(flown, Has.Length.EqualTo(1), "one card left play");
        Assert.That(flown[0], Is.EqualTo(played.HeroDiscard > 0 ? "discard" : "exhausted"), "the card flew to the pile the model put it in");
        await Expect(Page.GetByTestId($"plaque-plays-{first}")).ToHaveAttributeAsync("data-left", "1");
        // The plaque draws a full card only for the play left.
        await Expect(Page.GetByTestId($"plaque-plays-{first}").Locator(".ll-plays__card--full")).ToHaveCountAsync(1);
    }

    [Test]
    public async Task TheHandIsHeldAsAFan_AndTheCardUnderThePointerRises_AndAFigureUnderItShowsItsPlaque()
    {
        await OpenHomeAsync(Page);
        await StartSoloAsync(Page);
        ILocator hand = Page.GetByTestId("hand");
        await Expect(hand).ToHaveAttributeAsync("data-count", "5");

        // HandFanTests proves the arc's numbers. This proves the page draws them: the cards run left to right with the
        // middle highest, the card under the pointer rises, and the fan fits a narrow window.
        HandLayout rest = await SettledHandAsync();
        for (int ndx = 1; ndx < 5; ndx++)
            Assert.That(rest.Slots[ndx][0], Is.GreaterThan(rest.Slots[ndx - 1][0]), "the fan keeps hand order");
        Assert.That(rest.Slots[2][1], Is.LessThan(Math.Min(rest.Slots[0][1], rest.Slots[4][1])), "the middle of the fan rides highest");

        // Each card is drawn as a cover: its art is loaded, it has at least one step sticker, and its name fits its
        // masthead in at most two lines with no word cut off.
        CardFace[] faces = await ReadPageAsync<CardFace[]>(Page, @"async () => Promise.all(
            [...document.querySelectorAll('[data-testid=hand] .ll-card')].map(async card => {
                const art = card.querySelector('.ll-card__art img');
                const title = card.querySelector('.ll-card__title');
                return {
                    id: card.dataset.testid,
                    art: await art.decode().then(() => art.naturalWidth > 0, () => false),
                    stickers: card.querySelectorAll('.ll-card__spine .ll-card__sticker').length,
                    titleFits: title.scrollWidth <= title.clientWidth + 1 && title.clientHeight <= 2.5 * parseFloat(getComputedStyle(title).lineHeight),
                };
            }))");
        Assert.That(faces, Has.Length.EqualTo(5));
        foreach (CardFace face in faces)
        {
            Assert.That(face.Art, Is.True, $"{face.Id} shows its art");
            Assert.That(face.Stickers, Is.GreaterThan(0), $"{face.Id} has a step sticker");
            Assert.That(face.TitleFits, Is.True, $"{face.Id}'s name fits its masthead");
        }

        // At rest the hand sits partly below the screen's edge, with the top of each card in view.
        double[] card   = rest.FirstCard;
        double   bottom = Page.ViewportSize!.Height;
        Assert.That(card[1] + card[3], Is.GreaterThan(bottom + card[3] * 0.3), "the card's lower part is below the screen's edge");
        Assert.That(card[1], Is.LessThan(bottom - card[3] * 0.5), "the card's upper half is in view");

        // The first card's middle is not covered by its neighbour, which starts most of a card width to the right. The
        // hovered card rises wholly into view.
        await Page.Mouse.MoveAsync((float)(card[0] + card[2] / 2), (float)(card[1] + (bottom - card[1]) / 2));
        await ExpectHandAsync("the first card lifted wholly into view", "slots => slots[0].card.bottom <= innerHeight", 0);
        await ShotAsync(Page, "fan-hover");
        // The card rises away from the pointer, but the slot that holds the hover stays where the card was: the pointer
        // resting on the card's lowest part in view keeps it lifted.
        await Page.Mouse.MoveAsync((float)(card[0] + card[2] / 2), (float)(bottom - 10));
        HandLayout low = await SettledHandAsync();
        Assert.That(low.FirstCard[1], Is.LessThan(card[1] - 20), "the card stays lifted with the pointer on its lower part");
        Assert.That(low.Slots[0][1], Is.EqualTo(rest.Slots[0][1]).Within(1), "the hovered slot does not move");
        Assert.That(low.Slots[1][0], Is.GreaterThan(rest.Slots[1][0] + 10), "the card beside the hovered one makes room for it");
        // Scrolling a card into view, as a click does, does not move the battle up the screen.
        await Page.Locator("[data-testid='hand'] .ll-card").Last.ScrollIntoViewIfNeededAsync();
        Assert.That(await ReadPageAsync<double>(Page, "() => { const battle = document.querySelector('[data-testid=battle]'); return battle.scrollTop + battle.getBoundingClientRect().top + document.scrollingElement.scrollTop; }"),
                    Is.EqualTo(0), "the battle stays in place");

        // An enemy under the pointer shows its plaque, and a hero under it marks the hero's plaque, until the pointer leaves.
        (float ex, float ey) = await FigureOnScreenAsync(Page, "f.side === 'enemy'", "a bandit");
        await Page.Mouse.MoveAsync(ex, ey);
        await Expect(Page.GetByTestId("foe-plaque")).ToHaveCSSAsync("opacity", "1");
        await ShotAsync(Page, "foe-plaque");
        // A slinger has a trait, and its plaque states it. A guard has none.
        bool[] trait = await ReadPageAsync<bool[]>(Page, "() => { const foe = document.querySelector('[data-testid=foe-plaque]'); return [foe.dataset.art === 'slinger', !!foe.querySelector('[data-testid=foe-text]')?.textContent.trim()]; }");
        Assert.That(trait[1], Is.EqualTo(trait[0]), "the plaque states a trait exactly when the enemy has one");
        // The plaque leaves the enemy's standee in view, which stands above its base.
        LocatorBoundingBoxResult plaque = (await Page.GetByTestId("foe-plaque").BoundingBoxAsync())!;
        bool covers = ex >= plaque.X && ex <= plaque.X + plaque.Width && ey - 50 >= plaque.Y && ey - 50 <= plaque.Y + plaque.Height;
        Assert.That(covers, Is.False, $"the plaque at {plaque.X},{plaque.Y} {plaque.Width}x{plaque.Height} leaves the enemy at {ex},{ey} in view");
        (float hx, float hy) = await FigureOnScreenAsync(Page, "f.side === 'hero' && f.id === 0", "the first hero");
        await Page.Mouse.MoveAsync(hx, hy);
        await Expect(Page.GetByTestId("plaque-0")).ToHaveClassAsync(new Regex("ll-plaque--inspected"));
        await Expect(Page.GetByTestId("foe-plaque")).ToBeHiddenAsync();

        // On a narrow window the fan narrows its spacing: no card leaves the screen or covers the turn controls.
        await Page.Mouse.MoveAsync(0, 0);
        await Expect(Page.GetByTestId("plaque-0")).Not.ToHaveClassAsync(new Regex("ll-plaque--inspected"));
        await Page.SetViewportSizeAsync(760, 900);
        await ExpectHandAsync("the fan on screen and clear of the turn controls at 760 px",
                              "slots => slots[0].x >= 0 && slots[4].right <= document.querySelector('.ll-tray__controls').getBoundingClientRect().x");
        await ShotAsync(Page, "fan-narrow");

        // A card dragged and let go over the hand goes back into it, and its release is no click that would play it.
        TestState beforeDrag = (await TestStateAsync(Page))!;
        ILocator playable = Page.Locator("[data-testid='hand'] .ll-fan__slot--playable").First;
        string dragged = (await playable.GetAttributeAsync("data-card"))!;
        await DragCardAsync(playable, 60, -10);
        await Expect(Page.Locator(".ll-drag-ghost")).ToHaveCountAsync(0);
        Assert.That((await TestStateAsync(Page))!.IntentsSent, Is.EqualTo(beforeDrag.IntentsSent), "a drag that ends over the hand plays nothing");
        // Dragged up out of the hand and let go over the board, the card is played.
        // Once the card can be played again: playback the board holds input for makes it unplayable until it is done.
        await DragCardAsync(Page.Locator($"[data-testid='hand'] .ll-fan__slot--playable[data-card='{dragged}']"), -20, -320);
        await ExpectTestStateAsync(Page, s => s.ActiveCard == dragged, "the dragged card in play");
        await Expect(Page.GetByTestId("in-play")).ToHaveAttributeAsync("data-card", dragged);
    }

    [Test]
    public async Task Reload_ReattachesToTheSameBattle()
    {
        await OpenHomeAsync(Page);
        await StartSoloAsync(Page);
        await EndTurnAsync(Page, 1);
        TestState before = (await TestStateAsync(Page))!;

        await Page.GotoAsync(GameUrl);
        // The session attaches the battle before it reports itself connected, so a player's first connected state
        // says whether the player is in a battle. CoopTests reads a player's absence from a battle that way.
        TestState session = await ExpectTestStateAsync(Page, s => s.ConnectionStatus == "Connected" && s.TotalLogins == 2, "the session after the reload", BootTimeout);
        Assert.That(session.BattlePhase, Is.Not.Null, "the battle is attached by the time the session is connected");
        TestState after = await ExpectTestStateAsync(Page, s => s.Screen == "battle" && s.BattlePhase == "Heroes" && !s.Trailing, "the battle after the reload", BattleTimeout);

        Assert.That(after.Round, Is.EqualTo(before.Round));
        Assert.That(after.MySeats, Is.EqualTo(new[] { 0, 1 }));
        Assert.That(after.Island, Is.EqualTo(before.Island));
        await SelectSeatAsync(Page, before.MySeat!.Value);
        Assert.That((await TestStateAsync(Page))!.Hand, Is.EqualTo(before.Hand));
        await Expect(Page.GetByTestId("hud-round")).ToHaveTextAsync("2");
        await Expect(Page.GetByTestId("end-turn")).ToBeEnabledAsync();
    }

    [Test]
    public async Task TheKeysMoveTheCamera_ButNotWhileTypingInAField_AndNeitherKeysNorMouseLeaveTheIsland_NorDoesAResizeUndoIt()
    {
        await OpenHomeAsync(Page);
        await StartSoloAsync(Page);
        const string figureOnScreen = @"() => {
            const board = window.lesserLegendsBoard, f = board.figures().find(f => f.alive);
            return board.screenOf(f.q, f.r);
        }";
        await Page.WaitForFunctionAsync("() => window.lesserLegendsBoard && window.lesserLegendsBoard.isReady()", null, Polled);
        JsonElement start = await ReadPageAsync<JsonElement>(Page, figureOnScreen);

        // W held while a field has the focus types into the field. Q held once the field is gone turns the view, which
        // moves the figure on screen but leaves the point the camera looks at where it was: the W still held never
        // drove it.
        const string view = "() => window.lesserLegendsBoard.view()";
        JsonElement before = await ReadPageAsync<JsonElement>(Page, view);
        await RunOnPageAsync(Page, "() => { const f = document.createElement('input'); f.id = 'key-test'; document.body.append(f); f.focus(); }");
        await Page.Keyboard.DownAsync("KeyW");
        await RunOnPageAsync(Page, "() => document.getElementById('key-test').remove()");
        await Page.Keyboard.DownAsync("KeyQ");
        await Page.WaitForFunctionAsync($"() => Math.abs(({figureOnScreen})().x - {start.GetProperty("x").GetDouble()}) > 40", null, Polled);
        await Page.Keyboard.UpAsync("KeyQ");
        await Page.Keyboard.UpAsync("KeyW");
        JsonElement turned = await ReadPageAsync<JsonElement>(Page, view);
        Assert.That(turned.GetProperty("x").GetDouble(), Is.EqualTo(before.GetProperty("x").GetDouble()).Within(1e-6), "the W typed into the field did not move the camera");
        Assert.That(turned.GetProperty("z").GetDouble(), Is.EqualTo(before.GetProperty("z").GetDouble()).Within(1e-6), "the W typed into the field did not move the camera");

        // The right arrow, which pans as D does, pans the camera to where the island ends: it comes to rest exactly a
        // reach from the island, where only the bound holds it, as a camera passing out to sea would not.
        await Page.Keyboard.DownAsync("ArrowRight");
        await Page.WaitForFunctionAsync("() => { const v = window.lesserLegendsBoard.view(); return Math.abs(v.fromIsland - v.reach) < 1e-6; }", null, Polled);
        await Page.Keyboard.UpAsync("ArrowRight");

        // A mouse drag meets the same bound: dragging the board to the right pans the camera away from where the arrow left it,
        // to another part of the island's edge, where it stops in the same way.
        JsonElement keyEnd = await ReadPageAsync<JsonElement>(Page, view);
        string atOtherEdge = FormattableString.Invariant(
            $"() => {{ const v = window.lesserLegendsBoard.view(); return Math.hypot(v.x - {keyEnd.GetProperty("x").GetDouble()}, v.z - {keyEnd.GetProperty("z").GetDouble()}) > 5 && Math.abs(v.fromIsland - v.reach) < 1e-6; }}");
        int width = Page.ViewportSize!.Width, height = Page.ViewportSize.Height;
        for (int drag = 0; drag < 6 && !await ReadPageAsync<bool>(Page, atOtherEdge); drag++)
        {
            await Page.Mouse.MoveAsync(width * 0.25f, height * 0.45f);
            await Page.Mouse.DownAsync();
            await Page.Mouse.MoveAsync(width * 0.75f, height * 0.45f, new MouseMoveOptions { Steps = 8 });
            await Page.Mouse.UpAsync();
        }
        await Page.WaitForFunctionAsync(atOtherEdge, null, Polled);

        // Once the player has moved the camera, a resize keeps their view instead of framing the board afresh. The test
        // waits until an observer of the board's canvas sees a width other than the one before: the board's own observer, made
        // earlier, has seen it by then.
        await RunOnPageAsync(Page, @"() => {
            const canvas = document.querySelector('.ll-board canvas'), before = canvas.clientWidth;
            new ResizeObserver((entries, observer) => {
                if (entries[0].contentRect.width === before) return;
                observer.disconnect();
                window.boardResized = true;
            }).observe(canvas);
        }");
        await Page.SetViewportSizeAsync(width - 200, height - 100);
        await Page.WaitForFunctionAsync("() => window.boardResized", null, Polled);
        // The drags' glide may still slide the camera along the coast, but a framing would put it back where the framing
        // of the whole board looks.
        JsonElement kept = await ReadPageAsync<JsonElement>(Page, view);
        double fromHome = Math.Sqrt(Math.Pow(kept.GetProperty("x").GetDouble() - kept.GetProperty("homeX").GetDouble(), 2) +
                                    Math.Pow(kept.GetProperty("z").GetDouble() - kept.GetProperty("homeZ").GetDouble(), 2));
        Assert.That(fromHome, Is.GreaterThan(1), "a resize keeps the player's view, instead of framing the whole board afresh");
    }

    /// <summary>
    /// Press on a card in the hand, drag it by the given offset in steps, showing the dragged copy, and let go. The press
    /// is on the card's left edge, which the card to its right does not cover, once the fan has stopped moving, so the
    /// card is still there when the press lands.
    /// </summary>
    async Task DragCardAsync(ILocator slot, float dx, float dy)
    {
        // From a hand at rest: a card raised under the pointer moves its neighbours aside, and one could cover the slot.
        await Page.Mouse.MoveAsync(0, 0);
        await SettledHandAsync();
        LocatorBoundingBoxResult box = (await slot.BoundingBoxAsync())!;
        float x = box.X + 14, y = box.Y + 40;
        await Page.Mouse.MoveAsync(x, y);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(x + dx, y + dy, new MouseMoveOptions { Steps = 6 });
        await Expect(Page.Locator(".ll-drag-ghost")).ToHaveCountAsync(1);
        await Page.Mouse.UpAsync();
    }

    /// <summary>What a card in the hand shows: whether its art loaded, how many step stickers it has, and whether its name fits.</summary>
    class CardFace
    {
        public string Id { get; set; } = "";
        public bool Art { get; set; }
        public int Stickers { get; set; }
        public bool TitleFits { get; set; }
    }

    /// <summary>The hand's slots as <c>[x, y]</c>, and the first card as <c>[x, y, width, height]</c>.</summary>
    class HandLayout
    {
        public double[][] Slots { get; set; } = [];
        public double[] FirstCard { get; set; } = [];
    }

    /// <summary>
    /// The hand once nothing in it moves: every draw motion and transition has ended. A transition a re-render cancels
    /// counts as ended, and the wait repeats until none is running. Each round of the wait takes up to 5 s, so the read
    /// has a longer limit than other reads.
    /// </summary>
    async Task<HandLayout> SettledHandAsync()
        => await ReadPageAsync<HandLayout>(Page, @"async () => {
            const hand = document.querySelector('[data-testid=hand]');
            // The light passing over a card (.ll-fan__glare) moves no card.
            const moving = motion => motion.effect.getComputedTiming().endTime !== Infinity && !motion.effect.target.matches('.ll-fan__glare');
            for (let running; (running = hand.getAnimations({ subtree: true }).filter(moving)).length; )
                await Promise.race([Promise.all(running.map(motion => motion.finished.catch(() => {}))), new Promise(done => setTimeout(done, 5000))]);
            const slots = [...hand.querySelectorAll('.ll-fan__slot')].map(slot => { const r = slot.getBoundingClientRect(); return [r.x, r.y]; });
            const card = hand.querySelector('.ll-fan__slot .ll-card').getBoundingClientRect();
            return { slots, firstCard: [card.x, card.y, card.width, card.height] };
        }", TimeSpan.FromSeconds(20));

    /// <summary>
    /// Wait up to 15 seconds for <paramref name="predicate"/>, a function of the hand's slot rectangles (each with its
    /// card's as <c>card</c>) and <paramref name="arg"/>. Fails with the rectangles when it does not hold.
    /// </summary>
    async Task ExpectHandAsync(string what, string predicate, double arg = 0)
    {
        const string Rects = "[...document.querySelectorAll('[data-testid=hand] .ll-fan__slot')].map(slot => Object.assign(slot.getBoundingClientRect().toJSON(), { card: slot.querySelector('.ll-card').getBoundingClientRect().toJSON() }))";
        PageWaitForFunctionOptions options = Polled;
        options.Timeout = 15000;
        try
        {
            await Page.WaitForFunctionAsync($"arg => ({predicate})({Rects}, arg)", arg, options);
        }
        catch (TimeoutException)
        {
            Assert.Fail($"Expected {what}. The hand's slots: {await ReadPageAsync<string>(Page, $"() => JSON.stringify({Rects})")}");
        }
    }

    /// <summary>End the player's turn in <paramref name="round"/>, which ends both heroes' turns, and wait for the next round.</summary>
    async Task EndTurnAsync(IPage page, int round)
    {
        await EndMyTurnAsync(page);
        await ExpectPartyTurnAsync(page, round + 1);
    }
}
