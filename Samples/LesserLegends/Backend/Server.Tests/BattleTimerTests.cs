using Game.Logic;
using Game.Logic.Tests;
using Game.Server.Battle;
using Metaplay.Core;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.Server.Tests
{
    /// <summary>
    /// The host's one timer: which stamp it waits for, what a stamp calls for when it fires, a timer for a stamp that is
    /// no longer the earliest, and the second look at a stamp that lapsed without moving the battle. The browser tests
    /// run with no turn deadline, so these are the only tests of it.
    /// </summary>
    [TestFixture]
    public class BattleTimerTests
    {
        static readonly MetaTime Start   = MetaTime.FromMillisecondsSinceEpoch(1_800_000_000_000);
        static readonly TimeSpan Padding = TimeSpan.FromMilliseconds(50);

        SharedGameConfig _config;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            _config = await TestGameConfig.LoadSharedAsync();
        }

        static MetaTime At(int seconds) => Start + MetaDuration.FromSeconds(seconds);

        /// <summary>A started battle with the deadline and grace clocks given, and nothing else to act on.</summary>
        BattleModel Battle(MetaTime? deadline = null, MetaTime? grace0 = null, MetaTime? grace1 = null)
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config);
            battle.Pacing.DeadlineAt   = deadline;
            battle.Pacing.DeadlineKind = BattleDeadlineKind.Turn;
            battle.Pacing.GraceEndsAt  = new List<MetaTime?> { grace0, grace1 };
            return battle;
        }

        [Test]
        public void TheTimerWaits_ForTheEarliestStamp()
        {
            Assert.That(BattleAttention.NextAttentionAt(Battle(), resultRetryAt: null), Is.Null, "nothing to wait for");
            Assert.That(BattleAttention.NextAttentionAt(Battle(deadline: At(90)), null), Is.EqualTo(At(90)));
            Assert.That(BattleAttention.NextAttentionAt(Battle(deadline: At(90), grace1: At(30)), null), Is.EqualTo(At(30)), "a grace before the deadline");
            Assert.That(BattleAttention.NextAttentionAt(Battle(deadline: At(90), grace0: At(40), grace1: At(30)), At(20)), Is.EqualTo(At(20)), "a result retry before both");
        }

        [Test]
        public void AnEndedBattle_WaitsOnlyForTheResultRetry()
        {
            BattleModel battle = Battle(deadline: At(10), grace0: At(5));
            battle.Phase = BattlePhase.Ended;

            Assert.That(BattleAttention.NextAttentionAt(battle, null), Is.Null);
            Assert.That(BattleAttention.NextAttentionAt(battle, At(15)), Is.EqualTo(At(15)));
            Assert.That(BattleAttention.Due(battle, null, At(10)).Kind, Is.EqualTo(AttentionKind.None), "an ended battle has no deadline to lapse");
            Assert.That(BattleAttention.Due(battle, null, At(5)).Kind, Is.EqualTo(AttentionKind.None), "nor a grace to run out");
        }

        [Test]
        public void AStamp_CallsForTheDeadline_ThenTheGrace_ThenTheRetry()
        {
            BattleModel battle = Battle(deadline: At(30), grace1: At(30));
            Assert.That(BattleAttention.Due(battle, At(30), At(30)).Kind, Is.EqualTo(AttentionKind.Deadline), "the deadline comes first");

            battle.Pacing.DeadlineAt = At(90);
            Attention grace = BattleAttention.Due(battle, At(30), At(30));
            Assert.That(grace.Kind, Is.EqualTo(AttentionKind.Grace), "then the grace");
            Assert.That(grace.GraceSeats, Is.EqualTo(new[] { 1 }));

            battle.Pacing.GraceEndsAt[1] = null;
            Assert.That(BattleAttention.Due(battle, At(30), At(30)).Kind, Is.EqualTo(AttentionKind.ResultRetry), "then the retry");
            Assert.That(BattleAttention.Due(battle, At(30), At(31)).Kind, Is.EqualTo(AttentionKind.None), "a stamp nothing has");
        }

        [Test]
        public void GracesEndingTogether_AreAllCovered()
        {
            // A solo player who leaves holds both seats, whose grace ends at the same time.
            Attention due = BattleAttention.Due(Battle(grace0: At(30), grace1: At(30)), null, At(30));

            Assert.That(due.Kind, Is.EqualTo(AttentionKind.Grace));
            Assert.That(due.GraceSeats, Is.EqualTo(new[] { 0, 1 }));
        }

        [Test]
        public void TheTimer_IsArmedOncePerStamp_AtTheStampPlusThePadding()
        {
            BattleTimer timer = new BattleTimer();

            Assert.That(timer.Arm(At(30), Padding), Is.EqualTo(At(30) + MetaDuration.FromTimeSpan(Padding)));
            Assert.That(timer.Arm(At(30), Padding), Is.Null, "a timer already waits for the stamp");
            Assert.That(timer.Arm(At(20), Padding), Is.EqualTo(At(20) + MetaDuration.FromTimeSpan(Padding)), "an earlier stamp gets its own timer");
            Assert.That(timer.ArmedFor, Is.EqualTo(At(20)));

            Assert.That(timer.Arm(null, Padding), Is.Null);
            Assert.That(timer.ArmedFor, Is.Null, "nothing waits");
        }

        [Test]
        public void ATimerForAStampNoLongerTheEarliest_DoesNothing()
        {
            BattleTimer timer = new BattleTimer();
            timer.Arm(At(30), Padding);
            timer.Arm(At(20), Padding);

            Assert.That(timer.Fire(At(30), current: At(20)), Is.False, "an earlier stamp came since");
            Assert.That(timer.ArmedFor, Is.EqualTo(At(20)), "the timer for the earliest still waits");
            Assert.That(timer.Fire(At(20), current: null), Is.False, "the stamp went away");
            Assert.That(timer.Fire(At(20), current: At(20)), Is.True);
        }

        [Test]
        public void AStampActedOn_ThatMovedTheBattle_GetsATimerAgain_WhenAnotherStampHasTheSameTime()
        {
            // A disconnected seat's grace ends at the same time as the turn deadline: the deadline is acted on first.
            BattleTimer timer = new BattleTimer();
            timer.Arm(At(30), Padding);
            timer.Fire(At(30), current: At(30));

            Assert.That(timer.Acted(At(30), next: At(30), moved: true), Is.Null, "no second look");
            Assert.That(timer.Arm(At(30), Padding), Is.EqualTo(At(30) + MetaDuration.FromTimeSpan(Padding)),
                "the grace gets its own timer, which fires at once");
        }

        [Test]
        public void AStampActedOn_WhoseActingFailed_GetsATimerAgain()
        {
            BattleTimer timer = new BattleTimer();
            timer.Arm(At(30), Padding);
            timer.Fire(At(30), current: At(30));

            Assert.That(timer.Arm(At(30), Padding), Is.Not.Null,
                "acting on the stamp threw, so Acted never ran: the host's next rearm still arms a timer for it");
        }

        [Test]
        public void AStampThatLapsesWithoutMovingTheBattle_GetsOnlyATimerASecondOut()
        {
            BattleTimer timer = new BattleTimer();
            timer.Arm(At(30), Padding);
            timer.Fire(At(30), current: At(30));

            Assert.That(timer.Acted(At(30), next: At(30), moved: false), Is.EqualTo(BattleTimer.NoProgressRetry));
            Assert.That(timer.Arm(At(30), Padding), Is.Null,
                "the host's rearm finds the second look waiting, and arms no timer that would fire at once for the stamp already past");
            Assert.That(timer.Acted(At(30), next: At(60), moved: false), Is.Null, "a later stamp is the earliest now");
        }

        [Test]
        public void NobodyIsPlaying_OnlyWhenEveryPersonsSeatIsCoveredAndAway()
        {
            BattleModel battle = Battle();
            Assert.That(BattleAttention.NobodyIsPlaying(battle), Is.False);

            battle.Seats[0].IsCovered   = true;
            battle.Seats[0].IsConnected = false;
            Assert.That(BattleAttention.NobodyIsPlaying(battle), Is.False, "the other player plays on");

            battle.Seats[1].IsCovered   = true;
            battle.Seats[1].IsConnected = true;
            Assert.That(BattleAttention.NobodyIsPlaying(battle), Is.False, "a covered seat's player still connected may watch");

            battle.Seats[1].IsConnected = false;
            Assert.That(BattleAttention.NobodyIsPlaying(battle), Is.True);

            BattleModel withSidekick = BattleTestHelper.CreateStarted(_config, seat1: SeatKind.Sidekick);
            withSidekick.Seats[0].IsCovered   = true;
            withSidekick.Seats[0].IsConnected = false;
            Assert.That(BattleAttention.NobodyIsPlaying(withSidekick), Is.True, "the sidekick is not a person");
        }
    }
}
