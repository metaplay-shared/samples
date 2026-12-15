using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Metaplay.Core.Math;
using Microsoft.Playwright;
using WebClient.Components;
using WebClient.Testing;
using static Microsoft.Playwright.Assertions;

namespace WebClient.Tests;

/// <summary>
/// One player, driven through one browser page.
/// Its members are what the player sees and what they do, in the game's own terms, so that a test reads as what the players do
/// rather than as a series of clicks.
/// Multiplayer tests hold one of these per player (see <see cref="MultiplayerPageTest"/>).
/// </summary>
internal sealed class GamePlayer
{
    /// <summary>How long to wait for anything that needs the game server, such as a session starting or a world arriving.</summary>
    public const float ServerTimeoutMs = 20000;

    /// <summary>
    /// How long to wait for something that custody's next periodic retry brings about: a delivery again after one that got no answer, or
    /// the player's actor's next ask of the custodian world for the belongings.
    /// This is <see cref="ServerTimeoutMs"/> plus the interval between the retries (<see cref="Game.Logic.CustodyRules.RetryIntervalSeconds"/>).
    /// </summary>
    public const float CustodyRetryTimeoutMs = ServerTimeoutMs + Game.Logic.CustodyRules.RetryIntervalSeconds * 1000;

    public GamePlayer(IPage page)
    {
        Page = page;
    }

    public IPage Page { get; }

    /// <summary>The player's own name, as the screen shows it.</summary>
    public ILocator Name => Page.GetByTestId("player-name");

    /// <summary>The screen around the world list and the world view.</summary>
    public ILocator Screen => Page.GetByTestId("game-screen");

    /// <summary>
    /// The connection warning (WebClientBase's <c>ConnectionWarning</c>), which is on the page only while the session's connection is
    /// unhealthy.
    /// </summary>
    public ILocator ConnectionWarning => Page.GetByTestId("connection-warning");

    /// <summary>The connection overlay's dialog with the given title (WebClientBase's <c>ConnectionOverlay</c>).</summary>
    public ILocator ConnectionDialog(string title) => Page.GetByRole(AriaRole.Alertdialog, new() { Name = title, Exact = true });

    // The world list.
    public ILocator WorldListView     => Page.GetByTestId("world-list");
    public ILocator CreateWorldButton => Page.GetByTestId("create-world");
    public ILocator RefreshButton     => Page.GetByTestId("refresh-worlds");
    public ILocator Note              => Page.GetByTestId("world-note");

    /// <summary>The list row of the world with the given id.</summary>
    public ILocator Row(string worldId) => Page.Locator($"[data-testid=world-row][data-world-id='{worldId}']");

    public ILocator RowOnline(string worldId) => Row(worldId).GetByTestId("world-row-online");
    public ILocator RowVacant(string worldId) => Row(worldId).GetByTestId("world-row-vacant");
    public ILocator RowFull(string worldId)   => Row(worldId).GetByTestId("world-row-full");

    // The player's things at home, under the world list: the wardrobe, with what they wear and the clothes they hold, and their
    // inventory.
    public ILocator ThingsAtHome        => Page.GetByTestId("home-belongings");
    public ILocator OutfitAtHomePreview => ThingsAtHome.GetByTestId("wardrobe-preview");
    public ILocator WardrobeNoteAtHome  => ThingsAtHome.GetByTestId("wardrobe-note");
    public ILocator ItemsAtHome         => ThingsAtHome.GetByTestId("home-item");
    public ILocator ItemsAtHomeEmpty    => ThingsAtHome.GetByTestId("home-inventory-empty");

    /// <summary>
    /// The wardrobe's slot at home for <paramref name="slot"/> (<c>head</c>, <c>top</c>, <c>bottom</c>, <c>feet</c>).
    /// Its <c>data-item-id</c> is the item worn there.
    /// </summary>
    public ILocator OutfitSlotAtHome(string slot) => ThingsAtHome.Locator($"[data-testid='wardrobe-slot'][data-slot='{slot}']");

    /// <summary>A garment in the inventory at home, which the wardrobe at home offers to wear.</summary>
    public ILocator GarmentAtHome(string itemId) => ThingsAtHome.Locator($"[data-testid='wardrobe-garment'][data-item-id='{itemId}']");

    /// <summary>At home, wear the garment named <paramref name="displayName"/>, by tapping it among the clothes that the wardrobe offers.</summary>
    public Task WearAtHomeAsync(string displayName) =>
        ThingsAtHome.GetByRole(AriaRole.Button, new() { Name = $"Wear {displayName}", Exact = true }).ClickAsync();

    /// <summary>At home, take off the garment named <paramref name="displayName"/>, by tapping its slot in the wardrobe.</summary>
    public Task TakeOffAtHomeAsync(string displayName) =>
        ThingsAtHome.GetByRole(AriaRole.Button, new() { Name = $"Take off {displayName}", Exact = true }).ClickAsync();

    // The player's mail at home, between the world list and the things at home.
    public ILocator MailAtHome      => Page.GetByTestId("home-mail");
    public ILocator MailEmpty       => MailAtHome.GetByTestId("home-mail-empty");
    public ILocator MailToClaim     => MailAtHome.GetByTestId("home-mail-unclaimed");

    /// <summary>The mail at home titled <paramref name="title"/>.</summary>
    public ILocator Mail(string title) =>
        MailAtHome.GetByTestId("mail").Filter(new() { Has = Page.GetByTestId("mail-title").GetByText(title, new() { Exact = true }) });

    /// <summary>The attachments of a mail at home as the page shows them, such as <c>Carrot seeds × 3</c>.</summary>
    public static ILocator MailAttachments(ILocator mail) => mail.GetByTestId("mail-attachment-label");

    /// <summary>The slot of the item type <paramref name="itemId"/> in the inventory at home.</summary>
    public ILocator ItemAtHome(string itemId) => ThingsAtHome.Locator($"[data-testid='home-item'][data-item-id='{itemId}']");

    /// <summary>
    /// The inventory at home as the page shows it, in order: each slot's item type, and the slot's label that screen readers read,
    /// such as <c>carrot-seeds: Carrot seeds, 5</c>.
    /// </summary>
    public async Task<IReadOnlyList<string>> ItemsAtHomeShownAsync() =>
        await ItemsAtHome.EvaluateAllAsync<string[]>(
            "slots => slots.map(slot => slot.dataset.itemId + ': ' + slot.querySelector('[data-testid=home-item-label]').textContent)");

    /// <summary>
    /// Waits until the inventory at home shows exactly <paramref name="expected"/>, in that order, each with its name from the config and
    /// its count in full, and fails with what it showed if it doesn't within <paramref name="timeoutMs"/>.
    /// </summary>
    public async Task ExpectItemsAtHomeAsync(IReadOnlyList<(string Item, int Count)> expected, float timeoutMs = ServerTimeoutMs)
    {
        List<string> wanted   = expected.Select(entry => $"{entry.Item}: {E2EConfig.DisplayName(entry.Item)}, {entry.Count.ToString("N0", CultureInfo.InvariantCulture)}").ToList();
        DateTime     giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        while (true)
        {
            IReadOnlyList<string> shown = await ItemsAtHomeShownAsync();
            if (shown.SequenceEqual(wanted))
                return;
            if (DateTime.UtcNow > giveUpAt)
                Assert.Fail($"Timed out after {timeoutMs} ms waiting for the inventory at home to be [{string.Join("; ", wanted)}]. It was [{string.Join("; ", shown)}]");
            await Page.WaitForTimeoutAsync(100);
        }
    }

