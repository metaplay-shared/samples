using Game.Logic;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the player's in-game mail, which the home screen shows between the clearing list and the things at home
/// (<c>HomeMailView</c>). An operator sends the mail through the admin API, as the dashboard's "Send Mail" does
/// (<see cref="AdminApi.SendMailAsync"/>), with items as its attachments:
/// <list type="bullet">
/// <item>the mail shows at home with its title, text and attachments, the player claims the attachments, and the items join the things
/// at home, on the page and on the server; the player then deletes the mail;</item>
/// <item>a mail sent while the player is in a world arrives in the inbox and waits there, unclaimed, until the player is home; meanwhile
/// the "Leave clearing" button has a badge with how many mails are unread, and the home screen marks the mail as read as it shows
/// it.</item>
/// </list>
/// What the list shows, and when it is built again, is unit-tested in <see cref="HomeMailTests"/>, and the count of unread mail in
/// <see cref="UnreadMailTests"/>.
/// The items and counts are picked from the config (<see cref="E2EConfig"/>).
/// Requires a running game server and web client: a hand-started pair, or the one run_e2e.py starts.
/// </summary>
[TestFixture]
public class HomeMailViewTests : MultiplayerPageTest
{
    static readonly string Coin = E2EConfig.Currency;

    /// <summary>Produce that a new player doesn't have, so that a mail's produce adds a slot at home.</summary>
    static readonly string NewProduce = E2EConfig.ProduceTypes.First(item => E2EConfig.StarterHeld(item) == 0);

