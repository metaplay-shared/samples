using NUnit.Framework;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>Move costs and what blocks a move, on the Agora map.</summary>
    [TestFixture]
    public class PathTests : BattleFixture
    {
        [Test]
        public void Water_CostsTwo()
        {
            BattleModel battle = Empty();
            Hex from  = Cell(3, 2);
            Hex water = Cell(4, 2);
            Assert.That(battle.Map.TerrainAt(water), Is.EqualTo(Terrain.Water), "test setup");
            PlaceHero(battle, 0, from);
            Figure hero = battle.HeroFigure(0);

            Assert.That(PathMap.Destinations(battle, hero, 1, jump: false), Does.Not.Contain(water));
            Assert.That(PathMap.Destinations(battle, hero, 2, jump: false), Does.Contain(water));
            PathMap paths = PathMap.Flood(battle, hero, 2, jump: false);
            Assert.That(paths.TryGetCost(water, out int cost), Is.True);
            Assert.That(cost, Is.EqualTo(2));
        }

        [Test]
        public void Jump_PaysOneForWater()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(3, 2));
            Assert.That(PathMap.Destinations(battle, battle.HeroFigure(0), 1, jump: true), Does.Contain(Cell(4, 2)));
        }

        [Test]
        public void RockAndTree_CannotBeEnteredOrPassed()
        {
            BattleModel battle = Empty();
            Hex from   = Cell(8, 3);
            Hex beyond = Cell(11, 3);
            Assert.That(battle.Map.TerrainAt(Cell(9, 3)), Is.EqualTo(Terrain.Rock), "test setup");
            Assert.That(battle.Map.TerrainAt(Cell(10, 3)), Is.EqualTo(Terrain.Rock), "test setup");
            PlaceHero(battle, 0, from);
            Figure hero = battle.HeroFigure(0);

            PathMap walk = PathMap.Flood(battle, hero, 10, jump: false);
            Assert.That(walk.TryGetCost(Cell(9, 3), out int _), Is.False, "a rock is never entered");
            Assert.That(walk.TryGetCost(beyond, out int walkCost), Is.True);
            Assert.That(walkCost, Is.GreaterThan(Hex.Distance(from, beyond)), "the walk goes around the rocks");

            Hex tree = Cell(7, 6);
            Assert.That(battle.Map.TerrainAt(tree), Is.EqualTo(Terrain.Tree), "test setup");
            PlaceHero(battle, 0, Cell(6, 6));
            Assert.That(PathMap.Flood(battle, hero, 10, jump: false).TryGetCost(tree, out int _), Is.False, "a tree is never entered");
        }

        [Test]
        public void Jump_IgnoresObstaclesButCannotLandOnThem()
        {
            BattleModel battle = Empty();
            Hex from   = Cell(8, 3);
            Hex beyond = Cell(11, 3);
            PlaceHero(battle, 0, from);
            AddEnemy(battle, "guard", Cell(7, 3));
            Figure hero = battle.HeroFigure(0);

            PathMap jump = PathMap.Flood(battle, hero, 3, jump: true);
            Assert.That(jump.TryGetCost(beyond, out int cost), Is.True);
            Assert.That(cost, Is.EqualTo(3), "straight over the rocks");
            Assert.That(jump.PathTo(beyond), Has.Count.EqualTo(3));

            List<Hex> landings = PathMap.Destinations(battle, hero, 3, jump: true);
            Assert.That(landings, Does.Contain(beyond));
            Assert.That(landings, Does.Not.Contain(Cell(9, 3)), "cannot land on a rock");
            Assert.That(landings, Does.Not.Contain(Cell(7, 3)), "cannot land on the enemy");
            Assert.That(landings, Does.Contain(Cell(6, 3)), "can jump over the enemy");
        }

        [Test]
        public void Enemy_BlocksAHeroMove()
        {
            BattleModel battle = Empty();
            Hex from    = Cell(4, 3);
            Hex blocker = Cell(5, 3);
            Hex beyond  = Cell(6, 3);
            PlaceHero(battle, 0, from);
            AddEnemy(battle, "guard", blocker);

            PathMap paths = PathMap.Flood(battle, battle.HeroFigure(0), 10, jump: false);
            Assert.That(paths.TryGetCost(blocker, out int _), Is.False);
            Assert.That(paths.TryGetCost(beyond, out int cost), Is.True);
            Assert.That(cost, Is.GreaterThan(2), "the hero must walk around the enemy");
        }

        [Test]
        public void Ally_CanBePassedButNotStoppedOn()
        {
            BattleModel battle = Empty();
            Hex from   = Cell(4, 3);
            Hex ally   = Cell(5, 3);
            Hex beyond = Cell(6, 3);
            PlaceHero(battle, 0, from);
            PlaceHero(battle, 1, ally);
            Figure hero = battle.HeroFigure(0);

            PathMap paths = PathMap.Flood(battle, hero, 2, jump: false);
            Assert.That(paths.TryGetCost(beyond, out int cost), Is.True);
            Assert.That(cost, Is.EqualTo(2), "straight through the ally");
            Assert.That(paths.PathTo(beyond), Is.EqualTo(new List<Hex> { ally, beyond }));

            List<Hex> destinations = PathMap.Destinations(battle, hero, 2, jump: false);
            Assert.That(destinations, Does.Contain(beyond));
            Assert.That(destinations, Does.Not.Contain(ally));
        }

        [Test]
        public void EnemiesPassEachOtherButNotHeroes()
        {
            BattleModel battle = Empty();
            Figure mover = AddEnemy(battle, "guard", Cell(4, 3));
            AddEnemy(battle, "guard", Cell(5, 3));
            PlaceHero(battle, 0, Cell(7, 3));

            PathMap paths = PathMap.Flood(battle, mover, 10, jump: false);
            Assert.That(paths.TryGetCost(Cell(6, 3), out int cost), Is.True);
            Assert.That(cost, Is.EqualTo(2), "through the other guard");
            Assert.That(paths.TryGetCost(Cell(7, 3), out int _), Is.False, "never into a hero");
            Assert.That(PathMap.CanStop(battle, mover, Cell(5, 3)), Is.False);
            Assert.That(PathMap.CanStop(battle, mover, Cell(4, 3)), Is.True, "its own hex");
        }

        [Test]
        public void Destinations_ExcludeTheStartAndOccupiedHexesAndRespectPoints()
        {
            BattleModel battle = Empty();
            Hex from = Cell(6, 3);
            PlaceHero(battle, 0, from);
            Hex enemyHex = Cell(7, 3);
            AddEnemy(battle, "guard", enemyHex);
            Figure hero = battle.HeroFigure(0);

            List<Hex> destinations = PathMap.Destinations(battle, hero, 3, jump: false);
            Assert.That(destinations, Does.Not.Contain(from));
            Assert.That(destinations, Does.Not.Contain(enemyHex));
            Assert.That(destinations, Is.Unique);
            PathMap paths = PathMap.Flood(battle, hero, 3, jump: false);
            foreach (Hex hex in destinations)
            {
                Assert.That(battle.Map.IsStandable(hex), Is.True, $"{hex}");
                Assert.That(paths.TryGetCost(hex, out int cost), Is.True);
                Assert.That(cost, Is.InRange(1, 3), $"{hex}");
            }
        }

        [Test]
        public void PathTo_StartsNextToTheMoverAndEndsAtTheDestination()
        {
            BattleModel battle = Empty();
            Hex from = Cell(3, 3);
            Hex to   = Cell(7, 3);
            PlaceHero(battle, 0, from);
            PathMap paths = PathMap.Flood(battle, battle.HeroFigure(0), 10, jump: false);

            List<Hex> path = paths.PathTo(to);
            Assert.That(path[^1], Is.EqualTo(to));
            Assert.That(Hex.Distance(from, path[0]), Is.EqualTo(1));
            for (int ndx = 1; ndx < path.Count; ndx++)
                Assert.That(Hex.Distance(path[ndx - 1], path[ndx]), Is.EqualTo(1));
            Assert.That(paths.PathTo(from), Is.Empty);
        }
    }
}
