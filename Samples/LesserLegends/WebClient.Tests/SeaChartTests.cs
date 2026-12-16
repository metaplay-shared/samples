using System.Text.RegularExpressions;
using System.Text.Json;
using Microsoft.Playwright;
using WebClient.Testing;

namespace WebClient.Tests;

/// <summary>
/// The Sea Chart reaches every client and is drawn on the home screen: one player sees their own ship, another's ship,
/// and the battle the other starts. The chart's rules and its host's batching are unit-tested; this proves the chart
/// replicates through the real client and reaches the 3D chart. The chart is read through
/// <c>window.lesserLegendsChart</c> (chart-bridge.js), one call per check. Other tests' players share the chart, so
/// each check looks for this test's players only.
/// </summary>
[TestFixture]
public class SeaChartTests : LegendsPageTest
{
    /// <summary>A wait for the chart to show a change: the host's flush interval and a round trip, with room to spare.</summary>
    const int ChartTimeout = 15000;

    static string? ShipOf(TestState state, string playerId)
        => state.ChartShips?.FirstOrDefault(ship => ship.StartsWith(playerId + "|", StringComparison.Ordinal));

    /// <summary>The chart's battle on <paramref name="island"/> that <paramref name="playerId"/> fights, as <c>island|round|ended|party</c>.</summary>
    static string? BattleOf(TestState state, string island, string playerId)
        => state.ChartBattles?.FirstOrDefault(battle => battle.StartsWith(island + "|", StringComparison.Ordinal) && battle.Split('|')[3].Split(',').Contains(playerId));

    /// <summary>Wait until <paramref name="condition"/>, an expression of the chart hook <c>h</c>, holds on the page.</summary>
    static async Task ExpectDrawnAsync(IPage page, string condition, string what)
    {
        try
        {
            PageWaitForFunctionOptions options = Polled;
            options.Timeout = ChartTimeout;
            await page.WaitForFunctionAsync($"() => {{ const h = window.lesserLegendsChart; return !!h && h.isReady() && ({condition}); }}", null, options);
        }
        catch (TimeoutException)
        {
            string drawn = await ReadPageAsync<string>(page, "() => JSON.stringify({ me: window.lesserLegendsChart?.me(), ships: window.lesserLegendsChart?.ships(), battles: window.lesserLegendsChart?.battles(), labels: window.lesserLegendsChart?.labels() })");
            Assert.Fail($"Timed out waiting for {what}. The chart drew: {drawn}");
        }
    }

