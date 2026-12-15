using System.Text.RegularExpressions;
using System.Globalization;
using Microsoft.Playwright;
using WebClient.Components;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of owning "allotments", the plots of land in a world that players can buy, through the real server.
/// They cover:
/// <list type="bullet">
/// <item>buying a vacant allotment while standing next to it;</item>
/// <item>the map marking it for the owner and for another player, with the owner's name on it;</item>
/// <item>the world list pinning the owner's world;</item>
/// <item>the records of the purchase on the world's side and the player's side, as the admin API shows them;</item>
/// <item>selling the allotment after a confirmation;</item>
/// <item>a full world still letting an owner in.</item>
/// </list>
/// The tests read what the map marks from the map element's <c>data-allotment-owners</c> attribute
/// (<see cref="GamePlayer.AllotmentOwnersAsync"/>).
/// Requires a running game server and web client: a hand-started pair, or the one <c>run_e2e.py</c> starts.
/// <para>
/// The tiles come from the world's layout (<see cref="E2EMap"/>): the allotment nearest the spawn point, a tile of it, and the
/// open ground beside that tile.
/// The prices and the coins that a new player starts with are read from the config (<see cref="E2EConfig"/>).
/// </para>
/// </summary>
[TestFixture]
public class AllotmentsTests : MultiplayerPageTest
{
    private static readonly string BaseUrl       = ClientUrl();
    private static readonly string SmallLimitUrl = ClientUrl(query: "devPlayerLimit=2");

    static readonly int StarterCoins = E2EConfig.StarterCoins;
    static readonly int Price        = E2EConfig.Global.AllotmentPrice;
    static readonly int SalePrice    = E2EConfig.Global.AllotmentSalePrice;

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    /// <summary>
    /// Walks the player from the spawn point onto the nearest allotment, or onto the open ground beside it if
    /// <paramref name="beside"/> is set, and returns the allotment.
    /// </summary>
    static Task<E2EAllotment> WalkToAllotmentAsync(GamePlayer player, bool beside = false) => player.WalkToAllotmentAsync(beside);

