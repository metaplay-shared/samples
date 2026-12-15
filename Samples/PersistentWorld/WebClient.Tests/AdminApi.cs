using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace WebClient.Tests;

/// <summary>
/// The tests' client for the game server's admin API, which is the HTTP API behind the LiveOps Dashboard.
/// It covers the game's own endpoints for worlds, a player's custody, and the development hooks of worlds and players
/// (<c>Backend/Server/AdminApi/Controllers/</c>), and the SDK's endpoints for players, the audit log and the dashboard's admin
/// actions on a player.
/// <para>
/// A local server doesn't authenticate anyone, so every request runs as a <c>game-admin</c>.
/// A request can name other roles in the <c>Metaplay-AssumedUserRoles</c> header instead, which is how the tests check the
/// permissions.
/// </para>
/// </summary>
internal static class AdminApi
{
    /// <summary>
    /// The address where the admin API and the dashboard are served.
    /// This is the port that a hand-started <c>metaplay dev server</c> binds, unless the harness sets <c>E2E_SERVER_ADMIN_URL</c>.
    /// </summary>
    public static readonly string Origin = E2EStack.Setting("E2E_SERVER_ADMIN_URL") ?? "http://localhost:5550";

    private static readonly HttpClient Http = new HttpClient { BaseAddress = new Uri(Origin + "/api/") };

    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public sealed record WorldListItem(
        string   WorldId,
        string   Name,
        string?  LayoutId,
        int      PlayersOnline,
        int      PlayerLimit,
        int      PlayerLimitOverride,
        int      AllotmentCount,
        int      VacantAllotments,
        bool     IsRunning,
        DateTime LastUpdatedAt);

    public sealed record WorldAllotmentItem(string Label, int NumTiles, string? OwnerId, string? OwnerName, DateTime? BoughtAt, int NumCrops);

    /// <summary>
    /// Everything that a world's dashboard page shows apart from its layout (<c>GET worlds/{id}</c>): what the world says about
    /// itself, its map, its treasure and its chat.
    /// The layout is in the game config (<see cref="E2EConfig.MapOfWorldAsync"/>).
    /// </summary>
    public sealed record WorldDetails(
        string                      WorldId,
        string                      Name,
        string                      LayoutId,
        int                         PlayerLimit,
        int                         PlayerLimitOverride,
        DateTime                    CreatedAt,
        DateTime                    LastSavedAt,
        List<WorldAllotmentItem>    Allotments,
        List<MapAdminApi.Character> Characters,
        List<MapAdminApi.Stack>     GroundStacks,
        List<MapAdminApi.Crop>      Crops,
        int                         RipeStage,
        TreasureAdminApi.Treasure   Treasure,
        ChatAdminApi.Chat           Chat);

    /// <summary>An allotment that a player owns, as the player's model lists it: the world, and the allotment's label.</summary>
    public sealed record OwnedAllotment(string WorldId, string Allotment);

    public sealed record CreateWorldResponse(string WorldId, string Name, string LayoutId);

    /// <summary>The rules for creating a world: the longest name allowed, and the layouts that a new world can have.</summary>
    public sealed record CreateWorldRules(int MaxNameLength, List<string> LayoutIds);

    public sealed record AuditLogPayload(string EventTitle, string EventDescription);

    public sealed record AuditLogEvent(AuditLogPayload Payload);

    private sealed record AuditLogResult(List<AuditLogEvent> Entries);

    public static async Task<List<WorldListItem>> GetWorldsAsync()
        => await GetAsync<List<WorldListItem>>("worlds");

