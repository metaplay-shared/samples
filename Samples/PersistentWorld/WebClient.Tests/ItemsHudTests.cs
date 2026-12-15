using System.Globalization;
using System.Text.Json;
using Microsoft.Playwright;
using WebClient.Components;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the items over the map: the stacks on the ground, the context button and the inventory sheet.
/// They run on the development-only map preview (<c>/dev/map</c>) with its stand-in items, so they need no world on a server.
/// "You" stands on the first layout's spawn point (<c>?you=47,51</c>), with the preview's stacks around it:
/// <list type="bullet">
/// <item>turnips ×3 on the spawn point itself;</item>
/// <item>a straw hat and carrots ×2 sharing the tile to the north-east, (48, 50);</item>
/// <item>pumpkins to the south-east, (48, 52), whose pick-up the preview always refuses;</item>
/// <item>rain boots to the south-west, (46, 52), which "you" may not pick up ("This is on Mika's allotment");</item>
/// <item>a blue cap out of reach at (44, 48), and five stacks on one tile at (42, 54).</item>
/// </list>
/// What is on the ground, and which stacks are highlighted, is read from the map element's data-ground-items.
/// </summary>
[TestFixture]
public class ItemsHudTests : GamePageTest
{
    const int ViewWidth  = 390;
    const int ViewHeight = 844;

