using System.Text.RegularExpressions;
using Game.Logic;
using Metaplay.Core.Math;
using Microsoft.Playwright;
using WebClient.Components;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for items in a world, through the real server:
/// <list type="bullet">
/// <item>the starter kit in the inventory, and the coins in the top bar;</item>
/// <item>dropping part of a stack onto the player's tile, and another player walking up and picking it up;</item>
/// <item>the drop and the pick-up surviving a reload;</item>
/// <item>the allotment rule: on someone's allotment, only the owner and the player who dropped a stack may pick it up;</item>
/// <item>two players reaching for the same stack;</item>
/// <item>a player who arrives later seeing what lies on the ground.</item>
/// </list>
/// What is on the ground is read from the map element's data-ground-items (see <see cref="GamePlayer.GroundItemsAsync"/>).
/// Requires a running game server and web client: a hand-started pair, or the one run_e2e.py starts.
/// <para>
/// The tiles come from the world's layout (see <see cref="E2EMap"/>): the spawn point, open ground a few steps from it, and the
/// allotment nearest it.
/// The items are the starter kit's, read from the config (see <see cref="E2EConfig"/>): two of its seeds, and the hat and the
/// bottom garment that a new player wears.
/// </para>
/// </summary>
[TestFixture]
public class ItemsTests : MultiplayerPageTest
{
    /// <summary>The hat a new player starts wearing, and its name, from the config (see <see cref="E2EConfig"/>).</summary>
    static readonly string StarterHat     = E2EConfig.RequireStarterWorn(E2EConfig.HeadSlot);
    static readonly string StarterHatName = E2EConfig.DisplayName(StarterHat);
    private static readonly string BaseUrl = ClientUrl();

    /// <summary>
    /// The two seed types that the tests drop, with their names and starting counts.
    /// A new player holds at least two of each.
    /// </summary>
    static readonly string Seed          = E2EConfig.RequireStarterHeld(E2EConfig.StarterSeeds[0], 2);
    static readonly string OtherSeed     = E2EConfig.RequireStarterHeld(E2EConfig.OtherStarterSeed(Seed), 2);
    static readonly string SeedName      = E2EConfig.DisplayName(Seed);
    static readonly string OtherSeedName = E2EConfig.DisplayName(OtherSeed);
    static readonly int    StarterSeeds  = E2EConfig.StarterHeld(Seed);
    static readonly int    StarterOther  = E2EConfig.StarterHeld(OtherSeed);

    /// <summary>
    /// Returns a tile of open ground three steps from the spawn point, out of reach of anyone next to the spawn point,
    /// and the open ground beside that tile.
    /// </summary>
    static async Task<(IntVector2 Tile, IntVector2 Beside)> DropPlaceAsync(GamePlayer player)
    {
        E2EMap map = await player.WorldMapAsync();
        IntVector2 tile = map.OpenGroundNear(map.Spawn, 3);
        return (tile, map.BesideOnRow(tile));
    }

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    [Test]
    public async Task ANewPlayer_HasTheStarterKit_AndTheirCoinsInTheTopBar()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();

