using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.InGameMail;
using Metaplay.Core.Localization;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using Metaplay.Core.Rewards;
using WebClient.Components.Items;
using WebClient.Components.Mail;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests the list of the player's mail that the home screen shows (<see cref="HomeMail"/>): its order, what each mail shows, the
    /// count of mail to claim, and that the list is built again only when the inbox changes.
    /// The view itself is tested end to end in <see cref="HomeMailViewTests"/>.
    /// </summary>
    [TestFixture]
    public class HomeMailTests
    {
        static readonly SharedGameConfig Config  = E2EConfig.Config;
        static readonly ItemTypeId       Coin    = Config.CoinType.Id;
        static readonly ItemTypeId       Produce = Config.Crops.Values.First().Produce.GetItem(Config).Id;
        static readonly LanguageId       English = LanguageId.FromString("en");

        internal static PlayerModel NewPlayer() =>
            PlayerModelUtil.CreateNewPlayerModel<PlayerModel>(MetaTime.Now, Config, EntityId.Create(EntityKindCore.Player, 1), name: "Alice");

        /// <summary>Puts a mail with <paramref name="title"/> and the given items as its attachments in the player's inbox, and returns it.</summary>
        internal static SimplePlayerMail Deliver(PlayerModel player, string title, params (ItemTypeId Item, int Count)[] items)
        {
            List<MetaPlayerRewardBase> attachments = items.Select(item => (MetaPlayerRewardBase)new RewardItems(item.Item, item.Count)).ToList();
            SimplePlayerMail mail = new SimplePlayerMail(English, title, $"The text of {title}", attachments, MetaGuid.NewWithTime(DateTime.UtcNow));
            Assert.That(new PlayerAddMail(mail, player.CurrentTime).InvokeExecute(player, commit: true), Is.EqualTo(MetaActionResult.Success));
            return mail;
        }

        static bool Update(HomeMail home, PlayerModel player) => home.Update(player.MailInbox, Config, player.Language);

        [Test]
        public void TheNewestMail_IsFirst_WithItsTitleTextAndAttachments()
        {
            PlayerModel player = NewPlayer();
            Deliver(player, "First", (Coin, 10));
            Deliver(player, "Second", (Produce, 3), (Coin, 1234));

            HomeMail home = new HomeMail();
            Assert.That(Update(home, player), Is.True);

            Assert.That(home.Mails.Select(mail => mail.Title), Is.EqualTo(new[] { "Second", "First" }));
            HomeMailItem second = home.Mails[0];
            Assert.That(second.Body, Is.EqualTo("The text of Second"));
            Assert.That(second.Attachments, Is.EqualTo(new[]
            {
                new HomeMailAttachment(Produce.Value, Config.Items[Produce].DisplayName, ItemIconRef.Of(Config.Items[Produce]), 3),
                new HomeMailAttachment(Coin.Value, Config.CoinType.DisplayName, ItemIconRef.Of(Config.CoinType), 1234),
            }));
            Assert.That(second.IsClaimed, Is.False);
            Assert.That(second.CanDelete, Is.False, "a mail with attachments is deleted only once they are claimed");
            Assert.That(home.NumUnclaimed, Is.EqualTo(2));
        }

        /// <summary>
        /// A mail without attachments has nothing to claim, and can be deleted at once.
        /// An attachment of an item type that the config doesn't have shows with the unknown icon and its id.
        /// </summary>
        [Test]
        public void AMailWithoutAttachments_HasNothingToClaim_AndAnUnknownItemShowsItsId()
        {
            PlayerModel player = NewPlayer();
            Deliver(player, "Just text");
            Deliver(player, "Odd", (ItemTypeId.FromString("no-such-item"), 2));

            HomeMail home = new HomeMail();
            Update(home, player);

            HomeMailItem justText = home.Mails[1];
            Assert.That((justText.Attachments.Count, justText.HasUnclaimed, justText.CanDelete), Is.EqualTo((0, false, true)));
            Assert.That(home.Mails[0].Attachments.Single(), Is.EqualTo(new HomeMailAttachment("no-such-item", "no-such-item", ItemIconRef.Unknown, 2)));
            Assert.That(home.NumUnclaimed, Is.EqualTo(1));
        }

        /// <summary>
        /// An unchanged inbox keeps the list as it is, so that the view has nothing to render.
        /// A mail that arrives, is claimed or is deleted builds a new list.
        /// A mail being read doesn't, because the list doesn't show whether a mail has been read.
        /// </summary>
        [Test]
        public void TheList_IsBuiltAgain_OnlyWhenTheInboxChanges()
        {
            PlayerModel player = NewPlayer();
            SimplePlayerMail first = Deliver(player, "First", (Coin, 10));
            HomeMail home = new HomeMail();
            Update(home, player);
            IReadOnlyList<HomeMailItem> shown = home.Mails;

            Assert.That(Update(home, player), Is.False);
            Assert.That(home.Mails, Is.SameAs(shown));

            Deliver(player, "Second");
            Assert.That(Update(home, player), Is.True, "a mail arrived");
            Assert.That(home.Mails.Select(mail => mail.Title), Is.EqualTo(new[] { "Second", "First" }));
            Assert.That(Update(home, player), Is.False);

            Assert.That(new PlayerToggleMailIsRead(first.Id, isRead: true).InvokeExecute(player, commit: true), Is.EqualTo(MetaActionResult.Success));
            Assert.That(Update(home, player), Is.False, "a mail was read");

            Assert.That(new PlayerConsumeMail(first.Id).InvokeExecute(player, commit: true), Is.EqualTo(MetaActionResult.Success));
            Assert.That(Update(home, player), Is.True, "a mail was claimed");
            Assert.That((home.Mails[1].IsClaimed, home.Mails[1].CanDelete, home.NumUnclaimed), Is.EqualTo((true, true, 0)));

            Assert.That(new PlayerDeleteMail(first.Id).InvokeExecute(player, commit: true), Is.EqualTo(MetaActionResult.Success));
            Assert.That(Update(home, player), Is.True, "a mail was deleted");
            Assert.That(home.Mails.Select(mail => mail.Title), Is.EqualTo(new[] { "Second" }));
        }
    }
}
