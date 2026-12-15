using System.Text.RegularExpressions;
using Metaplay.Core.Math;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of farming through the real server:
/// <list type="bullet">
/// <item>planting a seed from the inventory on the player's own allotment;</item>
/// <item>the crop growing through its stages and ripening;</item>
/// <item>harvesting it into the inventory;</item>
/// <item>another player seeing the crop, but not being offered it;</item>
/// <item>a sale of the allotment clearing the crops.</item>
/// </list>
/// The tests read what the map draws from the map element's <c>data-crops</c> attribute (<see cref="GamePlayer.CropsAsync"/>),
/// including the art pack sprite that each crop is drawn with.
/// Requires a running game server and web client.
/// <para>
/// The tiles come from the world's layout, as in <see cref="AllotmentsTests"/>: the allotment nearest the spawn point
/// (<see cref="E2EMap"/>).
/// The crop grows from the seed that ripens soonest of those a new player starts with (<see cref="E2EConfig.StarterSeed"/>).
/// It ripens in its <c>GrowTime</c>, which is a few seconds on the E2E harness's stack, because the harness's config makes it
/// quick (<c>GameConfigSource/E2EOverrides/</c>).
/// What the crop gives, its art, and the seeds that a new player starts with are read from the config (<see cref="E2EConfig"/>)
/// rather than restated.
/// A new player can afford one allotment.
/// </para>
/// </summary>
[TestFixture]
public class FarmingTests : MultiplayerPageTest
{
    private static readonly string BaseUrl = ClientUrl();

    static readonly string Seed = E2EConfig.RequireStarterHeld(E2EConfig.StarterSeed, 2);

    static readonly string SeedName        = E2EConfig.DisplayName(Seed);
    static readonly string Produce         = E2EConfig.Produce(Seed);
    static readonly string ProduceName     = E2EConfig.DisplayName(Produce);
    static readonly string Art             = E2EConfig.CropArt(Seed);
    static readonly int    StarterSeeds    = E2EConfig.StarterHeld(Seed);
    static readonly int    ProducePerCrop  = E2EConfig.ProduceCount(Seed);

    /// <summary>How long to wait for the crop to ripen after it was seen planted, with room for a slow machine.</summary>
    static readonly float RipenTimeoutMs = E2EConfig.RipenTimeoutMs(Seed);

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    /// <summary>Walks the player from the spawn point onto the nearest allotment, buys it, and returns it.</summary>
    static Task<E2EAllotment> BuyTheAllotmentAsync(GamePlayer player) => player.BuyNearestAllotmentAsync();

    [Test]
    public async Task PlantingASeed_ItGrowsAndRipens_AndHarvestingItPutsTheProduceInTheInventory()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();
        await Expect(alice.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // Before Alice owns an allotment, she can't plant a seed, and the inventory says why.
        await alice.OpenInventoryAsync();
        await alice.Slot(Seed).ClickAsync();
        await Expect(alice.PlantButton).ToHaveCountAsync(0);
        await Expect(alice.PlantHint).ToHaveTextAsync("Seeds grow on an allotment of your own.");
        await alice.CloseInventoryAsync();

        E2EAllotment allotment = await BuyTheAllotmentAsync(alice);
        IntVector2 stand = allotment.Stand;

        // Standing on her allotment, she plants one seed, which goes on the tile she stands on.
        // The crop's first stage is drawn as a sprout.
        await alice.PlantAsync(Seed);
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds - 1}");
        IReadOnlyList<GamePlayer.SeenCrop> planted = await alice.WaitForCropsAsync(seen => seen.Count == 1, "the crop on Alice's map");
        Assert.That(planted.Single(), Is.EqualTo(new GamePlayer.SeenCrop(stand.X, stand.Y, 0, false, true, false, Art, E2EArtPack.CropSprite(Art, 0, ripe: false))));
        await alice.CloseInventoryAsync();

        // The crop's status says how long it has left, and so does the allotment's sheet.
        // The status stays in the lane left of the controls column (the pan and Dig buttons), so it never covers them.
        await Expect(alice.CropStatus).ToHaveTextAsync(new Regex($@"{ProduceName} · ripe in \d+ s$"));
        LocatorBoundingBoxResult status   = (await alice.CropStatus.BoundingBoxAsync())!;
        LocatorBoundingBoxResult controls = (await alice.Page.Locator(".world-map-controls").BoundingBoxAsync())!;
        Assert.That(status.X + status.Width, Is.LessThanOrEqualTo(controls.X), "the crop status ends left of the controls column");
        await alice.OpenAllotmentAsync();
        await Expect(alice.AllotmentCrops).ToHaveTextAsync(new Regex(@"^1 growing · next ripe in \d+ s$"));
        await alice.CloseAllotmentAsync();