    /// <summary>
    /// Waits until what the character wears at home is what a new player starts wearing (<c>E2EConfig.StarterWorn</c>), as
    /// <see cref="ExpectOutfitAtHomeAsync"/> does.
    /// </summary>
    public Task ExpectStarterOutfitAtHomeAsync(float timeoutMs = ServerTimeoutMs) =>
        ExpectOutfitAtHomeAsync(E2EConfig.ClothingSlotsInOrder.Select(E2EConfig.StarterWorn).ToList(), timeoutMs);

    /// <summary>
    /// Waits until what the character wears at home is <paramref name="worn"/>, the item type worn in each slot from head to feet
    /// (<c>E2EConfig.ClothingSlotsInOrder</c>), or null where nothing is: each slot with that garment and its name, or empty, and the
    /// picture of the character drawn in those garments' art.
    /// </summary>
    public async Task ExpectOutfitAtHomeAsync(IReadOnlyList<string?> worn, float timeoutMs = ServerTimeoutMs)
    {
        for (int index = 0; index < worn.Count; index++)
        {
            ILocator slot = OutfitSlotAtHome(E2EConfig.ClothingSlotsInOrder[index]);
            await Expect(slot).ToHaveAttributeAsync("data-item-id", worn[index] ?? "", new() { Timeout = timeoutMs });
            if (worn[index] is string garment)
                await Expect(slot).ToContainTextAsync(E2EConfig.DisplayName(garment));
        }
        string drawn = OutfitKey(worn);
        await Expect(OutfitAtHomePreview).ToHaveAttributeAsync("data-drawn", drawn, new() { Timeout = timeoutMs });
        string wornNames = string.Join(", ", worn.OfType<string>().Select(E2EConfig.DisplayName));
        await Expect(OutfitAtHomePreview).ToHaveAccessibleNameAsync(wornNames.Length == 0 ? "Your character, in the plain gown" : $"Your character, wearing {wornNames}");
    }

    // The world the player is in.
    public ILocator WorldView   => Page.GetByTestId("world-view");
    public ILocator WorldName   => Page.GetByTestId("world-name");
    public ILocator WorldOnline => Page.GetByTestId("world-online");
    public ILocator LeaveButton => Page.GetByTestId("leave-world");

    /// <summary>The badge on the "Leave clearing" button that counts the unread mail at home.</summary>
    public ILocator LeaveButtonMailBadge => LeaveButton.GetByTestId("leave-world-mail");

    /// <summary>
    /// The world's map.
    /// The renderer publishes its camera on this element as data attributes.
    /// Each time the client pushes it new state, it also publishes what it draws, such as the characters and the destination marker
    /// (see <c>WorldMapView.razor</c>).
    /// </summary>
    public ILocator Map => Page.GetByTestId("world-map");

    /// <summary>
    /// One character on the map, as the renderer was last given it.
    /// <c>X</c> and <c>Y</c> are the tile that its feet are on, and the flags say how it is shown.
    /// <c>Outfit</c> is what it wears: each slot where a garment is worn, as <c>slot=art</c> with the art pack's ids, from head to feet,
    /// joined with <c>|</c> (see <see cref="OutfitKey"/>).
    /// </summary>
    public sealed record SeenCharacter(string Id, string Name, int X, int Y, bool Local, bool Away, bool Moving, string Outfit = "");

    /// <summary>
    /// Returns an outfit as <see cref="SeenCharacter.Outfit"/> and the wardrobe's picture (<c>data-drawn</c>) write it.
    /// <paramref name="worn"/> is the item type worn in each slot of <c>E2EConfig.ClothingSlotsInOrder</c>, or null where nothing is.
    /// </summary>
    public static string OutfitKey(IReadOnlyList<string?> worn) =>
        string.Join("|", E2EConfig.ClothingSlotsInOrder.Zip(worn).Where(slot => slot.Second != null).Select(slot => $"{slot.First}={E2EConfig.ClothingArt(slot.Second)}"));

    /// <summary>The characters on the map now, or none if the map hasn't been given any yet.</summary>
    public async Task<IReadOnlyList<SeenCharacter>> CharactersOnMapAsync()
    {
        if (await Map.CountAsync() == 0)
            return Array.Empty<SeenCharacter>();
        string? json = await Map.GetAttributeAsync("data-characters", new() { Timeout = ServerTimeoutMs });
        if (string.IsNullOrEmpty(json))
            return Array.Empty<SeenCharacter>();
        return JsonSerializer.Deserialize<List<SeenCharacter>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    /// <summary>
    /// Poll the characters on the map until <paramref name="condition"/> holds, and return them.
    /// On a timeout, the exception names <paramref name="what"/> and the characters last seen.
    /// </summary>
    public async Task<IReadOnlyList<SeenCharacter>> WaitForCharactersAsync(Func<IReadOnlyList<SeenCharacter>, bool> condition, string what, float timeoutMs = ServerTimeoutMs)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        IReadOnlyList<SeenCharacter> seen = Array.Empty<SeenCharacter>();
        while (true)
        {
            seen = await CharactersOnMapAsync();
            if (condition(seen))
                return seen;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for {what}. The map showed: [{string.Join(", ", seen)}]");
            await Page.WaitForTimeoutAsync(100);
        }
    }

    /// <summary>
    /// Wait until the map shows the named player exactly <paramref name="count"/> times (0 when they are gone), and return the
    /// characters.
    /// </summary>
    public Task<IReadOnlyList<SeenCharacter>> WaitForOnMapAsync(string playerName, int count = 1, float timeoutMs = ServerTimeoutMs) =>
        WaitForCharactersAsync(seen => seen.Count(c => c.Name == playerName) == count, $"{playerName} on the map {count} time(s)", timeoutMs);

    /// <summary>Wait until the map shows exactly <paramref name="count"/> characters, and return them.</summary>
    public Task<IReadOnlyList<SeenCharacter>> WaitForNumberOnMapAsync(int count, float timeoutMs = ServerTimeoutMs) =>
        WaitForCharactersAsync(seen => seen.Count == count, $"{count} character(s) on the map", timeoutMs);

    /// <summary>Wait until the named player's character is on the map, and return it.</summary>
    public async Task<SeenCharacter> OnMapAsync(string playerName) => (await WaitForOnMapAsync(playerName)).Single(c => c.Name == playerName);

