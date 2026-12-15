using System.Text.Json;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// Tests that on a phone-sized page, the map keeps the player's character in view above whichever sheet is open over the map.
/// <list type="bullet">
/// <item>This holds for the inventory, chat, wardrobe, merchant's, allotment's and trade sheets, and near the map's bottom edge
/// too.</item>
/// <item>With the trade sheet, the other trader is in view as well.</item>
/// <item>Once the sheet closes, the view frames the character as it did before.</item>
/// </list>
/// Where a character is drawn is worked out from the camera that the map publishes (WorldMapView), and compared with where the
/// sheet and the top bar are on the page.
/// The tests run on the suite's phone and on a shorter one.
/// On both, every sheet reaches over the middle of the view, so a character that the camera kept in the middle would be under the
/// sheet.
/// </summary>
[TestFixture(390, 844)]
[TestFixture(375, 667)]
public class SheetLiftTests : MultiplayerPageTest
{
    readonly int _width;
    readonly int _height;

    public SheetLiftTests(int width, int height)
    {
        _width  = width;
        _height = height;
    }

    /// <summary>
    /// How far below its feet a character is drawn, in tiles.
    /// The ring that the player's own character stands on (drawCharacter in world-map.js) reaches 0.17 of a tile below the feet.
    /// </summary>
    const double BelowFeet = 0.2;

