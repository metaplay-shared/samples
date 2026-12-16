using NUnit.Framework;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>Hex math and map parsing. These need no config: the map rows are written in the test.</summary>
    [TestFixture]
    public class HexAndMapTests
    {
        static Hex Cell(int column, int row) => Hex.FromOffset(column, row);

        [Test]
        public void Distance_CountsHexSteps()
        {
            Hex origin = new Hex(0, 0);
            Assert.That(Hex.Distance(origin, origin), Is.EqualTo(0));
            Assert.That(Hex.Distance(origin, new Hex(3, 0)), Is.EqualTo(3));
            Assert.That(Hex.Distance(origin, new Hex(0, -2)), Is.EqualTo(2));
            Assert.That(Hex.Distance(origin, new Hex(2, -2)), Is.EqualTo(2), "a diagonal along one axis");
            Assert.That(Hex.Distance(origin, new Hex(2, 2)), Is.EqualTo(4), "against the grain");
            Assert.That(Hex.Distance(new Hex(-1, 3), new Hex(2, -1)), Is.EqualTo(Hex.Distance(new Hex(2, -1), new Hex(-1, 3))));
        }

        [Test]
        public void Neighbors_AreSixDistinctHexesAtDistanceOne()
        {
            Hex center = new Hex(2, -1);
            HashSet<Hex> seen = new HashSet<Hex>();
            for (int direction = 0; direction < 6; direction++)
            {
                Hex neighbor = center.Neighbor(direction);
                Assert.That(Hex.Distance(center, neighbor), Is.EqualTo(1));
                Assert.That(seen.Add(neighbor), Is.True, $"direction {direction} repeats a neighbor");
            }
        }

        [Test]
        public void Neighbors_OfOppositeDirectionsCancel()
        {
            Hex center = new Hex(1, 1);
            for (int direction = 0; direction < 3; direction++)
                Assert.That(center.Neighbor(direction).Neighbor(direction + 3), Is.EqualTo(center));
        }

        [Test]
        public void Parse_ReadsTerrainStartsAndSpawnPoints()
        {
            BattleMap map = BattleMap.Parse(new List<string>
            {
                "_.#T",
                "~1 2",
                "ab..",
            });

            Assert.That(map.TerrainAt(Cell(0, 0)), Is.EqualTo(Terrain.Void), "'_' is no hex");
            Assert.That(map.TerrainAt(Cell(1, 0)), Is.EqualTo(Terrain.Floor));
            Assert.That(map.TerrainAt(Cell(2, 0)), Is.EqualTo(Terrain.Rock));
            Assert.That(map.TerrainAt(Cell(3, 0)), Is.EqualTo(Terrain.Tree));
            Assert.That(map.TerrainAt(Cell(0, 1)), Is.EqualTo(Terrain.Water));
            Assert.That(map.TerrainAt(Cell(2, 1)), Is.EqualTo(Terrain.Void), "' ' is no hex");
            Assert.That(map.TerrainAt(new Hex(40, 40)), Is.EqualTo(Terrain.Void), "outside the rows");

            Assert.That(map.HeroStarts[0], Is.EqualTo(Cell(1, 1)));
            Assert.That(map.HeroStarts[1], Is.EqualTo(Cell(3, 1)));
            Assert.That(map.TerrainAt(map.HeroStarts[0]), Is.EqualTo(Terrain.Floor), "a start hex is floor");

            Assert.That(map.TryGetSpawnPoint('a', out Hex a), Is.True);
            Assert.That(a, Is.EqualTo(Cell(0, 2)));
            Assert.That(map.TerrainAt(a), Is.EqualTo(Terrain.Floor), "a spawn point is floor");
            Assert.That(map.HasSpawnPoint('b'), Is.True);
            Assert.That(map.HasSpawnPoint('c'), Is.False);

            Assert.That(map.Cells, Has.Count.EqualTo(10), "every character but '_' and ' ' is a hex");
            Assert.That(map.Cells[0].Hex, Is.EqualTo(Cell(1, 0)), "cells are in row order");
        }

        [Test]
        public void Parse_OddRowsAreOffsetRight()
        {
            BattleMap map = BattleMap.Parse(new List<string> { "..", ".." });

            // In offset rows the hex below-right of column 0 on an even row is column 0 of the odd row.
            Assert.That(Hex.Distance(Cell(0, 0), Cell(0, 1)), Is.EqualTo(1));
            Assert.That(Hex.Distance(Cell(1, 0), Cell(0, 1)), Is.EqualTo(1));
            Assert.That(Hex.Distance(Cell(0, 0), Cell(1, 1)), Is.EqualTo(2));
            Assert.That(map.TerrainAt(Cell(1, 1)), Is.EqualTo(Terrain.Floor));
        }

        [Test]
        public void Standable_IsFloorAndWaterOnly()
        {
            BattleMap map = BattleMap.Parse(new List<string> { ".#T~" });
            Assert.That(map.IsStandable(Cell(0, 0)), Is.True);
            Assert.That(map.IsStandable(Cell(1, 0)), Is.False);
            Assert.That(map.IsStandable(Cell(2, 0)), Is.False);
            Assert.That(map.IsStandable(Cell(3, 0)), Is.True);
            Assert.That(map.IsStandable(Cell(4, 0)), Is.False, "void");
        }

        [TestCase('#')]
        [TestCase('T')]
        public void LineOfSight_IsBlockedByRockAndTree(char blocker)
        {
            BattleMap map = BattleMap.Parse(new List<string>
            {
                ".....",
                "..X..".Replace('X', blocker),
                ".....",
            });

            Assert.That(map.HasLineOfSight(Cell(0, 1), Cell(4, 1)), Is.False, "straight through the blocker");
            Assert.That(map.HasLineOfSight(Cell(0, 0), Cell(4, 0)), Is.True, "along the row above it");
        }

        [Test]
        public void LineOfSight_IsNotBlockedByWater()
        {
            BattleMap map = BattleMap.Parse(new List<string> { "..~~.." });
            Assert.That(map.HasLineOfSight(Cell(0, 0), Cell(5, 0)), Is.True);
        }

        [Test]
        public void LineOfSight_ToANeighborOrItselfIsAlwaysClear()
        {
            BattleMap map = BattleMap.Parse(new List<string> { ".#." });
            Assert.That(map.HasLineOfSight(Cell(0, 0), Cell(0, 0)), Is.True);
            Assert.That(map.HasLineOfSight(Cell(0, 0), Cell(1, 0)), Is.True, "a blocker hex itself can be seen");
        }

        [Test]
        public void LineOfSight_IsSymmetric()
        {
            BattleMap map = BattleMap.Parse(new List<string>
            {
                "..#....T..",
                ".....#....",
                "..T.......",
                "......#...",
                "...~......",
            });

            int checkedPairs = 0, blockedPairs = 0;
            foreach ((Hex from, Terrain _) in map.Cells)
            {
                foreach ((Hex to, Terrain _) in map.Cells)
                {
                    bool forward  = map.HasLineOfSight(from, to);
                    bool backward = map.HasLineOfSight(to, from);
                    Assert.That(backward, Is.EqualTo(forward), $"{from} -> {to}");
                    checkedPairs++;
                    blockedPairs += forward ? 0 : 1;
                }
            }
            Assert.That(blockedPairs, Is.GreaterThan(0), "the map has blocked lines to compare");
            Assert.That(checkedPairs, Is.EqualTo(map.Cells.Count * map.Cells.Count));
        }
    }
}