    /// <summary>A garment, for a mail with attachments of several kinds.</summary>
    static readonly string Garment = E2EConfig.GarmentTypes.First();

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = 390, Height = 844 },
        DeviceScaleFactor = 2,
    };

    /// <summary>Returns a mail title that no other test's mail has.</summary>
    static string UniqueTitle(string what) => $"{what} {Guid.NewGuid():N}"[..(what.Length + 9)];

    /// <summary>Returns how the mail lists an attachment of <paramref name="count"/> items of <paramref name="item"/>.</summary>
    static string AttachmentLabel(string item, int count) => $"{E2EConfig.DisplayName(item)} × {count:N0}";

    [Test]
    public async Task AnOperatorsMail_ShowsAtHome_AndClaimingItAddsItsItemsToTheThingsAtHome()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(ClientUrl());
        await alice.ExpectItemsAtHomeAsync(E2EConfig.InInventoryOrder(E2EConfig.StarterHeld));
        await Expect(alice.MailEmpty).ToBeVisibleAsync();
        string playerId = (await TestStateAsync(alice.Page))!.PlayerId!;

        string title = UniqueTitle("A gift");
        await AdminApi.SendMailAsync(playerId, title, "Something for your clearing.", (Coin, 25), (NewProduce, 3));

        // The mail shows as it arrives, with its text and its attachments, and nothing is added before it is claimed.
        ILocator mail = alice.Mail(title);
        await Expect(mail).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(mail.GetByTestId("mail-body")).ToHaveTextAsync("Something for your clearing.");
        await Expect(GamePlayer.MailAttachments(mail)).ToHaveTextAsync(new[] { AttachmentLabel(Coin, 25), AttachmentLabel(NewProduce, 3) });
        Assert.That(await mail.GetByTestId("mail-attachment").Locator(".item-icon").CountAsync(), Is.EqualTo(2), "each attachment has its icon");
        await Expect(alice.MailToClaim).ToHaveTextAsync("1 to claim");
        await Expect(mail.GetByTestId("mail-delete")).ToHaveCountAsync(0, new() { Timeout = 0 });
        await alice.ExpectItemsAtHomeAsync(E2EConfig.InInventoryOrder(E2EConfig.StarterHeld));

        // Claiming adds the items to the things at home, on the page and on the server.
        await mail.GetByRole(AriaRole.Button, new() { Name = "Claim" }).ClickAsync();
        Dictionary<string, int> claimed = new Dictionary<string, int> { [Coin] = 25, [NewProduce] = 3 };
        await alice.ExpectItemsAtHomeAsync(E2EConfig.InInventoryOrder(item => E2EConfig.StarterHeld(item) + claimed.GetValueOrDefault(item)));
        await Expect(mail.GetByTestId("mail-claimed")).ToBeVisibleAsync();
        await Expect(alice.MailToClaim).ToHaveCountAsync(0);
        Dictionary<string, int> atHome = await AdminApi.WaitForInventoryAtHomeAsync(playerId, items => items.GetValueOrDefault(NewProduce) == 3, "the mail's items on the server");
        Assert.That(atHome[Coin], Is.EqualTo(E2EConfig.StarterCoins + 25));
        Assert.That((await AdminApi.GetMailInboxAsync(playerId)).Single(), Is.EqualTo(new AdminApi.MailInInbox(title, IsClaimed: true, IsRead: true)));

        // Once claimed, the mail can be deleted.
        await mail.GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
        await Expect(mail).ToHaveCountAsync(0);
        await Expect(alice.MailEmpty).ToBeVisibleAsync();
        await WaitUntilAsync(async () => (await AdminApi.GetMailInboxAsync(playerId)).Count == 0, "the mail deleted on the server");
    }

    /// <summary>
    /// Mail can arrive while the player is in a world.
    /// It waits in the inbox, and the "Leave clearing" button shows a badge with how many mails are unread, whether or not they have
    /// attachments; with no unread mail there is no badge.
    /// At home, the home screen shows the mail and marks it as read, and the player claims a mail's attachments.
    /// So back in a world there is no badge, although a mail still has attachments to claim, and the badge counts only the mail that
    /// arrives during that visit.
    /// </summary>
    [Test]
    public async Task MailSentWhileThePlayerIsInAWorld_ShowsAsUnreadOnTheLeaveButton_UntilThePlayerHasBeenHome()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(ClientUrl());
        string playerId = (await TestStateAsync(alice.Page))!.PlayerId!;
        string worldId = await alice.CreateWorldAsync();
        await Expect(alice.LeaveButton).ToHaveAccessibleNameAsync("Leave clearing");
        await Expect(alice.LeaveButtonMailBadge).ToHaveCountAsync(0, new() { Timeout = 0 });

        // A mail without attachments counts.
        string news = UniqueTitle("News");
        await AdminApi.SendMailAsync(playerId, news, "Nothing attached.");
        await Expect(alice.LeaveButtonMailBadge).ToHaveTextAsync("1", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.LeaveButton).ToHaveAccessibleNameAsync("Leave clearing, 1 unread mail at home");
        Assert.That(await AdminApi.WaitForMailAsync(playerId, news), Is.EqualTo(new AdminApi.MailInInbox(news, IsClaimed: false, IsRead: false)), "the mail arrived while the player is in the world");

        // So do mails with attachments.
        string title = UniqueTitle("For later");
        await AdminApi.SendMailAsync(playerId, title, "Claim this at home.", (NewProduce, 2));
        await AdminApi.SendMailAsync(playerId, UniqueTitle("Also for later"), "And this.", (Coin, 5));
        await Expect(alice.LeaveButtonMailBadge).ToHaveTextAsync("3", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.LeaveButton).ToHaveAccessibleNameAsync("Leave clearing, 3 unread mails at home");

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        string shot = Path.Combine(directory, "leave-button-mail-badge.png");
        await alice.Page.Locator(".hud-bar").ScreenshotAsync(new() { Path = shot });
        TestContext.AddTestAttachment(shot, "The clearing's bottom bar, with the badge for 3 unread mails at home on the Leave button");

        // At home, the mail shows, and the home screen marks it as read, on the server too.
        await alice.LeaveWorldAsync();
        ILocator mail = alice.Mail(title);
        await Expect(mail).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.MailAtHome.GetByTestId("mail")).ToHaveCountAsync(3);
        await Expect(alice.MailToClaim).ToHaveTextAsync("2 to claim");
        await alice.ExpectItemsAtHomeAsync(E2EConfig.InInventoryOrder(E2EConfig.StarterHeld));
        await WaitUntilAsync(async () => (await AdminApi.GetMailInboxAsync(playerId)).All(inInbox => inInbox.IsRead), "the mail read on the server");

        await mail.GetByRole(AriaRole.Button, new() { Name = "Claim" }).ClickAsync();
        await alice.ExpectItemsAtHomeAsync(E2EConfig.InInventoryOrder(item => E2EConfig.StarterHeld(item) + (item == NewProduce ? 2 : 0)));
        await Expect(alice.MailToClaim).ToHaveTextAsync("1 to claim");
        await AdminApi.WaitForInventoryAtHomeAsync(playerId, items => items.GetValueOrDefault(NewProduce) == 2, "the mail's items on the server");

        // Back in the world, the mail that the player has seen doesn't count, although one of them still has attachments to claim.
        await alice.JoinWorldAsync(worldId);
        await Expect(alice.LeaveButton).ToHaveAccessibleNameAsync("Leave clearing");
        await Expect(alice.LeaveButtonMailBadge).ToHaveCountAsync(0, new() { Timeout = 0 });

        // A mail that arrives during this visit counts.
        await AdminApi.SendMailAsync(playerId, UniqueTitle("More news"), "Nothing attached either.");
        await Expect(alice.LeaveButtonMailBadge).ToHaveTextAsync("1", new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.LeaveButton).ToHaveAccessibleNameAsync("Leave clearing, 1 unread mail at home");
    }

    /// <summary>
    /// Takes screenshots of the home screen with mail, at phone size and at desktop size, and attaches them to the test's results, for a
    /// person to look at: a mail with attachments to claim, above one whose attachments have been claimed, and one without attachments.
    /// </summary>
    [Test]
    public async Task Screenshots_OfTheHomeScreenWithMail()
    {
        GamePlayer alice = FirstPlayer;
        await alice.OpenAsync(ClientUrl());
        string playerId = (await TestStateAsync(alice.Page))!.PlayerId!;

        string welcome = UniqueTitle("Welcome");
        await AdminApi.SendMailAsync(playerId, welcome, "Welcome to the mountains!\nHere is something to get you started.", (Coin, 50));
        await alice.Mail(welcome).GetByRole(AriaRole.Button, new() { Name = "Claim" }).ClickAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        string news = UniqueTitle("News");
        await AdminApi.SendMailAsync(playerId, news, "The merchant has new seeds this week.");
        string gift = UniqueTitle("A gift");
        await AdminApi.SendMailAsync(playerId, gift, "Thanks for playing! Here are a few things for your clearing.", (Coin, 25), (NewProduce, 3), (Garment, 1));
        await Expect(alice.Mail(gift)).ToBeVisibleAsync(new() { Timeout = GamePlayer.ServerTimeoutMs });
        await Expect(alice.MailAtHome.GetByTestId("mail")).ToHaveCountAsync(3);

        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        async Task ShotAsync(string name, string description)
        {
            await alice.Page.WaitForTimeoutAsync(500);
            string path = Path.Combine(directory, name);
            await alice.Page.ScreenshotAsync(new() { Path = path });
            TestContext.AddTestAttachment(path, description);
        }

        await alice.MailAtHome.ScrollIntoViewIfNeededAsync();
        await ShotAsync("home-mail-phone.png", "The home screen's mail at phone size");
        await alice.Page.SetViewportSizeAsync(1280, 900);
        await ShotAsync("home-mail-desktop.png", "The home screen at desktop size");
    }
}
