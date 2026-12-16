using NUnit.Framework;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Focused cases of the sidekick policy. Whole battles in <see cref="SelfPlayTests"/> already prove that it
    /// never sends an intent the host refuses; these pin down particular choices.
    /// </summary>
    [TestFixture]
    public class SidekickTests : BattleFixture
    {
        static readonly Hex Center = Cell(6, 3);

        static BattleIntent Choose(BattleModel battle, int seat)
        {
            BattleIntent intent = Sidekick.Choose(battle, seat);
            if (intent != null)
                Assert.That(intent.Check(battle, seat), Is.EqualTo(BattleRefusal.None), $"the sidekick proposed a {intent.GetType().Name} the host would refuse");
            return intent;
        }

        /// <summary>Thessa on Center holding only the given cards.</summary>
        BattleModel ThessaHolding(params string[] cards)
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            battle.Heroes[0].Hand = new List<CardId>(System.Array.ConvertAll(cards, Card));
            return battle;
        }

        [Test]
        public void Muster_AsksNothingOfTheSidekick()
        {
            BattleModel battle = BattleTestHelper.Create(Config, seat1: SeatKind.Sidekick);
            Assert.That(Sidekick.IsWaitingFor(battle, 1), Is.False);
            Assert.That(Choose(battle, 1), Is.Null);
        }

        [Test]
        public void Choose_IsNullWhenTheBattleIsNotWaitingForTheSeat()
        {
            BattleModel battle = Empty(SeatKind.Sidekick);
            Do(battle, 1, new EndTurnIntent());
            Assert.That(Sidekick.Choose(battle, 1), Is.Null, "its turn is over");
            Assert.That(Sidekick.Choose(battle, 0), Is.Not.Null, "the partner is still acting");

            BattleRules.End(battle, BattleOutcome.Retreated);
            Assert.That(Sidekick.Choose(battle, 0), Is.Null, "the battle is over");
        }

        [Test]
        public void Turn_EndsWhenNoCardIsWorthPlaying()
        {
            // Measured Force: attack 3 range 3, with nobody on the board to hit.
            BattleModel battle = ThessaHolding("ic4");
            Assert.That(Choose(battle, 0), Is.InstanceOf<EndHeroTurnIntent>());
        }

        [Test]
        public void Turn_DoesNotExhaustACardOnAnAttackWithNothingInReach()
        {
            BattleModel battle = ThessaHolding("ic7");
            AddEnemy(battle, "guard", Cell(11, 6));
            Assert.That(Choose(battle, 0), Is.InstanceOf<EndHeroTurnIntent>(), "Bronze Thunder is exhausted and has nobody to hit");
        }

        [Test]
        public void Turn_KeepsAnExhaustCardWhileAPlainCardWillDo()
        {
            BattleModel battle = ThessaHolding("ic7", "ic4");
            AddEnemy(battle, "guard", Cell(8, 3));

            PlayCardIntent intent = (PlayCardIntent)Choose(battle, 0);
            Assert.That(intent.Card, Is.EqualTo(Card("ic4")), "one enemy is not a crowd worth Bronze Thunder");
        }

        [Test]
        public void Turn_PlaysADrawCardOnlyWhenThereIsACardToDraw()
        {
            // No Wall Holds: move 4 jump, draw 1. With no enemy about, only the draw makes it worth playing.
            BattleModel battle = ThessaHolding("ic2");
            Assert.That(Choose(battle, 0), Is.InstanceOf<EndHeroTurnIntent>(), "the draw and discard piles are empty");

            battle.Heroes[0].DrawPile.Add(Card("ic4"));
            Assert.That(Choose(battle, 0), Is.InstanceOf<PlayCardIntent>());
        }

        [Test]
        public void Turn_DoesNotPlayACardForAnAttackOutOfSight()
        {
            // Measured Force: attack 3 range 3. The guard is 3 hexes away, behind rocks.
            BattleModel battle = ThessaHolding("ic4");
            PlaceHero(battle, 0, Cell(8, 3));
            Figure guard = AddEnemy(battle, "guard", Cell(11, 3));
            Assert.That(Hex.Distance(battle.HeroFigure(0).Pos, guard.Pos), Is.EqualTo(3), "test setup");
            Assert.That(battle.Map.HasLineOfSight(battle.HeroFigure(0).Pos, guard.Pos), Is.False, "test setup");

            Assert.That(Choose(battle, 0), Is.InstanceOf<EndHeroTurnIntent>());
        }

        [Test]
        public void Turn_DoesNotPlayACardForASelfHealWhileOnlyThePartnerIsHurt()
        {
            // Keystone: attack 3, heal 2 range 0. A heal of range 0 reaches only the hero itself.
            BattleModel battle = ThessaHolding("ic11");
            PlaceHero(battle, 1, Cell(7, 3));
            battle.HeroFigure(1).Hp = 1;

            Assert.That(Choose(battle, 0), Is.InstanceOf<EndHeroTurnIntent>(), "nobody to hit and nothing to heal on Thessa");

            battle.HeroFigure(0).Hp = battle.HeroFigure(0).MaxHp - 2;
            Assert.That(Choose(battle, 0), Is.InstanceOf<PlayCardIntent>(), "Thessa is hurt herself");
        }

        [Test]
        public void Turn_DoesNotExhaustACardOnASelfHealWhileOnlyThePartnerIsHurt()
        {
            // Hold the Line: shield 4, heal 3 range 0, Exhaust. No enemy is about, so only the heal could be worth it.
            BattleModel battle = ThessaHolding("ic13");
            PlaceHero(battle, 1, Cell(7, 3));
            battle.HeroFigure(1).Hp = 1;

            Assert.That(Choose(battle, 0), Is.InstanceOf<EndHeroTurnIntent>());
        }

        [Test]
        public void Turn_MovesAHealInReachOfTheHurtPartner()
        {
            // Stand Behind Me: move 2, heal 3 range 1, shield 2. The partner is 3 hexes away, and no enemy is about.
            BattleModel battle = ThessaHolding("ic9");
            PlaceHero(battle, 1, Cell(3, 3));
            battle.HeroFigure(1).Hp = 1;
            Assert.That(Hex.Distance(battle.HeroFigure(0).Pos, battle.HeroFigure(1).Pos), Is.EqualTo(3), "test setup");

            Do(battle, 0, (PlayCardIntent)Choose(battle, 0));
            Do(battle, 0, (MoveIntent)Choose(battle, 0));
            TargetIntent heal = (TargetIntent)Choose(battle, 0);
            Assert.That(heal.FigureId, Is.EqualTo(1), "the heal reaches the partner");
        }

        [Test]
        public void Turn_AHurtHeroBeforeASelfHealStillClosesIn()
        {
            // Stand Behind Me: move 2, heal 3 range 1, shield 2. Thessa is the only one hurt, so every hex serves the
            // heal alike, and the move goes towards the guard.
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            battle.HeroFigure(0).Hp = battle.HeroFigure(0).MaxHp - 3;
            Figure guard = AddEnemy(battle, "guard", Cell(11, 1));
            int before = Hex.Distance(Center, guard.Pos);
            PlayTo(battle, 0, "ic9", StepOp.Move);

            MoveIntent move = (MoveIntent)Choose(battle, 0);
            Assert.That(Hex.Distance(move.Destination, guard.Pos), Is.LessThan(before));
        }

        [Test]
        public void Turn_EndsOnceTheTurnsCardsArePlayed()
        {
            BattleModel battle = ThessaHolding("ic1", "ic6");
            AddEnemy(battle, "guard", Cell(7, 3));
            Assert.That(Choose(battle, 0), Is.InstanceOf<PlayCardIntent>(), "test setup");

            battle.Heroes[0].CardsPlayed = Config.Global.CardsPerTurn;

            Assert.That(Choose(battle, 0), Is.InstanceOf<EndHeroTurnIntent>());
        }

        [Test]
        public void Turn_HealsTheMostHurtHeroInReach()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            PlaceHero(battle, 1, Cell(7, 3));
            battle.HeroFigure(0).Hp = battle.HeroFigure(0).MaxHp - 1;
            battle.HeroFigure(1).Hp = 4;
            PlayTo(battle, 0, "ic9", StepOp.Heal);

            TargetIntent intent = (TargetIntent)Choose(battle, 0);
            Assert.That(intent.FigureId, Is.EqualTo(1));
        }

        [Test]
        public void Turn_SkipsAHealWhenNobodyIsHurt()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            PlaceHero(battle, 1, Cell(7, 3));
            PlayTo(battle, 0, "ic9", StepOp.Heal);

            Assert.That(Choose(battle, 0), Is.InstanceOf<SkipStepIntent>());
        }

        [Test]
        public void Turn_AttacksTheWeakestTargetInReach()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            AddEnemy(battle, "captain", Cell(5, 3));
            Figure weak = AddEnemy(battle, "guard", Cell(7, 3));
            PlayTo(battle, 0, "ic6", StepOp.Attack);

            TargetIntent intent = (TargetIntent)Choose(battle, 0);
            Assert.That(intent.FigureId, Is.EqualTo(weak.Id));
        }

        [Test]
        public void Turn_ClosesInOnAnEnemyOutOfReach()
        {
            BattleModel battle = ThessaHolding("ic6");
            PlaceHero(battle, 0, Cell(3, 3));
            Figure guard = AddEnemy(battle, "guard", Cell(8, 3));
            int before = Hex.Distance(battle.HeroFigure(0).Pos, guard.Pos);
            Assert.That(before, Is.GreaterThan(3 + 1), "test setup: Make an Entrance cannot reach it this turn");

            PlayCardIntent play = (PlayCardIntent)Choose(battle, 0);
            Assert.That(play.Card, Is.EqualTo(Card("ic6")));
            Do(battle, 0, play);

            MoveIntent move = (MoveIntent)Choose(battle, 0);
            Assert.That(Hex.Distance(move.Destination, guard.Pos), Is.LessThan(before));
        }
    }
}
