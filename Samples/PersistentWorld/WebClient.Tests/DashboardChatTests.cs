using System.Text.RegularExpressions;
using Metaplay.Core.Math;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests of the chat card on a world's dashboard page (<c>Backend/Dashboard/src/views/WorldChatCard.vue</c>).
/// <list type="bullet">
/// <item>What a player says appears as they say it, without a reload, under their name, which links to their player page.</item>
/// <item>The line that the world adds when a treasure is found appears too, with no sender.</item>
/// </list>
/// The player is in the web client, in a phone-sized page of the test's own, and the dashboard is in a desktop-sized browser
/// context of its own.
/// The tests are skipped without a dashboard build, as <see cref="DashboardWorldsTests"/> are.
/// </summary>
[TestFixture]
public class DashboardChatTests : MultiplayerPageTest
{
    [OneTimeSetUp]
    public static Task VerifyDashboardUnderTestIsThisBuild() => DashboardUnderTest.VerifyIsThisBuildAsync(AdminApi.Origin);

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize = new ViewportSize { Width = 390, Height = 844 },
    };

    [Test]
    public async Task TheChatCard_ShowsEachMessageAsItComes_WithWhoSaidIt_AndTheWorldsOwnLinesWithNoSender()
    {
        // Alice gets a shovel (the config's ShovelItem) from the development hook ?grant=, so that she can dig up a treasure.
        GamePlayer alice     = FirstPlayer;
        string     aliceName = await alice.OpenAsync(ClientUrl(query: $"grant={E2EConfig.Shovel}:1"));
        string     worldId   = await alice.CreateWorldAsync();
        string     aliceId   = await alice.OwnIdAsync();

        IBrowserContext dashboardContext = await Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1600, Height = 1100 } });
        try
        {
            IPage dashboard = await dashboardContext.NewPageAsync();
            await dashboard.GotoAsync($"{AdminApi.Origin}/worlds/{worldId}");

            ILocator card     = dashboard.GetByTestId("world-chat");
            ILocator messages = card.GetByTestId("world-chat-message");
            await Expect(card.GetByTestId("world-chat-empty")).ToHaveTextAsync("No messages since the world started.", new() { Timeout = DashboardPage.TimeoutMs });
            await Expect(card.GetByTestId("world-chat-note")).ToContainTextAsync($"Only the last {E2EConfig.Global.ChatRecentMessages} messages");

            // What Alice says appears without a reload, under her name, which links to her player page.
            await alice.SayAsync("Hello from the meadow!");
            await Expect(messages).ToHaveCountAsync(1, new() { Timeout = DashboardPage.TimeoutMs });
            ILocator first = messages.First;
            await Expect(first.GetByTestId("world-chat-text")).ToHaveTextAsync("Hello from the meadow!");
            await Expect(first.GetByTestId("world-chat-sender")).ToHaveTextAsync(aliceName);
            await Expect(first.GetByRole(AriaRole.Link, new() { Name = aliceName })).ToHaveAttributeAsync("href", $"/players/{aliceId}");
            await Expect(first.GetByTestId("world-chat-time")).ToHaveTextAsync(new Regex(@"^\d\d:\d\d:\d\d$"));
            await Expect(first).Not.ToHaveAttributeAsync("data-system", "true");

            // An operator buries a treasure next to Alice, and she digs it up.
            // The world's line that says so comes last, with no sender.
            await alice.CloseChatAsync();
            GamePlayer.SeenCharacter  me       = await alice.OnMapAsync(aliceName);
            TreasureAdminApi.Treasure treasure = await TreasureAdminApi.BuryAsync(worldId, new TreasureAdminApi.Tile(me.X, me.Y));
            await alice.WalkFarAsync(new IntVector2(treasure.Tile!.X, treasure.Tile.Y));
            ILocator dig = alice.Page.GetByTestId("dig-button");
            await Expect(dig).ToHaveAttributeAsync("data-state", "ready", new() { Timeout = GamePlayer.ServerTimeoutMs });
            await dig.ClickAsync();

            await Expect(messages).ToHaveCountAsync(2, new() { Timeout = DashboardPage.TimeoutMs });
            ILocator line = messages.Last;
            await Expect(line).ToHaveAttributeAsync("data-system", "true");
            await Expect(line.GetByTestId("world-chat-text")).ToHaveTextAsync($"{aliceName} found the treasure!");
            await Expect(line.GetByTestId("world-chat-sender")).ToHaveCountAsync(0);
            await Expect(messages.First.GetByTestId("world-chat-text")).ToHaveTextAsync("Hello from the meadow!", new() { Timeout = 1000 });

            string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
            Directory.CreateDirectory(directory);
            string shot = Path.Combine(directory, "dashboard-world-chat.png");
            await card.ScreenshotAsync(new() { Path = shot });
            TestContext.AddTestAttachment(shot, "The world's chat on the dashboard, with Alice's message and the line for her treasure find");
        }
        finally
        {
            await dashboardContext.CloseAsync();
        }
    }
}
