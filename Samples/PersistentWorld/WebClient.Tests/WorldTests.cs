using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for worlds:
/// <list type="bullet">
/// <item>creating a world, finding it on the world list, and joining it from there;</item>
/// <item>seeing who else is there on the map;</item>
/// <item>leaving, and being taken back in after a reload;</item>
/// <item>a full world turning players away.</item>
/// </list>
/// Each world is a multiplayer entity on the server that the browser client follows, so these are also the tests that a multiplayer
/// entity works in the browser build of the client.
/// Requires a running game server and web client: a hand-started pair, or the one run_e2e.py starts.
/// <para>
/// The tests that need a full world create one with a player limit of two.
/// The development-only create takes a limit for the new world alone, and the client passes the page's <c>devPlayerLimit</c> query
/// parameter to it, so these tests don't change any other world's limit.
/// </para>
/// </summary>
[TestFixture]
public class WorldTests : MultiplayerPageTest
{
    private static readonly string BaseUrl       = ClientUrl();
    private static readonly string SmallLimitUrl = ClientUrl(query: "devPlayerLimit=2");

    /// <summary>The most players a world admits. The top bar and the list show the number of players out of this.</summary>
    static readonly int PlayerLimit = E2EConfig.Global.MaxPlayersPerWorld;

    [Test]
    public async Task CreatingAWorld_GivesItAGeneratedName_AndPutsTheCreatorInIt()
    {
        GamePlayer alice     = FirstPlayer;
        string     aliceName = await alice.OpenAsync(BaseUrl);

        string worldId = await alice.CreateWorldAsync();

        Assert.That(worldId, Does.Match(@"^World:\w+$"));
        await Expect(alice.WorldName).ToHaveTextAsync(new Regex(@"^[A-Z][a-z]+( \d+)?$"));
        await Expect(alice.WorldOnline).ToHaveTextAsync($"1 / {PlayerLimit}");
        IReadOnlyList<GamePlayer.SeenCharacter> seen = await alice.WaitForNumberOnMapAsync(1);
        Assert.That(seen.Single().Name, Is.EqualTo(aliceName));
        Assert.That(seen.Single().Local, Is.True);
    }

    [Test]
    public async Task TheList_ShowsACreatedWorld_WithItsCounts()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        // Both clients boot at the same time.
        await Task.WhenAll(alice.OpenAsync(BaseUrl), bob.OpenAsync(BaseUrl));

        string worldId   = await alice.CreateWorldAsync();
        string worldName = (await alice.WorldName.TextContentAsync())!.Trim();

        // The world saves its row a few seconds after Alice arrives, so the list's count can take a refresh or two to show her.
        await bob.FindRowAsync(worldId);
        await bob.RefreshUntilAsync(async () => (await bob.RowOnline(worldId).TextContentAsync())?.Trim() == $"1 / {PlayerLimit}");

