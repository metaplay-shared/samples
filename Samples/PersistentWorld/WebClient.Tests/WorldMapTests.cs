using System.Globalization;
using System.Text.Json;
using Game.Logic;
using Metaplay.Core.Math;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the map renderer and its camera, on the development-only map preview (<c>/dev/map</c>).
/// The preview shows the first layout of the game config with stand-in characters on scripted routes, one of them "you", walking
/// back and forth along the path.
/// The camera is read from the data attributes that the renderer keeps on the map element, rather than from pixels.
/// <para>
/// The page is sized like a phone held upright, with a device pixel ratio of 2, so the canvas has to be drawn at twice its CSS size
/// to be crisp.
/// </para>
/// </summary>
[TestFixture]
public class WorldMapTests : GamePageTest
{
    const int ViewWidth  = 390;
    const int ViewHeight = 844;

    /// <summary>The zoom limits, in CSS pixels per tile, that <c>wwwroot/js/world-map.js</c> keeps to, whatever the size of the map and of the view.</summary>
    static readonly double TilePxFarthest = E2EMapRenderer.TilePxFarthest;
    static readonly double TilePxNearest  = E2EMapRenderer.TilePxNearest;

    /// <summary>
    /// The top-left tile of the footprint of the first layout's merchant, which the preview shows (see <see cref="E2EConfig.FirstMap"/>).
    /// </summary>
    static readonly IntVector2 Merchant = E2EConfig.FirstMap.Merchant;

    /// <summary>The middle of the first layout's merchant, where the "Merchant" button centres the view.</summary>
    static readonly double MerchantX = E2EConfig.FirstMap.MerchantCentre.X;
    static readonly double MerchantY = E2EConfig.FirstMap.MerchantCentre.Y;

    /// <summary>The URL path the art pack is served under.</summary>
    const string ArtPath = "/Assets/Art/Clearing/";

