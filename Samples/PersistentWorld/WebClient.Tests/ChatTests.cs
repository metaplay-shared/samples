using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace WebClient.Tests;

/// <summary>
/// Test helpers for the chat sheet in a world, as extensions of <see cref="GamePlayer"/>: the Chat button in the bottom bar with
/// its unread badge, and the sheet with the messages and the field to write in.
/// </summary>
internal static class ChatSheet
{
    public static ILocator ChatButton(this GamePlayer player)   => player.Page.GetByTestId("open-chat");
    public static ILocator ChatUnread(this GamePlayer player)   => player.Page.GetByTestId("chat-unread");
    public static ILocator Chat(this GamePlayer player)         => player.Page.GetByRole(AriaRole.Dialog, new() { Name = "Chat", Exact = true });
    public static ILocator ChatMessages(this GamePlayer player) => player.Page.GetByTestId("chat-message");
    public static ILocator ChatInput(this GamePlayer player)    => player.Page.GetByRole(AriaRole.Textbox, new() { Name = "Message", Exact = true });
    public static ILocator ChatSend(this GamePlayer player)     => player.Page.GetByRole(AriaRole.Button, new() { Name = "Send", Exact = true });
    public static ILocator ChatNote(this GamePlayer player)     => player.Page.GetByTestId("chat-note");

    /// <summary>Opens the chat sheet, if it isn't open.</summary>
    public static async Task OpenChatAsync(this GamePlayer player)
    {
        if (await player.Chat().CountAsync() == 0)
            await player.ChatButton().ClickAsync();
        await Expect(player.Chat()).ToBeVisibleAsync();
    }

    /// <summary>Closes the chat sheet, if it is open, so that the bottom bar can be reached again.</summary>
    public static async Task CloseChatAsync(this GamePlayer player)
    {
        if (await player.Chat().CountAsync() > 0)
            await player.Page.GetByRole(AriaRole.Button, new() { Name = "Close chat" }).ClickAsync();
        await Expect(player.Chat()).ToHaveCountAsync(0);
    }

    /// <summary>
    /// Says <paramref name="text"/> in the chat, opening the chat sheet if it isn't open, and waits until the message shows in the
    /// chat.
    /// </summary>
    public static async Task SayAsync(this GamePlayer player, string text)
    {
        await player.OpenChatAsync();
        await player.ChatInput().FillAsync(text);
        await player.ChatInput().PressAsync("Enter");
        await Expect(player.ChatInput()).ToHaveValueAsync("");
        await Expect(player.ChatMessages().Last).ToContainTextAsync(text, new() { Timeout = GamePlayer.ServerTimeoutMs });
    }

    /// <summary>
    /// A speech bubble on the map, as the renderer was last given it: the character that it is over (<c>Id</c>), its text, and the
    /// lines that it is drawn as.
    /// </summary>
    public sealed record SeenBubble(string Id, int Order, string Text, string[] Lines);

