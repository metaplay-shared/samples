using System.Globalization;
using Game.Logic;
using Metaplay.Core.Math;
using Microsoft.Playwright;
using WebClient.Components;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the map in a world:
/// <list type="bullet">
/// <item>players seeing each other's characters;</item>
/// <item>walking by tapping a tile, and the destination marker;</item>
/// <item>a walk that keeps being drawn moving between the world's updates;</item>
/// <item>a refused move;</item>
/// <item>a tap on the merchant, which walks to a tile beside it;</item>
/// <item>a screenshot of two players mid-walk.</item>
/// </list>
/// Who is on the map, and where, is read from the data attributes that the renderer keeps on the map element
/// (see <see cref="GamePlayer.CharactersOnMapAsync"/>).
/// Requires a running game server and web client: a hand-started pair, or the one run_e2e.py starts.
/// <para>
/// The tiles come from the world's layout (see <see cref="E2EMap"/>).
/// Players arrive at the spawn point, and the tiles walked to are open ground a few steps from there, in view on this phone-sized
/// page.
/// </para>
/// </summary>
[TestFixture]
public class WalkingTests : MultiplayerPageTest
{
    /// <summary>The most players a world admits. The top bar shows the number of players out of this.</summary>
    static readonly int PlayerLimit = E2EConfig.Global.MaxPlayersPerWorld;