        // The crop grows through its stages, then ripens, and is offered for harvest.
        for (int stage = 1; stage < E2EConfig.CropGrowingStages; stage++)
        {
            IReadOnlyList<GamePlayer.SeenCrop> growing = await alice.WaitForCropsAsync(seen => seen.Count == 1 && seen[0].Stage == stage, $"the crop's stage {stage}", RipenTimeoutMs);
            Assert.That(growing.Single().Sprite, Is.EqualTo(E2EArtPack.CropSprite(Art, stage, ripe: false)));
        }
        IReadOnlyList<GamePlayer.SeenCrop> ripe = await alice.WaitForCropsAsync(seen => seen.Count == 1 && seen[0].Ripe && seen[0].Highlighted, "the crop ripe and in reach", RipenTimeoutMs);
        Assert.That(ripe.Single(), Is.EqualTo(new GamePlayer.SeenCrop(stand.X, stand.Y, E2EConfig.RipeStage, true, true, true, Art, E2EArtPack.CropSprite(Art, E2EConfig.RipeStage, ripe: true))));
        await Expect(alice.CropStatus).ToHaveCountAsync(0);
        await Expect(alice.HarvestAction).ToHaveAccessibleNameAsync($"Harvest {ProduceName} ×{ProducePerCrop}");

        // Tapping the ripe crop's tile only walks there, both from next to it (in reach) and from further off.
        // Only the harvest pill harvests the crop, and it is still offered when she stands on the tile again.
        foreach (IntVector2 from in new[] { allotment.Beside, allotment.FurtherOff })
        {
            await alice.WalkToAsync(from);
            await alice.WalkToAsync(stand);
            Assert.That(await alice.CropsAsync(), Has.Count.EqualTo(1), $"the tap from {from} walked; nothing was harvested");
            await Expect(alice.HarvestAction).ToHaveAccessibleNameAsync($"Harvest {ProduceName} ×{ProducePerCrop}");
        }