    [Test]
    public async Task BuyingAVacantAllotment_MarksItOnTheMap_AndTheOtherPlayerSeesWhoOwnsIt()
    {
        GamePlayer alice     = FirstPlayer;
        GamePlayer bob       = await NewPlayerAsync();
        // The clients boot in parallel.
        Task<string> aliceOpening = alice.OpenAsync(BaseUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        string aliceName = await aliceOpening;
        await bobOpening;
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        await alice.WaitForNumberOnMapAsync(2);

        // Alice owns nothing yet, so there is no "My allotment" button.
        // She is away from the allotments, so no allotment is offered to her either.
        await Expect(alice.MyAllotmentButton).ToHaveCountAsync(0);
        await Expect(alice.AllotmentAction).ToHaveCountAsync(0);

        // Next to the allotment, Alice is offered it.
        // Its sheet says that it is vacant, how big it is and what it costs.
        E2EAllotment allotment = await WalkToAllotmentAsync(alice, beside: true);
        string label = allotment.Label;
        await Expect(alice.AllotmentAction).ToHaveAccessibleNameAsync($"Allotment {label}, for sale");
        await alice.OpenAllotmentAsync();
        await Expect(alice.AllotmentSheet).ToHaveAccessibleNameAsync($"Allotment {label}");
        await Expect(alice.AllotmentOwner).ToHaveTextAsync("Nobody: it's vacant");
        await Expect(alice.AllotmentSize).ToHaveTextAsync($"{allotment.NumTiles} tiles");
        await Expect(alice.BuyButton).ToHaveAccessibleNameAsync($"Buy for {Price} coins");

        await alice.BuyAllotmentAsync();

        await Expect(alice.ItemNote).ToHaveTextAsync($"Allotment {label} is yours!");
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins - Price} coins");
        await Expect(alice.SellButton).ToBeVisibleAsync();
        await Expect(alice.MyAllotmentButton).ToBeVisibleAsync();
        IReadOnlyList<GamePlayer.SeenAllotmentOwner> seenByAlice = await alice.WaitForAllotmentOwnersAsync(seen => seen.Count == 1, "Alice's allotment on her map");
        Assert.That(seenByAlice.Single(), Is.EqualTo(new GamePlayer.SeenAllotmentOwner(label, aliceName, true, allotment.SignTile.X, allotment.SignTile.Y)));

        // Bob sees it marked as someone else's, with Alice's name on it, and no "My allotment" button.
        IReadOnlyList<GamePlayer.SeenAllotmentOwner> seenByBob = await bob.WaitForAllotmentOwnersAsync(seen => seen.Count == 1, "Alice's allotment on Bob's map");
        Assert.That(seenByBob.Single(), Is.EqualTo(new GamePlayer.SeenAllotmentOwner(label, aliceName, false, allotment.SignTile.X, allotment.SignTile.Y)));
        await Expect(bob.MyAllotmentButton).ToHaveCountAsync(0);

        // When Bob is next to it, its sheet names Alice, and offers him nothing to buy.
        await WalkToAllotmentAsync(bob, beside: true);
        await Expect(bob.AllotmentAction).ToHaveAccessibleNameAsync($"Allotment {label}, {aliceName}'s");
        await bob.OpenAllotmentAsync();
        await Expect(bob.AllotmentOwner).ToHaveTextAsync(aliceName);
        await Expect(bob.BuyButton).ToHaveCountAsync(0);

        // The "My allotment" button pans Alice's view to her allotment.
        await alice.CloseAllotmentAsync();
        await alice.MyAllotmentButton.ClickAsync();
        await Expect(alice.Map).ToHaveAttributeAsync("data-following", "false");
        await Expect(alice.Map).ToHaveAttributeAsync("data-center-x", allotment.Middle.X.ToString("0.00", CultureInfo.InvariantCulture));

        // The world's record, as the admin API shows it, names Alice as the owner of this allotment, and of no other.
        string aliceId = await alice.OwnIdAsync();
        AdminApi.WorldDetails details = await AdminApi.GetWorldAsync(worldId);
        AdminApi.WorldAllotmentItem listed = details.Allotments.Single(a => a.Label == label);
        Assert.That((listed.OwnerId, listed.OwnerName, listed.NumTiles), Is.EqualTo((aliceId, aliceName, allotment.NumTiles)));
        Assert.That(details.Allotments.Count(a => a.OwnerId != null), Is.EqualTo(1));

        // Alice leaves. Her record of allotments, which the world had in custody while she was in it, comes home with the allotment in it.
        // On the world list, her world is marked as hers, and has one vacant allotment fewer.
        await alice.LeaveWorldAsync();
        Assert.That((await AdminApi.WaitForHomeAsync(aliceId, GamePlayer.ServerTimeoutMs)).Allotments, Is.EqualTo(new[] { new AdminApi.OwnedAllotment(worldId, label) }));
        // The first list after leaving already pins her world as hers (LeavingTests checks that).
        // The vacant count comes from the world's database row, which has it as of the world's last save, so the list is refreshed
        // until it shows the purchase.
        await Expect(alice.Row(worldId).GetByText("Yours", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        string vacant = $"{allotment.Map.AllotmentCount - 1} vacant";
        await alice.RefreshUntilAsync(async () => (await alice.RowVacant(worldId).TextContentAsync())?.Trim() == vacant);
    }

    [Test]
    public async Task TwoPlayersBuyingOneAllotment_OneGetsIt_AndTheOtherIsToldAndGetsTheirCoinsBack()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        // The clients boot in parallel.
        await Task.WhenAll(alice.OpenAsync(BaseUrl), bob.OpenAsync(BaseUrl));
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        await WalkToAllotmentAsync(alice, beside: true);
        await WalkToAllotmentAsync(bob, beside: true);
        await alice.OpenAllotmentAsync();
        await bob.OpenAllotmentAsync();

        // Both players press Buy at the same moment by the wall clock, which both pages share, so that neither client has heard of
        // the other's purchase yet.
        long at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1500;
        // Each page answers whether it found the Buy button to press.
        const string clickAt = "([selector, at]) => new Promise(resolve => setTimeout(() => { const button = document.querySelector(selector); button?.click(); resolve(button !== null); }, Math.max(0, at - Date.now())))";
        bool[] pressed = await Task.WhenAll(
            alice.Page.EvaluateAsync<bool>(clickAt, new object[] { "[data-testid=buy-allotment]", at }),
            bob.Page.EvaluateAsync<bool>(clickAt, new object[] { "[data-testid=buy-allotment]", at }));
        // A page whose timer fires late may already have heard of the other's purchase, and then it has no Buy button.
        // Then neither player is refused, so the test can't check the refusal, and it fails here.
        Assert.That(pressed, Is.All.True, "both pages pressed Buy (a page whose timer fired late had already heard of the other's purchase)");

        // Exactly one of them owns it.
        // The other one is told so, and gets the price back.
        await alice.WaitForAllotmentOwnersAsync(seen => seen.Count == 1, "the allotment to have an owner");
        GamePlayer.SeenAllotmentOwner owner = (await alice.AllotmentOwnersAsync()).Single();
        (GamePlayer winner, GamePlayer loser) = owner.Mine ? (alice, bob) : (bob, alice);
        await Expect(winner.AllotmentOwner).ToHaveTextAsync("You", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(loser.Coins).ToHaveAccessibleNameAsync($"{StarterCoins} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(winner.Coins).ToHaveAccessibleNameAsync($"{StarterCoins - Price} coins");
        await Expect(loser.AllotmentOwner).Not.ToHaveTextAsync("You");
        await loser.WaitForAllotmentOwnersAsync(seen => seen.Count == 1 && !seen[0].Mine, "the winner's allotment on the loser's map");
    }

    [Test]
    public async Task SellingAfterAConfirmation_MakesTheAllotmentVacant_AndPaysTheSalePrice()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        // The clients boot in parallel.
        await Task.WhenAll(alice.OpenAsync(BaseUrl), bob.OpenAsync(BaseUrl));
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        E2EAllotment allotment = await WalkToAllotmentAsync(alice);
        await alice.BuyAllotmentAsync();
        await bob.WaitForAllotmentOwnersAsync(seen => seen.Count == 1, "Alice's allotment on Bob's map");

        // The first time Alice is asked to confirm, she cancels, and nothing changes.
        await alice.SellButton.ClickAsync();
        await Expect(alice.Page.GetByTestId("sell-confirmation")).ToContainTextAsync($"for {SalePrice} coins");
        await alice.CancelSale.ClickAsync();
        await Expect(alice.SellButton).ToBeVisibleAsync();
        await Expect(alice.AllotmentOwner).ToHaveTextAsync("You");

        // The second time, she confirms.
        await alice.SellButton.ClickAsync();
        await alice.ConfirmSale.ClickAsync();

        await Expect(alice.ItemNote).ToHaveTextAsync($"You sold Allotment {allotment.Label} for {SalePrice} coins", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Coins).ToHaveAccessibleNameAsync($"{StarterCoins - Price + SalePrice} coins");
        await Expect(alice.AllotmentOwner).ToHaveTextAsync("Nobody: it's vacant");
        await Expect(alice.MyAllotmentButton).ToHaveCountAsync(0);
        await alice.WaitForAllotmentOwnersAsync(seen => seen.Count == 0, "no owned allotment on Alice's map");
        await bob.WaitForAllotmentOwnersAsync(seen => seen.Count == 0, "no owned allotment on Bob's map");

        string aliceId = await alice.OwnIdAsync();
        Assert.That((await AdminApi.GetWorldAsync(worldId)).Allotments.All(a => a.OwnerId == null), Is.True);
        await alice.CloseAllotmentAsync();
        await alice.LeaveWorldAsync();
        Assert.That((await AdminApi.WaitForHomeAsync(aliceId, GamePlayer.ServerTimeoutMs)).Allotments, Is.Empty, "her record of allotments comes home without it");
    }

    /// <summary>
    /// The notes that say an allotment was bought or sold hold still while they are up, even though the page renders again on every frame.
    /// <list type="bullet">
    /// <item>Each note keeps one element, which shows the note's text once and keeps it.</item>
    /// <item>The column of notes stays the same element.</item>
    /// <item>The note's pop-in plays out until the note is fully in view.</item>
    /// <item>The note is taken down no sooner than its time is up.</item>
    /// </list>
    /// </summary>
    [Test]
    public async Task TheNotesOfBuyingAndSelling_HoldStillWhileTheyAreUp()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();
        E2EAllotment allotment = await WalkToAllotmentAsync(alice);
        await alice.OpenAllotmentAsync();
        double duration = MapNotes.DurationOf(MapNoteSource.Items).TotalMilliseconds;

        async Task ExpectNoteHoldsStillAsync(string text)
        {
            await Expect(alice.ItemNote).ToHaveTextAsync(text, new() { Timeout = GamePlayer.ServerTimeoutMs });
            await Expect(alice.ItemNote).ToHaveCSSAsync("opacity", "1");
            // Wait a few more frames, on each of which the page renders again.
            await alice.Page.WaitForTimeoutAsync(300);
            GamePlayer.NoteHistory history = await alice.NoteHistoryAsync();
            GamePlayer.SeenNote[] seen = history.From(MapNoteSource.Items).ToArray();
            Assert.That(history.SameColumn, Is.True, "the column stayed the same element");
            Assert.That(seen.Select(note => note.Texts), Is.EqualTo(new[] { new[] { text } }), $"\"{text}\" showed once, in one element that kept it");
            // The note may have been taken down by now, but not before its time was up.
            Assert.That(seen[0].RemovedAt, Is.Null.Or.AtLeast(seen[0].AddedAt + duration - 100), $"\"{text}\" stayed up until its time was up");
            await Expect(alice.NotesFrom(MapNoteSource.Items)).ToHaveCountAsync(0, new() { Timeout = 5000 });
        }

        await alice.WatchNotesAsync();
        await alice.BuyButton.ClickAsync();
        await ExpectNoteHoldsStillAsync($"Allotment {allotment.Label} is yours!");

        await alice.WatchNotesAsync();
        await alice.SellButton.ClickAsync();
        await alice.ConfirmSale.ClickAsync();
        await ExpectNoteHoldsStillAsync($"You sold Allotment {allotment.Label} for {SalePrice} coins");
    }

    /// <summary>
    /// The admin API asks a world that has stopped for its details, which starts the world from its last save, allotment owners
    /// included.
    /// </summary>
    [Test]
    public async Task TheAdminApi_StartsAStoppedWorld_AndShowsItsOwner()
    {
        GamePlayer alice     = FirstPlayer;
        string     aliceName = await alice.OpenAsync(BaseUrl);
        string     worldId = await alice.CreateWorldAsync();
        E2EAllotment bought = await WalkToAllotmentAsync(alice);
        await alice.BuyAllotmentAsync();
        await alice.CloseAllotmentAsync();
        string aliceId = await alice.OwnIdAsync();
        await alice.LeaveWorldAsync();

        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while ((await AdminApi.GetWorldsAsync()).Single(world => world.WorldId == worldId).IsRunning)
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(deadline), "The world didn't stop after its last player left.");
            await Task.Delay(500);
        }

