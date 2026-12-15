using System.Net;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for a world's chat through the game server's admin API, which returns it with the rest of the world's details
/// (<c>GET /api/worlds/{id}</c>), behind the chat card on the dashboard's world page:
/// <list type="bullet">
/// <item>the chat has a player's messages, with who sent them;</item>
/// <item>only roles that may view worlds may read the chat, and reading it adds nothing to the audit log.</item>
/// </list>
/// A line that the world adds itself, saying who found a treasure, is checked where a treasure is found (<see cref="TreasureTests"/>).
/// Requires a running game server, and for the tests with a player in the world the web client too.
/// </summary>
[TestFixture]
public class WorldChatAdminApiTests : MultiplayerPageTest
{
    /// <summary>A role with no permissions at all.</summary>
    private const string NoPermissionsRole = "e2e-no-permissions";

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize = new ViewportSize { Width = 390, Height = 844 },
    };

    [Test]
    public async Task TheChat_HasAPlayersMessages_WithWhoSentThem()
    {
        GamePlayer alice     = FirstPlayer;
        string     aliceName = await alice.OpenAsync(ClientUrl());
        string     worldId   = await alice.CreateWorldAsync();
        string     aliceId   = await alice.OwnIdAsync();

        ChatAdminApi.Chat before = (await AdminApi.GetWorldAsync(worldId)).Chat;
        Assert.That(before.Messages, Is.Empty, "a new world has no chat");
        Assert.That(before.RecentMessages, Is.EqualTo(E2EConfig.Global.ChatRecentMessages));

        await alice.SayAsync("Hello from the meadow!");
        await alice.SayAsync("Anyone want to trade?");

        ChatAdminApi.Chat chat = (await AdminApi.WaitForWorldAsync(worldId, candidate => candidate.Chat.Messages.Count == 2, "Alice's two messages")).Chat;
        Assert.That(chat.Messages.Select(message => message.Text), Is.EqualTo(new[] { "Hello from the meadow!", "Anyone want to trade?" }), "oldest first");
        foreach (ChatAdminApi.Message message in chat.Messages)
        {
            Assert.That((message.SenderId, message.SenderName, message.IsSystemLine), Is.EqualTo(((string?)aliceId, (string?)aliceName, false)));
            Assert.That(message.SentAt, Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(1)));
        }
        Assert.That(chat.Messages[1].Id, Is.GreaterThan(chat.Messages[0].Id));
        Assert.That(chat.Messages[1].SentAt, Is.GreaterThanOrEqualTo(chat.Messages[0].SentAt));
    }

    [Test]
    public async Task TheChat_NeedsTheViewPermission_WhichSupportHas_AndReadingItIsntAudited()
    {
        AdminApi.CreateWorldResponse created = await AdminApi.CreateWorldAsync(AdminApi.UniqueWorldName());
        string details = $"worlds/{created.WorldId}";

        foreach (string role in new[] { "game-admin", "game-viewer", "customer-support-senior", "customer-support-agent" })
            Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Get, details, roles: role), Is.EqualTo(HttpStatusCode.OK), role);
        Assert.That(await AdminApi.StatusOfAsync(HttpMethod.Get, details, roles: NoPermissionsRole), Is.EqualTo(HttpStatusCode.Forbidden));

        Assert.That((await AdminApi.GetAuditLogEventsAsync(created.WorldId)).Select(logEvent => logEvent.Payload.EventTitle), Is.EqualTo(new[] { "World created" }));
    }
}