    static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(30);

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = ViewWidth, Height = ViewHeight },
        DeviceScaleFactor = 2,
        HasTouch          = true,
    };

    ILocator Map           => Page.GetByTestId("world-map");
    ILocator ContextAction => Page.GetByTestId("context-action");
    ILocator Sheet         => Page.GetByRole(AriaRole.Dialog, new() { Name = "Inventory", Exact = true });
    ILocator LastAction    => Page.GetByTestId("dev-map-last-item-action");

    /// <summary>"You", for the notes over the map (<see cref="GamePlayer.NotesFrom"/>, <see cref="GamePlayer.WatchNotesAsync"/>).</summary>
    GamePlayer You => new GamePlayer(Page);

    /// <summary>
    /// Open the preview with "you" standing on <paramref name="you"/>, and wait until the stacks are on the map.
    /// <paramref name="query"/> adds to the preview's query, such as <c>silent=1</c>.
    /// </summary>
    async Task OpenPreviewAsync(string you = "47,51", string? query = null)
    {
        await Page.GotoAsync(ClientUrl("/dev/map", query == null ? $"you={you}" : $"you={you}&{query}"));
        await Expect(Map).ToHaveAttributeAsync("data-ready", "true", new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
        await Expect(Map).ToHaveAttributeAsync("data-ground-items", new System.Text.RegularExpressions.Regex("turnips"), new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
        await WaitForAsync(async () => (await ReadCameraAsync()).LocalX != null, "the player's character to be drawn");
    }

    [Test]
    public async Task GroundItems_AreOnTheirTiles_AndThoseInReachAreHighlighted()
    {
        await OpenPreviewAsync();

        Dictionary<string, GroundStack> stacks = (await ReadGroundItemsAsync()).ToDictionary(stack => stack.Id);
        Assert.That(stacks.Keys, Is.EquivalentTo(new[] { "turnips", "straw-hat", "carrots", "pumpkins", "rain-boots", "blue-cap", "pile-1", "pile-2", "pile-3", "pile-4", "pile-5" }));
        Assert.That((stacks["turnips"].X, stacks["turnips"].Y, stacks["turnips"].Count), Is.EqualTo((47, 51, 3)));
        Assert.That((stacks["straw-hat"].X, stacks["straw-hat"].Y), Is.EqualTo((stacks["carrots"].X, stacks["carrots"].Y)));

        // The highlighted stacks are those in reach that the player is allowed to pick up.
        // In reach means on the player's tile or one of the eight around it.
        string[] highlighted = stacks.Values.Where(stack => stack.Highlighted).Select(stack => stack.Id).ToArray();
        Assert.That(highlighted, Is.EquivalentTo(new[] { "turnips", "straw-hat", "carrots", "pumpkins" }));

        // Only the stack on the player's own tile is drawn beside their character, out from under it.
        string[] beside = stacks.Values.Where(stack => stack.Beside).Select(stack => stack.Id).ToArray();
        Assert.That(beside, Is.EquivalentTo(new[] { "turnips" }));
    }

    [Test]
    public async Task TappingTheStackBesideThePlayer_PicksItUp()
    {
        await OpenPreviewAsync();

        // On the player's own tile, the turnips lie at the front right of the tile, clear of the character.
        await TapAsync(47.8, 51.82);

        await Expect(LastAction).ToHaveTextAsync("Picked up turnips");
        await Expect(Map).ToHaveAttributeAsync("data-destination", "");
    }

    [Test]
    public async Task StacksMoveBeside_TheTileThePlayerStopsOn_NotTheTilesTheyWalkOver()
    {
        await OpenPreviewAsync();
        await WaitForAsync(async () => (await ReadGroundItemsAsync()).Single(stack => stack.Id == "turnips").Beside, "the turnips to be drawn beside the player");

        // Walk to the pumpkins' tile.
        // As soon as "you" set off, the turnips go back to the middle of their tile, because nothing is drawn beside a character
        // that is walking.
        // The walk is over in about half a second, which a poll can miss on a slow machine, so the page records whether the map
        // ever published the stacks with none beside the player.
        await Map.EvaluateAsync(@"map => new MutationObserver(() => {
            if (JSON.parse(map.dataset.groundItems || '[]').every(stack => !stack.beside))
                window.noStackBesideSeen = true;
        }).observe(map, { attributes: true, attributeFilter: ['data-ground-items'] })");
        await TapAsync(48.92, 52.92);
        await WaitForAsync(() => Page.EvaluateAsync<bool>("() => window.noStackBesideSeen === true"), "no stack beside the walking player");

        // Once "you" stop on the pumpkins' tile, the pumpkins come out from under the character.
        await WaitForAsync(async () =>
        {
            Dictionary<string, GroundStack> stacks = (await ReadGroundItemsAsync()).ToDictionary(stack => stack.Id);
            return stacks["pumpkins"].Beside && !stacks["turnips"].Beside;
        }, "the pumpkins to be drawn beside the player");
    }

    [Test]
    public async Task ContextButton_OffersTheNearestStack_AndPicksItUp()
    {
        await OpenPreviewAsync();

        // The stack on the player's own tile comes first.
        await Expect(ContextAction).ToHaveAccessibleNameAsync("Pick up Turnip ×3");
        await ContextAction.ClickAsync();
        await Expect(LastAction).ToHaveTextAsync("Picked up turnips");
        await WaitForAsync(async () => (await ReadGroundItemsAsync()).All(stack => stack.Id != "turnips"), "the turnips to leave the ground");

        // Next come the stacks on the corner tiles; stacks that are equally near are ordered by id.
        await Expect(ContextAction).ToHaveAccessibleNameAsync("Pick up Carrot ×2");

        // The inventory held 12 turnips, and now holds the 3 picked up too.
        await Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true }).ClickAsync();
        await Expect(Slot("turnip")).ToHaveAccessibleNameAsync("Turnip, 15");
    }

    [Test]
    public async Task ContextButton_IsAbsent_WithNothingInReach()
    {
        // Two tiles from the out-of-reach blue cap, and nowhere near the rest.
        await OpenPreviewAsync("42,48");

        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true })).ToBeVisibleAsync();
        await Expect(ContextAction).ToHaveCountAsync(0);
        Assert.That((await ReadGroundItemsAsync()).Where(stack => stack.Highlighted), Is.Empty);
    }

    [Test]
    public async Task TappingAStackInReach_PicksItUp_RatherThanWalking()
    {
        await OpenPreviewAsync();

        // The straw hat lies on the left of the tile it shares with the carrots.
        await TapAsync(48.27, 50.5);

        await Expect(LastAction).ToHaveTextAsync("Picked up straw-hat");
        await Expect(Map).ToHaveAttributeAsync("data-last-tap", "48,50");
        await Expect(Map).ToHaveAttributeAsync("data-destination", "");
        await Expect(Page.GetByTestId("dev-map-last-tap")).ToHaveTextAsync("Tap a tile");
        await WaitForAsync(async () => (await ReadGroundItemsAsync()).All(stack => stack.Id != "straw-hat"), "the straw hat to leave the ground");
        Assert.That((await ReadGroundItemsAsync()).Any(stack => stack.Id == "carrots"), Is.True);
    }

    [Test]
    public async Task TappingAStackOutOfReach_WalksToIt()
    {
        await OpenPreviewAsync();

        await TapAsync(44.5, 48.5);

        await Expect(Page.GetByTestId("dev-map-last-tap")).ToHaveTextAsync("Tapped 44, 48");
        await Expect(Map).ToHaveAttributeAsync("data-destination", "44,48");
        await Expect(LastAction).ToHaveTextAsync("");
    }

    [Test]
    public async Task TappingAStackThePlayerMayNotPickUp_SaysWhy_AndWalksThere()
    {
        await OpenPreviewAsync();

        await TapAsync(46.5, 52.5);

        // The player can still walk onto the tile, for example to leave something beside the stack.
        await Expect(You.ItemNote).ToHaveTextAsync("This is on Mika's allotment");
        await Expect(Map).ToHaveAttributeAsync("data-destination", "46,52");
        await Expect(LastAction).ToHaveTextAsync("");
    }

    [Test]
    public async Task TappingATileWithAStack_AwayFromItsIcon_WalksThere()
    {
        await OpenPreviewAsync();

        // The pumpkins lie in the middle of their tile, so a tap on the tile's corner is a tap on the tile, not on the stack.
        await TapAsync(48.92, 52.92);

        await Expect(Page.GetByTestId("dev-map-last-tap")).ToHaveTextAsync("Tapped 48, 52");
        await Expect(Map).ToHaveAttributeAsync("data-destination", "48,52");
        await Expect(LastAction).ToHaveTextAsync("");
    }

    [Test]
    public async Task ARefusedPickUp_ShowsANote_AndTheStackStays()
    {
        await OpenPreviewAsync();

        await TapAsync(48.5, 52.5);

        await Expect(LastAction).ToHaveTextAsync("Picked up pumpkins");
        await Expect(You.ItemNote).ToHaveTextAsync("Someone else picked that up first");
        Assert.That((await ReadGroundItemsAsync()).Any(stack => stack.Id == "pumpkins"), Is.True);
        // The note goes after a moment.
        await Expect(You.NotesFrom(MapNoteSource.Items)).ToHaveCountAsync(0, new() { Timeout = 5000 });
    }

    /// <summary>
    /// When the same refusal comes again while its note is up, it isn't listed twice.
    /// Instead, the note that is up is taken down, and the refusal is shown again as a new note with an element of its own, so that
    /// a screen reader announces it again.
    /// The column, which is the live region, stays the same element throughout.
    /// </summary>
    [Test]
    public async Task ARefusalAgain_WhileItsNoteIsUp_ShowsItAgain_AsANewNote_InTheSameLiveRegion()
    {
        const string Refused = "Someone else picked that up first";
        // The notes are held up, so that the first is still up when the refusal comes again, however slowly the page runs.
        await OpenPreviewAsync(query: "holdNotes=1");

        await TapAsync(48.5, 52.5);
        await Expect(You.ItemNote).ToHaveTextAsync(Refused);
        await You.WatchNotesAsync();
        await TapAsync(48.5, 52.5);

        await WaitForAsync(async () => (await You.NoteHistoryAsync()).Notes.Count >= 2, "the note to be shown again");
        GamePlayer.NoteHistory history = await You.NoteHistoryAsync();
        Assert.That(history.Notes.Select(note => (note.Texts.Single(), note.WasUp, note.RemovedAt != null)),
            Is.EqualTo(new[] { (Refused, true, true), (Refused, false, false) }), "the note up was taken down, and a new one added");
        Assert.That(history.SameColumn, Is.True, "the column stayed the same element");
        await Expect(You.NotesUp).ToHaveTextAsync(new[] { Refused });
    }

    [Test]
    public async Task InventorySheet_ShowsTheItemsAndCoins_AndClosesBackToTheMap()
    {
        await OpenPreviewAsync();
        ILocator inventory = Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true });

        await inventory.ClickAsync();

        await Expect(Sheet).ToBeVisibleAsync();
        await Expect(inventory).ToHaveAttributeAsync("aria-expanded", "true");
        // The coins are the first slot, and the sheet starts on the first stack after them.
        await Expect(Page.GetByTestId("inventory-slot").First).ToHaveAccessibleNameAsync("Coin, 386");
        await Expect(Page.GetByTestId("inventory-details-name")).ToHaveTextAsync("Turnip seeds");
        await Expect(Page.GetByTestId("inventory-slot")).ToHaveCountAsync(8);
        await Expect(Slot("turnip-seed")).ToHaveAccessibleNameAsync("Turnip seeds, 8");
        await Expect(Slot("straw-hat")).ToHaveAccessibleNameAsync("Straw hat, 1");
        // Focus moves into the sheet, and the map is still there behind it.
        // The context button goes away while the sheet is open.
        await Expect(Sheet).ToBeFocusedAsync();
        await Expect(Map).ToBeVisibleAsync();
        await Expect(ContextAction).ToHaveCountAsync(0);

        // Selecting a stack shows its name and category.
        await Slot("straw-hat").ClickAsync();
        await Expect(Slot("straw-hat")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(Page.GetByTestId("inventory-details-name")).ToHaveTextAsync("Straw hat");
        await Expect(Page.GetByTestId("inventory-details-category")).ToHaveTextAsync("Clothing");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Drop", Exact = true })).ToBeVisibleAsync();

        // Escape closes it, and focus goes back to the Inventory button.
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Sheet).ToHaveCountAsync(0);
        await Expect(inventory).ToBeFocusedAsync();
        await Expect(inventory).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(ContextAction).ToBeVisibleAsync();

        // And the close button closes it too.
        await inventory.ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Close inventory" }).ClickAsync();
        await Expect(Sheet).ToHaveCountAsync(0);
    }

    [Test]
    public async Task Drop_WithAChosenQuantity_DropsThatMany_OntoThePlayersTile()
    {
        await OpenPreviewAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true }).ClickAsync();

        // The drop is the whole stack by default, and the picker makes it fewer.
        await Slot("turnip").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Drop 12" })).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "One fewer" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Drop 11" })).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Spinbutton, new() { Name = "How many to drop" }).FillAsync("5");
        await Page.GetByRole(AriaRole.Spinbutton, new() { Name = "How many to drop" }).PressAsync("Tab");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Drop 5" }).ClickAsync();

        // The sheet closes as it sends the drop, and the dropped turnips land on the player's tile, on the turnips already there.
        await Expect(Sheet).ToHaveCountAsync(0);
        await Expect(LastAction).ToHaveTextAsync("Dropped 5 Turnip");
        await WaitForAsync(async () => (await ReadGroundItemsAsync()).Any(stack => stack.Id == "turnips" && stack.Count == 8), "the dropped turnips on the ground");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true }).ClickAsync();
        await Expect(Slot("turnip")).ToHaveAccessibleNameAsync("Turnip, 7");
    }

    [Test]
    public async Task QuantityPicker_KeepsBetweenOneAndTheStack()
    {
        await OpenPreviewAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true }).ClickAsync();
        await Slot("carrot-seed").ClickAsync();
        ILocator quantity = Page.GetByRole(AriaRole.Spinbutton, new() { Name = "How many to drop" });

        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "One more" })).ToBeDisabledAsync();
        await quantity.FillAsync("99");
        await quantity.PressAsync("Tab");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Drop 3" })).ToBeVisibleAsync();
        await quantity.FillAsync("0");
        await quantity.PressAsync("Tab");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Drop 1" })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "One fewer" })).ToBeDisabledAsync();

        // A single item has no quantity to pick.
        await Slot("straw-hat").ClickAsync();
        await Expect(quantity).ToHaveCountAsync(0);
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Drop", Exact = true })).ToBeVisibleAsync();
    }

    [Test]
    public async Task Coins_AreDroppedWithTheQuantityPicker_LikeAnyStack()
    {
        await OpenPreviewAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true }).ClickAsync();

        await Slot("coin").ClickAsync();
        await Expect(Page.GetByTestId("inventory-details-category")).ToHaveTextAsync("Money · 386 held");
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Drop 386" })).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Spinbutton, new() { Name = "How many to drop" }).FillAsync("40");
        await Page.GetByRole(AriaRole.Spinbutton, new() { Name = "How many to drop" }).PressAsync("Tab");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Drop 40" }).ClickAsync();

        // A stack of coins lands on the player's tile, drawn with the coin's icon and its count.
        await Expect(LastAction).ToHaveTextAsync("Dropped 40 Coin");
        await WaitForAsync(async () => (await ReadGroundItemsAsync()).Any(stack => stack.Icon == "🪙" && stack.Count == 40 && stack.X == 47 && stack.Y == 51),
            "the dropped coins on the ground");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true }).ClickAsync();
        await Expect(Slot("coin")).ToHaveAccessibleNameAsync("Coin, 346");
    }

    [Test]
    public async Task Keyboard_ReachesTheMainControls()
    {
        await OpenPreviewAsync();

        // The context button and the Inventory button are ordinary buttons: focus and Enter work them.
        await ContextAction.FocusAsync();
        await Page.Keyboard.PressAsync("Enter");
        await Expect(LastAction).ToHaveTextAsync("Picked up turnips");

        ILocator inventory = Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true });
        await inventory.FocusAsync();
        await Page.Keyboard.PressAsync("Enter");
        await Expect(Sheet).ToBeVisibleAsync();
        await Expect(Sheet).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Tab");
        await Page.Keyboard.PressAsync("Tab");
        await Expect(Sheet.Locator(":focus")).ToHaveCountAsync(1);
    }

    [Test]
    public async Task Escape_ClosesTheSheet_WithFocusOnTheMap()
    {
        await OpenPreviewAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true }).ClickAsync();
        await Expect(Sheet).ToBeFocusedAsync();

        // A tap on the map above the sheet takes focus out of it.
        await TapAsync(44.5, 44.5);
        await Expect(Sheet.Locator(":focus")).ToHaveCountAsync(0);
        await Expect(Sheet).Not.ToBeFocusedAsync();

        await Page.Keyboard.PressAsync("Escape");
        await Expect(Sheet).ToHaveCountAsync(0);
    }

    [Test]
    public async Task APickUpWithNoAnswer_StaysPending()
    {
        // With silent=1, the preview never answers a pick-up.
        await OpenPreviewAsync(query: "silent=1");

        await ContextAction.FocusAsync();
        await Page.Keyboard.PressAsync("Enter");

        // While the pick-up is pending, the button says so, and keeps focus.
        await Expect(ContextAction).ToHaveAccessibleNameAsync("Picking up Turnip ×3…");
        await Expect(ContextAction).ToHaveAttributeAsync("aria-disabled", "true");
        await Expect(ContextAction).ToBeFocusedAsync();

        // It stays pending until an answer comes, however long that takes.
        await Page.WaitForTimeoutAsync(3000);
        await Expect(ContextAction).ToHaveAccessibleNameAsync("Picking up Turnip ×3…");
    }

    [Test]
    public async Task AStackThatGoesWhileTheSheetIsOpen_LeavesIt()
    {
        // With holdDrops=1, drops stay on their way until the test lands them.
        // So the test can look at the sheet while a drop is on its way, however slowly the page runs, rather than racing a timed
        // landing.
        await OpenPreviewAsync(query: "holdDrops=1");
        ILocator landDrops = Page.GetByTestId("dev-map-land-drops");
        ILocator inventory = Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true });
        await inventory.ClickAsync();
        await Slot("turnip").ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Drop 12" }).ClickAsync();
        await inventory.ClickAsync();

        // The whole stack is on its way to the ground, so its slot shows it as dropping, and there is nothing left to drop.
        await Expect(Slot("turnip")).ToHaveAccessibleNameAsync("Turnip, dropping 12");
        await Slot("turnip").ClickAsync();
        await Expect(Page.GetByTestId("inventory-dropping")).ToHaveTextAsync("Dropping 12…");
        await Expect(Page.GetByTestId("drop-item")).ToHaveCountAsync(0);

        // Once it has landed, the slot and its details go, and the sheet stays open.
        await Expect(landDrops).ToHaveTextAsync("Land 1 held drop");
        await landDrops.ClickAsync();
        await Expect(Slot("turnip")).ToHaveCountAsync(0);
        await Expect(Page.GetByTestId("inventory-slot")).ToHaveCountAsync(7);
        await Expect(Page.GetByTestId("inventory-details")).ToHaveCountAsync(0);
        await Expect(Sheet).ToBeVisibleAsync();
    }

    /// <summary>Screenshots of the map with items on the ground, and of the open inventory, attached for a look.</summary>
    [Test]
    public async Task Screenshots_OfGroundItemsAndTheInventory()
    {
        await OpenPreviewAsync();
        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);

        string ground = Path.Combine(directory, "items-ground.png");
        await Page.ScreenshotAsync(new() { Path = ground });
        TestContext.AddTestAttachment(ground, "The map preview with stand-in items on the ground around the player, those on the player's tile beside the character");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true }).ClickAsync();
        await Slot("straw-hat").ClickAsync();
        // Let the sheet's slide-in finish.
        await Page.WaitForTimeoutAsync(500);
        string sheet = Path.Combine(directory, "items-inventory.png");
        await Page.ScreenshotAsync(new() { Path = sheet });
        TestContext.AddTestAttachment(sheet, "The inventory sheet open over the map, with the straw hat selected");
    }

    ILocator Slot(string itemId) => Page.Locator($"[data-testid='inventory-slot'][data-item-id='{itemId}']");

    /// <summary>Tap the map at a position in tiles, worked out from the camera the map publishes.</summary>
    async Task TapAsync(double tileX, double tileY)
    {
        Camera camera = await ReadCameraAsync();
        LocatorBoundingBoxResult box = (await Page.GetByTestId("world-map-canvas").BoundingBoxAsync())!;
        double x = box.X + box.Width / 2 + (tileX - camera.CenterX) * camera.TilePx;
        double y = box.Y + box.Height / 2 + (tileY - camera.CenterY) * camera.TilePx;
        await Page.Mouse.ClickAsync((float)x, (float)y);
    }

    record GroundStack(string Id, int X, int Y, string Icon, int Count, bool Highlighted, bool Beside);

    async Task<List<GroundStack>> ReadGroundItemsAsync()
    {
        string? json = await Map.GetAttributeAsync("data-ground-items");
        List<GroundStack> stacks = new List<GroundStack>();
        if (string.IsNullOrEmpty(json))
            return stacks;
        foreach (JsonElement e in JsonDocument.Parse(json).RootElement.EnumerateArray())
        {
            stacks.Add(new GroundStack(
                e.GetProperty("id").GetString()!,
                e.GetProperty("x").GetInt32(),
                e.GetProperty("y").GetInt32(),
                e.GetProperty("icon").GetString()!,
                e.GetProperty("count").GetInt32(),
                e.GetProperty("highlighted").GetBoolean(),
                e.GetProperty("beside").GetBoolean()));
        }
        return stacks;
    }

    record Camera(double CenterX, double CenterY, double TilePx, double? LocalX);

    async Task<Camera> ReadCameraAsync()
    {
        string json = await Map.EvaluateAsync<string>("map => JSON.stringify({ ...map.dataset })");
        Dictionary<string, string?> d = JsonSerializer.Deserialize<Dictionary<string, string?>>(json)!;
        return new Camera(Number(d.GetValueOrDefault("centerX")) ?? 0, Number(d.GetValueOrDefault("centerY")) ?? 0,
            Number(d.GetValueOrDefault("tilePx")) ?? 0, Number(d.GetValueOrDefault("localX")));
    }

    static double? Number(string? value) =>
        string.IsNullOrEmpty(value) ? null : double.Parse(value, CultureInfo.InvariantCulture);

    static async Task WaitForAsync(Func<Task<bool>> condition, string what, int timeoutMs = 10000)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
                return;
            await Task.Delay(50);
        }
        throw new AssertionException($"Timed out waiting for {what}.");
    }
}