        await alice.HarvestAction.ClickAsync();
        await alice.WaitForCropsAsync(seen => seen.Count == 0, "the crop gone from the tile");
        await Expect(alice.ItemNote).ToHaveTextAsync($"Harvested {ProduceName} ×{ProducePerCrop}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.HarvestAction).ToHaveCountAsync(0);
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Produce)).ToHaveAccessibleNameAsync($"{ProduceName}, {E2EConfig.StarterHeld(Produce) + ProducePerCrop}");
    }

    /// <summary>
    /// Two seeds planted one right after the other go onto two tiles, because the client counts the tile that the first seed is on
    /// its way to as taken.
    /// Another player sees both crops, can't harvest them, and sees them go when the owner sells the allotment, as the sale's
    /// confirmation warned.
    /// The admin API counts the crops along the way.
    /// </summary>
    [Test]
    public async Task AnotherPlayer_SeesTheCrops_ButIsntOfferedThem_AndASaleClearsThem()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        // The clients boot in parallel.
        await Task.WhenAll(alice.OpenAsync(BaseUrl), bob.OpenAsync(BaseUrl));
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        E2EAllotment allotment = await BuyTheAllotmentAsync(alice);
        IntVector2 stand = allotment.Stand;
        IntVector2 next  = allotment.FirstNeighbourOnIt(stand);

        await alice.PlantAsync(Seed);
        await alice.PlantButton.ClickAsync();
        IReadOnlyList<GamePlayer.SeenCrop> crops = await alice.WaitForCropsAsync(seen => seen.Count == 2, "both crops on Alice's map");
        Assert.That(crops.Select(c => (c.X, c.Y)), Is.EquivalentTo(new[] { (stand.X, stand.Y), (next.X, next.Y) }),
            "her own tile, then the first of her allotment next to it");
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds - 2}");
        await alice.CloseInventoryAsync();

        // Bob sees them as someone else's.
        await bob.WaitForCropsAsync(seen => seen.Count == 2 && seen.All(c => !c.Mine), "Alice's crops on Bob's map");
        AdminApi.WorldDetails details = await AdminApi.GetWorldAsync(worldId);
        Assert.That(details.Allotments.Single(a => a.Label == allotment.Label).NumCrops, Is.EqualTo(2));

        // Standing next to them once they are ripe, Bob isn't offered them, and tapping one walks him there.
        await bob.WalkFarAsync(allotment.Beside);
        await bob.WaitForCropsAsync(seen => seen.Count == 2 && seen.All(c => c.Ripe && !c.Highlighted), "Alice's crops ripe on Bob's map", RipenTimeoutMs);
        await Expect(bob.HarvestAction).ToHaveCountAsync(0);
        await Expect(bob.CropStatus).ToHaveCountAsync(0);
        await bob.WalkToAsync(stand);
        Assert.That(await bob.CropsAsync(), Has.Count.EqualTo(2), "the tap walked; nothing was harvested");

        // Alice sells the allotment, after a confirmation that says the crops will be lost, and the crops go for both players.
        await alice.OpenAllotmentAsync();
        await alice.SellButton.ClickAsync();
        await Expect(alice.Page.GetByTestId("sell-confirmation")).ToContainTextAsync("Its 2 crops are lost.");
        await alice.ConfirmSale.ClickAsync();
        await alice.WaitForCropsAsync(seen => seen.Count == 0, "no crops on Alice's map");
        await bob.WaitForCropsAsync(seen => seen.Count == 0, "no crops on Bob's map");
        Assert.That((await AdminApi.GetWorldAsync(worldId)).Allotments.Single(a => a.Label == allotment.Label).NumCrops, Is.EqualTo(0));
    }

    /// <summary>
    /// Takes screenshots at phone size of crops drawn from the art pack, and attaches them to the test's results for a person to
    /// look at.
    /// They show a ripe crop, a growing one and another seed's sprout, first with the character beside them, and then with the
    /// character among them, on the growing crop's tile next to the ripe one.
    /// </summary>
    [Test]
    public async Task Screenshot_OfCropsGrowing()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();
        await Expect(alice.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = GamePlayer.ServerTimeoutMs });
        E2EAllotment allotment = await BuyTheAllotmentAsync(alice);
        string otherSeed = E2EConfig.OtherStarterSeed(Seed);

        // Plant one seed now, and the same seed again once the first is at its last growing stage, so that the first is ripe while
        // the second is at its first growing stage.
        // The other seed goes in straight after the second, rather than once the first is ripe, because the second is at that stage
        // for only a few seconds. The other seed ripens more slowly, so it is still a sprout by then.
        await alice.PlantAsync(Seed);
        await alice.WaitForCropsAsync(seen => seen.Count == 1, "the first crop");
        await alice.WaitForCropsAsync(seen => seen.Count == 1 && seen[0].Stage == E2EConfig.CropGrowingStages - 1, "the first crop's last growing stage", RipenTimeoutMs);
        await alice.PlantButton.ClickAsync();
        await alice.WaitForCropsAsync(seen => seen.Count == 2, "the second crop");
        await alice.PlantAsync(otherSeed);
        IReadOnlyList<GamePlayer.SeenCrop> crops = await alice.WaitForCropsAsync(seen => seen.Count == 3 && seen.Count(c => c.Ripe) == 1 && seen.Any(c => !c.Ripe && c.Stage == 1),
            "a ripe crop, one at its first growing stage and another seed's", RipenTimeoutMs);
        await alice.CloseInventoryAsync();
        Assert.That(crops.Select(c => c.Sprite), Is.EquivalentTo(new[] { E2EArtPack.CropSprite(Art, E2EConfig.RipeStage, ripe: true), E2EArtPack.CropSprite(Art, 1, ripe: false), E2EArtPack.CropSprite(E2EConfig.CropArt(otherSeed), 0, ripe: false) }));

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);

        // The first screenshot is from off the allotment, beside the crops, so that her character doesn't hide them.
        await alice.WalkToAsync(allotment.Beside);
        await alice.Page.WaitForTimeoutAsync(500);
        string beside = Path.Combine(directory, "farming-crops.png");
        await alice.Page.ScreenshotAsync(new() { Path = beside });
        TestContext.AddTestAttachment(beside, "A ripe crop to harvest, a growing one and another seed's sprout");

        // The second is from the growing crop's tile, next to the ripe one, where her character is drawn in depth order with the
        // crops around her.
        await alice.WalkToAsync(allotment.FirstNeighbourOnIt(allotment.Stand));
        await alice.Page.WaitForTimeoutAsync(500);
        string among = Path.Combine(directory, "farming-crops-depth.png");
        await alice.Page.ScreenshotAsync(new() { Path = among });
        TestContext.AddTestAttachment(among, "The character among the crops, drawn in depth order with them");
    }
}