    /// <summary>
    /// Returns everything that the world's dashboard page shows apart from its layout, asking as a user with <paramref name="roles"/> if
    /// given.
    /// The server asks the world, which starts it if it isn't running, and keeps it running for a while after.
    /// </summary>
    public static async Task<WorldDetails> GetWorldAsync(string worldId, string? roles = null)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"worlds/{worldId}", roles: roles);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<WorldDetails>(Json))!;
    }

    /// <summary>
    /// Polls the world's details (<see cref="GetWorldAsync"/>) until <paramref name="condition"/> holds, and returns them at that point.
    /// </summary>
    public static async Task<WorldDetails> WaitForWorldAsync(string worldId, Func<WorldDetails, bool> condition, string what, TimeSpan? timeout = null)
    {
        DateTime giveUpAt = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (true)
        {
            WorldDetails world = await GetWorldAsync(worldId);
            if (condition(world))
                return world;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out waiting for {what} in {worldId}.");
            await Task.Delay(250);
        }
    }

    /// <summary>
    /// Returns the audit log events about a world, newest first.
    /// The audit log names a world by its id without the kind, so the query leaves out the <c>World:</c> part.
    /// </summary>
    public static async Task<List<AuditLogEvent>> GetAuditLogEventsAsync(string worldId)
        => (await GetAsync<AuditLogResult>($"auditLog/search?targetType=World&targetId={worldId.Split(':')[1]}&limit=50")).Entries;

    /// <summary>Returns the player's name as the LiveOps Dashboard shows it, which is the name in the player's model.</summary>
    public static async Task<string> GetPlayerNameAsync(string playerId)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"players/{playerId}");
        await EnsureSuccessAsync(response);
        using JsonDocument details = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return details.RootElement.GetProperty("model").GetProperty("playerName").GetString()!;
    }

    /// <summary>
    /// Renames a player, as the dashboard's "Change Name" does (<c>POST players/{id}/changeName</c>, the SDK's
    /// <c>PlayerChangeNameController</c>).
    /// The SDK sets the name in the player's model before it answers, and a player with a session gets the change a round trip later.
    /// </summary>
    public static async Task RenamePlayerAsync(string playerId, string newName)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"players/{playerId}/changeName", new { newName });
        await EnsureSuccessAsync(response);
    }

    /// <summary>
    /// Returns the allotments that the player owns according to its belongings at "home", that is, in the player's model
    /// (<c>PlayerModel.Belongings.Allotments</c>).
    /// This is what the dashboard's Allotments card lists while no world has the player's belongings in custody.
    /// While a world has them in custody, the record at home is empty, and the card lists the allotments in the mirror instead
    /// (<see cref="GetCustodyMirrorAsync"/>).
    /// </summary>
    public static async Task<List<OwnedAllotment>> GetAllotmentsAtHomeAsync(string playerId)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"players/{playerId}");
        await EnsureSuccessAsync(response);
        using JsonDocument details = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return details.RootElement.GetProperty("model").GetProperty("belongings").GetProperty("allotments").Deserialize<List<OwnedAllotment>>(Json)!;
    }

    /// <summary>
    /// Waits until the player's belongings are home, and returns the inventory and the allotments of the belongings at home.
    /// The belongings are home once the player's custody names no world (<see cref="GetCustodyMirrorAsync"/>), as after the
    /// check-out from the last world they were in.
    /// </summary>
    public static async Task<(Dictionary<string, int> Inventory, List<OwnedAllotment> Allotments)> WaitForHomeAsync(string playerId, float timeoutMs)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        while ((await GetCustodyMirrorAsync(playerId)).WorldId != null)
        {
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"The belongings of {playerId} didn't come home");
            await Task.Delay(200);
        }
        return (await GetInventoryAtHomeAsync(playerId), await GetAllotmentsAtHomeAsync(playerId));
    }

    /// <summary>
    /// Polls the inventory at home (<see cref="GetInventoryAtHomeAsync"/>) until it satisfies <paramref name="condition"/>, and returns
    /// it at that point.
    /// If it doesn't within <paramref name="timeoutMs"/>, the test fails, saying what it waited for (<paramref name="what"/>) and what
    /// was at home.
    /// </summary>
    public static async Task<Dictionary<string, int>> WaitForInventoryAtHomeAsync(string playerId, Func<Dictionary<string, int>, bool> condition, string what, float timeoutMs = GamePlayer.ServerTimeoutMs)
    {
        DateTime                deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        Dictionary<string, int> home     = await GetInventoryAtHomeAsync(playerId);
        while (!condition(home))
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"Waiting for {what}, home stayed {string.Join(", ", home.Select(entry => $"{entry.Value} x {entry.Key}"))}");
            await Task.Delay(200);
            home = await GetInventoryAtHomeAsync(playerId);
        }
        return home;
    }

    /// <summary>
    /// Returns the inventory of the player's belongings at home (<c>PlayerModel.Belongings.Inventory</c>), as item type id to count.
    /// </summary>
    public static async Task<Dictionary<string, int>> GetInventoryAtHomeAsync(string playerId)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"players/{playerId}");
        await EnsureSuccessAsync(response);
        using JsonDocument details = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return details.RootElement.GetProperty("model").GetProperty("belongings").GetProperty("inventory").GetProperty("items").Deserialize<Dictionary<string, int>>(Json)!;
    }

    /// <summary>
    /// The player's "custody" as the player's model has it (<c>PlayerModel.Custody</c>): which world has the player's belongings in
    /// custody, and the player's copy of what that world has in custody, which is called the "mirror".
    /// <list type="bullet">
    /// <item><c>WorldId</c> is the custodian world, or null when nothing is in custody.</item>
    /// <item><c>Token</c> is the custody token, as text.
    /// Each check-in gets a new one, so it tells one stay in a world from another.</item>
    /// <item><c>AsOf</c> is when the belongings were as the mirror shows them: the time of the check-in, or of the world's last
    /// save.</item>
    /// <item><c>Items</c> are the items in custody, as item type id to count.</item>
    /// <item><c>Allotments</c> are the allotments in custody.</item>
    /// </list>
    /// </summary>
    public sealed record CustodyMirror(string? WorldId, string Token, DateTime? AsOf, Dictionary<string, int> Items, List<OwnedAllotment> Allotments);

    /// <summary>Returns the player's custody and its mirror (see <see cref="CustodyMirror"/>).</summary>
    public static async Task<CustodyMirror> GetCustodyMirrorAsync(string playerId)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"players/{playerId}");
        await EnsureSuccessAsync(response);
        using JsonDocument details = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        JsonElement mirror     = details.RootElement.GetProperty("model").GetProperty("custody");
        string?     worldId    = mirror.GetProperty("worldId").GetString();
        JsonElement belongings = mirror.GetProperty("belongingsMirror");
        if (worldId == null || worldId == "None" || belongings.ValueKind == JsonValueKind.Null)
            return new CustodyMirror(null, "", null, new Dictionary<string, int>(), new List<OwnedAllotment>());
        Dictionary<string, int> items      = belongings.GetProperty("inventory").GetProperty("items").Deserialize<Dictionary<string, int>>(Json)!;
        List<OwnedAllotment>    allotments = belongings.GetProperty("allotments").Deserialize<List<OwnedAllotment>>(Json)!;
        return new CustodyMirror(worldId, mirror.GetProperty("token").GetRawText(), mirror.GetProperty("mirrorAsOf").GetDateTime(), items, allotments);
    }

    /// <summary>
    /// Polls the player's custody and mirror (<see cref="GetCustodyMirrorAsync"/>) until they satisfy <paramref name="condition"/>,
    /// and returns them at that point.
    /// If they don't within <paramref name="timeoutMs"/>, the test fails, saying what it waited for (<paramref name="what"/>) and
    /// what the mirror showed.
    /// </summary>
    public static async Task<CustodyMirror> WaitForMirrorAsync(string playerId, Func<CustodyMirror, bool> condition, string what, float timeoutMs = GamePlayer.ServerTimeoutMs)
    {
        DateTime      deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        CustodyMirror mirror   = await GetCustodyMirrorAsync(playerId);
        while (!condition(mirror))
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"Waiting for {what}, the mirror stayed {mirror.WorldId ?? "empty"}: {string.Join(", ", mirror.Items.Select(entry => $"{entry.Value} x {entry.Key}"))}");
            await Task.Delay(200);
            mirror = await GetCustodyMirrorAsync(playerId);
        }
        return mirror;
    }

    /// <summary>
    /// Asks the server to give the player back the belongings that a world had in custody, because that world is gone
    /// (<c>POST players/{id}/custody/release</c>).
    /// This is the operator's "release".
    /// The request is made as a user with <paramref name="roles"/>, if given.
    /// Returns the status and the body, which is what was given back, or the server's error with the reason.
    /// </summary>
    public static async Task<(HttpStatusCode Status, string Body)> ReleaseFromCustodyAsync(string playerId, string? roles = null)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"players/{playerId}/custody/release", new { }, roles);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// Whether a world's check-outs are held back for testing, and how many check-outs the world has held back since the hold started.
    /// </summary>
    public sealed record CheckOutHold(bool IsHeld, int NumHeldBack);

    /// <summary>
    /// For testing: holds the world's check-outs back (<paramref name="hold"/> true), or lets them go again
    /// (<c>POST worlds/{id}/development/checkOutHold</c>; only where development features are on).
    /// While the check-outs are held, the world gives no player's belongings back, just as a world that can't start doesn't.
    /// Letting them go gives back at once the belongings in custody of players who aren't there.
    /// </summary>
    public static async Task<CheckOutHold> HoldCheckOutsAsync(string worldId, bool hold)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"worlds/{worldId}/development/checkOutHold", new { hold });
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<CheckOutHold>(Json))!;
    }

    /// <summary>
    /// Returns whether the world's check-outs are held back, and how many it has held back (<see cref="HoldCheckOutsAsync"/>).
    /// </summary>
    public static async Task<CheckOutHold> GetCheckOutHoldAsync(string worldId)
        => await GetAsync<CheckOutHold>($"worlds/{worldId}/development/checkOutHold");

    /// <summary>
    /// A request to refuse custody's deliveries, for testing (<see cref="RefuseCheckInsAsync"/>, <see cref="RefuseCheckOutsAsync"/>): how
    /// many more deliveries the receiver will refuse, and how many it has refused since the request was made.
    /// </summary>
    public sealed record DeliveryRefusal(int Remaining, int NumRefused);

    /// <summary>
    /// For testing: the world refuses the next <paramref name="count"/> check-ins delivered to it, without deciding them, as a world that
    /// can't be reached would (<c>POST worlds/{id}/development/checkInRefusal</c>; only where development features are on).
    /// The player's actor then delivers its check-in again at its next periodic retry.
    /// The request keeps the world running until a request with a count of 0 ends it, or for 5 minutes at most.
    /// </summary>
    public static async Task<DeliveryRefusal> RefuseCheckInsAsync(string worldId, int count)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"worlds/{worldId}/development/checkInRefusal", new { count });
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<DeliveryRefusal>(Json))!;
    }

    /// <summary>Returns how many more check-ins the world will refuse, and how many it has refused (<see cref="RefuseCheckInsAsync"/>).</summary>
    public static async Task<DeliveryRefusal> GetCheckInRefusalAsync(string worldId)
        => await GetAsync<DeliveryRefusal>($"worlds/{worldId}/development/checkInRefusal");

    /// <summary>
    /// For testing: the player's actor refuses the next <paramref name="count"/> check-outs delivered to it, without deciding them, as a
    /// player's actor that can't be reached would (<c>POST players/{id}/development/checkOutRefusal</c>; only where development features
    /// are on).
    /// The world then delivers its check-out again at its next periodic retry.
    /// The request keeps the player's actor running until a request with a count of 0 ends it, or for 5 minutes at most.
    /// </summary>
    public static async Task<DeliveryRefusal> RefuseCheckOutsAsync(string playerId, int count)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"players/{playerId}/development/checkOutRefusal", new { count });
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<DeliveryRefusal>(Json))!;
    }

    /// <summary>
    /// Returns how many more check-outs the player's actor will refuse, and how many it has refused (<see cref="RefuseCheckOutsAsync"/>).
    /// </summary>
    public static async Task<DeliveryRefusal> GetCheckOutRefusalAsync(string playerId)
        => await GetAsync<DeliveryRefusal>($"players/{playerId}/development/checkOutRefusal");

    /// <summary>
    /// For testing: crashes the player's actor, as an unexpected error would, with no final save
    /// (<c>POST players/{id}/development/crash</c>; only where development features are on).
    /// The player's session ends with an internal error, and the actor's next start, at the next message for it, is from its last save.
    /// The server answers as the actor crashes, a moment before it has stopped.
    /// </summary>
    public static async Task CrashPlayerAsync(string playerId)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"players/{playerId}/development/crash");
        await EnsureSuccessAsync(response);
    }

    /// <summary>
    /// What went with a world's row (<see cref="RemoveWorldRowAsync"/>): the number of players whose belongings the world had in custody.
    /// </summary>
    public sealed record RemovedRow(int NumInCustody);

    /// <summary>
    /// For testing: removes the world's database row, as if someone deleted it by hand
    /// (<c>POST worlds/{id}/development/removeRow</c>; only where development features are on).
    /// The world doesn't give back the players' belongings that it has in custody; they go with the row.
    /// Only an operator's release can then give them back, from each player's mirror (<see cref="ReleaseFromCustodyAsync"/>).
    /// The server answers once the row is gone.
    /// The world must have no players in it, and none on their way in.
    /// </summary>
    public static async Task<RemovedRow> RemoveWorldRowAsync(string worldId)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"worlds/{worldId}/development/removeRow");
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<RemovedRow>(Json))!;
    }

    /// <summary>
    /// How many players had sessions in a crashed world, their characters there or still waiting for their check-ins, and how many
    /// players' belongings it had in custody (<see cref="CrashWorldAsync"/>).
    /// </summary>
    public sealed record CrashedWorld(int NumPlayers, int NumInCustody);

    /// <summary>
    /// For testing: crashes the world's actor, as an unexpected error would, with no final save
    /// (<c>POST worlds/{id}/development/crash</c>; only where development features are on).
    /// The sessions in the world end, and the world's next start is from its last save.
    /// The server answers as the world crashes, a moment before the world's actor has stopped.
    /// </summary>
    public static async Task<CrashedWorld> CrashWorldAsync(string worldId)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"worlds/{worldId}/development/crash");
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<CrashedWorld>(Json))!;
    }

    /// <summary>
    /// Publishes the active game config again, as a new config with the same content, and returns the ids of the config that was active
    /// before and of the new one.
    /// It downloads the active config's archive (<c>GET gameConfig/{id}/download</c>) and uploads it as the new active config
    /// (<c>POST gameConfig?setAsActive=true</c>), as an operator publishing a config does.
    /// Every running world then runs with another config than the active one, so it restarts onto it.
    /// </summary>
    public static async Task<(string Before, string After)> PublishTheActiveConfigAgainAsync()
    {
        string before = await GetAsync<string>("activeGameConfigId");
        using HttpResponseMessage download = await SendAsync(HttpMethod.Get, $"gameConfig/{before}/download");
        await EnsureSuccessAsync(download);
        byte[] archive = await download.Content.ReadAsByteArrayAsync();

        using HttpRequestMessage upload = new HttpRequestMessage(HttpMethod.Post, "gameConfig?setAsActive=true&parentMustMatchActive=false&name=E2E%20republish");
        upload.Content = new ByteArrayContent(archive);
        upload.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        using HttpResponseMessage uploaded = await Http.SendAsync(upload);
        await EnsureSuccessAsync(uploaded);

        string after = await GetAsync<string>("activeGameConfigId");
        return (before, after);
    }

    private sealed record NewPlayerResponse(string Id);

    /// <summary>
    /// Creates a new player with no client, with the SDK's testing endpoint, and returns the player's id.
    /// The new player has the starter kit, as any new player does.
    /// </summary>
    public static async Task<string> CreateTestPlayerAsync()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "testing/createPlayer");
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<NewPlayerResponse>(Json))!.Id;
    }

    /// <summary>
    /// Sends an in-game mail to the player, as the dashboard's "Send Mail" does (<c>POST players/{id}/sendMail</c>, the SDK's
    /// <c>PlayerMailController</c>): the SDK's simple mail, with a title and a text in English, and the game's reward of
    /// <c>Count</c> items of <c>Item</c> (<c>RewardItems</c>) for each of <paramref name="items"/> as its attachments.
    /// <para>
    /// The SDK enqueues the mail on the player's actor and answers before it has arrived.
    /// While the player has a session, the mail arrives a round trip to the client later.
    /// </para>
    /// </summary>
    public static async Task SendMailAsync(string playerId, string title, string body, params (string Item, int Count)[] items)
    {
        Dictionary<string, object> mail = new Dictionary<string, object>
        {
            ["$type"]       = "Metaplay.Core.InGameMail.SimplePlayerMail",
            ["title"]       = new { localizations = new Dictionary<string, string> { ["en"] = title } },
            ["body"]        = new { localizations = new Dictionary<string, string> { ["en"] = body } },
            ["attachments"] = items.Select(item => new Dictionary<string, object> { ["$type"] = "Game.Logic.RewardItems", ["item"] = item.Item, ["count"] = item.Count }).ToList(),
        };
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"players/{playerId}/sendMail", mail);
        await EnsureSuccessAsync(response);
    }

    /// <summary>
    /// A mail in the player's inbox as the server's model has it: its title in English, whether it has been claimed, and whether it has
    /// been read.
    /// </summary>
    public sealed record MailInInbox(string Title, bool IsClaimed, bool IsRead);

    /// <summary>Returns the mail in the player's inbox (<c>PlayerModel.MailInbox</c>), as the server's model has it, the oldest first.</summary>
    public static async Task<List<MailInInbox>> GetMailInboxAsync(string playerId)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"players/{playerId}");
        await EnsureSuccessAsync(response);
        using JsonDocument details = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        List<MailInInbox> inbox = new List<MailInInbox>();
        foreach (JsonElement mail in details.RootElement.GetProperty("model").GetProperty("mailInbox").EnumerateArray())
        {
            string title = mail.GetProperty("contents").GetProperty("title").GetProperty("localizations").GetProperty("en").GetString()!;
            inbox.Add(new MailInInbox(title, mail.GetProperty("hasBeenConsumed").GetBoolean(), mail.GetProperty("isRead").GetBoolean()));
        }
        return inbox;
    }

    /// <summary>
    /// Polls the player's inbox (<see cref="GetMailInboxAsync"/>) until it has a mail titled <paramref name="title"/>, and returns that
    /// mail.
    /// </summary>
    public static async Task<MailInInbox> WaitForMailAsync(string playerId, string title, float timeoutMs = GamePlayer.ServerTimeoutMs)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        while (true)
        {
            MailInInbox? mail = (await GetMailInboxAsync(playerId)).Find(mail => mail.Title == title);
            if (mail != null)
                return mail;
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"The mail '{title}' didn't reach the inbox of {playerId}");
            await Task.Delay(200);
        }
    }

    /// <summary>
    /// Returns a world name that no other test's world has: "E2E" and the start of a new GUID, 16 characters in all.
    /// </summary>
    public static string UniqueWorldName() => $"E2E {Guid.NewGuid():N}"[..16];

    /// <summary>
    /// Creates a world with the layout <paramref name="layoutId"/>, or with one picked at random, and returns the server's answer.
    /// </summary>
    public static async Task<CreateWorldResponse> CreateWorldAsync(string? name = null, string? layoutId = null)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "worlds", new { name, layoutId });
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<CreateWorldResponse>(Json))!;
    }

    public sealed record RenameWorldResponse(string WorldId, string OldName, string Name);

    /// <summary>
    /// Renames a world (<c>POST worlds/{id}/name</c>), as the dashboard's rename does, and returns the server's answer: the world's old
    /// name, and its new one as the server trimmed it.
    /// </summary>
    public static async Task<RenameWorldResponse> RenameWorldAsync(string worldId, string name)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"worlds/{worldId}/name", new { name });
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<RenameWorldResponse>(Json))!;
    }

    public sealed record ValidateWorldNameResponse(bool NameWasValid, string? Reason);

    /// <summary>
    /// Checks a world's new name (<c>POST worlds/{id}/validateName</c>), as the dashboard's rename does as the operator types it, and
    /// returns the server's answer: whether the name is valid, and why not.
    /// </summary>
    public static async Task<ValidateWorldNameResponse> ValidateWorldNameAsync(string worldId, string name)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"worlds/{worldId}/validateName", new { name });
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<ValidateWorldNameResponse>(Json))!;
    }

    /// <summary>Returns the rules for creating a world, which the dashboard's form reads too.</summary>
    public static async Task<CreateWorldRules> GetCreateWorldRulesAsync()
        => await GetAsync<CreateWorldRules>("worlds/createRules");

    /// <summary>
    /// Sends a request, as a user with <paramref name="roles"/> if given, and returns the response without checking its status.
    /// </summary>
    public static async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null, string? roles = null)
    {
        HttpRequestMessage request = new HttpRequestMessage(method, path);
        if (body != null)
            request.Content = JsonContent.Create(body, options: Json);
        if (roles != null)
            request.Headers.Add("Metaplay-AssumedUserRoles", roles);
        return await Http.SendAsync(request);
    }

    private static async Task<T> GetAsync<T>(string path)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, path);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    /// <summary>
    /// Fails with the server's own error message if the request failed, because the message says far more than the status code.
    /// </summary>
    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;
        string body = await response.Content.ReadAsStringAsync();
        throw new HttpRequestException($"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri} failed with {(int)response.StatusCode}: {body}", null, response.StatusCode);
    }

    /// <summary>Sends a request, as a user with <paramref name="roles"/> if given, and returns the response's status.</summary>
    public static async Task<HttpStatusCode> StatusOfAsync(HttpMethod method, string path, object? body = null, string? roles = null)
    {
        using HttpResponseMessage response = await SendAsync(method, path, body, roles);
        return response.StatusCode;
    }
}
