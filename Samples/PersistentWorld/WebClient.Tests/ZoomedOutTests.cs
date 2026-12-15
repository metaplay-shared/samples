using System.Globalization;
using System.Text.Json;
using Metaplay.Core.Math;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// Tests the map zoomed all the way out on a phone-sized page, in a world of the config's lowest layout, which is shorter than the
/// view at the farthest zoom.
/// <list type="bullet">
/// <item>The zoom stops at the renderer's farthest, as on any other map.</item>
/// <item>The map is centred along the view's height, with the background drawn around it.</item>
/// <item>The quick pan buttons still frame the view, and with a sheet open, the view still keeps the player's character above the
/// sheet.</item>
/// <item>A tap on the background does nothing.</item>
/// </list>
/// Screenshots of the map, with and without a sheet open, are attached to the test result, and also saved under the test work
/// directory's <c>screenshots/</c>.
/// </summary>
[TestFixture]
public class ZoomedOutTests : GamePageTest
{
    const int ViewWidth  = 390;
    const int ViewHeight = 844;

    static readonly double TilePxFarthest = E2EMapRenderer.TilePxFarthest;

    /// <summary>The config's layout with the fewest rows.</summary>
    static string LowestLayoutId => E2EConfig.LayoutIds.MinBy(id => E2EConfig.Map(id).Height)!;

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = ViewWidth, Height = ViewHeight },
        DeviceScaleFactor = 2,
    };

    [Test]
    public async Task OnTheLowestLayout_TheMapIsCentredOnTheBackground_AndThePanButtonsAndASheetStillFrameTheView()
    {
        (GamePlayer player, E2EMap map) = await ZoomedOutOnTheLowestLayoutAsync();

        // The view is taller than the map, so the map is centred along the view's height, and the background is drawn above and
        // below it.
        Camera camera = await WaitForCameraAsync(player, c => Math.Abs(c.CenterY - map.Height / 2.0) < 0.01, "the map centred along the view's height");
        double mapTop    = camera.ViewHeight / 2 - camera.CenterY * camera.TilePx;
        double mapBottom = mapTop + map.Height * camera.TilePx;
        double[] columns = Enumerable.Range(0, 9).Select(i => camera.ViewWidth * (0.05 + 0.1125 * i)).ToArray();
        double[] outside = { 2, mapTop / 2, (mapBottom + camera.ViewHeight) / 2, camera.ViewHeight - 2 };
        (int R, int G, int B)[][] samples = await CanvasPixelsAsync(player, outside, columns);
        for (int row = 0; row < outside.Length; row++)
        {
            foreach ((int R, int G, int B) pixel in samples[row])
                Assert.That(IsBackground(pixel), Is.True, $"the canvas at {outside[row]:0.#} px down (the map spans {mapTop:0.#}-{mapBottom:0.#} px) is {pixel}, not the background {E2EMapRenderer.OutsideColour}");
        }
        (int R, int G, int B)[] inside = (await CanvasPixelsAsync(player, new[] { (mapTop + mapBottom) / 2 }, columns))[0];
        Assert.That(inside.Any(pixel => !IsBackground(pixel)), Is.True, "the map is drawn across the middle of the view");
        await ScreenshotAsync($"zoomed-out-{LowestLayoutId}.png", $"The {LowestLayoutId} layout on a phone-sized view at the farthest zoom");

        // The quick pan buttons move the view along the map's width, and keep the map centred along its height.
        double half = camera.ViewWidth / 2 / camera.TilePx;
        double postX = Math.Clamp(map.MerchantCentre.X, half, map.Layout.Width - half);
        await Page.GetByTestId("pan-merchant").ClickAsync();
        await WaitForCameraAsync(player, c => !c.Following && Math.Abs(c.CenterX - postX) < 0.01 && Math.Abs(c.CenterY - map.Height / 2.0) < 0.01,
            "the view at the merchant, with the map still centred along the view's height");
        await Page.GetByTestId("pan-me").ClickAsync();
        await WaitForCameraAsync(player, c => c.Following && Math.Abs(c.CenterX - Math.Clamp(c.LocalX, half, map.Layout.Width - half)) < 0.01 && Math.Abs(c.CenterY - map.Height / 2.0) < 0.01,
            "the view back on the player's character, with the map still centred along the view's height");

        // With a sheet open, the view still keeps the player's character between the top bar and the sheet.
        await player.OpenInventoryAsync();
        Placement placement = await SettledPlacementAsync(player);
        Assert.That(placement.Camera.Following, Is.True, "the view follows the player's character");
        double feet = placement.MapTop + placement.Camera.ViewHeight / 2 + (placement.Camera.LocalY - placement.Camera.CenterY) * placement.Camera.TilePx;
        Assert.That(feet, Is.LessThan(placement.SheetTop), $"the player's character is drawn above the sheet (feet at {feet:0.#} px, the sheet's top at {placement.SheetTop:0.#} px)");
        Assert.That(feet, Is.GreaterThan(placement.BarBottom), $"the player's character is drawn below the top bar (feet at {feet:0.#} px, the bar's bottom at {placement.BarBottom:0.#} px)");
        await ScreenshotAsync($"zoomed-out-{LowestLayoutId}-sheet.png", $"The {LowestLayoutId} layout on a phone-sized view at the farthest zoom, with the inventory open");
    }

    [Test]
    public async Task OnTheLowestLayout_ATapOnTheBackgroundDoesNothing()
    {
        (GamePlayer player, E2EMap map) = await ZoomedOutOnTheLowestLayoutAsync();
        Camera camera = await WaitForCameraAsync(player, c => Math.Abs(c.CenterY - map.Height / 2.0) < 0.01, "the map centred along the view's height");
        GamePlayer.SeenCharacter before = (await player.CharactersOnMapAsync()).Single(c => c.Local);

        List<string> logged = new List<string>();
        Page.Console += (_, message) =>
        {
            if (message.Type is "error" or "warning")
                logged.Add(message.Text);
        };
        Page.PageError += (_, error) => logged.Add(error);
        await player.WatchNotesAsync();

        // Tap a tile and a half above the map's top edge and below its bottom edge, on the left, clear of the controls column.
        LocatorBoundingBoxResult box = (await player.Map.BoundingBoxAsync())!;
        double mapTop    = camera.ViewHeight / 2 - camera.CenterY * camera.TilePx;
        double mapBottom = mapTop + map.Height * camera.TilePx;
        double x = box.X + box.Width / 4;
        foreach (double y in new[] { box.Y + mapTop - 1.5 * camera.TilePx, box.Y + mapBottom + 1.5 * camera.TilePx })
        {
            string hit = await Page.EvaluateAsync<string>(
                "([x, y]) => { const hit = document.elementFromPoint(x, y); return hit?.dataset.testid ?? hit?.className ?? 'nothing'; }",
                new[] { x, y });
            Assert.That(hit, Is.EqualTo("world-map-canvas"), $"a tap at {x:0.#}, {y:0.#} reaches the map's canvas");
            await Page.Mouse.ClickAsync((float)x, (float)y);
        }

        // Nothing happens.
        await Page.WaitForTimeoutAsync(1000);
        Assert.That(await player.Map.GetAttributeAsync("data-last-tap"), Is.Null, "no tile was tapped");
        Assert.That(await player.Map.GetAttributeAsync("data-destination"), Is.Null.Or.Empty, "no destination is marked");
        GamePlayer.SeenCharacter after = (await player.CharactersOnMapAsync()).Single(c => c.Local);
        Assert.That((after.X, after.Y, after.Moving), Is.EqualTo((before.X, before.Y, false)), "the player's character stays where it stood");
        Assert.That((await player.NoteHistoryAsync()).Notes.Where(note => !note.WasUp), Is.Empty, "no note came up");
        Assert.That(logged, Is.Empty, "the client logged nothing");

        // A tap on the map itself still reaches it.
        IntVector2 open = map.OpenGroundNear(map.Spawn, 3);
        await player.TapTileAsync(open);
    }

    /// <summary>
    /// Create a world with the lowest layout, join it as a new player, and zoom all the way out once the player stands on the spawn
    /// point. The layout is shorter than the view at the farthest zoom.
    /// </summary>
    async Task<(GamePlayer Player, E2EMap Map)> ZoomedOutOnTheLowestLayoutAsync()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName(), LowestLayoutId);
        E2EMap map = await E2EConfig.MapOfWorldAsync(created.WorldId);

        GamePlayer player = new GamePlayer(Page);
        await player.OpenAsync(ClientUrl());
        await player.JoinWorldAsync(created.WorldId);
        await Expect(player.Map).ToHaveAttributeAsync("data-ready", "true", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(player.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await player.WaitForArrivalAsync(map.Spawn);

        LocatorBoundingBoxResult box = (await player.Map.BoundingBoxAsync())!;
        Assert.That(map.Height * TilePxFarthest, Is.LessThan(box.Height - 4 * TilePxFarthest),
            $"the {LowestLayoutId} layout's {map.Height} rows at the farthest zoom are shorter than this {box.Height:0} px view, with room to tap above and below them");
        await Page.Mouse.MoveAsync((float)(box.X + box.Width / 2), (float)(box.Y + box.Height / 2));
        for (int i = 0; i < 30; i++)
            await Page.Mouse.WheelAsync(0, 300);
        await Expect(player.Map).ToHaveAttributeAsync("data-tile-px", TilePxFarthest.ToString("0.00", CultureInfo.InvariantCulture));
        return (player, map);
    }

    static bool IsBackground((int R, int G, int B) pixel)
    {
        (int R, int G, int B) background = E2EMapRenderer.OutsideColour;
        return Math.Abs(pixel.R - background.R) <= 2 && Math.Abs(pixel.G - background.G) <= 2 && Math.Abs(pixel.B - background.B) <= 2;
    }

    /// <summary>The canvas's colour at each of <paramref name="rows"/> × <paramref name="columns"/>, given in CSS px from the canvas's top left.</summary>
    static async Task<(int R, int G, int B)[][]> CanvasPixelsAsync(GamePlayer player, double[] rows, double[] columns)
    {
        int[][][] pixels = await player.Page.GetByTestId("world-map-canvas").EvaluateAsync<int[][][]>(
            @"(canvas, [rows, columns]) => {
                const ctx = canvas.getContext('2d');
                const dpr = canvas.width / canvas.clientWidth;
                return rows.map(y => columns.map(x => Array.from(ctx.getImageData(Math.floor(x * dpr), Math.floor(y * dpr), 1, 1).data.slice(0, 3))));
            }",
            new object[] { rows, columns });
        return pixels.Select(row => row.Select(p => (p[0], p[1], p[2])).ToArray()).ToArray();
    }

    async Task ScreenshotAsync(string file, string description)
    {
        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, file);
        await Page.ScreenshotAsync(new() { Path = path });
        TestContext.AddTestAttachment(path, description);
    }

    /// <summary>The camera the map publishes, with the size of the view in CSS px.</summary>
    record Camera(double CenterX, double CenterY, double TilePx, bool Following, double LocalX, double LocalY, double ViewWidth, double ViewHeight);

    /// <summary>Where the map is on the page, its camera, the top of the sheet open over it and the bottom of its top bar, once the camera and the sheet have settled.</summary>
    record Placement(Camera Camera, double MapTop, double SheetTop, double BarBottom);

    const string ReadCamera = @"map => {
        const d = map.dataset;
        const box = map.getBoundingClientRect();
        return { centerX: Number(d.centerX), centerY: Number(d.centerY), tilePx: Number(d.tilePx), following: d.following === 'true',
                 localX: Number(d.localX), localY: Number(d.localY), viewWidth: box.width, viewHeight: box.height };
    }";

    static Camera ToCamera(JsonElement e) => new Camera(
        e.GetProperty("centerX").GetDouble(), e.GetProperty("centerY").GetDouble(), e.GetProperty("tilePx").GetDouble(),
        e.GetProperty("following").GetBoolean(), e.GetProperty("localX").GetDouble(), e.GetProperty("localY").GetDouble(),
        e.GetProperty("viewWidth").GetDouble(), e.GetProperty("viewHeight").GetDouble());

    /// <summary>Poll the camera until <paramref name="condition"/> holds, and return it.</summary>
    static async Task<Camera> WaitForCameraAsync(GamePlayer player, Func<Camera, bool> condition, string what)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(GamePlayer.ServerTimeoutMs);
        while (true)
        {
            Camera camera = ToCamera(await player.Map.EvaluateAsync<JsonElement>(ReadCamera));
            if (condition(camera))
                return camera;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out waiting for {what}. The camera was last {camera}.");
            await player.Page.WaitForTimeoutAsync(50);
        }
    }

    /// <summary>
    /// Where things are, once the camera has stopped easing and the sheet has finished sliding up.
    /// The map's data-camera-easing is set as soon as a sheet appears, so a test that has seen the sheet open waits here for the camera
    /// to frame it.
    /// </summary>
    static async Task<Placement> SettledPlacementAsync(GamePlayer player)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(GamePlayer.ServerTimeoutMs);
        while (true)
        {
            JsonElement e = await player.Map.EvaluateAsync<JsonElement>(
                $@"map => {{
                    const sheet = map.querySelector('.bottom-sheet');
                    const bar = map.querySelector('.world-map-top')?.firstElementChild;
                    const box = map.getBoundingClientRect();
                    return {{
                        camera: ({ReadCamera})(map),
                        settled: map.dataset.cameraEasing === 'false' && (!sheet || sheet.getAnimations().every(a => a.playState === 'finished')),
                        mapTop: box.top,
                        sheetTop: sheet ? sheet.getBoundingClientRect().top : box.bottom,
                        barBottom: bar ? bar.getBoundingClientRect().bottom : box.top,
                    }};
                }}");
            if (e.GetProperty("settled").GetBoolean())
                return new Placement(ToCamera(e.GetProperty("camera")), e.GetProperty("mapTop").GetDouble(), e.GetProperty("sheetTop").GetDouble(), e.GetProperty("barBottom").GetDouble());
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"The camera or the sheet didn't settle within {GamePlayer.ServerTimeoutMs} ms.");
            await player.Page.WaitForTimeoutAsync(100);
        }
    }
}