    [Test]
    public async Task AnotherPlayersShipAndBattle_ShowOnTheChart()
    {
        IPage a = Page;
        IPage b = await NewPlayerPageAsync();
        TestState[] home = await Task.WhenAll(OpenHomeAsync(a, ChartUrl), OpenHomeAsync(b));
        string playerA = home[0].PlayerId!;
        string playerB = home[1].PlayerId!;

        // Each player's chart shows both ships at the port, with the hero each has selected.
        await ExpectTestStateAsync(a, s => ShipOf(s, playerA) == $"{playerA}|Port|{home[0].Hero}" && ShipOf(s, playerB) == $"{playerB}|Port|{home[1].Hero}",
                                   "both ships at the port on A's chart", ChartTimeout);
        await ExpectTestStateAsync(b, s => ShipOf(s, playerA) != null && ShipOf(s, playerB) != null, "both ships on B's chart", ChartTimeout);

        // A's home screen draws both ships, A's own marked as A's and named. Only islands are picked: clicking a ship opens nothing.
        await ExpectDrawnAsync(a, $"""
            h.me() === '{playerA}'
            && h.ships().some(s => s.id === '{playerA}' && s.state === 'port' && s.hero === '{home[0].Hero}')
            && h.ships().some(s => s.id === '{playerB}' && s.state === 'port')
            && h.labels().some(l => l.kind === 'ship' && l.id === '{playerA}' && l.text.length > 0)
            && h.pickPointOf('ship', '{playerA}') !== null
            """, "A's chart drawing both ships, and naming A's own");
        // The chart's names are thinned out where they would overlap: the names always shown stay, even over each
        // other, and the rest are placed by rank, leaving out a name that would overlap one already placed.
        string[] kept = await ReadPageAsync<string[]>(a, """
            () => window.lesserLegendsChart.thinLabels([
                { key: 'always', x: 100, y: 100, w: 50, h: 20, rank: -1 },
                { key: 'alwaysToo', x: 120, y: 100, w: 50, h: 20, rank: -1 },
                { key: 'underAlways', x: 110, y: 110, w: 50, h: 20, rank: 2 },
                { key: 'later', x: 300, y: 100, w: 50, h: 20, rank: 2 },
                { key: 'earlier', x: 310, y: 105, w: 50, h: 20, rank: 1 },
                { key: 'clear', x: 500, y: 100, w: 50, h: 20, rank: 4 },
            ])
            """);
        Assert.That(kept, Is.EquivalentTo(new[] { "always", "alwaysToo", "earlier", "clear" }));
        // The flare's box leaves out the names under it, but not an island's name plate, which is its button.
        string[] uncovered = await ReadPageAsync<string[]>(a, """
            () => window.lesserLegendsChart.thinLabels([
                { key: 'plate', x: 100, y: 100, w: 50, h: 20, rank: 0 },
                { key: 'badge', x: 200, y: 100, w: 30, h: 30, rank: 1 },
                { key: 'name', x: 300, y: 100, w: 50, h: 20, rank: 4 },
            ], [{ l: 0, r: 400, t: 90, b: 120 }])
            """);
        Assert.That(uncovered, Is.EqualTo(new[] { "plate" }));
        // A battle's badge shows a symbol, not words: swords while it runs, a crown with the king on the island, and
        // once ended a star where it was won or a flag where it was lost, whatever its tier.
        string[] symbols = await ReadPageAsync<string[]>(a, """
            () => [
                { ended: false, won: false, boss: false, tier: 'Song' },
                { ended: false, won: false, boss: true, tier: 'None' },
                { ended: true, won: true, boss: true, tier: 'Legend' },
                { ended: true, won: false, boss: false, tier: 'None' },
                { ended: true, won: false, boss: false, tier: 'Song' },
                { ended: true, won: true, boss: false, tier: 'None' },
            ].map(window.lesserLegendsChart.symbolOf)
            """);
        Assert.That(symbols, Is.EqualTo(new[] { "fight", "boss", "star", "flag", "flag", "star" }));
        JsonElement mine = await ReadPageAsync<JsonElement>(a, $"() => window.lesserLegendsChart.pickPointOf('ship', '{playerA}')");
        await a.Mouse.ClickAsync((float)mine.GetProperty("x").GetDouble(), (float)mine.GetProperty("y").GetDouble());
        Assert.That(await ReadPageAsync<string?>(a, "() => window.lesserLegendsChart.picked()"), Is.Null, "a click on a ship picks nothing");
        // The panels over the chart frame the sea: a panel taller than its share of the width covers a side, even
        // where it is most of a narrow screen's width, and a wide one covers the top or the bottom. A panel under the
        // chart, as on a phone held upright, covers none of it, however tall it is.
        JsonElement insets = await ReadPageAsync<JsonElement>(a, """
            () => {
                const area = { left: 0, right: 520, top: 0, bottom: 400, width: 520, height: 400 };
                const f = window.lesserLegendsChart.insetFrom;
                return [
                    f(area, [{ left: 0, right: 320, top: 0, bottom: 400, width: 320, height: 400 }]),
                    f(area, [{ left: 0, right: 520, top: 300, bottom: 400, width: 520, height: 100 }]),
                    f(area, [{ left: 0, right: 520, top: 400, bottom: 1000, width: 520, height: 600 }]),
                ];
            }
            """);
        Assert.That(insets[0].GetProperty("left").GetInt32(), Is.EqualTo(320), "a narrow screen's side panel covers the left");
        Assert.That(insets[0].GetProperty("bottom").GetInt32(), Is.EqualTo(0), "a narrow screen's side panel leaves the bottom free");
        Assert.That(insets[1].GetProperty("bottom").GetInt32(), Is.EqualTo(100), "a wide panel at the bottom covers the bottom");
        foreach (string side in new[] { "left", "right", "top", "bottom" })
            Assert.That(insets[2].GetProperty(side).GetInt32(), Is.EqualTo(0), $"a panel under the chart leaves its {side} free");

        // B starts a solo battle. A's chart shows B's ship in battle, and the battle on B's island.
        TestState battle = await StartSoloAsync(b);
        string island = battle.Island!;
        TestState shown = await ExpectTestStateAsync(a, s => ShipOf(s, playerB) == $"{playerB}|Battle|{home[1].Hero}" && BattleOf(s, island, playerB) != null,
                                                     "B's ship and battle on A's chart", ChartTimeout);
        Assert.That(BattleOf(shown, island, playerB)!.Split('|')[2], Is.EqualTo("false"), "the battle is running");
        // A's chart draws the battle on B's island, fought by B's ship, and B's ship in it.
        await ExpectDrawnAsync(a, $"""
            h.ships().some(s => s.id === '{playerB}' && s.state === 'battle')
            && h.battles().some(b => b.island === '{island}' && !b.ended && b.party.some(m => m.ship === '{playerB}') && h.screenOf('battle', b.id) !== null)
            && h.pickPointOf('island', '{island}') !== null
            && document.querySelector('.ll-chart-label--battle[data-symbol][aria-label] svg') !== null
            """, "B's battle drawn on its island on A's chart, and a battle's badge with its symbol");
        // The island's window lists B's battle, with B in its party.
        JsonElement read = await ReadPageAsync<JsonElement>(a, $$"""
            () => {
                const h = window.lesserLegendsChart;
                return { name: h.ships().find(s => s.id === '{{playerB}}').name, point: h.pickPointOf('island', '{{island}}') };
            }
            """);
        JsonElement islandPoint = read.GetProperty("point");
        await a.Mouse.ClickAsync((float)islandPoint.GetProperty("x").GetDouble(), (float)islandPoint.GetProperty("y").GetDouble());
        await Expect(a.GetByTestId("island-window").Locator(".ll-island__battle", new() { HasText = read.GetProperty("name").GetString()! })).ToBeVisibleAsync();
        await a.Keyboard.PressAsync("Escape");

        // B leaves, which ends a battle nobody else plays. A's chart shows it ended and B's ship back at the port.
        await LeaveBattleAsync(b);
        await ExpectTestStateAsync(a, s => BattleOf(s, island, playerB)?.Split('|')[2] == "true" && ShipOf(s, playerB) == $"{playerB}|Port|{home[1].Hero}",
                                   "B's battle ended and B's ship at the port on A's chart", ChartTimeout);

        // B closes the game. B's ship leaves A's chart, although the server keeps B's session for a resume.
        await b.CloseAsync();
        await ExpectTestStateAsync(a, s => ShipOf(s, playerB) == null && ShipOf(s, playerA) != null, "B's ship gone from A's chart", ChartTimeout);
    }