    /// <summary>How long a walk of a few tiles may take to be seen, round trips included.</summary>
    const float WalkTimeoutMs = 10000;

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    [Test]
    public async Task BothPlayers_SeeEachOthersCharacters_WhereTheyArrived()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, string bobName, _) = await TwoPlayersInAWorldAsync();

        IReadOnlyList<GamePlayer.SeenCharacter> seenByAlice = await alice.CharactersOnMapAsync();
        IReadOnlyList<GamePlayer.SeenCharacter> seenByBob   = await bob.CharactersOnMapAsync();

        // Both players see the same characters on the same tiles, with each player's own character marked as theirs.
        Assert.That(seenByAlice.Select(c => (c.Id, c.Name, c.X, c.Y)), Is.EqualTo(seenByBob.Select(c => (c.Id, c.Name, c.X, c.Y))));
        Assert.That(seenByAlice.Single(c => c.Local).Name, Is.EqualTo(aliceName));
        Assert.That(seenByBob.Single(c => c.Local).Name, Is.EqualTo(bobName));
        Assert.That(seenByAlice.Any(c => c.Away || c.Moving), Is.False);

        // Both arrived on the spawn point: characters never block each other.
        IntVector2 spawn = (await alice.WorldMapAsync()).Spawn;
        GamePlayer.SeenCharacter aliceSeen = seenByBob.Single(c => c.Name == aliceName);
        GamePlayer.SeenCharacter bobSeen   = seenByBob.Single(c => c.Name == bobName);
        Assert.That((aliceSeen.X, aliceSeen.Y), Is.EqualTo((spawn.X, spawn.Y)));
        Assert.That((bobSeen.X, bobSeen.Y), Is.EqualTo((spawn.X, spawn.Y)));

        await Expect(alice.WorldOnline).ToHaveTextAsync($"2 / {PlayerLimit}");
        await Expect(bob.WorldOnline).ToHaveTextAsync($"2 / {PlayerLimit}");
        await Expect(bob.WorldName).ToHaveTextAsync((await alice.WorldName.TextContentAsync())!);

        // The map is a canvas, so who is here is also listed for screen readers.
        await Expect(bob.Page.GetByTestId("world-players").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(new[] { aliceName, $"{bobName} (you)" });
    }

    [Test]
    public async Task TappingATile_WalksThere_WithAMarker_AndTheOtherPlayerSeesTheArrival()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();
        E2EMap map = await alice.WorldMapAsync();
        IntVector2 path = map.OpenGroundNear(map.Spawn, 3);

        await alice.TapTileAsync(path);

        // The marker shows from the tap until Alice stands on it.
        await Expect(alice.Map).ToHaveAttributeAsync("data-destination", $"{path.X},{path.Y}");
        await alice.WaitForCharactersAsync(seen => seen.Any(c => c.Local && !c.Moving && (c.X, c.Y) == (path.X, path.Y)), "Alice to arrive", WalkTimeoutMs);
        await Expect(alice.Map).ToHaveAttributeAsync("data-destination", "");

        // Bob sees her get there too, and has no marker of his own.
        await bob.WaitForCharactersAsync(seen => seen.Any(c => c.Name == aliceName && !c.Moving && (c.X, c.Y) == (path.X, path.Y)), "Bob to see Alice arrive", WalkTimeoutMs);
        await Expect(bob.Map).ToHaveAttributeAsync("data-destination", "");
        await Expect(alice.NotesFrom(MapNoteSource.Move)).ToHaveCountAsync(0);
    }

    /// <summary>
    /// The longest that a walk may be drawn standing still before it ends.
    /// When nothing happens, the world sends its ticks only once a second.
    /// Between ticks, the client extrapolates the drawing time (<c>WorldDrawingTime</c>), and stops only when no update has come for
    /// the send interval plus a margin.
    /// If the client drew the walk at the model's time instead, the walk would stand still for most of each second; with the SDK's
    /// paced playback, it would stand still for a few hundred milliseconds.
    /// </summary>
    const double StillLimitMs = 300;

    /// <summary>
    /// Record, on every frame that the map draws, where the character with the given id is drawn, as (time, x, y) in turn.
    /// </summary>
    const string InstallProbe = @"id => {
        const el = document.querySelector('[data-testid=world-map]');
        window.__walk = [];
        el.frameProbe = (t, chars) => { const c = chars.get(id); if (c) window.__walk.push(t, c.drawX, c.drawY); };
    }";

    [Test]
    public async Task AWalk_IsDrawnMovingOn_BetweenTheWorldsUpdates()
    {
        (GamePlayer alice, _, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();
        E2EMap     map    = await alice.WorldMapAsync();
        IntVector2 spawn  = map.Spawn;
        int        northY = map.StraightRunNorth(spawn, 7);
        Assert.That(spawn.Y - northY, Is.GreaterThanOrEqualTo(5), "a walk long enough to span one of the world's sends");
        string aliceId = (await alice.CharactersOnMapAsync()).Single(c => c.Local).Id;
        await alice.Page.EvaluateAsync(InstallProbe, aliceId);
        await bob.Page.EvaluateAsync(InstallProbe, aliceId);

        await alice.WalkToAsync(new IntVector2(spawn.X, northY), WalkTimeoutMs);
        await bob.WaitForCharactersAsync(seen => seen.Any(c => c.Id == aliceId && !c.Moving && (c.X, c.Y) == (spawn.X, northY)), "Bob to see Alice arrive", WalkTimeoutMs);

        Assert.That(await LongestStandingStillMsAsync(alice.Page, spawn.Y + 0.5, northY + 0.5), Is.LessThan(StillLimitMs), "in Alice's own view");
        Assert.That(await LongestStandingStillMsAsync(bob.Page, spawn.Y + 0.5, northY + 0.5), Is.LessThan(StillLimitMs), "in Bob's view of her");
    }

    /// <summary>
    /// The longest time, in milliseconds, that the probe saw the walk from <paramref name="fromY"/> to <paramref name="toY"/> drawn in
    /// one place, between leaving <paramref name="fromY"/> and reaching <paramref name="toY"/>.
    /// </summary>
    static async Task<double> LongestStandingStillMsAsync(IPage page, double fromY, double toY)
    {
        double[] raw   = await page.EvaluateAsync<double[]>("() => window.__walk");
        int      start = -1;
        int      end   = -1;
        for (int i = 0; i + 2 < raw.Length; i += 3)
        {
            double y = raw[i + 2];
            if (start < 0 && Math.Abs(y - fromY) > 0.03)
                start = i;
            if (start >= 0 && Math.Abs(y - toY) < 0.01)
            {
                end = i;
                break;
            }
        }
        Assert.That(start >= 0 && end > start, Is.True, $"the walk was drawn from {fromY} to {toY}");

        double longest   = 0;
        double stillFrom = raw[start];
        for (int i = start + 3; i <= end; i += 3)
        {
            if (raw[i + 1] != raw[i - 2] || raw[i + 2] != raw[i - 1])
                stillFrom = raw[i];
            longest = Math.Max(longest, raw[i] - stillFrom);
        }
        return longest;
    }

    [Test]
    public async Task TappingABlockedTile_SaysSo_AndThePlayerStaysPut()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();

        // Alice stands next to a blocked tile first, so that it is in view.
        E2EMap map = await alice.WorldMapAsync();
        (IntVector2 blocked, IntVector2 stand) = map.BlockedTileNearSpawn();
        await alice.WalkFarAsync(map, stand);
        GamePlayer.SeenCharacter before = await alice.OnMapAsync(aliceName);
        await bob.WaitForCharactersAsync(seen => seen.Any(c => c.Name == aliceName && !c.Moving && (c.X, c.Y) == (before.X, before.Y)), "Bob to see Alice arrive", WalkTimeoutMs);

        await alice.TapTileAsync(blocked);

        await Expect(alice.NotesFrom(MapNoteSource.Move)).ToHaveTextAsync(new[] { "Can't go there" }, new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Map).ToHaveAttributeAsync("data-destination", "");
        GamePlayer.SeenCharacter after = await alice.OnMapAsync(aliceName);
        Assert.That((after.X, after.Y, after.Moving), Is.EqualTo((before.X, before.Y, false)));
        GamePlayer.SeenCharacter seenByBob = await bob.OnMapAsync(aliceName);
        Assert.That((seenByBob.X, seenByBob.Y, seenByBob.Moving), Is.EqualTo((before.X, before.Y, false)));

        // The note goes by itself after a moment.
        await Expect(alice.NotesFrom(MapNoteSource.Move)).ToHaveCountAsync(0, new() { Timeout = 10000 });
    }

    /// <summary>
    /// A tap on the merchant, whose tiles are blocked, walks the character to the tile beside the merchant that is nearest the tapped
    /// tile (<see cref="MapLayoutInfo.TryGetTileBesideMerchant"/>), with the marker there, and the player can deal with the merchant
    /// from there.
    /// </summary>
    [Test]
    public async Task TappingTheMerchant_WalksToTheTileBesideIt()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();

        // The merchant may be at the edge of the view, so bring it to the middle first.
        E2EMap     map    = await alice.WorldMapAsync();
        IntVector2 beside = map.Layout.TryGetTileBesideMerchant(map.Merchant) ?? throw new InvalidOperationException($"Layout {map.Layout.Id} has no walkable tile beside the merchant.");
        await alice.Page.GetByTestId("pan-merchant").ClickAsync();
        await Expect(alice.Map).ToHaveAttributeAsync("data-center-x", map.MerchantCentre.X.ToString("0.00", CultureInfo.InvariantCulture));
        await alice.TapTileAsync(map.Merchant);

        await Expect(alice.Map).ToHaveAttributeAsync("data-destination", $"{beside.X},{beside.Y}");
        await alice.WaitForArrivalAsync(beside, GamePlayer.ServerTimeoutMs);
        await Expect(alice.Map).ToHaveAttributeAsync("data-destination", "");
        await Expect(alice.Page.GetByTestId("merchant-action")).ToBeVisibleAsync();
        await Expect(alice.NotesFrom(MapNoteSource.Move)).ToHaveCountAsync(0);
        await bob.WaitForCharactersAsync(seen => seen.Any(c => c.Name == aliceName && !c.Moving && (c.X, c.Y) == (beside.X, beside.Y)), "Bob to see Alice arrive", WalkTimeoutMs);
    }

    /// <summary>A screenshot at phone size of two players in a world, one of them walking, attached to the test result for a look.</summary>
    [Test]
    public async Task Screenshot_TwoPlayersMidWalk()
    {
        (GamePlayer alice, string aliceName, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();
        await Expect(bob.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // A longer walk, so that Bob's view catches Alice partway through it.
        E2EMap map = await alice.WorldMapAsync();
        IntVector2 away = map.OpenGroundNear(map.Spawn, 4);
        await alice.TapTileAsync(away);
        await bob.WaitForCharactersAsync(seen => seen.Any(c => c.Name == aliceName && c.Moving), "Bob to see Alice walking", WalkTimeoutMs);
        await bob.Page.WaitForTimeoutAsync(300);

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string bobsView   = Path.Combine(directory, "world-two-players-walking.png");
        string alicesView = Path.Combine(directory, "world-walker-with-marker.png");
        await bob.Page.ScreenshotAsync(new() { Path = bobsView });
        await alice.Page.ScreenshotAsync(new() { Path = alicesView });
        TestContext.AddTestAttachment(bobsView, "Bob's view of Alice walking");
        TestContext.AddTestAttachment(alicesView, "Alice's view, walking to the marker");
    }
}
