using Metaplay.Core;
using Metaplay.Core.InGameMail;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using NUnit.Framework;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the player's in-game mail with the game's reward (<see cref="RewardItems"/>): a mail arrives in the inbox as the SDK's
    /// endpoint sends it (<see cref="PlayerAddMail"/>), and claiming its attachments (<see cref="PlayerConsumeMail"/>) adds the items to
    /// the inventory at home, up to the inventory's cap.
    /// The server doesn't check that the belongings are home when a mail is claimed; only the client does, by offering mail only on
    /// the home screen.
    /// </summary>
    [TestFixture]
    public class MailTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static ItemTypeId Produce => TestModels.Produce;
        static ItemTypeId Coin    => TestModels.Coin;

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        /// <summary>Puts <paramref name="mail"/> in the player's inbox, as the server does when an operator sends it.</summary>
        static void Deliver(PlayerModel player, MetaInGameMail mail)
            => Assert.That(TestModels.Execute(player, new PlayerAddMail(mail, player.CurrentTime)), Is.EqualTo(MetaActionResult.Success));

        [Test]
        public void ClaimingAMail_AddsItsItemsToTheInventoryAtHome()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            player.Belongings.Inventory.Add(Produce, 2);
            SimplePlayerMail mail = TestModels.MailWith((Produce, 3), (Coin, 50), (Produce, 1));
            Deliver(player, mail);
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(2), "a mail adds nothing until it is claimed");

            Assert.That(TestModels.Execute(player, new PlayerConsumeMail(mail.Id)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(6), "rewards of one type add up");
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(50));
            Assert.That(player.MailInbox.Single().HasBeenConsumed, Is.True);
        }

        [Test]
        public void AMail_IsClaimedOnce()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            SimplePlayerMail mail = TestModels.MailWith((Coin, 10));
            Deliver(player, mail);

            Assert.That(TestModels.Execute(player, new PlayerConsumeMail(mail.Id)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(player, new PlayerConsumeMail(mail.Id)), Is.EqualTo(MetaActionResult.MailAlreadyConsumed));

            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(10));
        }

        /// <summary>
        /// A mail with attachments can be deleted only once they have been claimed, so that the player can't lose them by mistake.
        /// This is the SDK's rule (<see cref="MetaInGameMail.MustBeConsumed"/>).
        /// A mail without attachments can be deleted at once.
        /// </summary>
        [Test]
        public void AMailWithAttachments_IsDeletedOnlyOnceClaimed()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            SimplePlayerMail withItems = TestModels.MailWith((Coin, 10));
            SimplePlayerMail textOnly  = TestModels.MailWith();
            Deliver(player, withItems);
            Deliver(player, textOnly);

            Assert.That(TestModels.Execute(player, new PlayerDeleteMail(withItems.Id)), Is.EqualTo(MetaActionResult.MailNotConsumed));
            Assert.That(TestModels.Execute(player, new PlayerDeleteMail(textOnly.Id)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(player, new PlayerConsumeMail(withItems.Id)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(player, new PlayerDeleteMail(withItems.Id)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.MailInbox, Is.Empty);
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(10));
        }

        /// <summary>The inventory holds at most <see cref="Inventory.MaxCount"/> items of a type, and what doesn't fit is lost.</summary>
        [Test]
        public void ItemsThatDontFit_AreLost()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            player.Belongings.Inventory.Add(Produce, Inventory.MaxCount - 1);
            SimplePlayerMail mail = TestModels.MailWith((Produce, 5), (Coin, 7));
            Deliver(player, mail);

            Assert.That(TestModels.Execute(player, new PlayerConsumeMail(mail.Id)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(Inventory.MaxCount));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Coin), Is.EqualTo(7), "the other rewards are given in full");
        }

        /// <summary>
        /// An item type that the player's config doesn't have is not added, because no world would accept the belongings with it.
        /// The dashboard's form offers only the config's item types, but the admin API takes any id.
        /// </summary>
        [Test]
        public void AnUnknownItemType_IsNotAdded()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            SimplePlayerMail mail = TestModels.MailWith((ItemTypeId.FromString("no-such-item"), 3), (Coin, 4));
            Deliver(player, mail);

            Assert.That(TestModels.Execute(player, new PlayerConsumeMail(mail.Id)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.Belongings.Inventory.Items.Keys, Is.EquivalentTo(new[] { Coin }));
            Assert.That(player.Belongings.TryFindUnknownItemType(TestModels.Config), Is.Null);
        }

        /// <summary>
        /// The client offers mail only at home, and the server doesn't check that, so a claim made while a world has the belongings in
        /// custody, which only a modified client could send, is accepted.
        /// Its items go into the inventory at home, where they wait, and join the belongings as the world checks them out: nothing is lost
        /// or doubled.
        /// </summary>
        [Test]
        public void AClaimWhileTheBelongingsAreAway_AddsTheItemsAtHome_AndTheyJoinTheBelongingsComingBack()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            player.Belongings.Inventory.Add(Produce, 2);
            WorldModel world = TestModels.CreateWorld();
            Assert.That(TestModels.Execute(player, TestModels.CheckInTo(world, Alice)), Is.EqualTo(MetaActionResult.Success));
            CheckIn checkIn = player.Custody.CheckIn;
            Assert.That(TestModels.WorldReceives(world, checkIn, hasPlace: true), Is.EqualTo(CheckInOutcome.Accepted));
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, CheckInOutcome.Accepted));
            SimplePlayerMail mail = TestModels.MailWith((Produce, 3));
            Deliver(player, mail);

            Assert.That(TestModels.Execute(player, new PlayerConsumeMail(mail.Id)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(3), "the items wait at home");
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(2), "the belongings in custody are as they were");

            Assert.That(TestModels.Execute(world, new WorldCheckOut(Alice)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(player, new PlayerAcceptCheckOut(world.CheckOuts.Last())), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.Custody.IsHome, Is.True);
            Assert.That(player.Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(5));
        }

        /// <summary>A mail and its rewards are saved with the player, and come back as they were.</summary>
        [Test]
        public void AMail_IsSavedWithThePlayer()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Alice);
            SimplePlayerMail mail = TestModels.MailWith((Produce, 3));
            Deliver(player, mail);

            PlayerModel restored = TestModels.RestorePlayer(TestModels.Save(player));

            SimplePlayerMail restoredMail = (SimplePlayerMail)restored.MailInbox.Single().Contents;
            Assert.That(restoredMail.Id, Is.EqualTo(mail.Id));
            RewardItems reward = (RewardItems)restoredMail.Attachments.Single();
            Assert.That((reward.Item, reward.Count), Is.EqualTo((Produce, 3)));
            Assert.That(TestModels.Execute(restored, new PlayerConsumeMail(mail.Id)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(restored.Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(3));
        }
    }
}
