using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for changing the player's name on the world list:
/// <list type="bullet">
/// <item>the header shows the new name, and the name survives a reload;</item>
/// <item>a rename by an operator in the LiveOps Dashboard shows in the header at once;</item>
/// <item>once the player joins a world, other players see the new name on the map and in the who's-here list;</item>
/// <item>the LiveOps Dashboard's admin API has the new name;</item>
/// <item>a name that the rules refuse says why, and changes nothing.</item>
/// </list>
/// The rules themselves are unit-tested (<c>PlayerNamesTests</c>).
/// Requires a running game server and web client: a hand-started pair, or the one run_e2e.py starts.
/// </summary>
[TestFixture]
public class PlayerNameTests : MultiplayerPageTest
{
    private static readonly string BaseUrl = ClientUrl();

    /// <summary>A name that no other test run is likely to use, so that a test can find its own player by it.</summary>
    private static string UniqueName(string first) => $"{first} {Random.Shared.Next(10_000, 100_000)}";

    [Test]
    public async Task ChangingTheName_ShowsItInTheHeader_AndItSurvivesAReload()
    {
        GamePlayer alice   = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        string     newName = UniqueName("Fern");

        // What was typed is trimmed.
        await alice.TypeNewNameAsync($"   {newName}  ");
        await Expect(alice.NameInput).ToHaveCountAsync(0, new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.Name).ToHaveTextAsync(newName);
        await Expect(alice.ChangeNameButton).ToBeFocusedAsync();

        await alice.Page.ReloadAsync();
        await Expect(alice.Name).ToHaveTextAsync(newName, new() { Timeout = GamePlayer.ServerTimeoutMs });
    }

    [Test]
    public async Task ARenameFromTheDashboard_ShowsOnTheHomeView_AtOnce()
    {
        GamePlayer alice   = FirstPlayer;
        string     oldName = await alice.OpenAsync(BaseUrl);
        await Expect(alice.WorldListView).ToBeVisibleAsync();
        await Expect(alice.Name).ToHaveTextAsync(oldName);
        string playerId = (await TestStateAsync(alice.Page))!.PlayerId!;

        string newName = UniqueName("Rowan");
        await AdminApi.RenamePlayerAsync(playerId, newName);

        // Once the client's model has the new name, the header shows it without a reload, and the field to change it offers it.
        await ExpectTestStateAsync(alice.Page, state => state.PlayerName == newName, "the new name in the client's model", (int)GamePlayer.ServerTimeoutMs);
        await Expect(alice.Name).ToHaveTextAsync(newName);
        await alice.ChangeNameButton.ClickAsync();
        await Expect(alice.NameInput).ToHaveValueAsync(newName);
    }

    [Test]
    public async Task ARenamedPlayer_IsSeenUnderTheNewName_InAWorld()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        // Both clients boot at the same time.
        Task<string> aliceOpening = alice.OpenAsync(BaseUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        await aliceOpening;
        string bobName = await bobOpening;

        string newName = UniqueName("Hazel");
        await alice.ChangeNameAsync(newName);

        string worldId = await bob.CreateWorldAsync();
        await alice.JoinWorldAsync(worldId);

        await bob.OnMapAsync(newName);
        // Check the who's-here list, in whatever order the world gives it.
        ILocator whoIsHere = bob.Page.GetByTestId("world-players").GetByRole(AriaRole.Listitem);
        await Expect(whoIsHere).ToHaveCountAsync(2);
        Assert.That((await whoIsHere.AllTextContentsAsync()).Select(text => text.Trim()), Is.EquivalentTo(new[] { $"{bobName} (you)", newName }));
        await alice.OnMapAsync(newName);

        // The LiveOps Dashboard shows the name from the player's model, and who is in the world from the world's.
        AdminApi.WorldDetails details = await AdminApi.GetWorldAsync(worldId);
        MapAdminApi.Character inWorld = details.Characters.Single(character => character.Name == newName);
        Assert.That(await AdminApi.GetPlayerNameAsync(inWorld.PlayerId), Is.EqualTo(newName));

        // The name can be changed on the world list only, so the world view has no button for it.
        await Expect(alice.ChangeNameButton).ToHaveCountAsync(0);
    }

    [Test]
    public async Task ARefusedName_SaysWhy_AndKeepsTheOldName()
    {
        GamePlayer alice   = FirstPlayer;
        string     oldName = await alice.OpenAsync(BaseUrl);

        await alice.TypeNewNameAsync("  A  ");
        await Expect(alice.NameNote).ToHaveTextAsync("A name needs at least 2 characters.");
        await Expect(alice.NameInput).ToHaveValueAsync("A");
        await Expect(alice.NameInput).ToBeFocusedAsync();

        await alice.NameInput.FillAsync(new string('x', 21));
        await alice.NameSaveButton.ClickAsync();
        await Expect(alice.NameNote).ToHaveTextAsync("A name can be at most 20 characters.");

        // Escape closes the field and leaves the name as it was.
        await alice.NameInput.PressAsync("Escape");
        await Expect(alice.NameInput).ToHaveCountAsync(0);
        await Expect(alice.Name).ToHaveTextAsync(oldName);
        await Expect(alice.ChangeNameButton).ToBeFocusedAsync();

        // Escape closes it from the buttons, too.
        await alice.ChangeNameButton.ClickAsync();
        await alice.NameSaveButton.FocusAsync();
        await alice.Page.Keyboard.PressAsync("Escape");
        await Expect(alice.NameInput).ToHaveCountAsync(0);

        // Cancel does the same, even after typing a name that would be valid.
        await alice.ChangeNameButton.ClickAsync();
        await Expect(alice.NameInput).ToHaveValueAsync(oldName);
        await alice.NameInput.FillAsync("Not Saved");
        await alice.Page.GetByRole(AriaRole.Button, new() { Name = "Cancel", Exact = true }).ClickAsync();
        await Expect(alice.Name).ToHaveTextAsync(oldName);

        await alice.Page.ReloadAsync();
        await Expect(alice.Name).ToHaveTextAsync(oldName, new() { Timeout = GamePlayer.ServerTimeoutMs });
    }
}