    static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(30);

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = ViewWidth, Height = ViewHeight },
        DeviceScaleFactor = 2,
        HasTouch          = true,
    };

    ILocator Map => Page.GetByTestId("world-map");

    readonly List<string> _failedArtRequests = new List<string>();
    readonly List<string> _loadedArt         = new List<string>();

    /// <summary>Open the preview and wait until the layout is drawn and the art has loaded.</summary>
    async Task OpenPreviewAsync(string? query = null)
    {
        Page.RequestFailed += (_, request) =>
        {
            if (request.Url.Contains(ArtPath))
                _failedArtRequests.Add($"{request.Url}: {request.Failure}");
        };
        Page.Response += (_, response) =>
        {
            if (!response.Url.Contains(ArtPath))
                return;
            if (response.Status >= 400)
                _failedArtRequests.Add($"{response.Url}: HTTP {response.Status}");
            else
                _loadedArt.Add(new Uri(response.Url).AbsolutePath);
        };

        List<string> consoleErrors = new List<string>();
        Page.Console += (_, message) =>
        {
            if (message.Type is "error" or "warning")
                consoleErrors.Add(message.Text);
        };
        Page.PageError += (_, error) => consoleErrors.Add(error);

        await Page.GotoAsync(ClientUrl("/dev/map", query));
        try
        {
            await Expect(Map).ToHaveAttributeAsync("data-ready", "true", new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
            await Expect(Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
        }
        catch (PlaywrightException ex)
        {
            // Name what the page said, since a renderer that never started has nothing else to show.
            throw new AssertionException($"The map preview did not finish loading. The page logged:{Environment.NewLine}" +
                string.Join(Environment.NewLine, consoleErrors) + Environment.NewLine + ex.Message);
        }
        // The first characters arrive with the preview's first push.
        await WaitForCameraAsync(camera => camera.LocalX != null, "the player's character to be drawn");
    }

    [Test]
    public async Task Canvas_IsDrawnAtDevicePixelSize_AndIsNotBlank()
    {
        await OpenPreviewAsync();

        JsonElement canvas = await Page.GetByTestId("world-map-canvas").EvaluateAsync<JsonElement>(@"canvas => {
            const ctx = canvas.getContext('2d');
            const colours = new Set();
            for (let y = 8; y < canvas.height; y += Math.floor(canvas.height / 24))
                for (let x = 8; x < canvas.width; x += Math.floor(canvas.width / 12)) {
                    const [r, g, b] = ctx.getImageData(x, y, 1, 1).data;
                    colours.add(`${r >> 3},${g >> 3},${b >> 3}`);
                }
            return { width: canvas.width, height: canvas.height, cssWidth: canvas.clientWidth, cssHeight: canvas.clientHeight, colours: colours.size };
        }");

        // The map fills the phone-width view, and its backing store is twice that on this 2x screen.
        Assert.That(canvas.GetProperty("cssWidth").GetInt32(), Is.EqualTo(ViewWidth));
        Assert.That(canvas.GetProperty("cssHeight").GetInt32(), Is.EqualTo(ViewHeight));
        Assert.That(canvas.GetProperty("width").GetInt32(), Is.EqualTo(ViewWidth * 2));
        Assert.That(canvas.GetProperty("height").GetInt32(), Is.EqualTo(ViewHeight * 2));
        // Textured ground, props and characters give many colours; a blank or single-fill canvas gives one or two.
        Assert.That(canvas.GetProperty("colours").GetInt32(), Is.GreaterThan(20));
    }

    [Test]
    public async Task Art_LoadsWithNoFailedRequests()
    {
        await OpenPreviewAsync();

        Assert.That(_failedArtRequests, Is.Empty);
        Assert.That(_loadedArt, Does.Contain(ArtPath + "manifest.json"));
        // Every image the pack names is loaded up front, as the map draws from them.
        Assert.That(E2EArtPack.Files, Is.Not.Empty);
        foreach (string file in E2EArtPack.Files)
            Assert.That(_loadedArt, Does.Contain(ArtPath + file));
        Assert.That(_loadedArt, Does.Contain(ArtPath + "draw.mjs"));
    }

    /// <summary>
    /// The merchant stands over its whole footprint drawn once from the art pack's sprite of it, once the art has loaded,
    /// rather than as the plain shapes the map falls back to.
    /// </summary>
    [Test]
    public async Task Merchant_IsDrawnOnceFromTheArtPack_OverItsFootprint()
    {
        await OpenPreviewAsync();
        await Page.GetByTestId("pan-merchant").ClickAsync();

        Assert.That(E2EArtPack.Has("prop.merchant"), Is.True, "the art pack has no prop.merchant");
        int size = MapLayoutInfo.MerchantSize;
        await Expect(Map).ToHaveAttributeAsync("data-merchant",
            $"{{\"x\":{Merchant.X},\"y\":{Merchant.Y},\"width\":{size},\"height\":{size},\"sprite\":\"prop.merchant\",\"drawn\":1}}");
    }

    [Test]
    public async Task Camera_FollowsThePlayersCharacter()
    {
        await OpenPreviewAsync();

        Camera first = await ReadCameraAsync();
        Assert.That(first.Following, Is.True);
        Assert.That(first.CenterX, Is.EqualTo(first.LocalX!.Value).Within(0.05));

        // "You" walks along the path, and the view goes with it.
        Camera later = await WaitForCameraAsync(camera => Math.Abs(camera.LocalX!.Value - first.LocalX.Value) > 1, "the player's character to walk");
        Assert.That(later.Following, Is.True);
        Assert.That(later.CenterX, Is.EqualTo(later.LocalX!.Value).Within(0.05));
    }

    [Test]
    public async Task MerchantButton_MovesTheView_AndMeResumesFollowing()
    {
        await OpenPreviewAsync();

        await Page.GetByTestId("pan-merchant").ClickAsync();
        await Expect(Map).ToHaveAttributeAsync("data-following", "false");
        // Check both axes, because X can arrive a frame before Y has settled, as the pan's easing ends.
        await WaitForCameraAsync(camera => Math.Abs(camera.CenterX - MerchantX) < 0.01
            && Math.Abs(camera.CenterY - ClampedCenterY(MerchantY, camera)) < 0.01, "the view to reach the merchant");
        // "Me" is lit as the way back to the player's character.
        await Expect(Page.GetByTestId("pan-me")).ToHaveAttributeAsync("aria-pressed", "false");

        // The view stays at the merchant while "you" walks on.
        await Task.Delay(500);
        Assert.That((await ReadCameraAsync()).CenterX, Is.EqualTo(MerchantX).Within(0.01));

        await Page.GetByTestId("pan-me").ClickAsync();
        await Expect(Map).ToHaveAttributeAsync("data-following", "true");
        await Expect(Page.GetByTestId("pan-me")).ToHaveAttributeAsync("aria-pressed", "true");
        await WaitForCameraAsync(camera => Math.Abs(camera.CenterX - camera.LocalX!.Value) < 0.05, "the view to be back on the player's character");
    }

    [Test]
    public async Task MyAllotmentButton_IsHidden_WhenThePlayerOwnsNone()
    {
        await OpenPreviewAsync();

        await Expect(Page.GetByTestId("pan-me")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("pan-merchant")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("pan-allotment")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task MyAllotmentButton_MovesTheViewToTheAllotment()
    {
        // The preview pretends "you" own the first allotment, the 10 x 5 one at (8, 7).
        await OpenPreviewAsync($"allotment={E2EConfig.FirstMap.Layout.AllotmentIds[0]}");

        await Page.GetByTestId("pan-allotment").ClickAsync();
        await Expect(Map).ToHaveAttributeAsync("data-following", "false");
        // Wait for the easing to end, because the pan eases both axes at once, and the centre can reach the column first.
        Camera camera = await WaitForCameraAsync(c => !c.Easing && Math.Abs(c.CenterX - 13) < 0.01, "the view to reach the allotment");
        Assert.That(camera.CenterY, Is.EqualTo(ClampedCenterY(9.5, camera)).Within(0.01));
    }

    [Test]
    public async Task WheelZoom_StopsAtBothLimits()
    {
        await OpenPreviewAsync();
        await Page.Mouse.MoveAsync(ViewWidth / 2, ViewHeight / 2);

        for (int i = 0; i < 20; i++)
            await Page.Mouse.WheelAsync(0, 300);
        Camera farthest = await WaitForCameraAsync(camera => camera.TilePx <= TilePxFarthest + 0.01, "the farthest zoom");
        Assert.That(farthest.TilePx, Is.EqualTo(TilePxFarthest).Within(0.01));
        Assert.That(farthest.TilesAcross, Is.EqualTo(ViewWidth / TilePxFarthest).Within(0.05));
        // Zooming away from the character stops following it.
        Assert.That(farthest.Following, Is.False);

        for (int i = 0; i < 20; i++)
            await Page.Mouse.WheelAsync(0, -300);
        Camera nearest = await WaitForCameraAsync(camera => camera.TilePx >= TilePxNearest - 0.01, "the nearest zoom");
        Assert.That(nearest.TilePx, Is.EqualTo(TilePxNearest).Within(0.01));
    }

    [Test]
    public async Task Tap_ReportsTheTileUnderIt()
    {
        await OpenPreviewAsync();
        await StopTheViewAsync();

        Camera camera = await ReadCameraAsync();
        const double tapX = 100, tapY = 330;
        int expectedX = (int)Math.Floor(camera.CenterX + (tapX - ViewWidth / 2.0) / camera.TilePx);
        int expectedY = (int)Math.Floor(camera.CenterY + (tapY - ViewHeight / 2.0) / camera.TilePx);

        await Page.Mouse.ClickAsync((float)tapX, (float)tapY);

        await Expect(Map).ToHaveAttributeAsync("data-last-tap", $"{expectedX},{expectedY}");
        // The tap reached the page's callback in .NET.
        await Expect(Page.GetByTestId("dev-map-last-tap")).ToHaveTextAsync($"Tapped {expectedX}, {expectedY}");
    }

    [Test]
    public async Task Drag_PansTheView_WithoutTapping()
    {
        await OpenPreviewAsync();
        await StopTheViewAsync();
        Camera before = await ReadCameraAsync();

        await Page.Mouse.MoveAsync(150, 350);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(250, 450, new() { Steps = 10 });
        await Page.Mouse.UpAsync();

        // Dragging the map 100 px right and down moves the view 100 px worth of tiles left and up. The camera is
        // published on the next frame, so wait for it to get there.
        double shift = 100 / before.TilePx;
        Camera after = await WaitForCameraAsync(
            camera => Math.Abs(camera.CenterX - (before.CenterX - shift)) < 0.02 && Math.Abs(camera.CenterY - (before.CenterY - shift)) < 0.02,
            "the view to pan by the drag");
        Assert.That(after.Following, Is.False);
        await AssertNoTapAsync();
    }

    [Test]
    public async Task Pinch_ZoomsWithinTheLimits_AndLiftingAFingerDoesNotJump()
    {
        await OpenPreviewAsync();
        await StopTheViewAsync();
        Camera before = await ReadCameraAsync();
        ICDPSession touch = await Context.NewCDPSessionAsync(Page);

        // Two fingers 190 px apart close to 90 px apart, about a midpoint that stays put.
        await TouchAsync(touch, "touchStart", (0, 100, 400), (1, 290, 400));
        for (int step = 1; step <= 5; step++)
            await TouchAsync(touch, "touchMove", (0, 100 + step * 10, 400), (1, 290 - step * 10, 400));
        Camera pinched = await WaitForCameraAsync(camera => Math.Abs(camera.TilePx - before.TilePx * 90 / 190) < 0.05, "the pinch to zoom out");
        Assert.That(pinched.Following, Is.False);

        // Pinching on past the farthest zoom stops there.
        for (int step = 1; step <= 4; step++)
            await TouchAsync(touch, "touchMove", (0, 150 + step * 10, 400), (1, 240 - step * 10, 400));
        Camera farthest = await WaitForCameraAsync(camera => camera.TilePx <= TilePxFarthest + 0.01, "the farthest zoom");
        Assert.That(farthest.TilePx, Is.EqualTo(TilePxFarthest).Within(0.01));

        // Lift the second finger, then move the first 12 px left: the view moves by those 12 px alone, not by the
        // distance back to where the gesture began or to the lifted finger.
        await TouchAsync(touch, "touchEnd", (1, 200, 400));
        await SettleAsync();
        Camera oneFinger = await ReadCameraAsync();
        for (int step = 1; step <= 3; step++)
            await TouchAsync(touch, "touchMove", (0, 190 - step * 4, 400));
        Camera moved = await WaitForCameraAsync(camera => camera.CenterX != oneFinger.CenterX, "the remaining finger to pan");
        await SettleAsync();
        moved = await ReadCameraAsync();
        Assert.That(moved.TilePx, Is.EqualTo(TilePxFarthest).Within(0.01));
        Assert.That(moved.CenterX - oneFinger.CenterX, Is.EqualTo(12 / moved.TilePx).Within(0.02));
        Assert.That(moved.CenterY, Is.EqualTo(oneFinger.CenterY).Within(0.02));

        await TouchAsync(touch, "touchEnd");
        await SettleAsync();
        await AssertNoTapAsync();
    }

    [Test]
    public async Task Preview_IsUnavailable_InOfflineMode_OnANamedHost()
    {
        // A page served from a named host, as a deployment is, even though the host resolves to this machine.
        // The browser has the fixture's launch options, and the host's mapping on top.
        BrowserTypeLaunchOptions options = new BrowserTypeLaunchOptions((await LaunchOptionsAsync())!);
        options.Args = [.. options.Args ?? [], "--host-resolver-rules=MAP world.example 127.0.0.1"];
        await using IBrowser browser = await BrowserType.LaunchAsync(options);
        IPage page = Watch(await browser.NewPageAsync());
        ExpectNoGameServerConnections(page);
        string url = new UriBuilder(ClientUrl("/dev/map", "offline")) { Host = "world.example" }.Uri.ToString();

        await page.GotoAsync(url);

        await Expect(page.GetByTestId("dev-map-unavailable")).ToBeVisibleAsync(new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
        await Expect(page.GetByTestId("world-map")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task Preview_IsAvailableInOfflineMode_OnALocalPage()
    {
        ExpectNoGameServerConnections();
        await OpenPreviewAsync("offline");
        Assert.That((await ReadCameraAsync()).Following, Is.True);
    }

    /// <summary>Screenshots of the preview at the normal and the farthest zoom, attached to the test result for a look.</summary>
    [Test]
    public async Task Screenshots_AtNormalAndFarthestZoom()
    {
        await OpenPreviewAsync();
        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);

        string normal = Path.Combine(directory, "world-map-normal.png");
        await Page.ScreenshotAsync(new() { Path = normal });
        TestContext.AddTestAttachment(normal, "The map preview at the normal zoom, following the player's character");

        await Page.Mouse.MoveAsync(ViewWidth / 2, ViewHeight / 2);
        for (int i = 0; i < 20; i++)
            await Page.Mouse.WheelAsync(0, 300);
        await WaitForCameraAsync(camera => camera.TilePx <= TilePxFarthest + 0.01, "the farthest zoom");

        string farthest = Path.Combine(directory, "world-map-farthest.png");
        await Page.ScreenshotAsync(new() { Path = farthest });
        TestContext.AddTestAttachment(farthest, "The map preview at the farthest zoom");
    }

    /// <summary>The preview's smaller crowd: three stand-ins on one tile of the path, which Mika walks through.</summary>
    const int CrowdAX = 49;
    const int CrowdAY = 48;
    static readonly string[] CrowdAIds   = { "ilo", "kai", "noa" };
    static readonly string[] CrowdANames = { "Ilo", "Kai", "Noa" };

    /// <summary>The preview's larger crowd: seven stand-ins on one tile, more than the map stacks name tags for.</summary>
    const int CrowdBX = 56;
    const int CrowdBY = 53;

    /// <summary>How many places the map spreads the characters on one tile over, and how many name tags it stacks there.</summary>
    const int SpreadPlaces = 6;
    const int TagStackMax  = 5;

    [Test]
    public async Task CharactersSharingATile_AreSpreadOverIt_AndTheirNameTagsDoNotOverlap()
    {
        await OpenPreviewAsync();
        await StopTheViewAsync();

        SharedTile crowd = await WaitForSharedTileAsync(CrowdAX, CrowdAY, tile => tile.Characters.Count == 3 && tile.Tags.Count == 3);
        // The first character by id takes the centre, and the others take places of their own around it.
        Assert.That(crowd.Characters.Select(c => c.Id), Is.EqualTo(CrowdAIds));
        Assert.That((crowd.Characters[0].Dx, crowd.Characters[0].Dy), Is.EqualTo((0.0, 0.0)));
        Assert.That(crowd.Characters.Select(c => (c.Dx, c.Dy)).Distinct().Count(), Is.EqualTo(3));
        Assert.That(crowd.Characters.All(c => Math.Abs(c.Dx) < 0.5 && Math.Abs(c.Dy) < 0.5), Is.True, "Everyone stays on their tile");
        // Every name is shown, stacked from the heads upwards, and no two tags overlap.
        Assert.That(crowd.Tags.Select(tag => tag.Label), Is.EqualTo(CrowdANames));
        AssertNoOverlaps(crowd.Tags);
        Assert.That(crowd.Tags.Zip(crowd.Tags.Skip(1)).All(pair => pair.Second.Y < pair.First.Y), Is.True, "Each tag is above the one before");

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string screenshot = Path.Combine(directory, "world-map-shared-tiles.png");
        await Page.ScreenshotAsync(new() { Path = screenshot });
        TestContext.AddTestAttachment(screenshot, "Two crowds by the merchant, each standing on one tile");
    }

    [Test]
    public async Task ManyCharactersOnATile_ShareTheSpreadPlaces_AndTheLastTagCountsTheRest()
    {
        await OpenPreviewAsync();
        await StopTheViewAsync();

        SharedTile crowd = await WaitForSharedTileAsync(CrowdBX, CrowdBY, tile => tile.Characters.Count == 7);
        Assert.That(crowd.Characters.Take(SpreadPlaces).Select(c => (c.Dx, c.Dy)).Distinct().Count(), Is.EqualTo(SpreadPlaces));
        // The tags show four names, in the order the characters take their places, and then how many more characters there are.
        Assert.That(crowd.Tags, Has.Count.EqualTo(TagStackMax));
        Assert.That(crowd.Tags.Select(tag => tag.Label), Is.EqualTo(new[] { "Ada", "Bo", "Cyrus", "Dee", "+3" }));
        AssertNoOverlaps(crowd.Tags);
    }

    [Test]
    public async Task ThePlayersCharacter_KeepsTheCentreOfASharedTile_AndItsTagIsNearestTheHeads()
    {
        await OpenPreviewAsync($"you={CrowdAX},{CrowdAY}");

        SharedTile crowd = await WaitForSharedTileAsync(CrowdAX, CrowdAY, tile => tile.Characters.Count == 4);
        Assert.That(crowd.Characters.Select(c => c.Id), Is.EqualTo(new[] { "you" }.Concat(CrowdAIds)));
        Assert.That((crowd.Characters[0].Dx, crowd.Characters[0].Dy), Is.EqualTo((0.0, 0.0)));
        Assert.That(crowd.Characters.Select(c => (c.Dx, c.Dy)).Distinct().Count(), Is.EqualTo(4));
        Assert.That(crowd.Tags.Select(tag => tag.Label), Is.EqualTo(new[] { "Aino" }.Concat(CrowdANames)));
        AssertNoOverlaps(crowd.Tags);
        // The view follows the character where it stands, at the tile's centre.
        Camera camera = await ReadCameraAsync();
        Assert.That(camera.LocalX, Is.EqualTo(CrowdAX + 0.5).Within(0.01));
        Assert.That(camera.LocalY, Is.EqualTo(CrowdAY + 0.5).Within(0.01));
    }

    [Test]
    public async Task AWalkerPassingThroughASharedTile_IsNotSpread()
    {
        await OpenPreviewAsync();
        await StopTheViewAsync();

        // Mika walks up and down the path through the smaller crowd's tile. Watch until she is on it.
        DateTime deadline = DateTime.UtcNow.AddSeconds(20);
        bool seenOnTile = false;
        while (!seenOnTile && DateTime.UtcNow < deadline)
        {
            // Both read at once, so they describe the same moment.
            string[] both = await Map.EvaluateAsync<string[]>("map => [map.dataset.characters ?? '[]', map.dataset.sharedTiles ?? '[]']");
            List<PublishedCharacter> characters = JsonSerializer.Deserialize<List<PublishedCharacter>>(both[0], JsonOptions)!;
            List<SharedTile> shared = JsonSerializer.Deserialize<List<SharedTile>>(both[1], JsonOptions)!;

            Assert.That(shared.SelectMany(tile => tile.Characters).Select(c => c.Id), Does.Not.Contain("mika"), "A walker is never spread");
            PublishedCharacter mika = characters.Single(c => c.Id == "mika");
            if (mika.Moving && mika.X == CrowdAX && mika.Y == CrowdAY)
            {
                seenOnTile = true;
                SharedTile crowd = shared.Single(tile => tile.X == CrowdAX && tile.Y == CrowdAY);
                Assert.That(crowd.Characters.Select(c => c.Id), Is.EqualTo(CrowdAIds));
            }
            await Task.Delay(40);
        }
        Assert.That(seenOnTile, Is.True, "Mika did not walk through the crowd's tile");
    }

    static void AssertNoOverlaps(IReadOnlyList<TagRect> tags)
    {
        for (int i = 0; i < tags.Count; i++)
        {
            for (int j = i + 1; j < tags.Count; j++)
            {
                TagRect a = tags[i], b = tags[j];
                bool overlap = a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;
                Assert.That(overlap, Is.False, $"The name tags {a} and {b} overlap");
            }
        }
    }

    static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

    record TagRect(string Label, double X, double Y, double W, double H);
    record SharedCharacter(string Id, double Dx, double Dy);
    record SharedTile(int X, int Y, List<SharedCharacter> Characters, List<TagRect> Tags);
    record PublishedCharacter(string Id, string Name, int X, int Y, bool Local, bool Away, bool Moving);

    /// <summary>
    /// Poll the map's published shared tiles until the one at (x, y) meets <paramref name="condition"/>, and return it.
    /// </summary>
    async Task<SharedTile> WaitForSharedTileAsync(int x, int y, Func<SharedTile, bool> condition, int timeoutMs = 10000)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        string? json = null;
        while (DateTime.UtcNow < deadline)
        {
            json = await Map.EvaluateAsync<string?>("map => map.dataset.sharedTiles ?? null");
            SharedTile? tile = JsonSerializer.Deserialize<List<SharedTile>>(json ?? "[]", JsonOptions)!.FirstOrDefault(t => t.X == x && t.Y == y);
            if (tile != null && condition(tile))
                return tile;
            await Task.Delay(50);
        }
        throw new AssertionException($"Timed out waiting for the shared tile ({x}, {y}). The map last published: {json}");
    }

    /// <summary>
    /// Send one touch event through the Chrome DevTools Protocol, because Playwright itself has no multi-touch.
    /// Fingers are given by id and position.
    /// A start or a move lists the fingers that are down; an end lifts the fingers it lists, or every finger when it lists none.
    /// </summary>
    static Task TouchAsync(ICDPSession session, string type, params (int Id, int X, int Y)[] fingers) =>
        session.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object>
        {
            ["type"]        = type,
            ["touchPoints"] = fingers.Select(finger => new Dictionary<string, object> { ["x"] = finger.X, ["y"] = finger.Y, ["id"] = finger.Id }).ToArray(),
        });

    /// <summary>Let the map draw two frames, so that the effect of the last input is published.</summary>
    Task SettleAsync() => Page.EvaluateAsync("() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)))");

    async Task AssertNoTapAsync()
    {
        Assert.That(await Map.EvaluateAsync<bool>("map => map.dataset.lastTap === undefined"), Is.True);
        await Expect(Page.GetByTestId("dev-map-last-tap")).ToHaveTextAsync("Tap a tile");
    }

    /// <summary>
    /// Stop following, and wait until the view has come to rest at the merchant.
    /// The view's centre reaching the merchant's column isn't enough, because the pan eases both axes at once: when "you" are near
    /// that column, the centre gets there while it still moves up or down.
    /// </summary>
    async Task StopTheViewAsync()
    {
        await Page.GetByTestId("pan-merchant").ClickAsync();
        await WaitForCameraAsync(camera => !camera.Following && !camera.Easing && Math.Abs(camera.CenterX - MerchantX) < 0.01, "the view to come to rest");
    }

    /// <summary>
    /// Where the view's centre ends up when the camera aims at <paramref name="y"/>.
    /// The view stays inside the map, so near the top or bottom edge, its centre stops half a view from the edge.
    /// The first layout is 60 tiles tall.
    /// </summary>
    static double ClampedCenterY(double y, Camera camera)
    {
        double half = ViewHeight / 2.0 / camera.TilePx;
        return Math.Clamp(y, half, 60 - half);
    }

    record Camera(double CenterX, double CenterY, double TilesAcross, double TilePx, bool Following, bool Easing, double? LocalX, double? LocalY);

    async Task<Camera> ReadCameraAsync()
    {
        string json = await Map.EvaluateAsync<string>("map => JSON.stringify({ ...map.dataset })");
        Dictionary<string, string?> d = JsonSerializer.Deserialize<Dictionary<string, string?>>(json)!;
        if (!d.ContainsKey("centerX"))
            throw new AssertionException($"The map publishes no camera. Its data attributes are: {string.Join(", ", d.Select(pair => $"{pair.Key}={pair.Value}"))}");
        return new Camera(
            Number(d["centerX"])!.Value,
            Number(d["centerY"])!.Value,
            Number(d["tilesAcross"])!.Value,
            Number(d["tilePx"])!.Value,
            d["following"] == "true",
            d.GetValueOrDefault("cameraEasing") == "true",
            Number(d.GetValueOrDefault("localX")),
            Number(d.GetValueOrDefault("localY")));
    }

    static double? Number(string? value) =>
        string.IsNullOrEmpty(value) ? null : double.Parse(value, CultureInfo.InvariantCulture);

    /// <summary>Poll the camera until <paramref name="condition"/> holds, and return it.</summary>
    async Task<Camera> WaitForCameraAsync(Func<Camera, bool> condition, string what, int timeoutMs = 10000)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        Camera? camera = null;
        while (DateTime.UtcNow < deadline)
        {
            camera = await ReadCameraAsync();
            if (condition(camera))
                return camera;
            await Task.Delay(50);
        }
        throw new AssertionException($"Timed out waiting for {what}. The camera was last {camera}.");
    }
}