        await Expect(bob.Row(worldId).GetByTestId("world-row-name")).ToHaveTextAsync(worldName);
        await Expect(bob.RowVacant(worldId)).ToHaveTextAsync($"{(await E2EConfig.MapOfWorldAsync(worldId)).AllotmentCount} vacant");
        await Expect(bob.RowFull(worldId)).ToHaveCountAsync(0);
        await Expect(bob.Row(worldId)).ToBeEnabledAsync();
    }

    [Test]
    public async Task SecondPlayer_JoinsFromTheList_AndBothSeeEachOther()
    {
        GamePlayer alice     = FirstPlayer;
        GamePlayer bob       = await NewPlayerAsync();
        // Both clients boot at the same time.
        Task<string> aliceOpening = alice.OpenAsync(BaseUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        string aliceName = await aliceOpening;
        string bobName = await bobOpening;

        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);

        await Expect(bob.WorldName).ToHaveTextAsync((await alice.WorldName.TextContentAsync())!);
        await bob.WaitForOnMapAsync(aliceName);
        await bob.WaitForOnMapAsync(bobName);
        await alice.WaitForOnMapAsync(bobName);
        await alice.WaitForNumberOnMapAsync(2);
        await Expect(alice.WorldOnline).ToHaveTextAsync($"2 / {PlayerLimit}");
    }

    [Test]
    public async Task Leaving_ReturnsToTheList_AndTakesThePlayerOffTheOthersMap()
    {
        GamePlayer alice     = FirstPlayer;
        GamePlayer bob       = await NewPlayerAsync();
        // Both clients boot at the same time.
        Task<string> aliceOpening = alice.OpenAsync(BaseUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        string aliceName = await aliceOpening;
        string bobName = await bobOpening;

        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        await alice.WaitForOnMapAsync(bobName);

        await bob.LeaveWorldAsync();

        await Expect(bob.WorldView).ToHaveCountAsync(0);
        await Expect(bob.Map).ToHaveCountAsync(0);
        await bob.FindRowAsync(worldId);
        await alice.WaitForOnMapAsync(bobName, count: 0);
        await alice.WaitForOnMapAsync(aliceName);
        await Expect(alice.WorldOnline).ToHaveTextAsync($"1 / {PlayerLimit}");
    }

    [Test]
    public async Task ClosingTheClient_ShowsThePlayerAwayOnTheMap_ThenRemovesThem()
    {
        GamePlayer alice     = FirstPlayer;
        GamePlayer bob       = await NewPlayerAsync();
        // Both clients boot at the same time.
        Task<string> aliceOpening = alice.OpenAsync(BaseUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        string aliceName = await aliceOpening;
        string bobName = await bobOpening;

        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        Assert.That((await alice.OnMapAsync(bobName)).Away, Is.False);

        await bob.Page.CloseAsync();

        // The server keeps a session whose connection is lost for a while, so that the client can resume it.
        // That while is Session:SessionLingerDuration: a minute by default, and a second on the E2E harness's stack.
        // Meanwhile, the player is still in the world but away, and it leaves when the session ends.
        IReadOnlyList<GamePlayer.SeenCharacter> seen = await alice.WaitForCharactersAsync(
            characters => characters.Any(c => c.Name == bobName && c.Away), $"{bobName} away");
        Assert.That(seen.Single(c => c.Name == aliceName).Away, Is.False);
        await alice.WaitForOnMapAsync(bobName, count: 0, timeoutMs: ServerUnderTest.SessionEndTimeoutMs);
    }

    /// <summary>
    /// Reloading starts a new session for the same player while the old session is still in the world.
    /// Every session starts outside any world, and the client takes the player back into the world that the last session ended in.
    /// The player sees the rejoin state, never the home view, while the world gives the belongings back and the join goes out, and
    /// then the world.
    /// <para>
    /// A player has one session actor, which the new session replaces.
    /// So the old session ends, and the world gives the belongings back, before the player goes back in, and the player is listed
    /// once afterwards.
    /// The opposite order, where the world notices the old session's end after the new session has entered, is covered by the unit
    /// tests of <c>WorldAdmissions</c>.
    /// </para>
    /// </summary>
    [Test]
    public async Task Reloading_TakesThePlayerBackIntoTheWorld_ListedOnce()
    {
        GamePlayer alice      = FirstPlayer;
        GamePlayer bob        = await NewPlayerAsync();
        // Both clients boot at the same time.
        Task<string> aliceOpening = alice.OpenAsync(BaseUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        string aliceName = await aliceOpening;
        string bobName = await bobOpening;
        string     worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);

        // The same browser context keeps the player's credentials, so reloading reconnects the same player.
        await alice.RecordScreensFromLoadAsync();
        await alice.OpenAsync(BaseUrl);

        await alice.WaitForRejoinAsync(worldId);
        string[] screens = (await alice.ScreensSeenAsync()).Select(entry => entry.Split('|')[0]).Where(screen => screen != "none").Distinct().ToArray();
        Assert.That(screens, Is.EqualTo(new[] { "Rejoining", "World" }));
        await alice.WaitForOnMapAsync(aliceName);
        await alice.WaitForOnMapAsync(bobName);
        await bob.WaitForOnMapAsync(aliceName);

        // Give the end of the replaced session time to reach the world, and then check that it took nobody out.
        await bob.Page.WaitForTimeoutAsync(5000);
        IReadOnlyList<GamePlayer.SeenCharacter> seen = await bob.CharactersOnMapAsync();
        Assert.That(seen.Select(c => c.Name), Is.EquivalentTo(new[] { aliceName, bobName }));
    }

    [Test]
    public async Task Reloading_InAFullWorld_TakesThePlayerBackIn()
    {
        // Two players fill a world with a limit of two.
        // The player who reloads leaves their place as their old session ends, and the rejoin takes the place again.
        GamePlayer alice      = FirstPlayer;
        GamePlayer bob        = await NewPlayerAsync();
        // Both clients boot at the same time.
        Task<string> aliceOpening = alice.OpenAsync(SmallLimitUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        await aliceOpening;
        string bobName = await bobOpening;
        string     worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);

        await bob.OpenAsync(BaseUrl);
        await bob.WaitForRejoinAsync(worldId);

        await Expect(bob.Note).ToHaveCountAsync(0);
        await alice.WaitForOnMapAsync(bobName);
    }

    [Test]
    public async Task LeavingAndRejoining_ListsThePlayerOnce()
    {
        GamePlayer alice      = FirstPlayer;
        GamePlayer bob        = await NewPlayerAsync();
        // Both clients boot at the same time.
        Task<string> aliceOpening = alice.OpenAsync(BaseUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        await aliceOpening;
        string bobName = await bobOpening;
        string     worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);

        await bob.LeaveWorldAsync();
        await alice.WaitForOnMapAsync(bobName, count: 0);
        await bob.JoinWorldAsync(worldId);

        await alice.WaitForOnMapAsync(bobName);
        await bob.WaitForNumberOnMapAsync(2);
    }

    [Test]
    public async Task JoiningAnotherWorld_MovesThePlayer()
    {
        GamePlayer alice         = FirstPlayer;
        GamePlayer bob           = await NewPlayerAsync();
        // Both clients boot at the same time.
        Task<string> aliceOpening = alice.OpenAsync(BaseUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        await aliceOpening;
        string bobName = await bobOpening;
        string     aliceWorld = await alice.CreateWorldAsync();
        string     bobWorld   = await bob.CreateWorldAsync();
        await bob.LeaveWorldAsync();

        await bob.JoinWorldAsync(aliceWorld);
        await alice.WaitForOnMapAsync(bobName);

        await bob.LeaveWorldAsync();
        await bob.JoinWorldAsync(bobWorld);
        await alice.WaitForOnMapAsync(bobName, count: 0);
        await bob.WaitForNumberOnMapAsync(1);
    }

    [Test]
    public async Task AFullWorld_RefusesAJoin_WithANote_AndIsMarkedFull()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        GamePlayer carol = await NewPlayerAsync();
        // The clients boot at the same time.
        await Task.WhenAll(alice.OpenAsync(SmallLimitUrl), bob.OpenAsync(BaseUrl), carol.OpenAsync(BaseUrl));
        string worldId = await alice.CreateWorldAsync();

        // Carol's list is fetched while there is still room, so her row still offers the world when Bob
        // takes the last place.
        ILocator carolsRow = await carol.FindEnabledRowAsync(worldId);
        await bob.JoinWorldAsync(worldId);

        await carolsRow.ClickAsync();

        await Expect(carol.Note).ToHaveTextAsync(new Regex("This clearing is full"), new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(carol.WorldView).ToHaveCountAsync(0);
        await Expect(carol.WorldListView).ToBeVisibleAsync();

        // Once the world has saved Bob's arrival, the list says that the world is full, and doesn't offer it.
        ILocator fullRow = await carol.FindFullRowAsync(worldId);
        await Expect(carol.RowOnline(worldId)).ToHaveTextAsync("2 / 2");
        await Expect(fullRow).ToBeDisabledAsync();
    }
}
