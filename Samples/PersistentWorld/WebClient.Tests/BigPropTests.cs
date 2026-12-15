using Game.Logic;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of the props that a layout places over several tiles, such as a big tree.
/// The map draws each of them once, from the prop's own art, over its whole footprint, rather than a plain rock on each tile.
/// There is also a screenshot of characters in front of and behind such a prop.
/// <para>
/// The tests read how the map draws the props from the <c>data-props</c> attribute that the renderer keeps on the map element
/// (<see cref="GamePlayer.PropsAsync"/>).
/// The prop, its art and its footprint come from the config (<see cref="E2EMap.NearestBigProp"/>).
/// </para>
/// </summary>
[TestFixture]
public class BigPropTests : MultiplayerPageTest
{
    private static readonly string BaseUrl = ClientUrl();

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    [Test]
    public async Task ABigProp_IsDrawnOnce_FromItsArt_OverItsWholeFootprint()
    {
        GamePlayer player = FirstPlayer;
        await player.OpenAsync(BaseUrl);
        await player.CreateWorldAsync();
        E2EMap     map   = await player.WorldMapAsync();
        PlacedProp prop  = map.NearestBigProp;
        PropInfo   info  = E2EConfig.Prop(prop.Prop);

        await player.WalkFarAsync(map, map.InFrontOf(prop));
        await Expect(player.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = GamePlayer.ServerTimeoutMs });

        IReadOnlyList<GamePlayer.SeenProp> seen = await player.WaitForPropsAsync(
            props => props.Any(p => p.X == prop.Tile.X && p.Y == prop.Tile.Y && p.Drawn == 1),
            $"the {prop.Prop} at {prop.Tile} drawn");
        GamePlayer.SeenProp drawn = seen.Single(p => p.X == prop.Tile.X && p.Y == prop.Tile.Y);
        Assert.That(drawn.Width, Is.EqualTo(info.Width));
        Assert.That(drawn.Height, Is.EqualTo(info.Height));
        Assert.That(drawn.Art, Is.EqualTo(info.Art));
        Assert.That(drawn.Sprite, Is.EqualTo($"prop.{info.Art}"), "drawn with its own sprite");
        Assert.That(drawn.TilesDrawn, Is.Zero, "none of its tiles drawn on their own");

        // Every prop the layout places, a boulder's too, is on the map, each drawn from its art.
        Assert.That(seen.Select(p => (p.X, p.Y)), Is.EquivalentTo(map.Layout.Props.Select(p => (p.Tile.X, p.Tile.Y))));
        Assert.That(seen.Select(p => p.Sprite), Has.All.Not.Null);
    }

    /// <summary>
    /// Takes a screenshot at phone size of a big prop with one character standing behind it and another in front of it, and attaches
    /// it to the test's results for a person to look at.
    /// In the screenshot, the prop hides the character behind it, and the character in front is drawn over the prop.
    /// </summary>
    [Test]
    public async Task Screenshot_CharactersInFrontOfAndBehindABigProp()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        Task<string> aliceOpening = alice.OpenAsync(BaseUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        await aliceOpening;
        await bobOpening;
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);

        E2EMap     map  = await alice.WorldMapAsync();
        PlacedProp prop = map.NearestBigProp;
        await Task.WhenAll(alice.WalkFarAsync(map, map.Behind(prop)), bob.WalkFarAsync(map, map.InFrontOf(prop)));
        await bob.WaitForCharactersAsync(seen => seen.Count == 2 && seen.All(c => !c.Moving), "both characters standing");
        await Expect(bob.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await bob.WaitForPropsAsync(props => props.Any(p => p.X == prop.Tile.X && p.Y == prop.Tile.Y && p.Drawn == 1), "the prop drawn");
        await bob.WaitForCameraAtRestAsync();

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "world-big-prop-in-front-and-behind.png");
        await bob.Page.ScreenshotAsync(new() { Path = path });
        TestContext.AddTestAttachment(path, "A character behind a big prop and another in front of it");
    }
}
