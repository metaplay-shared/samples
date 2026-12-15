using Game.Logic;
using Metaplay.Core.InGameMail;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using WebClient.Components.Mail;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests the count of unread mail (<see cref="UnreadMail"/>), which the "Leave clearing" button shows as a badge: which mails it
    /// counts, and that it counts again only when the inbox changes.
    /// The badge itself, and the home screen marking the mail as read, are tested end to end in <see cref="HomeMailViewTests"/>.
    /// </summary>
    [TestFixture]
    public class UnreadMailTests
    {
        static readonly SharedGameConfig Config = E2EConfig.Config;
        static readonly ItemTypeId       Coin   = Config.CoinType.Id;

        /// <summary>
        /// A mail counts until it has been read, whether or not it has attachments.
        /// Claiming a mail's attachments doesn't read it.
        /// </summary>
        [Test]
        public void EveryMailThatHasntBeenRead_Counts_WithOrWithoutAttachments()
        {
            PlayerModel player = HomeMailTests.NewPlayer();
            SimplePlayerMail gift = HomeMailTests.Deliver(player, "Gift", (Coin, 10));
            SimplePlayerMail text = HomeMailTests.Deliver(player, "Just text");
            HomeMailTests.Deliver(player, "Another gift", (Coin, 5));

            UnreadMail unread = new UnreadMail();
            unread.Update(player.MailInbox);
            Assert.That(unread.Count, Is.EqualTo(3));

            Assert.That(new PlayerToggleMailIsRead(text.Id, isRead: true).InvokeExecute(player, commit: true), Is.EqualTo(MetaActionResult.Success));
            unread.Update(player.MailInbox);
            Assert.That(unread.Count, Is.EqualTo(2), "a read mail without attachments no longer counts");

            Assert.That(new PlayerConsumeMail(gift.Id).InvokeExecute(player, commit: true), Is.EqualTo(MetaActionResult.Success));
            unread.Update(player.MailInbox);
            Assert.That(unread.Count, Is.EqualTo(2), "a claimed mail still counts until it is read");

            Assert.That(new PlayerToggleMailIsRead(gift.Id, isRead: true).InvokeExecute(player, commit: true), Is.EqualTo(MetaActionResult.Success));
            unread.Update(player.MailInbox);
            Assert.That(unread.Count, Is.EqualTo(1), "a read mail with attachments no longer counts");
        }

        /// <summary>
        /// An unchanged inbox isn't counted again, so a view can compare it on every frame.
        /// A mail that arrives, is read or is deleted counts it again, and so does an inbox of other mails of the same length.
        /// A claim doesn't, because it doesn't change whether the mail has been read.
        /// </summary>
        [Test]
        public void TheInbox_IsCountedAgain_OnlyWhenItChanges()
        {
            PlayerModel player = HomeMailTests.NewPlayer();
            UnreadMail unread = new UnreadMail();
            Assert.That(unread.Update(player.MailInbox), Is.False, "an empty inbox, as before any mail");
            Assert.That(unread.Count, Is.Zero);

            SimplePlayerMail first = HomeMailTests.Deliver(player, "First", (Coin, 10));
            Assert.That(unread.Update(player.MailInbox), Is.True, "a mail arrived");
            Assert.That(unread.Count, Is.EqualTo(1));
            Assert.That(unread.Update(player.MailInbox), Is.False);

            Assert.That(new PlayerToggleMailIsRead(first.Id, isRead: true).InvokeExecute(player, commit: true), Is.EqualTo(MetaActionResult.Success));
            Assert.That(unread.Update(player.MailInbox), Is.True, "a mail was read");
            Assert.That(unread.Count, Is.Zero);

            Assert.That(new PlayerConsumeMail(first.Id).InvokeExecute(player, commit: true), Is.EqualTo(MetaActionResult.Success));
            Assert.That(unread.Update(player.MailInbox), Is.False, "a mail was claimed, which doesn't change whether it has been read");

            Assert.That(new PlayerDeleteMail(first.Id).InvokeExecute(player, commit: true), Is.EqualTo(MetaActionResult.Success));
            HomeMailTests.Deliver(player, "Second", (Coin, 5));
            Assert.That(unread.Update(player.MailInbox), Is.True, "one mail was deleted and another arrived");
            Assert.That(unread.Count, Is.EqualTo(1));
            Assert.That(unread.Update(player.MailInbox), Is.False);
        }
    }
}