    /// <summary>
    /// Clicking an island on the chart, or its name plate, opens its window, with its foes and the two ways to play there. A locked
    /// island's window disables them. Play solo on an open island's window starts a battle on that island.
    /// </summary>
    [Test]
    public async Task Island_IsPlayedFromItsWindowOnTheChart()
    {
        await OpenHomeAsync(Page, ChartUrl);
        ILocator window = Page.GetByTestId("island-window");

        // Each island's name plate has a seal with the level it needs, with a padlock where the selected hero's level is below it.
        await Expect(Page.GetByTestId("island-court")).ToHaveClassAsync(new Regex("ll-chart-label--locked"));
        await Expect(Page.GetByTestId("island-stair")).Not.ToHaveClassAsync(new Regex("ll-chart-label--locked"));
        await Expect(Page.GetByTestId("island-stair").Locator(".ll-chart-label__seal")).ToHaveTextAsync(new Regex(@"\d"));

        // A new player's hero is below the court's level: its window says the level and offers no battle.
        await ClickIslandAsync("court");
        await Expect(window.GetByTestId("island-locked")).ToContainTextAsync("Reach level");
        await Expect(window.GetByTestId("chart-play")).ToBeDisabledAsync();
        await Expect(window.GetByTestId("chart-play-solo")).ToBeDisabledAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(window).ToHaveCountAsync(0);

        // An island's name plate on the chart opens its window too.
        await Page.GetByTestId("island-court").ClickAsync();
        await Expect(window.GetByTestId("island-locked")).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Page.GetByTestId("island-stair").ClickAsync();
        await Expect(window).ToContainTextAsync("The Drowned Stair");
        // A foe's button shows its popover, and pressing it again hides it, with the pointer still on it. A press
        // anywhere else in the window hides it too.
        ILocator foe = window.GetByTestId("island-foe").First;
        ILocator tip = window.GetByTestId("island-foe-tip");
        await foe.ClickAsync();
        await Expect(tip).ToContainTextAsync(await foe.InnerTextAsync());
        // The popover shows whole, inside the window's scrolling column, which would cut off any part below its end.
        // Pointing opens it without scrolling the column, so this checks the room under the foes, not the scroll.
        await window.GetByTestId("island-foe").Nth(1).HoverAsync();
        await Expect(tip).ToContainTextAsync(await window.GetByTestId("island-foe").Nth(1).InnerTextAsync());
        double room = await ReadPageAsync<double>(Page, @"() => {
            const w = document.querySelector(""[data-testid='island-window']"");
            const tip = w.querySelector(""[data-testid='island-foe-tip']"").getBoundingClientRect();
            const column = w.querySelector('.ll-island__scroll').getBoundingClientRect();
            return column.bottom - tip.bottom;
        }");
        Assert.That(room, Is.GreaterThanOrEqualTo(0), "the foe popover ends inside the window's scrolling column");
        await foe.HoverAsync();
        await foe.ClickAsync();
        await Expect(tip).ToHaveCountAsync(0);
        await foe.ClickAsync();
        await Expect(tip).ToBeVisibleAsync();
        await window.Locator(".ll-island__blurb").ClickAsync();
        await Expect(tip).ToHaveCountAsync(0);
        await Expect(window.GetByTestId("chart-play")).ToHaveTextAsync("Play with others");
        await window.GetByTestId("chart-play-solo").ClickAsync();
        await ExpectTestStateAsync(Page, s => s.Screen == "battle" && s.Island == "stair", "a solo battle on the island played from the chart", BattleTimeout);

        // Opened through the chart's hook, as a click on the island does.
        async Task ClickIslandAsync(string island)
        {
            await ExpectDrawnAsync(Page, $"h.pickPointOf('island', '{island}') !== null", $"the island {island} on screen");
            await RunOnPageAsync(Page, $"() => window.lesserLegendsChart.pick('island', '{island}')");
        }
    }