        int    coins    = E2EConfig.StarterCoins;
        string coin     = E2EConfig.Currency;
        string coinName = E2EConfig.DisplayName(coin);
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{coins} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Coins).ToContainTextAsync($"{coins}");
        await Expect(alice.Coins).ToContainTextAsync(E2EConfig.Icon(coin));

        await alice.OpenInventoryAsync();
        // The coins come first, pinned to the first slot, and then the other items in the config's order.
        // The starter clothes are worn, so they aren't in the inventory.
        string[] expected = new[] { coin }.Concat(E2EConfig.StarterInventory.Where(item => item != coin))
            .Select(item => $"{E2EConfig.DisplayName(item)}, {E2EConfig.StarterHeld(item)}")
            .ToArray();
        await Expect(alice.Page.GetByTestId("inventory-slot")).ToHaveCountAsync(expected.Length);
        string[] slots = (await alice.Page.GetByTestId("inventory-slot").EvaluateAllAsync<string[]>("slots => slots.map(s => s.getAttribute('aria-label'))"));
        Assert.That(slots, Is.EqualTo(expected));
        await Expect(alice.Page.GetByTestId("inventory-slot").First).ToHaveAttributeAsync("data-item-id", coin);
        // The sheet starts with the first stack after the coins selected, so that the money is never one stray tap away from being
        // dropped.
        await Expect(alice.Page.GetByTestId("inventory-details-name")).Not.ToHaveTextAsync(coinName);

        await alice.Slot(coin).ClickAsync();
        await Expect(alice.Page.GetByTestId("inventory-details-category")).ToHaveTextAsync($"{E2EConfig.CategoryName(coin)} · {coins} held");

        await alice.Slot(OtherSeed).ClickAsync();
        await Expect(alice.Page.GetByTestId("inventory-details-name")).ToHaveTextAsync(OtherSeedName);
        await Expect(alice.Page.GetByTestId("inventory-details-category")).ToHaveTextAsync($"{E2EConfig.CategoryName(OtherSeed)} · {StarterOther} held");
    }

    [Test]
    public async Task Dropping_PutsAStackOnThePlayersTile_AndTheOtherPlayerWalksUpAndPicksItUp()
    {
        (GamePlayer alice, _, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();
        (IntVector2 path, IntVector2 besidePath) = await DropPlaceAsync(alice);
        await alice.WalkFarAsync(path);

        await alice.DropAsync(Seed, 2);

        // The stack lies on Alice's tile, drawn beside her character, and the rest stays in her inventory.
        IReadOnlyList<GamePlayer.SeenStack> seenByAlice = await alice.WaitForGroundItemsAsync(seen => seen.Count == 1, "Alice's drop on the ground");
        GamePlayer.SeenStack stack = seenByAlice.Single();
        Assert.That((stack.X, stack.Y, stack.Count, stack.Icon, stack.Highlighted, stack.Beside), Is.EqualTo((path.X, path.Y, 2, E2EConfig.Icon(Seed), true, true)));
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds - 2}");
        await Expect(alice.Page.GetByTestId("inventory-dropping")).ToHaveCountAsync(0);
        await alice.CloseInventoryAsync();

        // Bob sees it where it lies, out of his reach, so he isn't offered it. He walks to the tile beside it.
        IReadOnlyList<GamePlayer.SeenStack> seenByBob = await bob.WaitForGroundItemsAsync(seen => seen.Count == 1, "Bob to see the stack");
        Assert.That((seenByBob.Single().Id, seenByBob.Single().X, seenByBob.Single().Y, seenByBob.Single().Highlighted, seenByBob.Single().Beside),
            Is.EqualTo((stack.Id, path.X, path.Y, false, false)));
        await Expect(bob.ContextAction).ToHaveCountAsync(0);
        await bob.WalkFarAsync(besidePath);

        // Next to it, he is offered it, and picks it up.
        await Expect(bob.ContextAction).ToHaveAccessibleNameAsync($"Pick up {SeedName} ×2");
        await bob.ContextAction.ClickAsync();

        // The stack leaves the ground for both players, and reaches Bob's inventory.
        await bob.WaitForGroundItemsAsync(seen => seen.Count == 0, "the stack to leave Bob's map");
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 0, "the stack to leave Alice's map");
        await bob.OpenInventoryAsync();
        await Expect(bob.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds + 2}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bob.NotesFrom(MapNoteSource.Items)).ToHaveCountAsync(0);
    }

    [Test]
    public async Task TappingAStackOutOfReach_WalksToIt_AndTappingItInReach_PicksItUp()
    {
        (GamePlayer alice, _, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();
        (IntVector2 path, _) = await DropPlaceAsync(alice);
        await alice.WalkFarAsync(path);
        await alice.DropAsync(OtherSeed, 1);
        GamePlayer.SeenStack stack = (await bob.WaitForGroundItemsAsync(seen => seen.Count == 1, "Bob to see the stack")).Single();

        // Out of reach, a tap on the stack is a tap on its tile: Bob walks there, and the stack stays.
        await bob.TapStackAsync(stack);
        await Expect(bob.Map).ToHaveAttributeAsync("data-destination", $"{path.X},{path.Y}");
        await bob.WaitForArrivalAsync(path);
        Assert.That((await bob.GroundItemsAsync()).Count, Is.EqualTo(1));

        // Once Bob stands on the stack's tile, the stack is drawn beside him, and a tap on it picks it up.
        stack = (await bob.WaitForGroundItemsAsync(seen => seen.Count == 1 && seen[0].Beside && seen[0].Highlighted, "the stack beside Bob, highlighted")).Single();
        await bob.TapStackAsync(stack);
        await bob.WaitForGroundItemsAsync(seen => seen.Count == 0, "the stack to leave Bob's map");
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 0, "the stack to leave Alice's map");
        await bob.OpenInventoryAsync();
        await Expect(bob.Slot(OtherSeed)).ToHaveAccessibleNameAsync($"{OtherSeedName}, {StarterOther + 1}", new() { Timeout = GamePlayer.ServerTimeoutMs });
    }

    /// <summary>
    /// Reloading the page restarts the client, with a new session for the same player.
    /// The new session takes the player back into the world, once the world has given the player's belongings back.
    /// <para>
    /// The world stays in memory on the server meanwhile, because the other player is still in it.
    /// So this test proves two things: what the client is sent when it comes back, and that the player's items were kept through
    /// the world's "check-out" (the world sending the belongings home) and the next "check-in" (sending them to the world again).
    /// It doesn't prove that what lies on the world's ground survives the world's actor stopping.
    /// </para>
    /// </summary>
    [Test]
    public async Task ADropAndAPickUp_SurviveAClientReload()
    {
        (GamePlayer alice, _, GamePlayer bob, _, string worldId) = await TwoPlayersInAWorldAsync();
        IntVector2 spawn = (await alice.WorldMapAsync()).Spawn;
        await alice.DropAsync(Seed, 1);
        GamePlayer.SeenStack dropped = (await bob.WaitForGroundItemsAsync(seen => seen.Count == 1, "Bob to see the drop")).Single();

        // Alice is taken back into the world, with the stack still where she left it, and her inventory as she left it.
        await alice.OpenAsync(BaseUrl);
        await alice.WaitForRejoinAsync(worldId);
        GamePlayer.SeenStack afterReload = (await alice.WaitForGroundItemsAsync(seen => seen.Count == 1, "the stack after Alice's reload")).Single();
        Assert.That((afterReload.Id, afterReload.X, afterReload.Y, afterReload.Count), Is.EqualTo((dropped.Id, spawn.X, spawn.Y, 1)));
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds - 1}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.CloseInventoryAsync();

        // Bob arrived on the spawn point too, so he can pick the stack up.
        // After his reload, the seed is still in his inventory, and the stack is still gone from the ground.
        await Expect(bob.ContextAction).ToHaveAccessibleNameAsync($"Pick up {SeedName}");
        await bob.ContextAction.ClickAsync();
        await bob.WaitForGroundItemsAsync(seen => seen.Count == 0, "the stack to leave Bob's map");
        await bob.OpenInventoryAsync();
        await Expect(bob.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds + 1}", new() { Timeout = GamePlayer.ServerTimeoutMs });

        await bob.OpenAsync(BaseUrl);
        await bob.WaitForRejoinAsync(worldId);
        await bob.WaitForNumberOnMapAsync(2);
        Assert.That(await bob.GroundItemsAsync(), Is.Empty);
        await bob.OpenInventoryAsync();
        await Expect(bob.Slot(Seed)).ToHaveAccessibleNameAsync($"{SeedName}, {StarterSeeds + 1}", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 0, "the stack to leave Alice's map");
    }

    [Test]
    public async Task OnSomeonesAllotment_OnlyTheOwnerAndTheDropperMayPickUp()
    {
        (GamePlayer alice, _, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();
        string aliceName = (await alice.Name.TextContentAsync())!.Trim();
        E2EAllotment allotment = await alice.BuyNearestAllotmentAsync();
        await alice.TakeOffAsync(StarterHatName);
        await alice.DropAsync(StarterHat, 1);
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 1, "Alice's drop on the ground");

        // Bob stands next to the stack, but isn't offered it.
        // Tapping the stack says why, and walks him onto the tile.
        await bob.WalkFarAsync(allotment.Beside);
        GamePlayer.SeenStack stack = (await bob.WaitForGroundItemsAsync(seen => seen.Count == 1, "Bob to see the stack")).Single();
        Assert.That((stack.X, stack.Y, stack.Highlighted), Is.EqualTo((allotment.Stand.X, allotment.Stand.Y, false)));
        await Expect(bob.ContextAction).ToHaveCountAsync(0);
        await bob.TapStackAsync(stack);
        await Expect(bob.ItemNote).ToHaveTextAsync($"This is on {aliceName}'s allotment");
        await Expect(bob.Map).ToHaveAttributeAsync("data-destination", $"{allotment.Stand.X},{allotment.Stand.Y}");
        Assert.That((await bob.GroundItemsAsync()).Count, Is.EqualTo(1));

        // Alice owns the allotment and dropped the stack, so she may pick it up.
        await Expect(alice.ContextAction).ToHaveAccessibleNameAsync($"Pick up {StarterHatName}");
        await alice.ContextAction.ClickAsync();
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 0, "the stack to leave Alice's map");
        await bob.WaitForGroundItemsAsync(seen => seen.Count == 0, "the stack to leave Bob's map");
        await alice.OpenInventoryAsync();
        await Expect(alice.Slot(StarterHat)).ToHaveAccessibleNameAsync($"{StarterHatName}, {E2EConfig.StarterHeld(StarterHat) + 1}", new() { Timeout = GamePlayer.ServerTimeoutMs });
    }

    /// <summary>
    /// Both players press "Pick up" on the same stack at the same time.
    /// The world gives the stack to the pick-up that arrives first.
    /// The other pick-up was sent before its client heard of the first, so the world refuses it, and that player is told.
    /// <para>
    /// The two presses aren't Playwright clicks.
    /// Playwright waits for a button to hold still before clicking it, and once one pick-up has landed the other player's button is
    /// gone, so the second click could never be sent.
    /// Instead, each page clicks its own button at the same moment of the wall clock that they share
    /// (see <see cref="ClickContextActionAtAsync"/>).
    /// That way, both requests leave before either client can have heard of the other's, which takes a round trip through the world.
    /// </para>
    /// <para>
    /// The notes that each page shows are recorded as they appear (<see cref="GamePlayer.WatchNotesAsync"/>), because a note is taken
    /// down after a moment.
    /// </para>
    /// </summary>
    [Test]
    public async Task TwoPlayersReachingForTheSameStack_OneGetsIt_AndTheOtherIsTold()
    {
        (GamePlayer alice, _, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();
        await alice.DropAsync(Seed, 2);
        await Expect(alice.ContextAction).ToHaveAccessibleNameAsync($"Pick up {SeedName} ×2", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bob.ContextAction).ToHaveAccessibleNameAsync($"Pick up {SeedName} ×2", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.WatchNotesAsync();
        await bob.WatchNotesAsync();

        long at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1000;
        string?[] clicks = await Task.WhenAll(ClickContextActionAtAsync(alice, at), ClickContextActionAtAsync(bob, at));
        Assert.That(clicks, Is.EqualTo(new[] { "clicked", "clicked" }), "both players should have pressed Pick up before either heard of the other's");

        await alice.WaitForGroundItemsAsync(seen => seen.Count == 0, "the stack to leave Alice's map");
        await bob.WaitForGroundItemsAsync(seen => seen.Count == 0, "the stack to leave Bob's map");
        await alice.OpenInventoryAsync();
        await bob.OpenInventoryAsync();
        string backToStart = $"{SeedName}, {StarterSeeds}";
        string dropped     = $"{SeedName}, {StarterSeeds - 2}";
        string pickedUp    = $"{SeedName}, {StarterSeeds + 2}";
        await WaitForAsync(async () =>
        {
            string? aliceSeeds = await alice.Slot(Seed).GetAttributeAsync("aria-label");
            string? bobSeeds   = await bob.Slot(Seed).GetAttributeAsync("aria-label");
            return (aliceSeeds == backToStart && bobSeeds == backToStart) || (aliceSeeds == dropped && bobSeeds == pickedUp);
        }, "the stack in one inventory");

        string? aliceHas = await alice.Slot(Seed).GetAttributeAsync("aria-label");
        GamePlayer loser  = aliceHas == backToStart ? bob : alice;
        GamePlayer winner = loser == bob ? alice : bob;
        await WaitForAsync(async () => (await ItemNotesSeenAsync(loser)).Length > 0, "the other player to be told");
        Assert.That(await ItemNotesSeenAsync(loser), Is.EqualTo(new[] { "Someone else picked that up first" }));

        // The winner is told nothing, not even late.
        await winner.Page.WaitForTimeoutAsync(3000);
        Assert.That(await ItemNotesSeenAsync(winner), Is.Empty, "the player who got the stack shouldn't be told anything");
    }

    /// <summary>
    /// Have the page click its "Pick up" button at <paramref name="atUnixMs"/> on the wall clock, which every page on this machine
    /// shares.
    /// Returns how it went: "clicked", "no button" if the button was already gone, or null if the page was reloaded meanwhile.
    /// </summary>
    static async Task<string?> ClickContextActionAtAsync(GamePlayer player, long atUnixMs)
    {
        // The page schedules the click itself and records how it went, and the test polls for that record, so that each
        // evaluation here returns at once.
        // An evaluation left pending in the page until the click, a second later, can fail with "Execution context was destroyed",
        // even though the page hasn't navigated.
        await player.Page.EvaluateAsync(@"at => {
            window.__pickUpClick = 'waiting';
            setTimeout(() => {
                while (Date.now() < at) {}
                const button = document.querySelector('[data-testid=""context-action""]');
                if (button)
                    button.click();
                window.__pickUpClick = button ? 'clicked' : 'no button';
            }, Math.max(0, at - 20 - Date.now()));
        }", atUnixMs);
        DateTime giveUpAt = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            string? result = await player.Page.EvaluateAsync<string?>("() => window.__pickUpClick ?? null");
            if (result != "waiting")
                return result;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException("The page didn't click its Pick up button when it was due to.");
            await Task.Delay(50);
        }
    }

    /// <summary>
    /// The texts of the notes with the items source that the page has shown since <see cref="GamePlayer.WatchNotesAsync"/>, in order.
    /// Notes that were already up when the watch started are left out.
    /// </summary>
    static async Task<string[]> ItemNotesSeenAsync(GamePlayer player) =>
        (await player.NoteHistoryAsync()).From(MapNoteSource.Items).Where(note => !note.WasUp).Select(note => note.Texts[0]).ToArray();

    [Test]
    public async Task APlayerWhoArrivesLater_SeesWhatLiesOnTheGround()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        string worldId = await alice.CreateWorldAsync();
        IntVector2 spawn = (await alice.WorldMapAsync()).Spawn;
        await alice.DropAsync(OtherSeed, 2);
        string bottom = E2EConfig.RequireStarterWorn(E2EConfig.BottomSlot);
        await alice.TakeOffAsync(E2EConfig.DisplayName(bottom));
        await alice.DropAsync(bottom, 1);
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 2, "Alice's drops on the ground");

        GamePlayer bob = await NewPlayerAsync();
        await bob.OpenAsync(BaseUrl);
        await bob.JoinWorldAsync(worldId);

        IReadOnlyList<GamePlayer.SeenStack> seen = await bob.WaitForGroundItemsAsync(seen => seen.Count == 2, "Bob to see both stacks");
        Assert.That(seen.Select(s => (s.X, s.Y, s.Icon, s.IconArt, s.Count)), Is.EquivalentTo(new[]
        {
            (spawn.X, spawn.Y, E2EConfig.Icon(OtherSeed), E2EConfig.IconArt(OtherSeed) ?? "", 2),
            (spawn.X, spawn.Y, E2EConfig.Icon(bottom), E2EConfig.IconArt(bottom) ?? "", 1),
        }));
        Assert.That(seen.All(s => s.Highlighted && s.Beside), Is.True, "Bob arrived on the spawn point, on the stacks' tile, in reach of both");
    }

    /// <summary>
    /// Takes screenshots at phone size after a drop, and attaches them for a look: the dropper's view with the stacks beside their
    /// character, the same view with the inventory open over the map, and the other player's view of the stacks.
    /// </summary>
    [Test]
    public async Task Screenshots_AfterADrop()
    {
        (GamePlayer alice, _, GamePlayer bob, _, _) = await TwoPlayersInAWorldAsync();
        await Expect(alice.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.WalkFarAsync((await DropPlaceAsync(alice)).Tile);
        await alice.DropAsync(Seed, 2);
        await alice.TakeOffAsync(StarterHatName);
        await alice.DropAsync(StarterHat, 1);
        await alice.WaitForGroundItemsAsync(seen => seen.Count == 2, "Alice's drops on the ground");
        await bob.WaitForGroundItemsAsync(seen => seen.Count == 2, "Bob to see the drops");
        await alice.Page.WaitForTimeoutAsync(300);

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string map = Path.Combine(directory, "world-drop-beside-character.png");
        await alice.Page.ScreenshotAsync(new() { Path = map });
        TestContext.AddTestAttachment(map, "Alice's view after dropping two stacks where she stands");

        await alice.OpenInventoryAsync();
        await alice.Slot(Seed).ClickAsync();
        await alice.Page.WaitForTimeoutAsync(500);
        string sheet = Path.Combine(directory, "world-drop-inventory.png");
        await alice.Page.ScreenshotAsync(new() { Path = sheet });
        TestContext.AddTestAttachment(sheet, "Alice's inventory open after the drops");

        string bobsView = Path.Combine(directory, "world-drop-seen-by-other.png");
        await bob.Page.ScreenshotAsync(new() { Path = bobsView });
        TestContext.AddTestAttachment(bobsView, "Bob's view of the stacks Alice dropped");
    }

    /// <summary>
    /// Clothes are drawn with their icons from the art pack, both in the inventory, where the image loads, and on the map, where
    /// the stack is given its art.
    /// Screenshots of both are attached for a look.
    /// </summary>
    [Test]
    public async Task Clothes_AreDrawnWithTheirArt_InTheInventoryAndOnTheGround()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();
        await Expect(alice.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = GamePlayer.ServerTimeoutMs });
        string bottom = E2EConfig.RequireStarterWorn(E2EConfig.BottomSlot);
        string hatArt    = E2EConfig.IconArt(StarterHat) ?? throw new InvalidOperationException($"{StarterHat} has no icon art.");
        string bottomArt = E2EConfig.IconArt(bottom) ?? throw new InvalidOperationException($"{bottom} has no icon art.");

        await alice.WalkFarAsync((await DropPlaceAsync(alice)).Tile);
        await alice.TakeOffAsync(StarterHatName);
        await alice.DropAsync(StarterHat, 1);
        await alice.TakeOffAsync(E2EConfig.DisplayName(bottom));
        IReadOnlyList<GamePlayer.SeenStack> seen = await alice.WaitForGroundItemsAsync(stacks => stacks.Count == 1, "the hat on the ground");
        Assert.That(seen.Single().IconArt, Is.EqualTo(hatArt), "the map draws the hat with its art");
        await alice.Page.WaitForTimeoutAsync(300);

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string map = Path.Combine(directory, "world-dropped-clothes.png");
        await alice.Page.ScreenshotAsync(new() { Path = map });
        TestContext.AddTestAttachment(map, "A dropped hat on the map, drawn with its art");

        await alice.OpenInventoryAsync();
        ILocator icon = alice.Slot(bottom).Locator("img.item-icon");
        await Expect(icon).ToHaveAttributeAsync("data-icon-art", bottomArt);
        await Expect(icon).ToHaveAttributeAsync("src", new Regex($"icons/{Regex.Escape(bottomArt)}\\.webp$"));
        await WaitForAsync(() => icon.EvaluateAsync<bool>("img => img.complete && img.naturalWidth > 0"), "the garment's icon to load");
        // Every item in the inventory is drawn with its art when it has some (seeds and produce as well as clothes), and an item with
        // none keeps its emoji.
        foreach (string item in E2EConfig.StarterInventory)
        {
            if (E2EConfig.IconArt(item) is string art)
                await Expect(alice.Slot(item).Locator("img.item-icon")).ToHaveAttributeAsync("data-icon-art", art);
            else
                await Expect(alice.Slot(item).Locator(".item-icon")).ToHaveTextAsync(E2EConfig.Icon(item));
        }
        await alice.Slot(bottom).ClickAsync();
        await alice.Page.WaitForTimeoutAsync(300);
        string sheet = Path.Combine(directory, "world-inventory-clothes.png");
        await alice.Page.ScreenshotAsync(new() { Path = sheet });
        TestContext.AddTestAttachment(sheet, "The inventory, with a garment's art icon");
    }

    /// <summary>
    /// Produce and seeds are drawn with their icons from the art pack, if they have them, both in the inventory and on the map.
    /// The test grants two of each produce in the config through the page URL (<c>?grant=</c>).
    /// Screenshots of both views are attached.
    /// </summary>
    [Test]
    public async Task ProduceAndSeeds_AreDrawnWithTheirArt_InTheInventoryAndOnTheGround()
    {
        IReadOnlyList<string> produce = E2EConfig.ProduceTypes;
        string dropped = produce[0];
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(ClientUrl(query: $"grant={string.Join(",", produce.Select(item => $"{item}:2"))}"));
        await alice.CreateWorldAsync();
        await Expect(alice.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = GamePlayer.ServerTimeoutMs });

        await alice.WalkFarAsync((await DropPlaceAsync(alice)).Tile);
        await alice.DropAsync(dropped, 1);
        await alice.DropAsync(Seed, 1);
        IReadOnlyList<GamePlayer.SeenStack> seen = await alice.WaitForGroundItemsAsync(stacks => stacks.Count == 2, "the produce and the seeds on the ground");
        Assert.That(seen.Select(s => (s.Icon, s.IconArt)), Is.EquivalentTo(new[]
        {
            (E2EConfig.Icon(dropped), E2EConfig.IconArt(dropped) ?? ""),
            (E2EConfig.Icon(Seed), E2EConfig.IconArt(Seed) ?? ""),
        }), "the map draws each stack with its art, if it has some");
        await alice.Page.WaitForTimeoutAsync(300);

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string map = Path.Combine(directory, "world-dropped-produce.png");
        await alice.Page.ScreenshotAsync(new() { Path = map });
        TestContext.AddTestAttachment(map, "Dropped produce and seeds on the map");

        await alice.OpenInventoryAsync();
        foreach (string item in E2EConfig.StarterSeeds.Concat(produce))
        {
            ILocator slot = alice.Slot(item);
            if (E2EConfig.IconArt(item) is string art)
            {
                ILocator icon = slot.Locator("img.item-icon");
                await Expect(icon).ToHaveAttributeAsync("data-icon-art", art);
                await WaitForAsync(() => icon.EvaluateAsync<bool>("img => img.complete && img.naturalWidth > 0"), $"{item}'s icon to load");
            }
            else
                await Expect(slot.Locator(".item-icon")).ToHaveTextAsync(E2EConfig.Icon(item));
        }
        await alice.Slot(dropped).ClickAsync();
        await alice.Page.WaitForTimeoutAsync(300);
        string sheet = Path.Combine(directory, "world-inventory-produce-seeds.png");
        await alice.Page.ScreenshotAsync(new() { Path = sheet });
        TestContext.AddTestAttachment(sheet, "The inventory, with the seeds' and the produce's art icons");
    }

    static async Task WaitForAsync(Func<Task<bool>> condition, string what, int timeoutMs = 20000)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
                return;
            await Task.Delay(100);
        }
        throw new AssertionException($"Timed out waiting for {what}.");
    }
}
