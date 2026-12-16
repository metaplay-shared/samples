using NUnit.Framework;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>Enemy turns, and what happens around a round: waves, heroes going down, the round cap.</summary>
    [TestFixture]
    public class EnemyAndRoundTests : BattleFixture
    {
        static readonly Hex Center = Cell(6, 3);

        static List<T> Events<T>(RecordingBattleListener listener) where T : BattleEvent
        {
            List<T> found = new List<T>();
            foreach (BattleEvent ev in listener.Events)
            {
                if (ev is T typed)
                    found.Add(typed);
            }
            return found;
        }

        #region Enemy AI

        [Test]
        public void Enemy_InReach_AttacksWithoutMoving()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            Figure guard = AddEnemy(battle, "guard", Cell(7, 3));
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(guard.Pos, Is.EqualTo(Cell(7, 3)));
            Assert.That(Events<MovedEvent>(events), Is.Empty);
            AttackEvent attack = Events<AttackEvent>(events)[0];
            Assert.That(attack.AttackerId, Is.EqualTo(guard.Id));
            Assert.That(attack.TargetId, Is.EqualTo(0));
            Assert.That(attack.Damage, Is.EqualTo(Config.Enemies[Enemy("guard")].Attack));
            Assert.That(battle.HeroFigure(0).Hp, Is.EqualTo(battle.HeroFigure(0).MaxHp - attack.Damage));
        }

        [Test]
        public void Enemy_OutOfReach_WalksItsMoveAlongTheShortestWay()
        {
            BattleModel battle = Empty();
            Hex heroAt = Cell(3, 3);
            PlaceHero(battle, 0, heroAt);
            Figure guard = AddEnemy(battle, "guard", Cell(8, 3));
            int move = Config.Enemies[Enemy("guard")].Move;
            int before = Hex.Distance(heroAt, guard.Pos);
            Assert.That(before - move, Is.GreaterThan(1), "test setup: the guard cannot reach the hero this turn");
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(Hex.Distance(heroAt, guard.Pos), Is.EqualTo(before - move));
            MovedEvent moved = Events<MovedEvent>(events)[0];
            Assert.That(moved.FigureId, Is.EqualTo(guard.Id));
            Assert.That(moved.Path, Has.Count.EqualTo(move));
            Assert.That(moved.Path[^1], Is.EqualTo(guard.Pos));
            Assert.That(Events<AttackEvent>(events), Is.Empty);
        }

        [Test]
        public void Enemy_ClosesInAndAttacksInTheSameTurn()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(3, 3));
            Figure guard = AddEnemy(battle, "guard", Cell(6, 3));
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(guard.Pos, Is.EqualTo(Cell(4, 3)));
            Assert.That(Events<AttackEvent>(events), Has.Count.EqualTo(1));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void Enemy_OnEqualCost_PrefersTheWeakerHero(int weaker)
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(5, 3));
            PlaceHero(battle, 1, Cell(7, 3));
            AddEnemy(battle, "guard", Center);
            battle.HeroFigure(weaker).Hp = 3;
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(Events<AttackEvent>(events)[0].TargetId, Is.EqualTo(weaker));
        }

        [Test]
        public void Skirmisher_AttacksFromAsFarAwayAsItCan()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(4, 3));
            PlaceHero(battle, 1, Cell(3, 3));
            Figure slinger = AddEnemy(battle, "slinger", Cell(5, 3));
            EnemyInfo info = Config.Enemies[Enemy("slinger")];
            Assert.That(info.Skirmish, Is.True, "test setup");
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(Hex.Distance(slinger.Pos, Cell(4, 3)), Is.EqualTo(info.Range), "it backed off to the edge of its range");
            Assert.That(Events<AttackEvent>(events).Exists(ev => ev.AttackerId == slinger.Id), Is.True);
        }

        [Test]
        public void Skirmisher_WithNoShotWithinItsMove_ClosesIn()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(3, 3));
            PlaceHero(battle, 1, Cell(3, 2));
            Figure slinger = AddEnemy(battle, "slinger", Cell(11, 3));
            int before = Hex.Distance(slinger.Pos, Cell(3, 3));
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(Hex.Distance(slinger.Pos, Cell(3, 3)), Is.LessThan(before));
            Assert.That(Events<AttackEvent>(events), Is.Empty);
        }

        [Test]
        public void Rally_AddsToTheAttackOfAnEnemyNextToTheCaptain()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            Figure guard = AddEnemy(battle, "guard", Cell(7, 3));
            AddEnemy(battle, "captain", Cell(8, 3));
            int rally = Config.Enemies[Enemy("captain")].Rally;
            Assert.That(rally, Is.GreaterThan(0), "test setup");
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            AttackEvent attack = Events<AttackEvent>(events).Find(ev => ev.AttackerId == guard.Id);
            Assert.That(attack.Damage, Is.EqualTo(Config.Enemies[Enemy("guard")].Attack + rally));
        }

        [Test]
        public void Cleave_AttacksEveryHeroInReach()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(5, 3));
            PlaceHero(battle, 1, Cell(7, 3));
            Figure boss = AddEnemy(battle, "boss", Center);
            Assert.That(Config.Enemies[Enemy("boss")].Cleave, Is.True, "test setup");
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            List<AttackEvent> attacks = Events<AttackEvent>(events).FindAll(ev => ev.AttackerId == boss.Id);
            Assert.That(attacks.ConvertAll(ev => ev.TargetId), Is.EquivalentTo(new[] { 0, 1 }));
        }

        [Test]
        public void Enemy_PrefersTheHeroItCanReachMoreCheaply()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(5, 3));
            PlaceHero(battle, 1, Cell(9, 2));
            battle.HeroFigure(1).Hp = 1;
            Figure guard = AddEnemy(battle, "guard", Center);
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(guard.Pos, Is.EqualTo(Center), "already next to Thessa");
            Assert.That(Events<AttackEvent>(events)[0].TargetId, Is.EqualTo(0), "the cheaper target wins over the weaker one");
        }

        [Test]
        public void RangedEnemy_MovesToGetLineOfSight()
        {
            BattleModel battle = Empty();
            Hex heroAt = Cell(8, 3);
            PlaceHero(battle, 0, heroAt);
            Figure slinger = AddEnemy(battle, "slinger", Cell(11, 3));
            Assert.That(Hex.Distance(heroAt, slinger.Pos), Is.LessThanOrEqualTo(Config.Enemies[Enemy("slinger")].Range), "test setup: in range");
            Assert.That(battle.Map.HasLineOfSight(slinger.Pos, heroAt), Is.False, "test setup: behind the ruin");
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(slinger.Pos, Is.Not.EqualTo(Cell(11, 3)));
            Assert.That(battle.Map.HasLineOfSight(slinger.Pos, heroAt), Is.True);
            AttackEvent attack = Events<AttackEvent>(events)[0];
            Assert.That(attack.AttackerId, Is.EqualTo(slinger.Id));
            Assert.That(attack.TargetId, Is.EqualTo(0));
        }

        [Test]
        public void RangedEnemy_InRangeAndSight_ShootsFromWhereItStands()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(8, 3));
            Figure slinger = AddEnemy(battle, "slinger", Cell(5, 3));
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(slinger.Pos, Is.EqualTo(Cell(5, 3)));
            Assert.That(Events<AttackEvent>(events)[0].AttackerId, Is.EqualTo(slinger.Id));
        }

        [Test]
        public void Enemy_WithNoWayToAnyHero_StaysPut()
        {
            BattleModel battle = Empty();
            // Thessa stands in the north-west corner, which has two hexes next to it, and a guard holds each.
            // Evadne is down, so the third guard has nowhere to attack from.
            Hex corner = Cell(3, 0);
            PlaceHero(battle, 0, corner);
            battle.HeroFigure(1).Alive   = false;
            battle.Heroes[1].TurnEnded   = true;
            List<Figure> plugs = new List<Figure>();
            for (int direction = 0; direction < 6; direction++)
            {
                if (battle.Map.IsStandable(corner.Neighbor(direction)))
                    plugs.Add(AddEnemy(battle, "guard", corner.Neighbor(direction)));
            }
            Assert.That(plugs, Has.Count.EqualTo(2), "test setup");
            Hex    apart   = Cell(7, 3);
            Figure trapped = AddEnemy(battle, "guard", apart);
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(trapped.Pos, Is.EqualTo(apart));
            Assert.That(Events<MovedEvent>(events).Exists(ev => ev.FigureId == trapped.Id), Is.False);
            Assert.That(Events<AttackEvent>(events).Exists(ev => ev.AttackerId == trapped.Id), Is.False);
            Assert.That(Events<AttackEvent>(events).Exists(ev => ev.AttackerId == plugs[0].Id), Is.True, "a guard next to Thessa attacks");
        }

        [Test]
        public void Enemy_TurnEventsAreBracketed()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(3, 3));
            Figure guard = AddEnemy(battle, "guard", Cell(6, 3));
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            List<BattleEvent> guardTurn = events.Events.FindAll(ev =>
                (ev is TurnStartedEvent started && started.FigureId == guard.Id)
                || (ev is MovedEvent moved && moved.FigureId == guard.Id)
                || (ev is AttackEvent attack && attack.AttackerId == guard.Id)
                || (ev is TurnEndedEvent ended && ended.FigureId == guard.Id));
            Assert.That(guardTurn.ConvertAll(ev => ev.GetType()), Is.EqualTo(new List<System.Type>
            {
                typeof(TurnStartedEvent), typeof(MovedEvent), typeof(AttackEvent), typeof(TurnEndedEvent),
            }));
        }

        #endregion

        #region Waves

        [Test]
        public void FirstWave_SpawnsAtItsSpawnPoints()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(Config);
            IslandInfo island = Config.Islands[Island("agora")];

            List<WaveSpawn> wave = island.WaveFor(1);
            List<Figure> enemies = battle.Figures.FindAll(figure => !figure.IsHero);
            Assert.That(enemies, Has.Count.EqualTo(wave.Count));
            for (int ndx = 0; ndx < wave.Count; ndx++)
            {
                Assert.That(island.Map.TryGetSpawnPoint(wave[ndx].SpawnPoint, out Hex at), Is.True);
                Assert.That(enemies[ndx].Enemy, Is.EqualTo(wave[ndx].Enemy));
                Assert.That(enemies[ndx].Pos, Is.EqualTo(at));
                Assert.That(enemies[ndx].Id, Is.EqualTo(BattleSeats.Count + ndx), "enemy ids follow the heroes'");
            }
        }

        [Test]
        public void NextRound_SpawnsItsWave()
        {
            BattleModel battle = Empty();
            RecordingBattleListener events = Record(battle);
            EndPartyTurn(battle);

            Assert.That(battle.Round, Is.EqualTo(2));
            List<WaveSpawn> wave = Config.Islands[Island("agora")].WaveFor(2);
            List<Figure> enemies = battle.Figures.FindAll(figure => !figure.IsHero);
            Assert.That(enemies.ConvertAll(figure => figure.Enemy), Is.EqualTo(wave.ConvertAll(spawn => spawn.Enemy)));
            Assert.That(Events<FigureSpawnedEvent>(events), Has.Count.EqualTo(wave.Count));
            Assert.That(Events<RoundStartedEvent>(events)[0].Round, Is.EqualTo(2));
        }

        [Test]
        public void Spawn_UsesTheEnemysSheetStats()
        {
            BattleModel battle = Empty();
            EndPartyTurn(battle);

            EnemyInfo guard   = Config.Enemies[Enemy("guard")];
            Figure    spawned = battle.Figures.Find(figure => !figure.IsHero);
            Assert.That(spawned.Enemy, Is.EqualTo(guard.Id));
            Assert.That(spawned.Hp, Is.EqualTo(guard.Hp));
            Assert.That(spawned.MaxHp, Is.EqualTo(guard.Hp));
            Assert.That(spawned.Attack, Is.EqualTo(guard.Attack));
        }

        [Test]
        public void Spawn_OnAnOccupiedHex_GoesToTheNearestFreeHex()
        {
            BattleModel battle = Empty();
            WaveSpawn spawn = Config.Islands[Island("agora")].WaveFor(2)[0];
            Assert.That(battle.Map.TryGetSpawnPoint(spawn.SpawnPoint, out Hex point), Is.True);
            PlaceHero(battle, 0, point);

            EndPartyTurn(battle);

            Figure spawned = battle.Figures.Find(figure => !figure.IsHero);
            Assert.That(Hex.Distance(spawned.Pos, point), Is.EqualTo(1));
            Assert.That(battle.Map.IsStandable(spawned.Pos), Is.True);
            Assert.That(battle.HeroFigure(0).Pos, Is.EqualTo(point));
        }

        /// <summary>Fill every free hex of the map with an enemy that deals no damage, so no figure can be placed.</summary>
        List<Figure> FillTheMap(BattleModel battle)
        {
            List<Figure> fillers = new List<Figure>();
            foreach ((Hex hex, Terrain _) in battle.Map.Cells)
            {
                if (!battle.Map.IsStandable(hex) || battle.FigureAt(hex) != null)
                    continue;
                Figure filler = AddEnemy(battle, "guard", hex);
                filler.Attack = 0;
                fillers.Add(filler);
            }
            return fillers;
        }

        static void AssertNoTwoFiguresShareAHex(BattleModel battle)
        {
            HashSet<Hex> taken = new HashSet<Hex>();
            foreach (Figure figure in battle.Figures)
            {
                if (figure.Alive)
                    Assert.That(taken.Add(figure.Pos), Is.True, $"two living figures stand on {figure.Pos}");
            }
        }

        [Test]
        public void Spawn_WithNoFreeHex_SkipsTheEnemyForTheRound()
        {
            BattleModel battle = Empty();
            Assert.That(Config.Islands[Island("agora")].WaveFor(2), Is.Not.Empty, "test setup: round 2 has a wave");
            FillTheMap(battle);
            int figures = battle.Figures.Count;
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(battle.Round, Is.EqualTo(2));
            Assert.That(battle.Figures, Has.Count.EqualTo(figures), "nothing spawned");
            Assert.That(Events<FigureSpawnedEvent>(events), Is.Empty);
            AssertNoTwoFiguresShareAHex(battle);
        }

        [Test]
        public void DownedHero_WithNoFreeHex_StaysDownUntilAHexIsFree()
        {
            BattleModel battle = Empty();
            Figure thessa = battle.HeroFigure(0);
            thessa.Hp    = 0;
            thessa.Alive = false;
            List<Figure> fillers = FillTheMap(battle);
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(battle.Round, Is.EqualTo(2));
            Assert.That(thessa.Alive, Is.False, "no hex to come back on");
            Assert.That(Events<HeroRevivedEvent>(events), Is.Empty);
            AssertNoTwoFiguresShareAHex(battle);

            Figure freed = fillers[0];
            freed.Alive = false;
            EndPartyTurn(battle);

            Assert.That(battle.Round, Is.EqualTo(3));
            Assert.That(thessa.Alive, Is.True);
            Assert.That(thessa.Pos, Is.EqualTo(freed.Pos), "the only free hex, taken before the wave spawns");
            Assert.That(Events<HeroRevivedEvent>(events), Has.Count.EqualTo(1));
            AssertNoTwoFiguresShareAHex(battle);
        }

        #endregion

        #region Downs and the end

        [Test]
        public void DownedHero_CostsScore_AndReturnsNextRoundAtHalfHealth()
        {
            BattleModel battle = Empty();
            battle.Score = 100;
            PlaceHero(battle, 0, Center);
            Figure thessa = battle.HeroFigure(0);
            thessa.Hp = 1;
            battle.Heroes[0].Momentum = 2;
            AddEnemy(battle, "guard", Cell(7, 3));
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            HeroState state = battle.Heroes[0];
            AttackEvent hit = Events<AttackEvent>(events)[0];
            Assert.That(hit.TargetId, Is.EqualTo(0));
            Assert.That(hit.Felled, Is.True);
            Assert.That(state.Downs, Is.EqualTo(1));
            Assert.That(state.Momentum, Is.EqualTo(0), "Momentum is lost");
            int loss = 100 * Config.Global.DownLossPercent / 100;
            Assert.That(battle.Score, Is.EqualTo(100 - loss));
            ScoreChangedEvent scored = Events<ScoreChangedEvent>(events)[0];
            Assert.That(scored.Delta, Is.EqualTo(-loss));
            Assert.That(scored.FigureId, Is.EqualTo(0));
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes), "one hero was still up, so the next round began");
            Assert.That(battle.Round, Is.EqualTo(2));

            Assert.That(thessa.Alive, Is.True);
            Assert.That(thessa.Hp, Is.EqualTo((thessa.MaxHp + 1) / 2));
            Assert.That(thessa.Pos, Is.EqualTo(Center), "back where she fell, which is free");
            Assert.That(state.TurnEnded, Is.False, "she takes part in the new party turn");
            HeroRevivedEvent revived = Events<HeroRevivedEvent>(events)[0];
            Assert.That(revived.FigureId, Is.EqualTo(0));
            Assert.That(revived.Hp, Is.EqualTo(thessa.Hp));
        }

        [Test]
        public void DownedHero_IsRevivedNextToItsHexWhenItIsTaken()
        {
            BattleModel battle = Empty();
            // Thessa went down on Center during the last enemy phase, and a guard now stands there. Evadne is
            // next to the guard, so it attacks her without moving and still holds Center when the round turns.
            Figure thessa = battle.HeroFigure(0);
            thessa.Pos   = Center;
            thessa.Hp    = 0;
            thessa.Alive = false;
            battle.Heroes[0].TurnEnded = true;
            PlaceHero(battle, 1, Cell(5, 3));
            AddEnemy(battle, "guard", Center);

            EndPartyTurn(battle);

            Assert.That(battle.FigureAt(Center)?.IsHero, Is.False, "test setup: the guard held Center");
            Assert.That(thessa.Alive, Is.True);
            Assert.That(Hex.Distance(thessa.Pos, Center), Is.EqualTo(1));
        }

        [Test]
        public void BothHeroesDown_WipesAndKeepsPartOfTheScore()
        {
            BattleModel battle = Empty();
            battle.Score = 100;
            PlaceHero(battle, 0, Cell(3, 3));
            PlaceHero(battle, 1, Cell(8, 5));
            battle.HeroFigure(0).Hp = 1;
            battle.HeroFigure(1).Hp = 1;
            AddEnemy(battle, "guard", Cell(4, 3));
            AddEnemy(battle, "guard", Cell(9, 5));

            EndPartyTurn(battle);

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Ended));
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Wiped));
            Assert.That(battle.Round, Is.EqualTo(1));
            Assert.That(battle.Result.Rounds, Is.EqualTo(1), "a wipe ends during the enemy phase, so the round counts");
            // Each down takes its share of what is left, and a wipe keeps part of the rest.
            int afterFirst  = 100 - 100 * Config.Global.DownLossPercent / 100;
            int afterSecond = afterFirst - afterFirst * Config.Global.DownLossPercent / 100;
            Assert.That(battle.Score, Is.EqualTo(afterSecond));
            Assert.That(battle.Result.FinalScore, Is.EqualTo(afterSecond * Config.Global.WipeKeepPercent / 100));
            Assert.That(battle.Pacing.DeadlineKind, Is.EqualTo(BattleDeadlineKind.None));
        }

        [Test]
        public void RoundCap_CompletesTheBattle()
        {
            BattleModel battle = Empty();
            battle.Round = Config.Global.RoundCap;
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Ended));
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Completed));
            Assert.That(battle.Round, Is.EqualTo(Config.Global.RoundCap));
            Assert.That(battle.Result.Rounds, Is.EqualTo(Config.Global.RoundCap));
            Assert.That(Events<BattleEndedEvent>(events)[0].Outcome, Is.EqualTo(BattleOutcome.Completed));
            Assert.That(Events<RoundStartedEvent>(events), Is.Empty);
        }

        #endregion
    }
}
