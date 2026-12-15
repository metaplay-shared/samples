using Metaplay.Core.Config;
using Metaplay.Core.Math;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// A route grid for the tests, drawn as text with one string per row.
    /// A <c>.</c> is walkable, and any other character is blocked.
    /// </summary>
    internal sealed class TestGrid : IRouteGrid
    {
        readonly string[] _rows;

        public TestGrid(params string[] rows)
        {
            _rows = rows;
        }

        /// <summary>Creates an open grid of the given size, where every tile is walkable.</summary>
        public static TestGrid Open(int width, int height) => new TestGrid(Enumerable.Repeat(new string('.', width), height).ToArray());

        public int Width  => _rows[0].Length;
        public int Height => _rows.Length;

        public bool IsWalkable(IntVector2 tile) => tile.X >= 0 && tile.X < Width && tile.Y >= 0 && tile.Y < Height && _rows[tile.Y][tile.X] == '.';
    }

    /// <summary>
    /// Tests of <see cref="RouteFinder"/>, which finds walking routes over the tile grid with A*.
    /// It also compresses a route into its "turning points": its start, the tiles where it changes direction, and its end.
    /// </summary>
    [TestFixture]
    public class RouteFinderTests
    {
        static IntVector2 V(int x, int y) => new IntVector2(x, y);

        /// <summary>Asserts that every step of the route goes to a neighbouring tile that the character can step to.</summary>
        static void AssertWalkable(IRouteGrid grid, List<IntVector2> tiles)
        {
            for (int ndx = 1; ndx < tiles.Count; ndx++)
            {
                IntVector2 step = tiles[ndx] - tiles[ndx - 1];
                Assert.That(Math.Abs(step.X) <= 1 && Math.Abs(step.Y) <= 1 && step != IntVector2.Zero, $"step {ndx} is not to a neighbour: {tiles[ndx - 1]} to {tiles[ndx]}");
                Assert.That(RouteFinder.CanStep(grid, tiles[ndx - 1], tiles[ndx]), $"step {ndx} from {tiles[ndx - 1]} to {tiles[ndx]} is not allowed");
            }
        }

        static int Cost(List<IntVector2> tiles)
        {
            int cost = 0;
            for (int ndx = 1; ndx < tiles.Count; ndx++)
            {
                IntVector2 step = tiles[ndx] - tiles[ndx - 1];
                cost += step.X != 0 && step.Y != 0 ? RouteFinder.DiagonalStepCost : RouteFinder.StraightStepCost;
            }
            return cost;
        }

        [Test]
        public void AStraightRoute_GoesTileByTile_AndHasTwoTurningPoints()
        {
            RouteSearchResult result = RouteFinder.Find(TestGrid.Open(6, 3), V(0, 1), V(4, 1));

            Assert.That(result.Outcome, Is.EqualTo(RouteOutcome.Found));
            Assert.That(result.Tiles, Is.EqualTo(new[] { V(0, 1), V(1, 1), V(2, 1), V(3, 1), V(4, 1) }));
            Assert.That(RouteFinder.ToTurningPoints(result.Tiles), Is.EqualTo(new[] { V(0, 1), V(4, 1) }));
        }

        [Test]
        public void ADiagonalRoute_StepsDiagonally()
        {
            RouteSearchResult result = RouteFinder.Find(TestGrid.Open(5, 5), V(0, 0), V(3, 3));

            Assert.That(result.Tiles, Is.EqualTo(new[] { V(0, 0), V(1, 1), V(2, 2), V(3, 3) }));
            Assert.That(RouteFinder.ToTurningPoints(result.Tiles), Is.EqualTo(new[] { V(0, 0), V(3, 3) }));
        }

        [Test]
        public void ToTheSameTile_TheRouteIsThatTile()
        {
            RouteSearchResult result = RouteFinder.Find(TestGrid.Open(3, 3), V(1, 1), V(1, 1));

            Assert.That(result.Outcome, Is.EqualTo(RouteOutcome.Found));
            Assert.That(result.Tiles, Is.EqualTo(new[] { V(1, 1) }));
            Assert.That(RouteFinder.ToTurningPoints(result.Tiles), Is.EqualTo(new[] { V(1, 1) }));
        }

        [Test]
        public void ARoute_GoesAroundAWall_ThroughItsGap_AtTheLowestCost()
        {
            TestGrid grid = new TestGrid(
                "..#....",
                "..#....",
                "..#....",
                ".......",
                "..#....");

            RouteSearchResult result = RouteFinder.Find(grid, V(0, 0), V(6, 0));

            Assert.That(result.Outcome, Is.EqualTo(RouteOutcome.Found));
            AssertWalkable(grid, result.Tiles);
            Assert.That(result.Tiles, Does.Contain(V(2, 3)), "the only way through the wall");
            // The cheapest route goes down to the gap and up the other side, stepping diagonally where the wall's corners allow it.
            // To the gap, it takes one diagonal step and three straight ones, because the end of the wall blocks a second
            // diagonal step.
            // From the gap, it takes one straight step and three diagonal ones.
            Assert.That(Cost(result.Tiles), Is.EqualTo(4 * RouteFinder.DiagonalStepCost + 4 * RouteFinder.StraightStepCost));
        }

        [Test]
        public void ADiagonalStep_NeverCutsACorner()
        {
            // The diagonal step from the bottom-left to the top-right would pass between an obstacle and open ground, cutting the
            // obstacle's corner.
            // So the route goes round by the open tile instead.
            TestGrid grid = new TestGrid(
                "..",
                ".#");

            RouteSearchResult result = RouteFinder.Find(grid, V(0, 1), V(1, 0));

            Assert.That(RouteFinder.CanStep(grid, V(0, 1), V(1, 0)), Is.False);
            Assert.That(result.Tiles, Is.EqualTo(new[] { V(0, 1), V(0, 0), V(1, 0) }));
        }

        [Test]
        public void ADiagonalStep_BetweenTwoObstacles_IsNotAllowedEither()
        {
            TestGrid grid = new TestGrid(
                ".#",
                "#.");

            Assert.That(RouteFinder.Find(grid, V(0, 0), V(1, 1)).Outcome, Is.EqualTo(RouteOutcome.Unreachable));
        }

        [Test]
        public void AnEnclosedTile_IsUnreachable()
        {
            TestGrid grid = new TestGrid(
                ".....",
                ".###.",
                ".#.#.",
                ".###.",
                ".....");

            RouteSearchResult result = RouteFinder.Find(grid, V(0, 0), V(2, 2));

            Assert.That(result.Outcome, Is.EqualTo(RouteOutcome.Unreachable));
            Assert.That(result.Tiles, Is.Null);
        }

        [Test]
        public void ABlockedDestination_OrOneOutsideTheMap_IsRefused()
        {
            TestGrid grid = new TestGrid(
                "...",
                ".#.",
                "...");

            Assert.That(RouteFinder.Find(grid, V(0, 0), V(1, 1)).Outcome, Is.EqualTo(RouteOutcome.Blocked));
            Assert.That(RouteFinder.Find(grid, V(0, 0), V(3, 0)).Outcome, Is.EqualTo(RouteOutcome.OutsideMap));
            Assert.That(RouteFinder.Find(grid, V(0, 0), V(0, -1)).Outcome, Is.EqualTo(RouteOutcome.OutsideMap));
        }

        [Test]
        public void AStartOnABlockedTile_CanStillWalkOff()
        {
            TestGrid grid = new TestGrid(
                "#..");

            RouteSearchResult result = RouteFinder.Find(grid, V(0, 0), V(2, 0));

            Assert.That(result.Tiles, Is.EqualTo(new[] { V(0, 0), V(1, 0), V(2, 0) }));
        }

        [Test]
        public void OfEquallyGoodRoutes_TheSameOneIsAlwaysChosen()
        {
            // Going round the obstacle over the top costs the same as going under the bottom.
            // Among tiles with the same estimated total cost, the search takes the one nearer the destination by the estimate first,
            // and then the one with the lower index, which here gives the top way.
            TestGrid grid = new TestGrid(
                "...",
                ".#.",
                "...");

            RouteSearchResult first = RouteFinder.Find(grid, V(0, 1), V(2, 1));

            Assert.That(first.Tiles, Is.EqualTo(new[] { V(0, 1), V(0, 0), V(1, 0), V(2, 0), V(2, 1) }));
            Assert.That(RouteFinder.ToTurningPoints(first.Tiles), Is.EqualTo(new[] { V(0, 1), V(0, 0), V(2, 0), V(2, 1) }));
        }

        [Test]
        public void OfEquallyCheapOrders_TheDiagonalComesFirst()
        {
            // One diagonal step and one straight step cost the same in either order.
            // Among tiles with the same estimated total cost, the one nearer the destination is searched first, and that is the
            // tile of the diagonal step.
            RouteSearchResult result = RouteFinder.Find(TestGrid.Open(3, 3), V(0, 0), V(2, 1));

            Assert.That(result.Tiles, Is.EqualTo(new[] { V(0, 0), V(1, 1), V(2, 1) }));
        }

        [Test]
        public void TheSearch_GivesUpPastItsCap_AndSoDoesARouteTooLong()
        {
            TestGrid grid = TestGrid.Open(40, 40);

            Assert.That(RouteFinder.Find(grid, V(0, 0), V(39, 39), maxSearchedTiles: 10).Outcome, Is.EqualTo(RouteOutcome.TooFar));
            Assert.That(RouteFinder.Find(grid, V(0, 0), V(39, 0), maxRouteSteps: 38).Outcome, Is.EqualTo(RouteOutcome.TooFar));
            Assert.That(RouteFinder.Find(grid, V(0, 0), V(39, 0), maxRouteSteps: 39).Outcome, Is.EqualTo(RouteOutcome.Found));
        }

        [Test]
        public void ASearch_AfterALargerOne_IsNotAffectedByIt()
        {
            // The searches on a thread reuse their working state, so a search on a smaller map must not see anything left over from
            // a previous, larger one.
            TestGrid large = TestGrid.Open(30, 30);
            TestGrid small = new TestGrid(
                "...",
                ".#.",
                "...");

            RouteFinder.Find(large, V(0, 0), V(29, 29));
            RouteSearchResult result = RouteFinder.Find(small, V(0, 1), V(2, 1));
            RouteFinder.Find(large, V(29, 0), V(0, 29));
            RouteSearchResult again = RouteFinder.Find(small, V(0, 1), V(2, 1));

            Assert.That(result.Tiles, Is.EqualTo(new[] { V(0, 1), V(0, 0), V(1, 0), V(2, 0), V(2, 1) }));
            Assert.That(again.Tiles, Is.EqualTo(result.Tiles));
        }

        [Test]
        public void AFoundRoute_ComesBackTileByTile_FromItsTurningPoints()
        {
            TestGrid grid = new TestGrid(
                "..#....",
                "..#....",
                ".......");

            List<IntVector2> tiles  = RouteFinder.Find(grid, V(0, 0), V(6, 0)).Tiles;
            List<IntVector2> points = RouteFinder.ToTurningPoints(tiles);

            Assert.That(RouteFinder.ToTiles(points), Is.EqualTo(tiles));
        }

        [Test]
        public void TurningPoints_AreTheCornersOfTheRoute()
        {
            List<IntVector2> tiles = new List<IntVector2> { V(0, 0), V(1, 0), V(2, 0), V(3, 1), V(4, 2), V(4, 3) };

            Assert.That(RouteFinder.ToTurningPoints(tiles), Is.EqualTo(new[] { V(0, 0), V(2, 0), V(4, 2), V(4, 3) }));
        }

        [Test]
        public void TheEstimate_IsTheCostWithNoObstacles()
        {
            Assert.That(RouteFinder.EstimateCost(V(0, 0), V(5, 0)), Is.EqualTo(50));
            Assert.That(RouteFinder.EstimateCost(V(0, 0), V(3, 3)), Is.EqualTo(42));
            Assert.That(RouteFinder.EstimateCost(V(4, 1), V(0, 0)), Is.EqualTo(3 * 10 + 14));
        }

        [TestFixture]
        public class OnTheShippedLayouts
        {
            SharedGameConfig _config;

            [OneTimeSetUp]
            public async Task SetUp()
            {
                ConfigArchive        staticArchive = await ConfigArchive.FromFileAsync(PlayerActionTests.StaticGameConfigPath);
                ReadOnlyMemory<byte> sharedBytes   = staticArchive.GetEntryByName("Shared.mpa").Bytes;
                _config = (SharedGameConfig)GameConfigUtil.ImportSharedConfig(ConfigArchive.FromBytes(sharedBytes));
            }

            [Test]
            public void EveryCornerOfEveryMap_CanBeReachedFromTheSpawnPoint_WithinTheCaps()
            {
                Assert.That(_config.MapLayouts, Is.Not.Empty);
                foreach (MapLayoutInfo layout in _config.MapLayouts.Values)
                    AssertEveryCornerReachable(layout);
            }

            static void AssertEveryCornerReachable(MapLayoutInfo layout)
            {
                // Find routes from the spawn point to the walkable tile nearest each corner of the map, and back again, so that the
                // routes cross the whole map.
                IntVector2[] corners = new[] { V(0, 0), V(layout.Width - 1, 0), V(0, layout.Height - 1), V(layout.Width - 1, layout.Height - 1) };
                foreach (IntVector2 corner in corners)
                {
                    IntVector2 target = NearestWalkable(layout, corner);
                    RouteSearchResult there = RouteFinder.Find(layout, layout.Spawn, target);
                    Assert.That(there.Outcome, Is.EqualTo(RouteOutcome.Found), $"{layout.Id}: to {target}");
                    AssertWalkable(layout, there.Tiles);

                    RouteSearchResult back = RouteFinder.Find(layout, target, layout.Spawn);
                    Assert.That(back.Outcome, Is.EqualTo(RouteOutcome.Found), $"{layout.Id}: back from {target}");
                    Assert.That(Cost(back.Tiles), Is.EqualTo(Cost(there.Tiles)), $"{layout.Id}: the cheapest route costs the same either way");
                }

                // Find a route from the top-left corner to the bottom-right one.
                RouteSearchResult across = RouteFinder.Find(layout, NearestWalkable(layout, corners[0]), NearestWalkable(layout, corners[3]));
                Assert.That(across.Outcome, Is.EqualTo(RouteOutcome.Found), $"{layout.Id}: corner to corner");
            }

            static IntVector2 NearestWalkable(MapLayoutInfo layout, IntVector2 from)
            {
                IntVector2 best     = layout.Spawn;
                int        bestCost = int.MaxValue;
                for (int y = 0; y < layout.Height; y++)
                {
                    for (int x = 0; x < layout.Width; x++)
                    {
                        IntVector2 tile = V(x, y);
                        int        cost = RouteFinder.EstimateCost(from, tile);
                        if (layout.IsWalkable(tile) && cost < bestCost)
                        {
                            best     = tile;
                            bestCost = cost;
                        }
                    }
                }
                return best;
            }
        }
    }
}
