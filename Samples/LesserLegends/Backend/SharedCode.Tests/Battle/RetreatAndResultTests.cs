using Metaplay.Core;
using NUnit.Framework;

namespace Game.Logic.Tests
{
    /// <summary>Calling and answering a retreat, abandoning a battle, and how the final result is worked out.</summary>
    [TestFixture]
    public class RetreatAndResultTests : BattleFixture
    {
        /// <summary>A battle in the party turn of the first round a retreat may be called in.</summary>
        BattleModel RetreatAllowed(SeatKind seat1 = SeatKind.Human, BattleTimings timings = default)
        {
            RequireRetreat();
            BattleModel battle = Empty(seat1, timings: timings);
            battle.Round = Config.Global.EarliestRetreatRound + 1;
            return battle;
        }

        /// <summary>Skip the calling test while retreats are switched off (<see cref="BattleRules.RetreatEnabled"/>).</summary>
        static void RequireRetreat()
        {
            if (!BattleRules.RetreatEnabled)
                Assert.Ignore("Retreat is disabled (BattleRules.RetreatEnabled).");
        }

        #region Retreat

        [Test]
        public void Retreat_IsNeverAllowedWhileDisabled()
        {
            if (BattleRules.RetreatEnabled)
                Assert.Ignore("Retreat is enabled.");
            BattleModel battle = Empty();
            battle.Round = Config.Global.EarliestRetreatRound + 1;
            Assert.That(BattleRules.RetreatRoundReached(battle), Is.True, "only the switch bars the call");
            Assert.That(Submit(battle, 0, new RetreatIntent(true)), Is.Not.EqualTo(BattleRefusal.None));
        }

        [Test]
        public void Retreat_IsNotAllowedUpToTheEarliestRound()
        {
            RequireRetreat();
            BattleModel battle = Empty();
            battle.Round = Config.Global.EarliestRetreatRound;
            Assert.That(Submit(battle, 0, new RetreatIntent(true)), Is.EqualTo(BattleRefusal.WrongPhase));

            battle.Round++;
            Assert.That(Submit(battle, 0, new RetreatIntent(true)), Is.EqualTo(BattleRefusal.None));
        }

        [Test]
        public void Retreat_CanBeCalledAfterPlayingCardsAndAfterEndingTheTurn()
        {
            BattleModel battle = RetreatAllowed();
            Play(battle, 0, "ic4");
            Assert.That(Submit(battle, 0, new RetreatIntent(true)), Is.EqualTo(BattleRefusal.None), "a card in play does not bar a call");
            Do(battle, 0, new RetreatIntent(false));
            Do(battle, 0, new SkipStepIntent());
            Do(battle, 0, new EndTurnIntent());
            Assert.That(Submit(battle, 0, new RetreatIntent(true)), Is.EqualTo(BattleRefusal.None), "a hero who has ended its turn can still call");
        }

