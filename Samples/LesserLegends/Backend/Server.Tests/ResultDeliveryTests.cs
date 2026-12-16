using Game.Logic;
using Game.Logic.Tests;
using Game.Server.Battle;
using Metaplay.Core;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Server.Tests
{
    /// <summary>
    /// Delivering a battle's result: who is owed one, how the attempts are counted and when the battle gives up, and how
    /// long the battle is kept alive for it.
    /// </summary>
    [TestFixture]
    public class ResultDeliveryTests
    {
        static readonly MetaTime Start    = MetaTime.FromMillisecondsSinceEpoch(1_800_000_000_000);
        static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);
        const int                Max      = 3;

        SharedGameConfig _config;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            _config = await TestGameConfig.LoadSharedAsync();
        }

        [Test]
        public void DeliveryStartsOnce()
        {
            ResultDelivery delivery = new ResultDelivery();
            Assert.That(delivery.TryStart(), Is.True);
            Assert.That(delivery.TryStart(), Is.False);
        }

        [Test]
        public void TheResultIsOfferedAgain_UntilTheAttemptsAreUsedUp()
        {
            ResultDelivery delivery = new ResultDelivery();
            MetaTime       now      = Start;
            for (int attempt = 1; attempt < Max; attempt++)
            {
                delivery.BeginAttempt();
                Assert.That(delivery.RetryAt, Is.Null, "no retry is due while an attempt runs");
                Assert.That(delivery.EndAttempt(allAcked: false, now, Max, Interval), Is.EqualTo(DeliveryOutcome.Retry));
                Assert.That(delivery.RetryAt, Is.EqualTo(now + MetaDuration.FromTimeSpan(Interval)));
                now = delivery.RetryAt.Value;
            }

            delivery.BeginAttempt();
            Assert.That(delivery.EndAttempt(allAcked: false, now, Max, Interval), Is.EqualTo(DeliveryOutcome.GaveUp));
            Assert.That(delivery.Attempts, Is.EqualTo(Max));
            Assert.That(delivery.RetryAt, Is.Null, "nothing more is due");
        }

        [Test]
        public void DeliveryEnds_OnceEverySeatHasRecordedTheResult()
        {
            ResultDelivery delivery = new ResultDelivery();
            delivery.BeginAttempt();
            Assert.That(delivery.EndAttempt(allAcked: false, Start, Max, Interval), Is.EqualTo(DeliveryOutcome.Retry));
            delivery.BeginAttempt();
            Assert.That(delivery.EndAttempt(allAcked: true, Start, Max, Interval), Is.EqualTo(DeliveryOutcome.Delivered));
            Assert.That(delivery.RetryAt, Is.Null);

            ResultDelivery last = new ResultDelivery();
            for (int attempt = 0; attempt < Max; attempt++)
                last.BeginAttempt();
            Assert.That(last.EndAttempt(allAcked: true, Start, Max, Interval), Is.EqualTo(DeliveryOutcome.Delivered), "the last attempt can still succeed");
        }

        [Test]
        public void TheWakelock_OutlastsEveryAttempt()
        {
            // The battle stays alive until the last attempt has been made, even when each attempt's asks time out.
            ResultDelivery delivery = new ResultDelivery();
            MetaTime       now      = Start;
            delivery.BeginAttempt();
            while (delivery.EndAttempt(allAcked: false, now, Max, Interval) == DeliveryOutcome.Retry)
            {
                now = delivery.RetryAt.Value;
                delivery.BeginAttempt();
            }
            TimeSpan lastAttemptAt = (now - Start).ToTimeSpan();

            Assert.That(ResultDelivery.WakelockDuration(Interval, Max), Is.GreaterThan(lastAttemptAt + Interval));
        }

        [Test]
        public void EachPlayer_IsOwedOneResult()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config);
            List<ResultRecipient> recipients = ResultDelivery.Recipients(battle);

            Assert.That(recipients.Select(r => r.Seats.Single()), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(recipients[0].Partner, Is.SameAs(battle.Seats[1]));
            Assert.That(recipients[1].Partner, Is.SameAs(battle.Seats[0]));
            Assert.That(recipients.All(r => r.OtherHeroes.Count == 0));

            battle.ResultAcked[0] = true;
            Assert.That(ResultDelivery.Recipients(battle).Select(r => r.Roster), Is.EqualTo(new[] { battle.Seats[1] }), "a recorded result is not offered again");
        }

        [Test]
        public void ThePlayerOfBothSeats_IsOwedOneResult_NamingBothHeroes()
        {
            BattleModel battle = BattleTestHelper.Create(_config);
            battle.Seats[1].PlayerId = battle.Seats[0].PlayerId;

            List<ResultRecipient> recipients = ResultDelivery.Recipients(battle);

            Assert.That(recipients, Has.Count.EqualTo(1));
            Assert.That(recipients[0].Seats, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(recipients[0].Roster.Hero, Is.EqualTo(BattleTestHelper.Thessa), "the first seat's hero leads the result");
            Assert.That(recipients[0].OtherHeroes, Is.EqualTo(new[] { BattleTestHelper.Evadne }));
            Assert.That(recipients[0].Partner, Is.Null, "nobody else is in the battle");
        }

        [Test]
        public void TheSidekick_IsOwedNoResult_ButIsNamedAsThePartner()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config, seat1: SeatKind.Sidekick);
            List<ResultRecipient> recipients = ResultDelivery.Recipients(battle);

            Assert.That(recipients, Has.Count.EqualTo(1));
            Assert.That(recipients[0].Partner.Kind, Is.EqualTo(SeatKind.Sidekick));
        }
    }
}