    /// <summary>Returns the speech bubbles on the map now, oldest first.</summary>
    public static async Task<IReadOnlyList<SeenBubble>> ChatBubblesAsync(this GamePlayer player)
    {
        string? json = await player.Map.GetAttributeAsync("data-chat-bubbles", new() { Timeout = GamePlayer.ServerTimeoutMs });
        return string.IsNullOrEmpty(json)
            ? Array.Empty<SeenBubble>()
            : System.Text.Json.JsonSerializer.Deserialize<List<SeenBubble>>(json, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    /// <summary>
    /// Polls the speech bubbles on the map until <paramref name="condition"/> holds, and returns them at that point.
    /// </summary>
    public static async Task<IReadOnlyList<SeenBubble>> WaitForChatBubblesAsync(this GamePlayer player, Func<IReadOnlyList<SeenBubble>, bool> condition, string what, float timeoutMs = GamePlayer.ServerTimeoutMs)
    {
        DateTime giveUpAt = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
        while (true)
        {
            IReadOnlyList<SeenBubble> seen = await player.ChatBubblesAsync();
            if (condition(seen))
                return seen;
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for {what}. The map showed: [{string.Join(", ", seen.Select(b => $"{b.Id}: {b.Text}"))}]");
            await player.Page.WaitForTimeoutAsync(100);
        }
    }

    /// <summary>Returns what the chat sheet shows, oldest first: each message's sender and text.</summary>
    public static async Task<IReadOnlyList<(string Sender, string Text)>> ChatLinesAsync(this GamePlayer player)
    {
        string[][] lines = await player.ChatMessages().EvaluateAllAsync<string[][]>(
            "items => items.map(i => [i.querySelector('[data-testid=chat-sender]').textContent.trim(), i.querySelector('[data-testid=chat-text]').textContent.trim()])");
        return lines.Select(line => (line[0], line[1])).ToList();
    }
}

/// <summary>
/// E2E tests of a world's chat through the real server:
/// <list type="bullet">
/// <item>two players chatting, and both seeing every message;</item>
/// <item>a player who arrives later seeing the recent messages;</item>
/// <item>the unread badge on the Chat button;</item>
/// <item>a message being refused, with a note that says why, when it is too long or comes too fast;</item>
/// <item>a message showing as a speech bubble over its sender's character.</item>
/// </list>
/// Requires a running game server and web client: a hand-started pair, or the one <c>run_e2e.py</c> starts.
/// </summary>
[TestFixture]
public class ChatTests : MultiplayerPageTest
{
    private static readonly string BaseUrl = ClientUrl();

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    [Test]
    public async Task TwoPlayersChat_AndBothSeeEveryMessage_WithWhoSaidIt()
    {
        GamePlayer alice     = FirstPlayer;
        GamePlayer bob       = await NewPlayerAsync();
        // The clients boot in parallel.
        Task<string> aliceOpening = alice.OpenAsync(BaseUrl);
        Task<string> bobOpening   = bob.OpenAsync(BaseUrl);
        string aliceName = await aliceOpening;
        string bobName = await bobOpening;
        string     worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        await alice.WaitForNumberOnMapAsync(2);

        await alice.OpenChatAsync();
        await bob.OpenChatAsync();
        await Expect(alice.Page.GetByTestId("chat-empty")).ToBeVisibleAsync();

        await alice.SayAsync("Hello from the meadow!");
        await Expect(bob.ChatMessages()).ToHaveCountAsync(1, new() { Timeout = GamePlayer.ServerTimeoutMs });
        await bob.SayAsync("Hi Alice 👩‍🌾");
        await Expect(alice.ChatMessages()).ToHaveCountAsync(2, new() { Timeout = GamePlayer.ServerTimeoutMs });

        (string, string)[] expected = { (aliceName, "Hello from the meadow!"), (bobName, "Hi Alice 👩‍🌾") };
        Assert.That(await alice.ChatLinesAsync(), Is.EqualTo(expected));
        Assert.That(await bob.ChatLinesAsync(), Is.EqualTo(expected));
        // A sender's name has one colour, which is the same for everyone who sees it.
        string aliceColour = await alice.ChatMessages().First.GetByTestId("chat-sender").GetAttributeAsync("class") ?? "";
        Assert.That(await bob.ChatMessages().First.GetByTestId("chat-sender").GetAttributeAsync("class"), Is.EqualTo(aliceColour));

        // With the sheet closed, the bottom bar is back, and the focus is on the Chat button again.
        await alice.CloseChatAsync();
        await Expect(alice.LeaveButton).ToBeVisibleAsync();
        await Expect(alice.ChatButton()).ToBeFocusedAsync();
    }

    [Test]
    public async Task APlayerArrivingLater_SeesTheRecentMessages_AsAlreadyRead()
    {
        GamePlayer alice     = FirstPlayer;
        string     aliceName = await alice.OpenAsync(BaseUrl);
        string     worldId = await alice.CreateWorldAsync();
        await alice.SayAsync("Is anyone around?");
        await alice.SayAsync("I'll wait by the merchant");

        GamePlayer bob = await NewPlayerAsync();
        await bob.OpenAsync(BaseUrl);
        await bob.JoinWorldAsync(worldId);

        // What was said before Bob came doesn't count as unread.
        await Expect(bob.ChatButton()).ToHaveAccessibleNameAsync("Chat");
        await Expect(bob.ChatUnread()).ToHaveCountAsync(0);

        await bob.OpenChatAsync();
        await Expect(bob.ChatMessages()).ToHaveCountAsync(2);
        Assert.That(await bob.ChatLinesAsync(), Is.EqualTo(new[] { (aliceName, "Is anyone around?"), (aliceName, "I'll wait by the merchant") }));
    }

    [Test]
    public async Task TheChatButton_CountsUnreadMessages_UntilTheChatIsOpened()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        // The clients boot in parallel.
        await Task.WhenAll(alice.OpenAsync(BaseUrl), bob.OpenAsync(BaseUrl));
        string worldId = await alice.CreateWorldAsync();
        await bob.JoinWorldAsync(worldId);
        await alice.WaitForNumberOnMapAsync(2);

        await alice.SayAsync("One");
        await alice.SayAsync("Two");

        await Expect(bob.ChatUnread()).ToHaveTextAsync("2", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(bob.ChatButton()).ToHaveAccessibleNameAsync("Chat, 2 unread");
        // Her own messages aren't unread for Alice.
        await alice.CloseChatAsync();
        await Expect(alice.ChatUnread()).ToHaveCountAsync(0);

        await bob.OpenChatAsync();
        await Expect(bob.ChatMessages()).ToHaveCountAsync(2);
        await bob.CloseChatAsync();
        await Expect(bob.ChatUnread()).ToHaveCountAsync(0);

        await alice.SayAsync("Three");
        await Expect(bob.ChatUnread()).ToHaveTextAsync("1", new() { Timeout = GamePlayer.ServerTimeoutMs });

        // With the chat open, a new message counts as read as soon as it arrives.
        await bob.OpenChatAsync();
        await alice.SayAsync("Four");
        await Expect(bob.ChatMessages()).ToHaveCountAsync(4, new() { Timeout = GamePlayer.ServerTimeoutMs });
        await bob.CloseChatAsync();
        await Expect(bob.ChatUnread()).ToHaveCountAsync(0);
    }

    [Test]
    public async Task AMessageThatCantBeSent_SaysWhy_AndIsntSent()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();
        await alice.OpenChatAsync();

        // Too long: one character over the limit.
        int maxLength = E2EConfig.Global.ChatMaxMessageLength;
        await alice.ChatInput().FillAsync(new string('a', maxLength + 1));
        await Expect(alice.ChatNote()).ToHaveTextAsync($"That's too long: a message can be at most {maxLength} characters.");
        await Expect(alice.ChatSend()).ToBeDisabledAsync();
        await alice.ChatInput().PressAsync("Enter");
        await Expect(alice.ChatNote()).ToContainTextAsync("too long");

        // Only spaces: there is nothing to send, and no note about it.
        await alice.ChatInput().FillAsync("    ");
        await Expect(alice.ChatSend()).ToBeDisabledAsync();
        await Expect(alice.ChatNote()).ToBeEmptyAsync();

        // A valid message is sent, with the spaces around it trimmed.
        await alice.ChatInput().FillAsync("  psst, over here  ");
        await Expect(alice.ChatSend()).ToBeEnabledAsync();
        await alice.ChatSend().ClickAsync();
        await Expect(alice.ChatMessages()).ToHaveCountAsync(1, new() { Timeout = GamePlayer.ServerTimeoutMs });
        Assert.That((await alice.ChatLinesAsync()).Single().Text, Is.EqualTo("psst, over here"));
    }

    [Test]
    public async Task AMessage_ShowsAsABubbleOverItsSender_ForEveryone_ThenGoes()
    {
        GamePlayer alice = FirstPlayer;
        GamePlayer bob   = await NewPlayerAsync();
        // The clients boot in parallel.
        await Task.WhenAll(alice.OpenAsync(BaseUrl), bob.OpenAsync(BaseUrl));
        string worldId = await alice.CreateWorldAsync();
        await alice.SayAsync("Said before Bob came");
        await bob.JoinWorldAsync(worldId);
        await bob.WaitForNumberOnMapAsync(2);
        string aliceId = await alice.OwnIdAsync();

        // What was said before Bob arrived shows no bubble for him, even though it is only seconds old.
        await bob.Page.WaitForTimeoutAsync(500);
        Assert.That(await bob.ChatBubblesAsync(), Is.Empty);

        await alice.SayAsync("Anyone for turnips?");
        DateTime sentAt = DateTime.UtcNow;
        await alice.CloseChatAsync();

        // Bob sees it over Alice's character, and so does Alice.
        IReadOnlyList<ChatSheet.SeenBubble> seen = await bob.WaitForChatBubblesAsync(b => b.Count == 1, "Alice's bubble");
        Assert.That(seen.Single().Id, Is.EqualTo(aliceId));
        Assert.That(seen.Single().Lines, Is.EqualTo(new[] { "Anyone for turnips?" }));
        await alice.WaitForChatBubblesAsync(b => b.Count == 1 && b[0].Id == aliceId && b[0].Text == "Anyone for turnips?", "her own bubble");

        // A newer message replaces it, and a long one is cut to two lines, ending in an ellipsis.
        string longText = "The turnips by the merchant are nearly ripe and there are far too many for one person to eat";
        await alice.SayAsync(longText);
        sentAt = DateTime.UtcNow;
        await alice.CloseChatAsync();
        seen = await bob.WaitForChatBubblesAsync(b => b.Count == 1 && b[0].Text == longText, "the newer bubble");
        string[] lines = seen.Single().Lines;
        Assert.That(lines.Length, Is.EqualTo(2));
        Assert.That(lines[1], Does.EndWith("…"));
        Assert.That(longText, Does.StartWith(lines[0]));

        // The bubble goes away after its time, for both players.
        // The time is the client's short one (E2ETimings.ChatBubbleShownFor), which this page asks for.
        // The bubble was up for most of that time, measured from when Alice saw her message in the chat, a little after it was sent.
        TimeSpan shownFor = E2ETimings.ChatBubbleShownFor;
        await bob.WaitForChatBubblesAsync(b => b.Count == 0, "the bubble to go", timeoutMs: (float)(shownFor * 2).TotalMilliseconds + 5000);
        Assert.That(DateTime.UtcNow - sentAt, Is.GreaterThan(shownFor / 2), "the bubble stayed up for most of its time");
        await alice.WaitForChatBubblesAsync(b => b.Count == 0, "her bubble to go", timeoutMs: 5000);
    }

    [Test]
    public async Task MessagesSentTooFast_AreRefused_WithANote()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(BaseUrl);
        await alice.CreateWorldAsync();
        await alice.OpenChatAsync();

        // A player can send a burst of messages in a row, as many as the config allows (ChatBurst); the next one is too soon.
        int burst = E2EConfig.Global.ChatBurst;
        for (int i = 1; i <= burst; i++)
        {
            await alice.ChatInput().FillAsync($"Message {i}");
            await alice.ChatInput().PressAsync("Enter");
            await Expect(alice.ChatInput()).ToHaveValueAsync("");
        }
        await alice.ChatInput().FillAsync($"Message {burst + 1}");
        await alice.ChatInput().PressAsync("Enter");

        await Expect(alice.ChatNote()).ToHaveTextAsync("You're sending messages quickly. Wait a moment.");
        await Expect(alice.ChatInput()).ToHaveValueAsync($"Message {burst + 1}");
        await Expect(alice.ChatMessages()).ToHaveCountAsync(burst, new() { Timeout = GamePlayer.ServerTimeoutMs });
        await alice.Page.WaitForTimeoutAsync(1000);
        await Expect(alice.ChatMessages()).ToHaveCountAsync(burst);
    }
}