    /// <summary>
    /// How far above the middle of its tile a character standing still may be drawn, in tiles.
    /// On a tile that several characters share, they are spread over the tile, up to 0.36 of a tile towards the back
    /// (SPREAD_PLACES in world-map.js).
    /// </summary>
    const double SpreadUp = 0.4;

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = _width, Height = _height },
        DeviceScaleFactor = 2,
    };

    [Test]
    public async Task EachSheet_KeepsThePlayersCharacterAboveIt_AndClosingItFramesTheCharacterAsBefore()
    {
        GamePlayer alice = FirstPlayer;
        // The merchant is offered anywhere, so its sheet opens at the spawn point, like the sheets of the bottom bar.
        await alice.OpenAsync(ClientUrl(query: "merchantAnywhere=1"));
        await alice.CreateWorldAsync();
        E2EMap map = await alice.WorldMapAsync();
        await alice.WaitForArrivalAsync(map.Spawn);
        await ExpectFramedAsBeforeAsync(alice, map, "on arriving");

        ILocator merchantAction = alice.Page.GetByTestId("merchant-action");
        ILocator merchantSheet  = alice.Page.GetByTestId("merchant-sheet");
        (string Name, ILocator Sheet, Func<Task> Open, Func<Task> Close)[] sheets =
        {
            ("inventory", alice.InventorySheet, alice.OpenInventoryAsync, alice.CloseInventoryAsync),
            ("chat", alice.Chat(), alice.OpenChatAsync, alice.CloseChatAsync),
            ("wardrobe", alice.WardrobeSheet, alice.OpenWardrobeAsync, alice.CloseWardrobeAsync),
            ("merchant's", merchantSheet,
                async () => { await merchantAction.ClickAsync(); await Expect(merchantSheet).ToBeVisibleAsync(); },
                async () => { await alice.Page.GetByRole(AriaRole.Button, new() { Name = "Close merchant" }).ClickAsync(); await Expect(merchantSheet).ToHaveCountAsync(0); }),
        };
        foreach ((string name, ILocator sheet, Func<Task> open, Func<Task> close) in sheets)
        {
            await open();
            await ExpectAboveSheetAsync(alice, sheet, $"the {name} sheet");
            await close();
            await ExpectFramedAsBeforeAsync(alice, map, $"after the {name} sheet closed");
        }

        // The allotment's sheet, standing on the allotment nearest the spawn point.
        await alice.WalkToAllotmentAsync();
        await alice.OpenAllotmentAsync();
        await ExpectAboveSheetAsync(alice, alice.AllotmentSheet, "the allotment's sheet");
        await alice.CloseAllotmentAsync();
        await ExpectFramedAsBeforeAsync(alice, map, "after the allotment's sheet closed");
    }

    [Test]
    public async Task TheTradeSheet_KeepsBothTradersAboveIt()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, string bobName, _) = await TwoPlayersInAWorldAsync();

        await Trading.StartAsync(alice, bob, aliceName, bobName);

        await ExpectAboveSheetAsync(alice, Trading.Sheet(alice, bobName), "Alice's trade sheet", everyone: true);
        await ExpectAboveSheetAsync(bob, Trading.Sheet(bob, aliceName), "Bob's trade sheet", everyone: true);
    }

    [Test]
    public async Task OnTheMapsBottomRow_TheCharacterIsAboveTheSheet_AndTheMapEndsNoHigherThanItsTop()
    {
        // The map preview, with "you" standing on the first layout's bottom row, where the view can't centre on the character.
        E2EMap     map  = E2EConfig.FirstMap;
        GamePlayer you  = FirstPlayer;
        int        row  = map.Height - 1;
        await Page.GotoAsync(ClientUrl("/dev/map", $"you={map.Spawn.X},{row}"));
        await Expect(you.Map).ToHaveAttributeAsync("data-ready", "true", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(you.Map).ToHaveAttributeAsync("data-local-y", $"{row}.50", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await ExpectFramedAsBeforeAsync(you, map, "on the bottom row");

        await you.InventoryButton.ClickAsync();
        Placement placement = await ExpectAboveSheetAsync(you, you.InventorySheet, "the inventory sheet");

        // The view reaches past the map's bottom edge to show the character above the sheet, but no further.
        // So the map's edge is drawn no higher than the sheet's top, allowing for the whole pixel that the map measures the sheet to,
        // and for the rounding of the camera's published position.
        double mapEdge = placement.ScreenY(map.Height);
        Assert.That(mapEdge, Is.GreaterThanOrEqualTo(placement.SheetTop - 1.5), "the map's bottom edge comes no higher than the sheet's top");

        await you.Page.GetByRole(AriaRole.Button, new() { Name = "Close inventory" }).ClickAsync();
        await Expect(you.InventorySheet).ToHaveCountAsync(0);
        await ExpectFramedAsBeforeAsync(you, map, "after the inventory sheet closed");
    }

    /// <summary>
    /// Wait until <paramref name="sheet"/> has come up and the camera has eased to it, and check that the player's character is
    /// drawn between the top bar and the sheet: its feet below the bar, and all of it above the sheet's top edge.
    /// If <paramref name="everyone"/> is true, every character on the map is checked, including the other trader.
    /// Returns where things were.
    /// </summary>
    static async Task<Placement> ExpectAboveSheetAsync(GamePlayer player, ILocator sheet, string what, bool everyone = false)
    {
        await Assertions.Expect(sheet).ToBeVisibleAsync();
        Placement placement = await SettledPlacementAsync(player);
        Assert.That(placement.Following, Is.True, $"{what}: the view follows the player's character");
        foreach (Placed character in placement.Characters.Where(c => everyone || c.Local))
        {
            // The player's own character is drawn where the map says.
            // Another character is drawn on its tile, perhaps spread up from the tile's middle.
            double feet = character.Local ? placement.ScreenY(placement.LocalY) : placement.ScreenY(character.Y + 0.5);
            double up   = character.Local ? 0 : SpreadUp;
            string who  = character.Local ? "the player's character" : $"{character.Name}'s character";
            Assert.That(feet + BelowFeet * placement.TilePx, Is.LessThanOrEqualTo(placement.SheetTop),
                $"{what}: {who} is drawn above the sheet's top (feet at {feet:0.#} px, the sheet's top at {placement.SheetTop:0.#} px)");
            Assert.That(feet - up * placement.TilePx, Is.GreaterThan(placement.BarBottom),
                $"{what}: {who} stands below the top bar (feet at {feet:0.#} px, the bar's bottom at {placement.BarBottom:0.#} px)");
        }
        Assert.That(placement.Characters.Count(c => c.Local), Is.EqualTo(1), $"{what}: the player's character is on the map");
        return placement;
    }

    /// <summary>
    /// Wait until the camera has eased back after a sheet closed, and check that it frames the player's character as it does with no
    /// sheet open: following the character, and centred on it unless that would show past the map's edges.
    /// </summary>
    static async Task ExpectFramedAsBeforeAsync(GamePlayer player, E2EMap map, string what)
    {
        Placement placement = await SettledPlacementAsync(player);
        Assert.That(placement.SheetOpen, Is.False, $"{what}: no sheet is open");
        Assert.That(placement.Following, Is.True, $"{what}: the view follows the player's character");
        double half     = placement.MapHeight / 2 / placement.TilePx;
        double expected = half * 2 >= map.Height ? map.Height / 2.0 : Math.Clamp(placement.LocalY, half, map.Height - half);
        Assert.That(placement.CenterY, Is.EqualTo(expected).Within(0.01), $"{what}: the view is centred on the character, inside the map");
    }

    /// <summary>
    /// Where the camera and what covers the map are, once the camera has stopped easing and any sheet has finished sliding up.
    /// The map's data-camera-easing is set as soon as a sheet appears or goes, so a test that has seen that happen waits here for the
    /// easing to finish.
    /// </summary>
    static async Task<Placement> SettledPlacementAsync(GamePlayer player)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(GamePlayer.ServerTimeoutMs);
        while (true)
        {
            Placement placement = await PlacementAsync(player);
            if (placement.Settled)
                return placement;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"The camera or the sheet didn't settle within {GamePlayer.ServerTimeoutMs} ms.");
            await player.Page.WaitForTimeoutAsync(100);
        }
    }

    static async Task<Placement> PlacementAsync(GamePlayer player)
    {
        JsonElement e = await player.Page.EvaluateAsync<JsonElement>(
            """
            () => {
                const map = document.querySelector('[data-testid=world-map]');
                const box = map.getBoundingClientRect();
                const d = map.dataset;
                const sheet = map.querySelector('.bottom-sheet');
                const bar = map.querySelector('.world-map-top')?.firstElementChild;
                return {
                    mapTop: box.top,
                    mapHeight: box.height,
                    centerY: Number(d.centerY),
                    tilePx: Number(d.tilePx),
                    localY: Number(d.localY),
                    following: d.following === 'true',
                    settled: d.cameraEasing === 'false' && (!sheet || sheet.getAnimations().every(a => a.playState === 'finished')),
                    sheetOpen: sheet !== null,
                    sheetTop: sheet ? sheet.getBoundingClientRect().top : box.bottom,
                    barBottom: bar ? bar.getBoundingClientRect().bottom : box.top,
                    characters: JSON.parse(d.characters || '[]').map(c => ({ name: c.name, y: c.y, local: c.local })),
                };
            }
            """);
        List<Placed> characters = e.GetProperty("characters").EnumerateArray()
            .Select(c => new Placed(c.GetProperty("name").GetString() ?? "", c.GetProperty("y").GetInt32(), c.GetProperty("local").GetBoolean()))
            .ToList();
        return new Placement(
            MapTop:     e.GetProperty("mapTop").GetDouble(),
            MapHeight:  e.GetProperty("mapHeight").GetDouble(),
            CenterY:    e.GetProperty("centerY").GetDouble(),
            TilePx:     e.GetProperty("tilePx").GetDouble(),
            LocalY:     e.GetProperty("localY").GetDouble(),
            Following:  e.GetProperty("following").GetBoolean(),
            Settled:    e.GetProperty("settled").GetBoolean(),
            SheetOpen:  e.GetProperty("sheetOpen").GetBoolean(),
            SheetTop:   e.GetProperty("sheetTop").GetDouble(),
            BarBottom:  e.GetProperty("barBottom").GetDouble(),
            Characters: characters);
    }

    /// <summary>A character on the map: its name, the row of the tile it is on, and whether it is the player's own.</summary>
    record Placed(string Name, int Y, bool Local);

    /// <summary>
    /// Where things were on the page at one moment:
    /// <list type="bullet">
    /// <item>where the map is on the page, and its camera;</item>
    /// <item>where the player's character is drawn, in tiles;</item>
    /// <item>whether the camera and the sheet have settled, and whether a sheet is open;</item>
    /// <item>where the sheet's top and the top bar's bottom are on the page (with no sheet open, the sheet's top is the map's
    /// bottom);</item>
    /// <item>the characters on the map.</item>
    /// </list>
    /// </summary>
    record Placement(double MapTop, double MapHeight, double CenterY, double TilePx, double LocalY, bool Following, bool Settled,
        bool SheetOpen, double SheetTop, double BarBottom, IReadOnlyList<Placed> Characters)
    {
        /// <summary>Where a row position <paramref name="y"/>, in tiles, is drawn on the page.</summary>
        public double ScreenY(double y) => MapTop + MapHeight / 2 + (y - CenterY) * TilePx;
    }
}