    /// <summary>
    /// A player who searches from an island's window waits at that island for all to see: another player's window of the
    /// island lists them first among its battles, with a Join button, and raises a notice over their ship with a Join button.
    /// Join pairs the two in a battle on that island. The two search in a lane of the queue of their own, and the flare
    /// names the player who has waited longest, so no other test searches from A's search until both are in the battle.
    /// </summary>
    [Test]
    public async Task AWaitingPlayer_IsJoinedAtTheirIslandFromTheChart()
    {
        IPage a = Page;
        IPage b = await NewPlayerPageAsync();
        string url = GameUrlWith($"speed=0.1&{CoopLane.NewQuery()}", chart: true);
        TestState[] home = await Task.WhenAll(OpenHomeAsync(a, url), OpenHomeAsync(b, url));
        await Task.WhenAll(OpenIslandAsync(a), OpenIslandAsync(b));
        ILocator window = b.GetByTestId("island-window");
        await Expect(window.GetByTestId("island-open-battle")).ToHaveCountAsync(0);

        using (await CoopQueue.TakeAloneAsync())
        {
            await a.GetByTestId("island-window").GetByTestId("chart-play").ClickAsync();

            await Expect(window.GetByTestId("island-open-battle")).ToHaveCountAsync(1);
            await Expect(window.GetByTestId("island-open-battle")).ToContainTextAsync("Waiting for a second player");
            await Expect(window.GetByTestId("island-join")).ToBeVisibleAsync();

            // The flare says so too, once the window is closed: the window's backdrop covers it. It is a speech balloon
            // over the island, its tail pointing at the place A's ship lies at off it, and names A in place of the
            // ship's own label. The island is named for screen readers.
            await b.Keyboard.PressAsync("Escape");
            await Expect(window).ToHaveCountAsync(0);
            ILocator flare = b.GetByTestId("chart-flare");
            await Expect(flare).ToContainTextAsync("is looking for a partner at The Drowned Stair");
            await ExpectDrawnAsync(b, $$"""
                (() => {
                    const ship = h.screenOf('ship', '{{home[0].PlayerId}}');
                    const tip = h.flareTip();
                    if (!ship || !tip || !document.querySelector("[data-testid='chart-flare'][data-tail]") || h.labels().some(l => l.kind === 'ship' && l.id === '{{home[0].PlayerId}}')) return false;
                    return Math.abs(tip.x - ship.x) <= 2 && Math.abs(tip.y - ship.y) <= 2;
                })()
                """, "the flare's tail pointing at A's ship, at its place off the island");
            // On a narrow chart the notice is wider than the part the panels leave free. It stays whole inside the chart.
            PageViewportSizeResult wide = b.ViewportSize!;
            await b.SetViewportSizeAsync(420, 800);
            await b.WaitForFunctionAsync("""
                () => {
                    const flare = document.querySelector("[data-testid='chart-flare']").getBoundingClientRect();
                    const chart = document.querySelector(".ll-chart__overlay").getBoundingClientRect();
                    return chart.width < 500 && flare.left >= chart.left - 1 && flare.right <= chart.right + 1;
                }
                """, null, Polled);
            await b.SetViewportSizeAsync(wide.Width, wide.Height);
            await flare.GetByTestId("chart-join").ClickAsync();

            Func<TestState, bool> paired = s => s.Screen == "battle" && s.Island == "stair" && s.SeatPlayers != null
                                              && s.SeatPlayers.Contains(home[0].PlayerId!) && s.SeatPlayers.Contains(home[1].PlayerId!);
            await Task.WhenAll(
                ExpectTestStateAsync(a, paired, "one battle of both players on the island A waited at", BattleTimeout),
                ExpectTestStateAsync(b, paired, "one battle of both players on the island A waited at", BattleTimeout));
        }

        static async Task OpenIslandAsync(IPage page)
        {
            await ExpectDrawnAsync(page, "h.pickPointOf('island', 'stair') !== null", "the island stair on screen");
            await RunOnPageAsync(page, "() => window.lesserLegendsChart.pick('island', 'stair')");
        }
    }