    /// <summary>
    /// Tap the centre of <paramref name="tile"/>.
    /// The tap's position on the screen is worked out from the camera that the map publishes, so the camera must be at rest.
    /// This waits for the camera to finish easing, such as to the framing of a sheet that opened or closed
    /// (<see cref="WaitForCameraEasedAsync"/>).
    /// <para>
    /// The tile must be in view, and clear of the bars and buttons over the map.
    /// If a pill covers the tile for a moment, this waits for it to go (<see cref="WaitForMapUncoveredAtAsync"/>).
    /// The notes over the map let taps through, so they never count as covering a tile.
    /// </para>
    /// </summary>
    public async Task TapTileAsync(IntVector2 tile)
    {
        await Expect(Map).ToHaveAttributeAsync("data-ready", "true", new() { Timeout = ServerTimeoutMs });
        await WaitForCameraEasedAsync();
        LocatorBoundingBoxResult box = (await Map.BoundingBoxAsync())!;
        double centerX = await NumberAttributeAsync("data-center-x");
        double centerY = await NumberAttributeAsync("data-center-y");
        double tilePx  = await NumberAttributeAsync("data-tile-px");
        double screenX = box.X + box.Width / 2 + (tile.X + 0.5 - centerX) * tilePx;
        double screenY = box.Y + box.Height / 2 + (tile.Y + 0.5 - centerY) * tilePx;
        await WaitForMapUncoveredAtAsync(screenX, screenY, $"tile {tile.X},{tile.Y}");
        await Page.Mouse.ClickAsync((float)screenX, (float)screenY);
        await Expect(Map).ToHaveAttributeAsync("data-last-tap", $"{tile.X},{tile.Y}");
    }

