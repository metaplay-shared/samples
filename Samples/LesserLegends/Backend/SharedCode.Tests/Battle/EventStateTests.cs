using Metaplay.Core;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Logic.Tests
{
    /// <summary>
    /// The client draws the screens around the board from the model as it stood when each event was emitted
    /// (BattlePresenter.Shown). These tests hold the rules to that: every event is emitted only once the model shows
    /// what the event says. Each event type states what the model must show with it, and an event type with no such
    /// statement fails, so a new event cannot be added without one.
    /// </summary>
    [TestFixture]
    public class EventStateTests : BattleFixture
    {
        /// <summary>Checks the model against each event as the rules emit it, and counts the event types seen.</summary>
        class ModelChecker : IBattleModelClientListener
        {
            readonly BattleModel _battle;
            public HashSet<Type> Seen { get; } = new HashSet<Type>();

            public ModelChecker(BattleModel battle)
            {
                _battle = battle;
                battle.ClientListener = this;
            }

            // The gold of every kill so far, which the battle's gold must already hold when the next kill is shown.
            int _goldSoFar;

            public void OnActionExecuted() { }

            public void OnBattleEvent(BattleEvent ev)
            {
                Seen.Add(ev.GetType());
                BattleModel b = _battle;
                string name = ev.GetType().Name;
                switch (ev)
                {
                    case BattleStartedEvent started:
                        Assert.That(b.Island, Is.EqualTo(started.Island), name);
                        break;

                    case RoundStartedEvent round:
                        Assert.That((b.Phase, b.Round), Is.EqualTo((BattlePhase.Heroes, round.Round)), name);
                        Assert.That(b.RetreatCalledBy, Is.EqualTo(BattleSeats.None), $"{name}: no retreat called yet");
                        foreach (HeroState hero in b.Heroes)
                        {
                            Assert.That((hero.CardsPlayed, hero.Shield), Is.EqualTo((0, 0)), $"{name}: card plays and shield are fresh");
                            Assert.That(hero.ActiveCard, Is.Null, $"{name}: no card in play");
                        }
                        break;

                    case FigureSpawnedEvent spawned:
                    {
                        Figure figure = b.FigureById(spawned.FigureId);
                        Assert.That(figure, Is.Not.Null, name);
                        Assert.That((figure.Alive, figure.Pos, figure.Hp), Is.EqualTo((true, spawned.Pos, spawned.Hp)), name);
                        if (figure.IsHero)
                            Assert.That(b.Heroes.Count, Is.GreaterThan(figure.Seat), $"{name}: the hero's state exists");
                        break;
                    }

                    case HeroRevivedEvent revived:
                    {
                        Figure figure = b.FigureById(revived.FigureId);
                        Assert.That((figure.Alive, figure.Pos, figure.Hp), Is.EqualTo((true, revived.Pos, revived.Hp)), name);
                        break;
                    }

                    case CardsDrawnEvent drawn:
                        Assert.That(b.Heroes[drawn.Seat].Hand.Count, Is.GreaterThanOrEqualTo(drawn.Count), $"{name}: the cards are in hand");
                        if (b.Phase == BattlePhase.Heroes)
                            Assert.That(b.Heroes[drawn.Seat].TurnEnded, Is.False, $"{name}: the hero takes part in the turn");
                        break;

                    case ReshuffledEvent reshuffled:
                        Assert.That(b.Heroes[reshuffled.Seat].Discard, Is.Empty, $"{name}: the discard pile is back in the draw pile");
                        break;

                    case HeroTurnEndedEvent ended:
                        Assert.That(b.IsHeroActing(ended.Seat), Is.False, name);
                        break;

                    case EnemyPhaseStartedEvent:
                        Assert.That(b.Phase, Is.EqualTo(BattlePhase.Enemies), name);
                        Assert.That(b.Pacing.DeadlineAt, Is.Null, $"{name}: no deadline while the enemies act");
                        break;

                    case TurnStartedEvent turn:
                    {
                        Figure figure = b.FigureById(turn.FigureId);
                        Assert.That((b.Phase, figure.IsHero, figure.Alive), Is.EqualTo((BattlePhase.Enemies, false, true)), name);
                        break;
                    }

                    case TurnEndedEvent:
                        Assert.That(b.Phase, Is.EqualTo(BattlePhase.Enemies), name);
                        break;

                    case CardPlayedEvent played:
                        Assert.That(b.Heroes[played.Seat].Hand, Does.Not.Contain(played.Card), $"{name}: the card left the hand");
                        break;

                    case ShieldGainedEvent shield:
                        Assert.That(b.Heroes[b.FigureById(shield.FigureId).Seat].Shield, Is.EqualTo(shield.ShieldAfter), name);
                        break;

                    case AutoStepEvent auto:
                    {
                        HeroState hero = b.Heroes[auto.Seat];
                        Assert.That(hero.HasActiveCard, Is.True, $"{name}: the card is in play");
                        // The card in play marks the step it is on as the one resolving.
                        ActionStep current = BattleRules.EffectiveSteps(b, auto.Seat, b.Content.Cards[hero.ActiveCard])[hero.StepIndex];
                        Assert.That((current.Op, current.Amount), Is.EqualTo((auto.Step.Op, auto.Step.Amount)),
                            $"{name}: the step resolving is the hero's current step");
                        break;
                    }

                    case MovedEvent moved:
                        Assert.That(b.FigureById(moved.FigureId).Pos, Is.EqualTo(moved.Path[^1]), name);
                        break;

                    case PushedEvent pushed:
                        Assert.That(b.FigureById(pushed.FigureId).Pos, Is.EqualTo(pushed.Path[^1]), name);
                        break;

                    case AttackEvent attack:
                    {
                        Figure target = b.FigureById(attack.TargetId);
                        Assert.That((target.Hp, target.Alive), Is.EqualTo((attack.HpAfter, !attack.Felled)), name);
                        break;
                    }

                    case SplashEvent splash:
                    {
                        Figure target = b.FigureById(splash.TargetId);
                        Assert.That((target.Hp, target.Alive), Is.EqualTo((splash.HpAfter, !splash.Felled)), name);
                        break;
                    }

                    case HealedEvent healed:
                        Assert.That(b.FigureById(healed.TargetId).Hp, Is.EqualTo(healed.HpAfter), name);
                        break;

                    case ScoreChangedEvent score:
                        _goldSoFar += score.Gold;
                        Assert.That((b.Score, b.Gold), Is.EqualTo((score.Score, _goldSoFar)), $"{name}: the score and the gold looted so far");
                        break;

                    case RetreatEvent retreat when retreat.Called:
                        // A call that ends the battle at once is followed by the battle's end; any other waits for an answer.
                        bool ends = b.IsEnded || !BattleRules.RetreatWaitsForAnswer(b, retreat.Seat);
                        Assert.That(b.RetreatCalledBy, Is.EqualTo(ends ? BattleSeats.None : retreat.Seat), name);
                        break;

                    case RetreatEvent:
                        Assert.That((b.RetreatCalledBy, b.RetreatVetoUsed, b.RetreatVetoedSeat), Is.Not.EqualTo((BattleSeats.None, false, BattleSeats.None)), name);
                        Assert.That((b.RetreatCalledBy, b.RetreatVetoUsed), Is.EqualTo((BattleSeats.None, true)), $"{name}: the veto is spent");
                        break;

                    case BattleEndedEvent ended:
                        Assert.That(b.Phase, Is.EqualTo(BattlePhase.Ended), name);
                        Assert.That(b.Result?.Outcome, Is.EqualTo(ended.Outcome), name);
                        break;

                    default:
                        Assert.Fail($"{name} has no statement here of what the model shows with it. Add one.");
                        break;
                }
            }
        }

        /// <summary>Play a card and skip every step that waits for a pick, so only the steps that resolve on their own run.</summary>
        static void PlaySkippingPicks(BattleModel battle, int seat, string card)
        {
            Play(battle, seat, card);
            while (BattleRules.CurrentStep(battle, seat) != null)
                Do(battle, seat, new SkipStepIntent());
        }

        [Test]
        public void EveryEvent_IsEmittedOnceTheModelShowsIt()
        {
            HashSet<Type> seen = new HashSet<Type>();

            // Whole battles on every island, played by the sidekick policy with every card a level-10 deck holds.
            foreach (IslandInfo island in Config.Islands.Values)
            {
                BattleModel battle = BattleTestHelper.Create(Config, SeatKind.Sidekick, SeatKind.Sidekick, level: 10);
                foreach (BattleSeat seat in battle.Seats)
                    seat.IslandVote = island.Id;
                ModelChecker checker = new ModelChecker(battle);
                BattleRules.StartBattle(battle, RandomPCG.CreateFromSeed(1));
                BattleTestHelper.PlayOut(battle, seed: 1);
                seen.UnionWith(checker.Seen);
            }

            // A retreat called and vetoed; and a second call, which ends the battle now that the veto is spent.
            if (BattleRules.RetreatEnabled)
            {
                BattleModel battle = BattleTestHelper.CreateStarted(Config);
                battle.Round = Config.Global.EarliestRetreatRound + 1;
                ModelChecker checker = new ModelChecker(battle);
                Do(battle, 0, new RetreatIntent(true));
                Do(battle, 1, new RetreatAnswerIntent(false));
                Do(battle, 1, new RetreatIntent(true));
                Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Retreated));
                seen.UnionWith(checker.Seen);
            }

            // A step that resolves on its own (shield) and a kill with a KillSplash Deed, which no deck the
            // battles above draw from is sure to reach.
            {
                BattleModel battle = Empty();
                PlaceHero(battle, 0, Cell(6, 3));
                battle.Heroes[0].Deeds.Add(Deed("bellcracked"));
                Figure victim = AddEnemy(battle, "guard", Cell(7, 3));
                AddEnemy(battle, "guard", Cell(8, 3));
                victim.Hp = 1;
                ModelChecker checker = new ModelChecker(battle);
                PlayTo(battle, 0, "ic6", StepOp.Attack);
                Do(battle, 0, new TargetIntent(victim.Id));
                PlaySkippingPicks(battle, 0, "ic9");
                seen.UnionWith(checker.Seen);
            }

            // Every event type was checked at least once, apart from the retreat's while retreats are switched off.
            List<string> unseen = typeof(BattleEvent).Assembly.GetTypes()
                .Where(type => type.IsSubclassOf(typeof(BattleEvent)) && !type.IsAbstract && !seen.Contains(type))
                .Where(type => BattleRules.RetreatEnabled || type != typeof(RetreatEvent))
                .Select(type => type.Name).ToList();
            Assert.That(unseen, Is.Empty, "event types these battles never emitted");
        }
    }
}
