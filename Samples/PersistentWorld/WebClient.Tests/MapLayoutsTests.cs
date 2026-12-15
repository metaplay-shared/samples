using System.Globalization;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests over every map layout in the game config, with one test case per layout:
/// <list type="bullet">
/// <item>a world created with the layout through the admin API draws in the client, and stands an arriving player on its spawn
/// point;</item>
/// <item>the layout has every place that the suite's other tests go to;</item>
/// <item>the development map preview (<c>/dev/map?layout=</c>) draws it, and a screenshot of the whole map at the farthest zoom is
/// attached to the test result for a look.</item>
/// </list>
/// Requires a running game server and web client: a hand-started pair, or the one run_e2e.py starts.
/// </summary>
[TestFixture]
public class MapLayoutsTests : GamePageTest
{
    /// <summary>Every layout in the config, by id: the test cases.</summary>
    public static IEnumerable<string> LayoutIds => E2EConfig.LayoutIds;

    /// <summary>The farthest zoom, in CSS pixels per tile, that <c>wwwroot/js/world-map.js</c> allows on every map.</summary>
    static readonly double FarthestTilePx = E2EMapRenderer.TilePxFarthest;

    static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(30);

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    [TestCaseSource(nameof(LayoutIds))]
    public async Task AWorldWithTheLayout_Draws_AndStandsAnArrivalOnItsSpawnPoint(string layoutId)
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName(), layoutId);
        Assert.That(created.LayoutId, Is.EqualTo(layoutId));
        E2EMap map = await E2EConfig.MapOfWorldAsync(created.WorldId);
        Assert.That(map.Layout.Id.Value, Is.EqualTo(layoutId));

        GamePlayer player = new GamePlayer(Page);
        string     name   = await player.OpenAsync(ClientUrl());
        await player.JoinWorldAsync(created.WorldId);

        await Expect(player.Map).ToHaveAttributeAsync("data-ready", "true", new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
        await Expect(player.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
        GamePlayer.SeenCharacter me = await player.OnMapAsync(name);
        Assert.That((me.X, me.Y), Is.EqualTo((map.Spawn.X, map.Spawn.Y)), "the first arrival stands on the spawn point");
        // The view follows the character, so it is drawn at the centre of the view.
        await Expect(player.Map).ToHaveAttributeAsync("data-following", "true");
        await Expect(player.Map).ToHaveAttributeAsync("data-local-x", (map.Spawn.X + 0.5).ToString("0.00", CultureInfo.InvariantCulture));

        // Zoom all the way out on this phone-sized view.
        // The zoom stops at the renderer's farthest, whatever the layout's size.
        await Page.Mouse.MoveAsync(195, 422);
        for (int i = 0; i < 30; i++)
            await Page.Mouse.WheelAsync(0, 300);
        await Expect(player.Map).ToHaveAttributeAsync("data-tile-px", FarthestTilePx.ToString("0.00", CultureInfo.InvariantCulture));

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"layout-{layoutId}-phone.png");
        await Page.ScreenshotAsync(new() { Path = path });
        TestContext.AddTestAttachment(path, $"The {layoutId} layout on a phone-sized view at the farthest zoom, just after arriving");
    }

    /// <summary>
    /// Every layout has the places that the suite's tests go to, each found from the layout (<see cref="E2EMap"/>): an allotment that
    /// can be used from beside it, a big prop to stand in front of and behind, the tile that the merchant is used from, open ground a few
    /// tiles from the spawn point and from the merchant, and a straight walk north from the spawn point.
    /// </summary>
    [TestCaseSource(nameof(LayoutIds))]
    public void TheLayout_HasThePlacesTheTestsGoTo(string layoutId)
    {
        E2EMap map = E2EConfig.Map(layoutId);

        Assert.That(map.Allotments, Has.Count.EqualTo(map.AllotmentCount), "every allotment can be used from open ground beside it");
        Assert.That(map.NearestAllotment, Is.Not.Null);
        Assert.That(map.NearestBigProp, Is.Not.Null);
        Assert.That(map.IsOpenGround(map.MerchantUseTile), Is.True);
        foreach (int distance in new[] { 3, 4 })
            Assert.That(map.IsOpenGround(map.OpenGroundNear(map.Spawn, distance)), Is.True, $"open ground {distance} from the spawn point");
        // The open ground north of the spawn point must be within two rows of it.
        // On a phone-sized view with a sheet open, the camera lifts the character into the middle of the view above the sheet, and
        // a tile further up can then be under the top bar, or under the treasure's hint below the top bar.
        Assert.That(map.OpenGroundNear(map.Spawn, 4, northOf: true).Y, Is.InRange(map.Spawn.Y - 2, map.Spawn.Y - 1), "open ground north of the spawn point, in view with a sheet open");
        Assert.That(map.IsOpenGround(map.OpenGroundNear(map.Merchant, 3)), Is.True, "open ground 3 from the merchant");
        Assert.That(map.StraightRunNorth(map.Spawn, 7), Is.LessThan(map.Spawn.Y), "a straight walk north from the spawn point");
    }

    /// <summary>
    /// The map preview draws the layout in a view the size of the whole map at the farthest zoom.
    /// A screenshot of it is attached to the test result for a look, and also saved under the test work directory's
    /// <c>screenshots/</c>.
    /// </summary>
    [TestCaseSource(nameof(LayoutIds))]
    public async Task Screenshot_TheWholeLayout_AtTheFarthestZoom_FromThePreview(string layoutId)
    {
        E2EMap map = E2EConfig.Map(layoutId);
        int width  = (int)Math.Round(map.Layout.Width * FarthestTilePx);
        int height = (int)Math.Round(map.Height * FarthestTilePx);
        await using IBrowserContext context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize      = new ViewportSize { Width = width, Height = height },
            DeviceScaleFactor = 1,
        });
        IPage    page = Watch(await context.NewPageAsync());
        ILocator view = page.GetByTestId("world-map");

        await page.GotoAsync(ClientUrl("/dev/map", $"layout={layoutId}"));

        await Expect(page.GetByTestId("dev-map-layout")).ToHaveTextAsync(layoutId, new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
        await Expect(view).ToHaveAttributeAsync("data-ready", "true", new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
        await Expect(view).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = (float)LoadTimeout.TotalMilliseconds });

        // The client keeps the map in a phone-width column whatever the window's width (app.css).
        // For this look at the whole map, the column is allowed to grow to the window's width, and the renderer follows, as it
        // does any resize.
        await page.AddStyleTagAsync(new() { Content = ".world-map { width: 100% !important; }" });

        // Zoom all the way out.
        // The view is the map's size at the farthest zoom, so the view then shows the whole map.
        await page.Mouse.MoveAsync(width / 2, height / 2);
        for (int i = 0; i < 30; i++)
            await page.Mouse.WheelAsync(0, 300);
        DateTime deadline = DateTime.UtcNow + LoadTimeout;
        while (double.Parse((await view.GetAttributeAsync("data-tile-px"))!, CultureInfo.InvariantCulture) > FarthestTilePx + 0.01)
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(deadline), "the farthest zoom");
            await Task.Delay(50);
        }
        await Expect(view).ToHaveAttributeAsync("data-tiles-across", map.Layout.Width.ToString("0.00", CultureInfo.InvariantCulture));

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"layout-{layoutId}.png");
        await page.ScreenshotAsync(new() { Path = path });
        TestContext.AddTestAttachment(path, $"The whole {layoutId} layout at the farthest zoom, from the map preview");
    }

    /// <summary>
    /// For a layout that the config doesn't have, the preview says so, rather than drawing the first layout in its place.
    /// </summary>
    [Test]
    public async Task ThePreview_SaysWhenTheLayoutDoesNotExist()
    {
        await Page.GotoAsync(ClientUrl("/dev/map", "layout=NoSuchLayout"));

        await Expect(Page.GetByTestId("dev-map-no-layout")).ToContainTextAsync("no map layout 'NoSuchLayout'", new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
        await Expect(Page.GetByTestId("world-map")).ToHaveCountAsync(0);
    }
}