    /// <summary>
    /// The chart, the board and the hero showcases draw with one WebGL canvas for the life of the page (board/stage.ts):
    /// the chart draws again after a battle, and a second battle draws, without the page making another context. A board
    /// whose battle screen closed before it was built does not take the canvas from the chart. The chart index.html starts
    /// making while .NET starts is the one the home screen shows: the page loads chart-bridge.js once and makes one chart.
    /// Each battle enters through its entrance, which this test alone leaves on: the lite chart is drawn still, so it does
    /// not fly, and the cover closes, the battle screen opens under it, and the cover opens once the board has drawn.
    /// </summary>
    [Test]
    public async Task ChartAndBoards_DrawWithOneContext()
    {
        await Page.AddInitScriptAsync("""
            window.__contexts = 0;
            const get = HTMLCanvasElement.prototype.getContext;
            HTMLCanvasElement.prototype.getContext = function (type, ...rest) {
                if (type === 'webgl2' || type === 'webgl') window.__contexts++;
                return get.call(this, type, ...rest);
            };
            window.__bridgeLoads = 0;
            new PerformanceObserver((list) => {
                for (const e of list.getEntries()) if (new URL(e.name).pathname.endsWith('/chart-bridge.js')) window.__bridgeLoads++;
            }).observe({ type: 'resource' });
            """);
        await OpenHomeAsync(Page, ClientUrl(query: "speed=0.1", chart: true));
        await ExpectDrawnAsync(Page, "true", "the chart drawn on the home screen");
        for (int battle = 1; battle <= 2; battle++)
        {
            await WatchSearchAsync(Page);
            await StartSoloAsync(Page);
            await Page.WaitForFunctionAsync("() => window.lesserLegendsBoard?.frames() > 0", null, Polled);
            await ExpectTestStateAsync(Page, s => s.Entry == "None", "the battle's entrance over");
            await Expect(Page.GetByTestId("battle-cover")).ToHaveCountAsync(0);
            Assert.That((await SearchSeenAsync(Page)).Cover, Is.EqualTo(new[] { "closing", "covered", "opening" }), $"the entrance of battle {battle}");
            await LeaveBattleAsync(Page);
            await ExpectDrawnAsync(Page, "true", $"the chart drawn again after battle {battle}");
        }

        // A battle screen that closes before its board is built leaves the canvas with the chart.
        await RunOnPageAsync(Page, """
            async () => {
                const bridge = await import('./board-bridge.js');
                const host = document.createElement('div');
                document.body.append(host);
                const mounting = bridge.mount(host, [{ q: 0, r: 0, type: 'Plain', spawn: false }], null);
                host.remove();
                bridge.dispose();
                await mounting;
            }
            """, TimeSpan.FromSeconds(30));
        await ExpectDrawnAsync(Page, "!!document.querySelector('.ll-chart__canvas > canvas')", "the chart keeping its canvas after a board mount its screen left");
        int[] counts = await ReadPageAsync<int[]>(Page, "() => [window.__contexts, window.__bridgeLoads, window.lesserLegendsChart.made()]");
        Assert.That(counts[0], Is.EqualTo(1), "WebGL contexts the page made");
        Assert.That(counts[1], Is.EqualTo(1), "loads of chart-bridge.js");
        Assert.That(counts[2], Is.EqualTo(1), "charts the page made");
    }
}