    /// <summary>
    /// Wait until a tap at (<paramref name="screenX"/>, <paramref name="screenY"/>) would land on the map's canvas rather than
    /// on something over it, such as a pill that is about to go away.
    /// A tap that lands on the pill is lost, so without this wait the test would wait for a walk that was never asked for.
    /// On a timeout, the exception names what stayed in the way.
    /// </summary>
    async Task WaitForMapUncoveredAtAsync(double screenX, double screenY, string what)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(ServerTimeoutMs);
        while (true)
        {
            string? cover = await Page.EvaluateAsync<string?>(
                @"([x, y]) => {
                    const hit = document.elementFromPoint(x, y);
                    if (hit !== null && hit.dataset.testid === 'world-map-canvas')
                        return null;
                    return hit === null ? 'nothing' : (hit.closest('[data-testid]')?.dataset.testid ?? hit.className ?? hit.tagName);
                }",
                new[] { screenX, screenY });
            if (cover == null)
                return;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"The map at {what} stayed covered by '{cover}' for {ServerTimeoutMs} ms, so a tap there can't reach it.");
            await Page.WaitForTimeoutAsync(100);
        }
    }

    /// <summary>
    /// Wait until the camera has stopped easing (the map's <c>data-camera-easing</c> is "false").
    /// The camera eases in two cases:
    /// <list type="bullet">
    /// <item>to where a pan button sent it;</item>
    /// <item>to the framing for a sheet that opened, closed or changed size, even while it follows a character that stands still.</item>
    /// </list>
    /// The map sets the attribute as soon as the sheet changes, so it is already "true" by the time a test sees the sheet open or close.
    /// </summary>
    public Task WaitForCameraEasedAsync() =>
        Expect(Map).ToHaveAttributeAsync("data-camera-easing", "false", new() { Timeout = ServerTimeoutMs });

    /// <summary>
    /// Wait until the camera has come to rest, meaning that its centre reads the same twice in a row, 200 ms apart.
    /// A tap is aimed from the camera's position, so a tap aimed while the camera moves lands somewhere else.
    /// </summary>
    public async Task WaitForCameraAtRestAsync(float timeoutMs = ServerTimeoutMs)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        string? last = null;
        while (true)
        {
            string now = $"{await Map.GetAttributeAsync("data-center-x")},{await Map.GetAttributeAsync("data-center-y")}";
            if (now == last)
                return;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"The camera didn't come to rest within {timeoutMs} ms.");
            last = now;
            await Page.WaitForTimeoutAsync(200);
        }
    }

    /// <summary>
    /// Tap <paramref name="tile"/>, and wait until the player's character stands on it.
    /// This also waits for the camera, which follows the character, to come to rest there, so that the next tap lands where it is aimed.
    /// </summary>
    public async Task WalkToAsync(IntVector2 tile, float timeoutMs = ServerTimeoutMs)
    {
        await TapTileAsync(tile);
        await WaitForArrivalAsync(tile, timeoutMs);
    }

    /// <summary>
    /// Walk to <paramref name="to"/>, however far it is from where the player stands, along the layout's route
    /// (<see cref="E2EMap.Route"/>).
    /// The walk goes in hops.
    /// Each hop taps the farthest tile of the route that is in view and not covered by anything over the map, and waits to arrive there.
    /// A tile with a stack on it is never tapped, because a tap there can pick up the stack instead of walking to the tile.
    /// </summary>
    public async Task WalkFarAsync(E2EMap map, IntVector2 to, float timeoutMs = ServerTimeoutMs)
    {
        const int MaxHops = 20;
        for (int hop = 0; hop < MaxHops; hop++)
        {
            SeenCharacter me = (await WaitForCharactersAsync(seen => seen.Any(c => c.Local && !c.Moving), "the player standing still")).Single(c => c.Local);
            IntVector2 from = new IntVector2(me.X, me.Y);
            if (from == to)
                return;
            await WaitForCameraAtRestAsync();
            IntVector2 next = await FarthestTappableAsync(map.Route(from, to));
            await WalkToAsync(next, timeoutMs);
        }
        throw new TimeoutException($"The player didn't reach {to} in {MaxHops} walks.");
    }

    /// <summary>Walk to <paramref name="to"/> however far it is, in the layout of the world the player is in (see <see cref="WalkFarAsync(E2EMap, IntVector2, float)"/>).</summary>
    public async Task WalkFarAsync(IntVector2 to, float timeoutMs = ServerTimeoutMs) => await WalkFarAsync(await WorldMapAsync(), to, timeoutMs);

    /// <summary>The layout of the world the player is in.</summary>
    public async Task<E2EMap> WorldMapAsync() => await E2EConfig.MapOfWorldAsync(await CurrentWorldIdAsync());

    /// <summary>
    /// The allotment nearest the spawn point of the world the player is in (<see cref="E2EMap.NearestAllotment"/>).
    /// In a new world, it is vacant.
    /// </summary>
    public async Task<E2EAllotment> NearestAllotmentAsync() => (await WorldMapAsync()).NearestAllotment;

    /// <summary>
    /// Walk to the nearest allotment (<see cref="NearestAllotmentAsync"/>), and return it.
    /// The player ends up on its <see cref="E2EAllotment.Stand"/> tile, or, if <paramref name="beside"/> is true, on the open ground
    /// <see cref="E2EAllotment.Beside"/> it.
    /// </summary>
    public async Task<E2EAllotment> WalkToAllotmentAsync(bool beside = false)
    {
        E2EAllotment allotment = await NearestAllotmentAsync();
        await WalkFarAsync(allotment.Map, beside ? allotment.Beside : allotment.Stand);
        return allotment;
    }

    /// <summary>
    /// Walk onto the nearest allotment, buy it (<see cref="BuyAllotmentAsync"/>), close its sheet, and return the allotment.
    /// </summary>
    public async Task<E2EAllotment> BuyNearestAllotmentAsync()
    {
        E2EAllotment allotment = await WalkToAllotmentAsync();
        await BuyAllotmentAsync();
        await CloseAllotmentAsync();
        return allotment;
    }

    /// <summary>
    /// The farthest tile of <paramref name="route"/>, other than its first, that a tap can reach now.
    /// Such a tile is in view, clear of the bars and buttons over the map, and has no stack on it.
    /// </summary>
    async Task<IntVector2> FarthestTappableAsync(IReadOnlyList<IntVector2> route)
    {
        await Expect(Map).ToHaveAttributeAsync("data-ready", "true", new() { Timeout = ServerTimeoutMs });
        await WaitForCameraEasedAsync();
        HashSet<(int, int)> stacks = (await GroundItemsAsync()).Select(stack => (stack.X, stack.Y)).ToHashSet();
        LocatorBoundingBoxResult box = (await Map.BoundingBoxAsync())!;
        double centerX = await NumberAttributeAsync("data-center-x");
        double centerY = await NumberAttributeAsync("data-center-y");
        double tilePx  = await NumberAttributeAsync("data-tile-px");

        List<IntVector2> candidates = route.Skip(1).Reverse().Where(tile => !stacks.Contains((tile.X, tile.Y))).ToList();
        double[][] points = candidates.Select(tile => new[]
        {
            box.X + box.Width / 2 + (tile.X + 0.5 - centerX) * tilePx,
            box.Y + box.Height / 2 + (tile.Y + 0.5 - centerY) * tilePx,
        }).ToArray();
        // A point is tappable when it is at least a whole tile inside the map's edges, and the canvas is what it hits.
        bool[] tappable = await Page.EvaluateAsync<bool[]>(
            @"([points, box, margin]) => points.map(([x, y]) => {
                if (x < box.x + margin || x > box.x + box.width - margin || y < box.y + margin || y > box.y + box.height - margin)
                    return false;
                const hit = document.elementFromPoint(x, y);
                return hit !== null && hit.dataset.testid === 'world-map-canvas';
            })",
            new object[] { points, new { x = box.X, y = box.Y, width = box.Width, height = box.Height }, tilePx });
        for (int i = 0; i < candidates.Count; i++)
        {
            if (tappable[i])
                return candidates[i];
        }
        throw new InvalidOperationException($"No tile of the route [{string.Join(" ", route)}] is in view to tap.");
    }

    /// <summary>
    /// Wait until the player's character stands on <paramref name="tile"/>, and the camera that follows the character has come to
    /// rest there.
    /// </summary>
    public async Task WaitForArrivalAsync(IntVector2 tile, float timeoutMs = ServerTimeoutMs)
    {
        await WaitForCharactersAsync(seen => seen.Any(c => c.Local && !c.Moving && (c.X, c.Y) == (tile.X, tile.Y)), $"the player to arrive at {tile.X},{tile.Y}", timeoutMs);
        // Once the character gets there, it is drawn at the tile's centre, and then the camera that follows it comes to rest.
        // The camera doesn't always keep the character at the view's centre: it holds it off centre above an open sheet, or at the
        // map's edge. So this checks where the character is drawn, rather than the camera's centre.
        await Expect(Map).ToHaveAttributeAsync("data-local-x", (tile.X + 0.5).ToString("0.00", CultureInfo.InvariantCulture), new() { Timeout = timeoutMs });
        await Expect(Map).ToHaveAttributeAsync("data-local-y", (tile.Y + 0.5).ToString("0.00", CultureInfo.InvariantCulture), new() { Timeout = timeoutMs });
        await WaitForCameraAtRestAsync(timeoutMs);
    }

    /// <summary>
    /// Tap the icon of <paramref name="stack"/>, which must be the only stack on its tile.
    /// The icon is in the middle of the tile, except on the tile where the player's character stands still: there it is at the
    /// front right, beside the character (as <c>itemPlaces</c> in world-map.js lays them out).
    /// As with <see cref="TapTileAsync"/>, the camera must be at rest, and this waits for it to finish easing
    /// (<see cref="WaitForCameraEasedAsync"/>).
    /// </summary>
    public async Task TapStackAsync(SeenStack stack)
    {
        (double placeX, double placeY) = stack.Beside ? (0.8, 0.82) : (0.5, 0.5);
        await Expect(Map).ToHaveAttributeAsync("data-ready", "true", new() { Timeout = ServerTimeoutMs });
        await WaitForCameraEasedAsync();
        LocatorBoundingBoxResult box = (await Map.BoundingBoxAsync())!;
        double centerX = await NumberAttributeAsync("data-center-x");
        double centerY = await NumberAttributeAsync("data-center-y");
        double tilePx  = await NumberAttributeAsync("data-tile-px");
        double screenX = box.X + box.Width / 2 + (stack.X + placeX - centerX) * tilePx;
        double screenY = box.Y + box.Height / 2 + (stack.Y + placeY - centerY) * tilePx;
        await WaitForMapUncoveredAtAsync(screenX, screenY, $"the stack on {stack.X},{stack.Y}");
        await Page.Mouse.ClickAsync((float)screenX, (float)screenY);
        await Expect(Map).ToHaveAttributeAsync("data-last-tap", $"{stack.X},{stack.Y}");
    }

    // Items: the coins in the top bar, the context button and the inventory sheet.
    public ILocator Coins           => Page.GetByTestId("world-coins");
    public ILocator ContextAction   => Page.GetByTestId("context-action");
    public ILocator InventoryButton => Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true });
    public ILocator InventorySheet  => Page.GetByRole(AriaRole.Dialog, new() { Name = "Inventory", Exact = true });

    /// <summary>
    /// Waits until the top bar shows <paramref name="coins"/> coins: the coins in the player's inventory in the world's custody.
    /// The world view shows only once the player's character is in the world, which it is only while the world has the inventory in
    /// custody.
    /// </summary>
    public Task WaitForInventoryInCustodyAsync(int coins, float timeoutMs = ServerTimeoutMs)
        => Expect(Coins).ToHaveAccessibleNameAsync($"{coins} coins", new() { Timeout = timeoutMs });

    // The notes over the map, under its top bar (MapNotesView).
    // The notes of every source share one column and one live region, in the order they were shown, the newest last.
    // Each note has its source on data-note-source.

    /// <summary>The column of notes over the map, which is always on the page.</summary>
    public ILocator NoteColumn => Page.GetByTestId("map-notes");

    /// <summary>Every note up over the map, the oldest first.</summary>
    public ILocator NotesUp => Page.GetByTestId("map-note");

    /// <summary>The notes up from <paramref name="source"/>, the oldest first, so <c>.Last</c> is the newest.</summary>
    public ILocator NotesFrom(MapNoteSource source) =>
        Page.Locator($"[data-testid=map-note][data-note-source={MapNotes.SourceName(source)}]");

    /// <summary>
    /// The newest note up from the items source (<see cref="MapNoteSource.Items"/>).
    /// Besides the items HUD's own notes, this source carries the world view's notes about an allotment bought or sold, a harvest or a dig.
    /// </summary>
    public ILocator ItemNote => NotesFrom(MapNoteSource.Items).Last;

    /// <summary>
    /// One note over the map, as <see cref="WatchNotesAsync"/> saw it.
    /// <list type="bullet">
    /// <item><c>Source</c> is the note's source.</item>
    /// <item><c>Texts</c> are the texts that the note's element showed, in turn. A note whose text never changed has just one.</item>
    /// <item><c>WasUp</c> says whether the note was already up when the watch started.</item>
    /// <item><c>AddedAt</c> and <see cref="RemovedAt"/> are when the element was added to the page and taken off it, in milliseconds on
    /// the page's clock (<c>performance.now()</c>). <see cref="RemovedAt"/> is null while the note is still up.</item>
    /// </list>
    /// </summary>
    public sealed record SeenNote(string Source, IReadOnlyList<string> Texts, bool WasUp, double AddedAt, double? RemovedAt);

    /// <summary>
    /// What the notes over the map did since <see cref="WatchNotesAsync"/>: every note element seen, in the order it appeared.
    /// <c>SameColumn</c> says whether the notes column on the page is still the element that was watched.
    /// If the page replaced the column, the watch missed whatever happened in the new one.
    /// </summary>
    public sealed record NoteHistory(bool SameColumn, IReadOnlyList<SeenNote> Notes)
    {
        /// <summary>The notes seen from <paramref name="source"/>, in the order they appeared.</summary>
        public IEnumerable<SeenNote> From(MapNoteSource source) => Notes.Where(note => note.Source == MapNotes.SourceName(source));
    }

    /// <summary>
    /// Start watching the notes over the map, for <see cref="NoteHistoryAsync"/> to report.
    /// The watch records each note element as it is added to the page and taken off it, and each text it shows.
    /// The notes already up are recorded first.
    /// Calling this again starts a new watch, which forgets the old one.
    /// </summary>
    public Task WatchNotesAsync() =>
        Page.EvaluateAsync(@"() => {
            window.__noteWatch?.observer.disconnect();
            const column = document.querySelector('[data-testid=""map-notes""]');
            const watch  = { column, notes: [], started: false };
            watch.take = () => {
                const now = performance.now();
                const up  = Array.from(column.children).filter(element => element.dataset.testid === 'map-note');
                for (const element of up) {
                    let seen = watch.notes.find(note => note.element === element);
                    if (!seen) {
                        seen = { element, source: element.dataset.noteSource, texts: [], wasUp: !watch.started, addedAt: now, removedAt: null };
                        watch.notes.push(seen);
                    }
                    if (seen.texts[seen.texts.length - 1] !== element.textContent)
                        seen.texts.push(element.textContent);
                }
                for (const seen of watch.notes)
                    if (seen.removedAt === null && !up.includes(seen.element))
                        seen.removedAt = now;
            };
            watch.take();
            watch.started  = true;
            watch.observer = new MutationObserver(() => watch.take());
            watch.observer.observe(column, { subtree: true, childList: true, characterData: true });
            window.__noteWatch = watch;
        }");

    /// <summary>What the notes over the map did since <see cref="WatchNotesAsync"/>, up to now.</summary>
    public async Task<NoteHistory> NoteHistoryAsync()
    {
        string json = await Page.EvaluateAsync<string>(@"() => {
            const watch = window.__noteWatch;
            watch.observer.takeRecords();
            watch.take();
            return JSON.stringify({
                sameColumn: document.querySelector('[data-testid=""map-notes""]') === watch.column,
                notes: watch.notes.map(note => ({ source: note.source, texts: note.texts, wasUp: note.wasUp, addedAt: note.addedAt, removedAt: note.removedAt })),
            });
        }");
        return JsonSerializer.Deserialize<NoteHistory>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    // The wardrobe.
    public ILocator WardrobeButton  => Page.GetByRole(AriaRole.Button, new() { Name = "Wardrobe", Exact = true });
    public ILocator WardrobeSheet   => Page.GetByRole(AriaRole.Dialog, new() { Name = "Wardrobe", Exact = true });
    public ILocator WardrobePreview => Page.GetByTestId("wardrobe-preview");

    /// <summary>
    /// The wardrobe's slot for <paramref name="slot"/>, a slot id from the config such as <c>head</c>, while the sheet is open.
    /// Its <c>data-item-id</c> is the item worn there.
    /// </summary>
    public ILocator WardrobeSlot(string slot) => Page.Locator($"[data-testid='wardrobe-slot'][data-slot='{slot}']");

    /// <summary>A garment in the player's inventory, which the open wardrobe offers to wear.</summary>
    public ILocator WardrobeGarment(string itemId) => Page.Locator($"[data-testid='wardrobe-garment'][data-item-id='{itemId}']");

    /// <summary>Open the wardrobe sheet, if it isn't open.</summary>
    public async Task OpenWardrobeAsync()
    {
        if (await WardrobeSheet.CountAsync() == 0)
            await WardrobeButton.ClickAsync();
        await Expect(WardrobeSheet).ToBeVisibleAsync();
    }

    /// <summary>
    /// In the wardrobe, take off the garment named <paramref name="displayName"/>, which puts it in the inventory.
    /// Then close the wardrobe.
    /// </summary>
    public async Task TakeOffAsync(string displayName)
    {
        await OpenWardrobeAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = $"Take off {displayName}", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = $"Wear {displayName}", Exact = true })).ToBeVisibleAsync();
        await CloseWardrobeAsync();
    }

    /// <summary>Close the wardrobe sheet, if it is open.</summary>
    public async Task CloseWardrobeAsync()
    {
        if (await WardrobeSheet.CountAsync() > 0)
            await Page.GetByRole(AriaRole.Button, new() { Name = "Close wardrobe" }).ClickAsync();
        await Expect(WardrobeSheet).ToHaveCountAsync(0);
    }

    /// <summary>The inventory slot of the item type <paramref name="itemId"/>, while the sheet is open.</summary>
    public ILocator Slot(string itemId) => Page.Locator($"[data-testid='inventory-slot'][data-item-id='{itemId}']");

    /// <summary>Open the inventory sheet, if it isn't open.</summary>
    public async Task OpenInventoryAsync()
    {
        if (await InventorySheet.CountAsync() == 0)
            await InventoryButton.ClickAsync();
        await Expect(InventorySheet).ToBeVisibleAsync();
    }

    /// <summary>
    /// Open the inventory sheet from the keyboard, if it isn't open, by focusing the Inventory button and pressing Enter.
    /// This is for a test that uses the inventory while another sheet covers the bottom bar, such as the trade sheet.
    /// A tap can't reach the Inventory button under that sheet, but the keyboard can.
    /// The inventory then opens over the other sheet.
    /// </summary>
    public async Task OpenInventoryFromKeyboardAsync()
    {
        if (await InventorySheet.CountAsync() == 0)
        {
            await InventoryButton.FocusAsync();
            await Page.Keyboard.PressAsync("Enter");
        }
        await Expect(InventorySheet).ToBeVisibleAsync();
    }

    /// <summary>Close the inventory sheet, if it is open.</summary>
    public async Task CloseInventoryAsync()
    {
        if (await InventorySheet.CountAsync() > 0)
            await Page.GetByRole(AriaRole.Button, new() { Name = "Close inventory" }).ClickAsync();
        await Expect(InventorySheet).ToHaveCountAsync(0);
    }

    /// <summary>
    /// Drop <paramref name="count"/> of the item type <paramref name="itemId"/> from the inventory.
    /// If the player holds only one of the type, the sheet has no quantity to choose, so <paramref name="count"/> must be 1.
    /// </summary>
    public async Task DropAsync(string itemId, int count)
    {
        await OpenInventoryAsync();
        await Slot(itemId).ClickAsync();
        ILocator quantity = Page.GetByRole(AriaRole.Spinbutton, new() { Name = "How many to drop" });
        if (await quantity.CountAsync() > 0)
        {
            await quantity.FillAsync(count.ToString(CultureInfo.InvariantCulture));
            await quantity.PressAsync("Tab");
            await Page.GetByRole(AriaRole.Button, new() { Name = $"Drop {count}", Exact = true }).ClickAsync();
        }
        else
        {
            Assert.That(count, Is.EqualTo(1), "a single item has no quantity to choose");
            await Page.GetByRole(AriaRole.Button, new() { Name = "Drop", Exact = true }).ClickAsync();
        }
        await Expect(InventorySheet).ToHaveCountAsync(0);
    }

    /// <summary>
    /// One stack of items on the ground, as the map was last given it.
    /// Besides its id, tile, icon and count, it has:
    /// <list type="bullet">
    /// <item><c>Highlighted</c>: whether it is in reach and the player may pick it up;</item>
    /// <item><c>Beside</c>: whether it is drawn beside the player's own character;</item>
    /// <item><c>IconArt</c>: the art pack icon it is drawn with, or "" if it is drawn with its emoji.</item>
    /// </list>
    /// </summary>
    public sealed record SeenStack(string Id, int X, int Y, string Icon, int Count, bool Highlighted, bool Beside, string IconArt = "");

    /// <summary>The stacks on the map now, or none if the map hasn't been given any yet.</summary>
    public async Task<IReadOnlyList<SeenStack>> GroundItemsAsync()
    {
        if (await Map.CountAsync() == 0)
            return Array.Empty<SeenStack>();
        string? json = await Map.GetAttributeAsync("data-ground-items", new() { Timeout = ServerTimeoutMs });
        if (string.IsNullOrEmpty(json))
            return Array.Empty<SeenStack>();
        return JsonSerializer.Deserialize<List<SeenStack>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    /// <summary>Poll the stacks on the map until <paramref name="condition"/> holds, and return them.</summary>
    public async Task<IReadOnlyList<SeenStack>> WaitForGroundItemsAsync(Func<IReadOnlyList<SeenStack>, bool> condition, string what, float timeoutMs = ServerTimeoutMs)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        while (true)
        {
            IReadOnlyList<SeenStack> seen = await GroundItemsAsync();
            if (condition(seen))
                return seen;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for {what}. The map showed: [{string.Join(", ", seen)}]");
            await Page.WaitForTimeoutAsync(100);
        }
    }

    // The allotment in front of the player: the pill over the bottom bar, and the sheet it opens.
    public ILocator AllotmentAction  => Page.GetByTestId("allotment-action");
    public ILocator AllotmentSheet   => Page.GetByRole(AriaRole.Dialog, new() { NameRegex = new Regex("^Allotment ") });
    public ILocator AllotmentOwner   => Page.GetByTestId("allotment-owner");
    public ILocator AllotmentSize    => Page.GetByTestId("allotment-size");
    public ILocator BuyButton        => Page.GetByTestId("buy-allotment");
    public ILocator SellButton       => Page.GetByTestId("sell-allotment");
    public ILocator ConfirmSale      => Page.GetByTestId("confirm-sell");
    public ILocator CancelSale       => Page.GetByTestId("cancel-sell");
    public ILocator MyAllotmentButton => Page.GetByTestId("pan-allotment");

    /// <summary>Open the sheet of the allotment in front of the player, if it isn't open.</summary>
    public async Task OpenAllotmentAsync()
    {
        if (await AllotmentSheet.CountAsync() == 0)
            await AllotmentAction.ClickAsync();
        await Expect(AllotmentSheet).ToBeVisibleAsync();
    }

    /// <summary>Close the allotment sheet, if it is open.</summary>
    public async Task CloseAllotmentAsync()
    {
        if (await AllotmentSheet.CountAsync() > 0)
            await Page.GetByRole(AriaRole.Button, new() { Name = "Close allotment" }).ClickAsync();
        await Expect(AllotmentSheet).ToHaveCountAsync(0);
    }

    /// <summary>Buy the allotment in front of the player, and wait until the sheet says it is theirs.</summary>
    public async Task BuyAllotmentAsync()
    {
        await OpenAllotmentAsync();
        await BuyButton.ClickAsync();
        await Expect(AllotmentOwner).ToHaveTextAsync("You", new() { Timeout = ServerTimeoutMs });
    }

    /// <summary>One owned allotment as the map marks it: its label, its owner's name, whether it is the player's own, and where its sign stands.</summary>
    public sealed record SeenAllotmentOwner(string Label, string Owner, bool Mine, int? X, int? Y);

    /// <summary>The owned allotments the map marks now, or none if the map hasn't been given any yet.</summary>
    public async Task<IReadOnlyList<SeenAllotmentOwner>> AllotmentOwnersAsync()
    {
        if (await Map.CountAsync() == 0)
            return Array.Empty<SeenAllotmentOwner>();
        string? json = await Map.GetAttributeAsync("data-allotment-owners", new() { Timeout = ServerTimeoutMs });
        if (string.IsNullOrEmpty(json))
            return Array.Empty<SeenAllotmentOwner>();
        return JsonSerializer.Deserialize<List<SeenAllotmentOwner>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    /// <summary>Poll the owned allotments the map marks until <paramref name="condition"/> holds, and return them.</summary>
    public async Task<IReadOnlyList<SeenAllotmentOwner>> WaitForAllotmentOwnersAsync(Func<IReadOnlyList<SeenAllotmentOwner>, bool> condition, string what, float timeoutMs = ServerTimeoutMs)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        while (true)
        {
            IReadOnlyList<SeenAllotmentOwner> seen = await AllotmentOwnersAsync();
            if (condition(seen))
                return seen;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for {what}. The map showed: [{string.Join(", ", seen)}]");
            await Page.WaitForTimeoutAsync(100);
        }
    }

    // Farming: the harvest pill, the note of how long a crop has left, and the inventory's Plant action.
    public ILocator HarvestAction  => Page.GetByTestId("harvest-action");
    public ILocator CropStatus     => Page.GetByTestId("crop-status");
    public ILocator PlantButton    => Page.GetByTestId("plant-seed");
    public ILocator PlantHint      => Page.GetByTestId("plant-hint");
    public ILocator AllotmentCrops => Page.GetByTestId("allotment-crops");

    /// <summary>
    /// Plant one seed of the type <paramref name="itemId"/> from the inventory, on the tile that the client offers from where the
    /// player stands.
    /// The inventory sheet stays open afterwards, as it does after any planting.
    /// </summary>
    public async Task PlantAsync(string itemId)
    {
        await CloseAllotmentAsync();
        await OpenInventoryAsync();
        await Slot(itemId).ClickAsync();
        await PlantButton.ClickAsync();
    }

    /// <summary>
    /// One crop on the map, as the map was last given it: its tile and growth stage, and whether it is ripe, on the player's own
    /// allotment, and highlighted (in reach to harvest).
    /// <c>Art</c> is its art, and <c>Sprite</c> is the art pack sprite it is drawn with, or null while it is drawn with plain shapes.
    /// </summary>
    public sealed record SeenCrop(int X, int Y, int Stage, bool Ripe, bool Mine, bool Highlighted, string Art = "", string? Sprite = null);

    /// <summary>The crops on the map now, or none if the map hasn't been given any yet.</summary>
    public async Task<IReadOnlyList<SeenCrop>> CropsAsync()
    {
        if (await Map.CountAsync() == 0)
            return Array.Empty<SeenCrop>();
        string? json = await Map.GetAttributeAsync("data-crops", new() { Timeout = ServerTimeoutMs });
        if (string.IsNullOrEmpty(json))
            return Array.Empty<SeenCrop>();
        return JsonSerializer.Deserialize<List<SeenCrop>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    /// <summary>Poll the crops on the map until <paramref name="condition"/> holds, and return them.</summary>
    public async Task<IReadOnlyList<SeenCrop>> WaitForCropsAsync(Func<IReadOnlyList<SeenCrop>, bool> condition, string what, float timeoutMs = ServerTimeoutMs)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        while (true)
        {
            IReadOnlyList<SeenCrop> seen = await CropsAsync();
            if (condition(seen))
                return seen;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for {what}. The map showed: [{string.Join(", ", seen)}]");
            await Page.WaitForTimeoutAsync(100);
        }
    }

    /// <summary>
    /// One prop, as the map has it.
    /// <c>X</c> and <c>Y</c> are the top-left tile of its footprint, and <c>Width</c> and <c>Height</c> are its size in tiles.
    /// <c>Sprite</c> is the art pack sprite it is drawn with, or null while its tiles are drawn one by one.
    /// <c>Drawn</c> and <c>TilesDrawn</c> say how the last frame drew it: how many times its sprite was drawn, and how many of its
    /// tiles were drawn on their own.
    /// </summary>
    public sealed record SeenProp(int X, int Y, int Width, int Height, string Art, string? Sprite, int Drawn, int TilesDrawn);

    /// <summary>The props on the map now, or none if the map has no layout yet.</summary>
    public async Task<IReadOnlyList<SeenProp>> PropsAsync()
    {
        if (await Map.CountAsync() == 0)
            return Array.Empty<SeenProp>();
        string? json = await Map.GetAttributeAsync("data-props", new() { Timeout = ServerTimeoutMs });
        if (string.IsNullOrEmpty(json))
            return Array.Empty<SeenProp>();
        return JsonSerializer.Deserialize<List<SeenProp>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    /// <summary>Poll the props on the map until <paramref name="condition"/> holds, and return them.</summary>
    public async Task<IReadOnlyList<SeenProp>> WaitForPropsAsync(Func<IReadOnlyList<SeenProp>, bool> condition, string what, float timeoutMs = ServerTimeoutMs)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        while (true)
        {
            IReadOnlyList<SeenProp> seen = await PropsAsync();
            if (condition(seen))
                return seen;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for {what}. The map showed: [{string.Join(", ", seen)}]");
            await Page.WaitForTimeoutAsync(100);
        }
    }

    /// <summary>The player's own id, from their character on the map.</summary>
    public async Task<string> OwnIdAsync() => (await WaitForCharactersAsync(seen => seen.Any(c => c.Local), "the player's own character")).Single(c => c.Local).Id;

    async Task<double> NumberAttributeAsync(string name) =>
        double.Parse((await Map.GetAttributeAsync(name))!, CultureInfo.InvariantCulture);

    /// <summary>
    /// Open the client at <paramref name="url"/>, wait for the session's player and the game screen, and return the player's name.
    /// The name is read from the client's test state, because the page shows it only on the world list and in a world, and a page can
    /// open on a loading screen, such as the rejoin screen.
    /// </summary>
    public async Task<string> OpenAsync(string url)
    {
        await Page.GotoAsync(url);
        TestState state = await GamePageTest.ExpectTestStateAsync(Page, state => state.PlayerName != null && Regex.IsMatch(state.PlayerName, @"^Guest \d+$"),
            "a session with a new player", (int)ServerTimeoutMs);
        await Expect(Screen).ToBeVisibleAsync(new() { Timeout = ServerTimeoutMs });
        return state.PlayerName!;
    }

    // Changing the player's name, from the header on the world list.
    public ILocator ChangeNameButton => Page.GetByRole(AriaRole.Button, new() { Name = "Change name", Exact = true });
    public ILocator NameInput        => Page.GetByRole(AriaRole.Textbox, new() { Name = "Your name", Exact = true });
    public ILocator NameNote         => Page.GetByTestId("name-note");
    public ILocator NameSaveButton   => Page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });

    /// <summary>Open the name field, type <paramref name="typed"/> over the name there, and press Enter to save it.</summary>
    public async Task TypeNewNameAsync(string typed)
    {
        await ChangeNameButton.ClickAsync();
        await Expect(NameInput).ToBeFocusedAsync();
        await NameInput.FillAsync(typed);
        await NameInput.PressAsync("Enter");
    }

    /// <summary>Change the player's name to <paramref name="newName"/>, and wait until the header shows it.</summary>
    public async Task ChangeNameAsync(string newName)
    {
        await TypeNewNameAsync(newName);
        await Expect(NameInput).ToHaveCountAsync(0, new() { Timeout = ServerTimeoutMs });
        await Expect(Name).ToHaveTextAsync(newName);
    }

    /// <summary>The id of the world the player is in.</summary>
    public async Task<string> CurrentWorldIdAsync()
    {
        await Expect(WorldView).ToBeVisibleAsync(new() { Timeout = ServerTimeoutMs });
        return (await WorldView.GetAttributeAsync("data-world-id"))!;
    }

    /// <summary>Create a new world from the list, wait until the player is in it, and return its id.</summary>
    public async Task<string> CreateWorldAsync()
    {
        int entriesBefore = await EntriesAsync();
        await CreateWorldButton.ClickAsync();
        await WaitForEntryAfterAsync(entriesBefore);
        return await CurrentWorldIdAsync();
    }

    /// <summary>Refresh the list until it has the world's row, and return the row.</summary>
    public async Task<ILocator> FindRowAsync(string worldId)
    {
        await RefreshUntilAsync(async () => await Row(worldId).CountAsync() > 0);
        return Row(worldId);
    }

    /// <summary>
    /// Refresh the list until it has the world's row and the row can be pressed, and return the row.
    /// A full world's row can't be pressed, and the list can still show a world as full for a little while after a place there has
    /// come free, because the world's saved counts and the server's shared copy of the list are a few seconds behind.
    /// So every press of a row goes through here.
    /// </summary>
    public async Task<ILocator> FindEnabledRowAsync(string worldId)
    {
        ILocator row = Row(worldId);
        await RefreshUntilAsync(async () => await row.CountAsync() > 0 && await row.IsEnabledAsync());
        return row;
    }

    /// <summary>
    /// Refresh the list until it marks the world full, and return the row.
    /// This is for a test that expects a world to be full, because the list shows a world as full only a few seconds after it fills.
    /// </summary>
    public async Task<ILocator> FindFullRowAsync(string worldId)
    {
        await RefreshUntilAsync(async () => await RowFull(worldId).CountAsync() > 0);
        return Row(worldId);
    }

    /// <summary>
    /// Wait for the "rejoin" after a reload or a reconnect in the world with the given id.
    /// A new session always starts outside any world, so the client takes the player back into the world by itself, once the
    /// belongings that the world had in custody are back home.
    /// <para>
    /// <paramref name="entriesBefore"/> is the client's count of entries into a world before the new session
    /// (<see cref="TestState.WorldActivations"/>).
    /// After a reload it is 0, because the page starts afresh.
    /// After a reconnect, the world that the last session was in stays on screen between the sessions, so only a new entry shows that
    /// the rejoin has happened.
    /// </para>
    /// </summary>
    public async Task WaitForRejoinAsync(string worldId, int entriesBefore = 0)
    {
        await WaitForEntryAfterAsync(entriesBefore);
        await Expect(WorldView).ToHaveAttributeAsync("data-world-id", worldId, new() { Timeout = ServerTimeoutMs });
        await WaitForScreenAsync("World");
    }

    /// <summary>How many times the client has entered a world (<see cref="TestState.WorldActivations"/>), for <see cref="WaitForRejoinAsync"/>.</summary>
    public Task<int> WorldEntriesAsync() => EntriesAsync();

    /// <summary>
    /// Join the world with the given id from the list, and wait until the player is in it.
    /// A test whose world refuses the check-in at first waits longer (<paramref name="timeoutMs"/>), because the player is in only
    /// once the check-in is delivered again.
    /// </summary>
    public async Task JoinWorldAsync(string worldId, float timeoutMs = ServerTimeoutMs)
    {
        ILocator row = await FindEnabledRowAsync(worldId);
        int entriesBefore = await EntriesAsync();
        await row.ClickAsync();
        await WaitForEntryAfterAsync(entriesBefore, timeoutMs);
        await Expect(WorldView).ToHaveAttributeAsync("data-world-id", worldId, new() { Timeout = timeoutMs });
    }

    // The leaving view (LeavingView): the loading screen that the player sees outside any world while on the way out of a world or
    // into one.
    // That is while their belongings are on their way back from a world, while the client takes the player back into the world that
    // the last session ended in, and while the player is on the way into a world chosen on the home view.
    public ILocator LeavingView => Page.GetByTestId("leaving-view");
    public ILocator LeavingText => Page.GetByTestId("leaving-text");

    /// <summary>
    /// A script that records the screens the page shows, in order.
    /// The screen is the game screen's <c>data-screen</c>: <c>Home</c>, <c>Entering</c>, <c>World</c>, <c>Leaving</c> or
    /// <c>Rejoining</c>, or <c>none</c> while there is no game screen.
    /// Each entry is <c>screen|text</c>, where the text is what the leaving view shows, if anything.
    /// A new entry is recorded each time either part changes.
    /// This is a script rather than a method so that it can also be added before the page loads
    /// (<see cref="RecordScreensFromLoadAsync"/>).
    /// </summary>
    const string ScreenRecorder = @"(() => {
        window.__screensSeen = [];
        const note = () => {
            const screen = document.querySelector('[data-testid=""game-screen""]');
            const text   = document.querySelector('[data-testid=""leaving-text""]');
            const entry  = (screen ? screen.getAttribute('data-screen') : 'none') + '|' + (text ? text.textContent.trim() : '');
            const seen   = window.__screensSeen;
            if (seen.length === 0 || seen[seen.length - 1] !== entry)
                seen.push(entry);
        };
        note();
        new MutationObserver(note).observe(document, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ['data-screen'] });
    })()";

    /// <summary>Start recording the screens the page shows from now on (<see cref="ScreensSeenAsync"/>).</summary>
    public Task RecordScreensAsync() => Page.EvaluateAsync(ScreenRecorder);

    /// <summary>
    /// Record the screens that every page load shows from its start, starting with the next load (<see cref="ScreensSeenAsync"/>).
    /// </summary>
    public Task RecordScreensFromLoadAsync() => Page.AddInitScriptAsync(ScreenRecorder);

    /// <summary>The screens the page has shown since it started recording them, in order, as <c>screen|text</c>.</summary>
    public async Task<string[]> ScreensSeenAsync() => await Page.EvaluateAsync<string[]>("() => window.__screensSeen");

    /// <summary>
    /// Returns the screens in <paramref name="seen"/> (<see cref="ScreensSeenAsync"/>), in order, without the leaving view's text.
    /// A screen that stayed while only the text changed is listed once.
    /// A <c>none</c> entry, for a moment with no game screen, stays in the list, so that a test can see one it doesn't expect.
    /// </summary>
    public static List<string> ScreensOnly(IEnumerable<string> seen) => CollapseRepeats(seen.Select(entry => entry.Split('|')[0]));

    /// <summary>
    /// Returns the screens in <paramref name="seen"/> as <see cref="ScreensOnly"/> does, but without the <c>none</c> entries.
    /// A recording from the page's load (<see cref="RecordScreensFromLoadAsync"/>) starts with one, before the game screen is drawn.
    /// </summary>
    public static List<string> ScreensOnlyWithoutNone(IEnumerable<string> seen)
        => CollapseRepeats(seen.Select(entry => entry.Split('|')[0]).Where(screen => screen != "none"));

    static List<string> CollapseRepeats(IEnumerable<string> screens)
    {
        List<string> collapsed = new List<string>();
        foreach (string screen in screens)
        {
            if (collapsed.Count == 0 || collapsed[^1] != screen)
                collapsed.Add(screen);
        }
        return collapsed;
    }

    /// <summary>
    /// Wait until the page shows <paramref name="screen"/> (<c>data-screen</c>).
    /// This checks on every animation frame, so it also sees a screen that lasts only a moment.
    /// </summary>
    public Task WaitForScreenAsync(string screen, float timeoutMs = ServerTimeoutMs) =>
        Page.WaitForFunctionAsync("screen => document.querySelector('[data-testid=\"game-screen\"]')?.getAttribute('data-screen') === screen", screen,
            new() { Timeout = timeoutMs });

    /// <summary>Leave the current world and wait until the player is back on the world list.</summary>
    public async Task LeaveWorldAsync()
    {
        await LeaveButton.ClickAsync();
        await Expect(WorldListView).ToBeVisibleAsync(new() { Timeout = ServerTimeoutMs });
    }

    /// <summary>
    /// Press refresh until <paramref name="condition"/> holds.
    /// The list shows each world's saved player counts, which a world rewrites soon after players come and go: within a fraction of
    /// a second on the E2E harness's stack, and within a few seconds on a hand-started one.
    /// So a change in a count can take that long to show.
    /// </summary>
    public async Task RefreshUntilAsync(Func<Task<bool>> condition, float timeoutMs = 30000)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        while (true)
        {
            await Expect(RefreshButton).ToBeEnabledAsync(new() { Timeout = ServerTimeoutMs });
            if (await condition())
                return;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"The world list didn't get there within {timeoutMs} ms.");

            await Page.WaitForTimeoutAsync(300);
            await RefreshButton.ClickAsync();
        }
    }

    /// <summary>How many times the client has entered a world (<see cref="TestState.WorldActivations"/>).</summary>
    async Task<int> EntriesAsync() => (await GamePageTest.ExpectTestStateAsync(Page, _ => true, "a running client", (int)ServerTimeoutMs)).WorldActivations;

    /// <summary>
    /// Wait until the client has entered a world since the count was <paramref name="entriesBefore"/>, and shows it.
    /// The client counts the entry as soon as it has the world, and shows the world once the player's character is in it.
    /// </summary>
    async Task WaitForEntryAfterAsync(int entriesBefore, float timeoutMs = ServerTimeoutMs)
    {
        await GamePageTest.ExpectTestStateAsync(Page, state => state.WorldActivations != entriesBefore, "an entry into a world", (int)timeoutMs);
        await Expect(WorldView).ToBeVisibleAsync(new() { Timeout = timeoutMs });
    }
}
