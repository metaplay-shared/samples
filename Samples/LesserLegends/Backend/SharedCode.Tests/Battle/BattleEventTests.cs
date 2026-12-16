using NUnit.Framework;
using System;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>
    /// The event stream a client animates from: the events of a party turn, in the order the rules resolved them,
    /// with the values the client needs.
    /// </summary>
    [TestFixture]
    public class BattleEventTests : BattleFixture
    {
        /// <summary>Writes each notification as a line: the action starting, each event and the action's end.</summary>
        class NotificationLog : IBattleModelClientListener
        {
            public List<string> Lines { get; } = new List<string>();

            public void OnActionStarting(BattleAction action)
                => Lines.Add(action is BattleSeatAction seat ? $"start seat {seat.Seat} request {seat.RequestId}" : $"start {action.GetType().Name}");
            public void OnBattleEvent(BattleEvent ev) => Lines.Add(ev.GetType().Name);
            public void OnActionExecuted() => Lines.Add("executed");
        }

        [Test]
        public void Action_IsNamedBeforeItsEvents()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(6, 3));
            NotificationLog log = new NotificationLog();
            battle.ClientListener = log;

            BattleSeatAction play = new BattleSeatAction(0, 1, new PlayCardIntent(Card("ic6")), requestId: 7);
            Assert.That(play.Check(battle), Is.EqualTo(BattleRefusal.None));
            play.InvokeExecute(battle, commit: true);

            Assert.That(log.Lines, Is.EqualTo(new List<string> { "start seat 0 request 7", nameof(CardPlayedEvent), "executed" }),
                "the client tells the partner's play from its own by the action, so it must know the action before its events");
        }

        [Test]
        public void HeroTurn_PlayMoveAttackKill_EmitsOrderedEvents()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(6, 3));
            Figure guard = AddEnemy(battle, "guard", Cell(3, 3));
            guard.Hp = 1;
            RecordingBattleListener listener = Record(battle);

            // Make an Entrance: move 3; attack 2.
            Play(battle, 0, "ic6");
            Do(battle, 0, new MoveIntent(Cell(4, 3)));
            Do(battle, 0, new TargetIntent(guard.Id));
            EndPartyTurn(battle);

            List<BattleEvent> events = listener.Events;
            List<Type> expected = new List<Type>
            {
                typeof(CardPlayedEvent),
                typeof(MovedEvent),
                typeof(AttackEvent),
                typeof(ScoreChangedEvent),
                typeof(HeroTurnEndedEvent),
                typeof(HeroTurnEndedEvent),
                // No enemy is left, so the enemy phase is empty, and the next round opens with its wave. Both
                // hands still hold more than HandSize cards, so nobody draws.
                typeof(EnemyPhaseStartedEvent),
                typeof(RoundStartedEvent),
            };
            foreach (WaveSpawn _ in Config.Islands[Island("agora")].WaveFor(2))
                expected.Add(typeof(FigureSpawnedEvent));
            Assert.That(events.ConvertAll(ev => ev.GetType()), Is.EqualTo(expected));
            Assert.That(listener.ActionsExecuted, Is.EqualTo(5), "one notification per action");

            CardPlayedEvent played = (CardPlayedEvent)events[0];
            Assert.That((played.Seat, played.Card), Is.EqualTo((0, Card("ic6"))));

            MovedEvent moved = (MovedEvent)events[1];
            Assert.That(moved.FigureId, Is.EqualTo(0));
            Assert.That(moved.Path, Is.EqualTo(new List<Hex> { Cell(5, 3), Cell(4, 3) }));
            Assert.That(moved.Jump, Is.False);

            AttackEvent attack = (AttackEvent)events[2];
            Assert.That(attack.AttackerId, Is.EqualTo(0));
            Assert.That(attack.TargetId, Is.EqualTo(guard.Id));
            Assert.That(attack.From, Is.EqualTo(Cell(4, 3)));
            Assert.That(attack.To, Is.EqualTo(Cell(3, 3)));
            Assert.That(attack.Damage, Is.EqualTo(2 + 2), "two Momentum from the move");
            Assert.That(attack.HpAfter, Is.EqualTo(0));
            Assert.That(attack.Felled, Is.True);

            ScoreChangedEvent score = (ScoreChangedEvent)events[3];
            Assert.That(score.FigureId, Is.EqualTo(guard.Id));
            Assert.That(score.Delta, Is.EqualTo(Config.Enemies[Enemy("guard")].Score));
            Assert.That(score.Score, Is.EqualTo(battle.Score));
            Assert.That(score.Gold, Is.EqualTo(Config.Enemies[Enemy("guard")].Gold));
            Assert.That(battle.Gold, Is.EqualTo(Config.Enemies[Enemy("guard")].Gold), "the party loots the felled enemy's gold");

            Assert.That(((HeroTurnEndedEvent)events[4]).Seat, Is.EqualTo(0));
            Assert.That(((RoundStartedEvent)events[7]).Round, Is.EqualTo(2));
        }

        [Test]
        public void Attack_ThatDoesNotFell_EmitsNoScore()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(6, 3));
            Figure captain = AddEnemy(battle, "captain", Cell(7, 3));
            RecordingBattleListener listener = Record(battle);

            // Measured Force: attack 3 range 3.
            Play(battle, 0, "ic4");
            Do(battle, 0, new TargetIntent(captain.Id));

            Assert.That(listener.Events.ConvertAll(ev => ev.GetType()), Is.EqualTo(new List<Type> { typeof(CardPlayedEvent), typeof(AttackEvent) }));
            AttackEvent attack = (AttackEvent)listener.Events[1];
            Assert.That(attack.Damage, Is.EqualTo(3));
            Assert.That(attack.HpAfter, Is.EqualTo(captain.MaxHp - 3));
            Assert.That(attack.Felled, Is.False);
        }

        [Test]
        public void Start_EmitsTheIslandTheHeroesTheFirstRoundAndTheWave()
        {
            BattleModel battle = BattleTestHelper.Create(Config);
            RecordingBattleListener listener = Record(battle);
            battle.Seats[0].IslandVote = Island("agora");
            BattleTestHelper.Arrive(battle, 0);
            BattleTestHelper.Arrive(battle, 1);

            List<Type> expected = new List<Type>
            {
                typeof(BattleStartedEvent),
                typeof(FigureSpawnedEvent),
                typeof(FigureSpawnedEvent),
                typeof(RoundStartedEvent),
            };
            foreach (WaveSpawn _ in Config.Islands[Island("agora")].WaveFor(1))
                expected.Add(typeof(FigureSpawnedEvent));
            expected.Add(typeof(CardsDrawnEvent));
            expected.Add(typeof(CardsDrawnEvent));
            Assert.That(listener.Events.ConvertAll(ev => ev.GetType()), Is.EqualTo(expected));
            Assert.That(((BattleStartedEvent)listener.Events[0]).Island, Is.EqualTo(Island("agora")));
            Assert.That(((FigureSpawnedEvent)listener.Events[1]).Enemy, Is.Null, "a hero");
            Assert.That(((FigureSpawnedEvent)listener.Events[^3]).Enemy, Is.Not.Null, "an enemy");
            Assert.That(((CardsDrawnEvent)listener.Events[^1]).Count, Is.EqualTo(Config.Global.HandSize), "the opening draw");
        }
    }
}