        AdminApi.WorldDetails details = await AdminApi.GetWorldAsync(worldId);
        AdminApi.WorldAllotmentItem allotment = details.Allotments.Single(a => a.Label == bought.Label);
        Assert.That((allotment.OwnerId, allotment.OwnerName), Is.EqualTo((aliceId, aliceName)));
        Assert.That(details.Allotments.Count(a => a.OwnerId != null), Is.EqualTo(1));
        Assert.That(details.Characters, Is.Empty, "nobody is in it");
    }

    /// <summary>
    /// Takes screenshots at phone size and attaches them to the test's results, for a person to look at.
    /// They show the buy sheet of a vacant allotment, the owner's view of their allotment, another player's view of it, and the sale's
    /// confirmation.
    /// </summary>
    [Test]
    public async Task Screenshots_OfBuyingAndOwning()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        // The clients boot in parallel.
        await Task.WhenAll(alice.OpenAsync(BaseUrl), bob.OpenAsync(BaseUrl));
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        await Expect(alice.Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await WalkToAllotmentAsync(alice, beside: true);
        await WalkToAllotmentAsync(bob, beside: true);

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        async Task ShotAsync(GamePlayer player, string name, string description)
        {
            await player.Page.WaitForTimeoutAsync(500);
            string path = Path.Combine(directory, name);
            await player.Page.ScreenshotAsync(new() { Path = path });
            TestContext.AddTestAttachment(path, description);
        }

        await ShotAsync(alice, "allotment-vacant-pill.png", "Alice next to a vacant allotment");
        await alice.OpenAllotmentAsync();
        await ShotAsync(alice, "allotment-buy-sheet.png", "The buy sheet of a vacant allotment");
        await alice.BuyAllotmentAsync();
        await alice.CloseAllotmentAsync();
        await bob.WaitForAllotmentOwnersAsync(seen => seen.Count == 1, "Alice's allotment on Bob's map");
        await ShotAsync(alice, "allotment-owned-by-me.png", "Alice's view of her own allotment");
        await ShotAsync(bob, "allotment-owned-by-other.png", "Bob's view of Alice's allotment");
        await alice.MyAllotmentButton.ClickAsync();
        await ShotAsync(alice, "allotment-panned-to-mine.png", "Alice's view panned to her allotment, its sign in view");
        await alice.OpenAllotmentAsync();
        await alice.SellButton.ClickAsync();
        await ShotAsync(alice, "allotment-sell-confirmation.png", "The sale's confirmation");
    }

    /// <summary>
    /// A world keeps room for every allotment owner, so an owner gets into the world even when its "visitor room" is full.
    /// The visitor room is what is left of the world's player limit after the owners' places.
    /// Here the limit is two and one allotment is owned, so there is room for one visitor: Bob gets in, and Carol is turned away.
    /// </summary>
    [Test]
    public async Task AFullWorld_TurnsAVisitorAway_ButLetsAnOwnerIn()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        GamePlayer carol = await NewPlayerAsync();
        // The clients boot in parallel.
        await Task.WhenAll(alice.OpenAsync(SmallLimitUrl), bob.OpenAsync(BaseUrl), carol.OpenAsync(BaseUrl));
        string worldId = await alice.CreateWorldAsync();
        await WalkToAllotmentAsync(alice);
        await alice.BuyAllotmentAsync();
        await alice.CloseAllotmentAsync();
        await alice.LeaveWorldAsync();

        // Carol's list is fetched while there is still visitor room, so her row still offers the world after Bob takes the last
        // place.
        // A list fetched later could already show the world as full, and a full row can't be pressed.
        ILocator carolsRow = await carol.FindEnabledRowAsync(worldId);
        await bob.JoinWorldAsync(worldId);
        await carolsRow.ClickAsync();
        await Expect(carol.Note).ToHaveTextAsync(new Regex("This clearing is full"), new() { Timeout = GamePlayer.ServerTimeoutMs });

        // Once the world has saved Bob's arrival, Carol's list shows the world as full, and doesn't offer it.
        await Expect(await carol.FindFullRowAsync(worldId)).ToBeDisabledAsync();

        await alice.JoinWorldAsync(worldId);
        await alice.WaitForNumberOnMapAsync(2);
        await Expect(alice.MyAllotmentButton).ToBeVisibleAsync();
    }
}