        [Test]
        public void Retreat_WithASidekickPartner_EndsAtOnce()
        {
            BattleModel battle = RetreatAllowed(SeatKind.Sidekick);
            battle.Score = 100;

            Do(battle, 0, new RetreatIntent(true));

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Ended));
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Retreated));
            Assert.That(battle.Result.FinalScore, Is.EqualTo(100), "the party keeps its score at full health");
        }

        [Test]
        public void Retreat_WhenOnePlayerPlaysBothHeroes_EndsAtOnce()
        {
            BattleModel battle = RetreatAllowed();
            battle.Seats[1].PlayerId = battle.Seats[0].PlayerId;
            Assert.That(battle.IsOnePlayer, Is.True);

            Do(battle, 1, new RetreatIntent(true));

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Ended));
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Retreated));
        }

        [Test]
        public void Retreat_WithAHumanPartner_NeedsAgreement()
        {
            BattleModel battle = RetreatAllowed();
            RecordingBattleListener events = Record(battle);

            Do(battle, 0, new RetreatIntent(true));
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes));
            Assert.That(battle.RetreatCalledBy, Is.EqualTo(0));
            RetreatEvent called = (RetreatEvent)events.Events.Find(ev => ev is RetreatEvent);
            Assert.That(called.Seat, Is.EqualTo(0));
            Assert.That(called.Called, Is.True);

            Assert.That(Submit(battle, 0, new RetreatAnswerIntent(true)), Is.EqualTo(BattleRefusal.Illegal), "the caller cannot answer its own call");
            Assert.That(Submit(battle, 1, new RetreatIntent(true)), Is.EqualTo(BattleRefusal.Illegal), "a call is already waiting");

            Do(battle, 1, new RetreatAnswerIntent(true));
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Ended));
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Retreated));
        }

        [Test]
        public void RetreatAnswer_NeedsACall()
        {
            BattleModel battle = Empty();
            battle.Round = Config.Global.EarliestRetreatRound + 1;
            Assert.That(Submit(battle, 1, new RetreatAnswerIntent(true)), Is.EqualTo(BattleRefusal.Illegal));
            Assert.That(Submit(battle, 1, new RetreatAnswerIntent(false)), Is.EqualTo(BattleRefusal.Illegal));
        }

        [Test]
        public void Retreat_AWaitingCallHoldsTheRoundBack_UntilWithdrawn()
        {
            BattleModel battle = RetreatAllowed();
            int round = battle.Round;
            Do(battle, 0, new RetreatIntent(true));
            EndPartyTurn(battle);
            Assert.That(battle.Round, Is.EqualTo(round), "both have ended but the call is unanswered");
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes));

            Assert.That(Submit(battle, 1, new RetreatIntent(false)), Is.EqualTo(BattleRefusal.Illegal), "only the caller withdraws");
            Do(battle, 0, new RetreatIntent(false));

            Assert.That(battle.RetreatCalledBy, Is.EqualTo(BattleSeats.None));
            Assert.That(battle.Round, Is.EqualTo(round + 1), "the enemies acted and the next round began");
        }

        [Test]
        public void Retreat_VetoIsSpentOnce_AndTheNextCallGoesThrough()
        {
            BattleModel battle = RetreatAllowed();
            RecordingBattleListener events = Record(battle);
            Do(battle, 0, new RetreatIntent(true));
            Do(battle, 1, new RetreatAnswerIntent(false));

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes));
            Assert.That(battle.RetreatVetoUsed, Is.True);
            Assert.That(battle.RetreatCalledBy, Is.EqualTo(BattleSeats.None));
            RetreatEvent veto = (RetreatEvent)events.Events.FindLast(ev => ev is RetreatEvent);
            Assert.That(veto.Seat, Is.EqualTo(1));
            Assert.That(veto.Called, Is.False);

            Do(battle, 1, new RetreatIntent(true));
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Ended), "with the veto spent, a call needs no answer");
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Retreated));
        }

        [Test]
        public void Retreat_VetoedSeat_CannotCallAgainUntilTheNextRound()
        {
            BattleModel battle = RetreatAllowed();
            int round = battle.Round;
            Do(battle, 0, new RetreatIntent(true));
            Do(battle, 1, new RetreatAnswerIntent(false));

            Assert.That(battle.RetreatVetoedSeat, Is.EqualTo(0));
            Assert.That(Submit(battle, 0, new RetreatIntent(true)), Is.EqualTo(BattleRefusal.Illegal), "the vetoed seat waits a round");

            EndPartyTurn(battle);
            Assert.That(battle.Round, Is.EqualTo(round + 1));
            Assert.That(battle.RetreatVetoedSeat, Is.EqualTo(BattleSeats.None));

            Do(battle, 0, new RetreatIntent(true));
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Ended), "in a later round, the veto is spent and the call needs no answer");
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Retreated));
        }

        [Test]
        public void Retreat_TakenBack_CanBeCalledAgainInTheSameRound()
        {
            BattleModel battle = RetreatAllowed();
            Do(battle, 0, new RetreatIntent(true));
            Do(battle, 0, new RetreatIntent(false));
            Assert.That(Submit(battle, 0, new RetreatIntent(true)), Is.EqualTo(BattleRefusal.None), "only a veto bars a repeat call");
        }

        [Test]
        public void Retreat_RecordsOnlyTheRoundsPlayed()
        {
            BattleModel battle = RetreatAllowed(SeatKind.Sidekick);
            int round = battle.Round;

            Do(battle, 0, new RetreatIntent(true));

            Assert.That(battle.Result.Rounds, Is.EqualTo(round - 1), "the round whose party turn was open was not finished");
        }

        [Test]
        public void Abandon_DuringAPartyTurn_RecordsOnlyTheRoundsPlayed()
        {
            BattleModel battle = Empty();
            new BattleAbandon().InvokeExecute(battle, commit: true);
            Assert.That(battle.Result.Rounds, Is.EqualTo(0), "round 1 was not finished");
        }

        [Test]
        public void Retreat_VetoAfterBothHaveEnded_LetsTheEnemiesAct()
        {
            BattleModel battle = RetreatAllowed();
            int round = battle.Round;
            Do(battle, 0, new RetreatIntent(true));
            EndPartyTurn(battle);

            Do(battle, 1, new RetreatAnswerIntent(false));

            Assert.That(battle.Round, Is.EqualTo(round + 1));
        }

        [Test]
        public void Retreat_CoveringTheSeatThatMustAnswer_LetsTheCallThrough()
        {
            BattleModel battle = RetreatAllowed();
            Do(battle, 0, new RetreatIntent(true));

            BattleCoverSeat cover = new BattleCoverSeat(1);
            Assert.That(cover.Check(battle), Is.EqualTo(BattleRefusal.None));
            cover.InvokeExecute(battle, commit: true);

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Ended));
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Retreated));
        }

        [Test]
        public void Retreat_CoveringTheCaller_LeavesTheCallWaiting()
        {
            BattleModel battle = RetreatAllowed();
            Do(battle, 0, new RetreatIntent(true));
            new BattleCoverSeat(0).InvokeExecute(battle, commit: true);

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes));
            Assert.That(battle.RetreatCalledBy, Is.EqualTo(0));
        }

        [Test]
        public void CoverSeat_IsRefusedForASidekickOrACoveredSeat()
        {
            BattleModel battle = Empty(SeatKind.Sidekick);
            Assert.That(new BattleCoverSeat(1).Check(battle), Is.EqualTo(BattleRefusal.Illegal));
            new BattleCoverSeat(0).InvokeExecute(battle, commit: true);
            Assert.That(battle.Seats[0].IsCovered, Is.True);
            Assert.That(new BattleCoverSeat(0).Check(battle), Is.EqualTo(BattleRefusal.Illegal));
            Assert.That(new BattleCoverSeat(2).Check(battle), Is.EqualTo(BattleRefusal.NotASeat));
        }

        [Test]
        public void TurnDeadline_WithNoCall_IsRefused()
        {
            BattleModel battle = Empty(timings: new BattleTimings { Turn = MetaDuration.FromSeconds(90) });
            Assert.That(battle.Pacing.DeadlineKind, Is.EqualTo(BattleDeadlineKind.Turn));
            Assert.That(new BattleDeadlineLapsed(BattleDeadlineKind.Turn, 1).Check(battle), Is.EqualTo(BattleRefusal.Illegal), "no call: the host plays the heroes out instead");
        }

        [Test]
        public void TurnDeadline_WithAWaitingCall_Retreats()
        {
            BattleTimings paced = new BattleTimings { Turn = MetaDuration.FromSeconds(90) };
            BattleModel battle = RetreatAllowed(timings: paced);

            Do(battle, 0, new RetreatIntent(true));
            BattleDeadlineLapsed lapse = new BattleDeadlineLapsed(BattleDeadlineKind.Turn, 1);
            Assert.That(lapse.Check(battle), Is.EqualTo(BattleRefusal.None));
            lapse.InvokeExecute(battle, commit: true);

            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Retreated));
        }

        [Test]
        public void Abandon_DuringTheMuster_IsAbandoned()
        {
            BattleModel battle = BattleTestHelper.Create(Config);
            new BattleAbandon().InvokeExecute(battle, commit: true);
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Abandoned));
            Assert.That(new BattleAbandon().Check(battle), Is.EqualTo(BattleRefusal.WrongPhase), "already ended");
        }

        [Test]
        public void Abandon_AfterTheStart_IsScoredAsARetreat()
        {
            BattleModel battle = Empty();
            battle.Score = 70;
            new BattleAbandon().InvokeExecute(battle, commit: true);
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Retreated));
            Assert.That(battle.Result.FinalScore, Is.EqualTo(70));
        }

        [Test]
        public void SeatAction_IsRefusedOnceTheBattleHasEnded()
        {
            BattleModel battle = Empty(SeatKind.Sidekick);
            new BattleAbandon().InvokeExecute(battle, commit: true);
            Assert.That(Submit(battle, 0, new EndTurnIntent()), Is.EqualTo(BattleRefusal.WrongPhase));
            Assert.That(Submit(battle, 2, new EndTurnIntent()), Is.EqualTo(BattleRefusal.NotASeat));
        }

        [Test]
        public void ResultAck_IsRecordedPerHumanSeat()
        {
            BattleModel battle = Empty(SeatKind.Sidekick);
            Assert.That(new BattleSetResultAck(0).Check(battle), Is.EqualTo(BattleRefusal.Illegal), "not ended yet");
            new BattleAbandon().InvokeExecute(battle, commit: true);

            Assert.That(battle.AllSeatsAcked, Is.False);
            new BattleSetResultAck(0).InvokeExecute(battle, commit: true);
            Assert.That(battle.AllSeatsAcked, Is.True, "the sidekick's seat needs no ack");
        }

        #endregion

        #region Result

        [Test]
        public void Result_HealthFactorScalesTheScore()
        {
            Assert.That(Config.Global.HealthScorePercent, Is.EqualTo(30), "test setup: the numbers below assume 30%");
            BattleModel battle = Empty();
            Figure thessa = battle.HeroFigure(0);
            Figure evadne = battle.HeroFigure(1);
            Assert.That(thessa.MaxHp + evadne.MaxHp, Is.EqualTo(18), "test setup");
            battle.Score = 200;
            thessa.Hp = 5;
            evadne.Hp = 4;

            BattleRules.End(battle, BattleOutcome.Completed);

            // 200 * (70% + 30% * 9/18) = 170.
            Assert.That(battle.Result.FinalScore, Is.EqualTo(170));
        }

        [Test]
        public void Result_ADownedHeroCountsAsNoHealth()
        {
            BattleModel battle = Empty();
            battle.Score = 180;
            battle.HeroFigure(0).Hp    = 5;
            battle.HeroFigure(0).Alive = false;

            BattleRules.End(battle, BattleOutcome.Retreated);

            // 180 * (70% + 30% * 8/18) = 150.
            Assert.That(battle.Result.FinalScore, Is.EqualTo(150));
        }

        [Test]
        public void Result_WipeKeepsAShareWithoutTheHealthFactor()
        {
            BattleModel battle = Empty();
            battle.Score = 101;
            battle.Gold  = 31;
            BattleRules.End(battle, BattleOutcome.Wiped);
            Assert.That(battle.Result.FinalScore, Is.EqualTo(101 * Config.Global.WipeKeepPercent / 100));
            Assert.That(battle.Result.Gold, Is.EqualTo(31 * Config.Global.WipeKeepPercent / 100), "a wipe keeps the same share of the loot");
        }

        [Test]
        public void Result_AbandonedPaysNothing()
        {
            BattleModel battle = Empty();
            battle.Score = 300;
            battle.Gold  = 20;
            BattleRules.End(battle, BattleOutcome.Abandoned);
            Assert.That(battle.Result.Gold, Is.EqualTo(0));
            Assert.That(battle.Result.FinalScore, Is.EqualTo(0));
            Assert.That(battle.Result.Tier, Is.EqualTo(LegendTier.None));
            Assert.That(battle.Result.Renown, Is.EqualTo(0));
        }

        [Test]
        public void Result_TierFollowsTheIslandThresholds()
        {
            IslandInfo agora = Config.Islands[Island("agora")];
            (int Score, LegendTier Tier)[] cases =
            {
                (0, LegendTier.None),
                (agora.FootnoteScore - 1, LegendTier.None),
                (agora.FootnoteScore, LegendTier.Footnote),
                (agora.SongScore - 1, LegendTier.Footnote),
                (agora.SongScore, LegendTier.Song),
                (agora.LegendScore - 1, LegendTier.Song),
                (agora.LegendScore, LegendTier.Legend),
                (agora.LegendScore + 500, LegendTier.Legend),
            };
            foreach ((int score, LegendTier tier) in cases)
            {
                BattleModel battle = Empty();
                battle.Score = score;

                BattleRules.End(battle, BattleOutcome.Completed);

                Assert.That(battle.Result.Tier, Is.EqualTo(tier), $"score {score}");
            }
        }

        [TestCase(LegendTier.None)]
        [TestCase(LegendTier.Footnote)]
        [TestCase(LegendTier.Song)]
        [TestCase(LegendTier.Legend)]
        public void Result_RenownFollowsTheTier(LegendTier tier)
        {
            IslandInfo  agora  = Config.Islands[Island("agora")];
            BattleModel battle = Empty();
            battle.Score = tier switch
            {
                LegendTier.Legend   => agora.LegendScore,
                LegendTier.Song     => agora.SongScore,
                LegendTier.Footnote => agora.FootnoteScore,
                _                   => 0,
            };

            BattleRules.End(battle, BattleOutcome.Completed);

            int expected = tier switch
            {
                LegendTier.Legend   => Config.Global.RenownLegend,
                LegendTier.Song     => Config.Global.RenownSong,
                LegendTier.Footnote => Config.Global.RenownFootnote,
                _                   => Config.Global.RenownNoTier,
            };
            Assert.That(battle.Result.Tier, Is.EqualTo(tier));
            Assert.That(battle.Result.Renown, Is.EqualTo(expected));
        }

        [Test]
        public void Result_RecordsTheBattle()
        {
            BattleModel battle = Empty();
            // The round cap ends a battle between rounds, after the enemy phase of the last one.
            battle.Phase = BattlePhase.Enemies;
            battle.Round = 5;
            battle.Kills = 7;
            battle.Gold  = 23;
            RecordingBattleListener events = Record(battle);

            BattleRules.End(battle, BattleOutcome.Completed);

            BattleResult result = battle.Result;
            Assert.That(result.Rounds, Is.EqualTo(5));
            Assert.That(result.Kills, Is.EqualTo(7));
            Assert.That(result.Gold, Is.EqualTo(23), "the whole loot, whatever the party's health");
            Assert.That(result.Island, Is.EqualTo(Island("agora")));
            Assert.That(battle.IsEnded, Is.True);
            Assert.That(events.Events[^1], Is.InstanceOf<BattleEndedEvent>());
        }

        #endregion
    }
}
