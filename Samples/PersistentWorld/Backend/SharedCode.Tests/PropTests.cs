using Metaplay.Core.Math;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of "props", the art that a layout places over obstacle tiles (<see cref="MapLayoutInfo.Props"/>).
    /// The tests cover how a <c>#:&lt;id&gt;</c> cell is parsed, and each rule that <see cref="MapLayoutInfo.CheckProps"/> checks a
    /// layout's props against.
    /// The props here are the tests' own, so the rules are tested whatever the shipped <c>Props</c> sheet contains.
    /// <para>
    /// The layouts are written as one string per map row, as in <see cref="MapLayoutTests"/>.
    /// A digit is a tile of the allotment with that label.
    /// A cell that one character can't write, such as a prop's, is set with <see cref="With"/>.
    /// </para>
    /// </summary>
    [TestFixture]
    public class PropTests
    {
        static readonly PropId Big  = PropId.FromString("big");
        static readonly PropId Tall = PropId.FromString("tall");

        /// <summary>A config with the tests' own props: one of 2 x 2 tiles, and one of 1 x 2 tiles.</summary>
        static SharedGameConfig PropsConfig;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            await TestModels.LoadConfigAsync();
            PropsConfig = TestModels.ConfigWithProps(new PropInfo(Big, "big-art", 2, 2), new PropInfo(Tall, "tall-art", 1, 2));
        }

        /// <summary>
        /// A layout with room for props.
        /// It has a 2 x 2 block of obstacles at (2, 4), and another at (6, 4) with open ground to its right.
        /// </summary>
        static readonly string[] Layout =
        {
            "############",
            "#111.222.TT#",
            "#111.222.TT#",
            "#..........#",
            "#.##..##...#",
            "#.##..##S..#",
            "#..........#",
            "############",
        };

        static List<IReadOnlyList<string>> Cells(string[] mapRows)
            => mapRows.Select(row => (IReadOnlyList<string>)row.Select(code => char.IsDigit(code) ? $"A:{code}" : code.ToString()).ToList()).ToList();

        /// <summary>Returns the cells of <see cref="Layout"/>, with each of <paramref name="cells"/> (x, y, cell) set.</summary>
        static List<IReadOnlyList<string>> With(params (int X, int Y, string Cell)[] cells)
        {
            List<IReadOnlyList<string>> rows = Cells(Layout);
            foreach ((int x, int y, string cell) in cells)
            {
                List<string> row = rows[y].ToList();
                row[x] = cell;
                rows[y] = row;
            }
            return rows;
        }

        static MapLayoutInfo Parse(List<IReadOnlyList<string>> cells, out List<string> errors)
        {
            errors = new List<string>();
            return MapLayoutParser.TryParse(MapLayoutId.FromString("Test"), cells, errors);
        }

        static MapLayoutInfo ParseGood(List<IReadOnlyList<string>> cells)
        {
            MapLayoutInfo layout = Parse(cells, out List<string> errors);
            Assert.That(errors, Is.Empty);
            return layout;
        }

        /// <summary>
        /// Returns what <see cref="MapLayoutInfo.CheckProps"/> finds wrong with the props of the layout in <paramref name="cells"/>.
        /// The layout itself must parse without errors.
        /// </summary>
        static List<string> RuleErrorsOf(List<IReadOnlyList<string>> cells)
        {
            List<string> errors = new List<string>();
            ParseGood(cells).CheckProps(PropsConfig, errors);
            return errors;
        }

        [Test]
        public void APropCell_IsAnObstacleTile_AndPlacesThePropAtIt()
        {
            MapLayoutInfo layout = ParseGood(With((2, 4, "#:big"), (6, 4, "#:tall"), (7, 4, "#:tall")));

            Assert.That(layout.Props.Select(p => (p.Tile, p.Prop.ToString())), Is.EqualTo(new[]
            {
                (new IntVector2(2, 4), Big.Value),
                (new IntVector2(6, 4), Tall.Value),
                (new IntVector2(7, 4), Tall.Value),
            }));
            Assert.That(layout.TileAt(new IntVector2(2, 4)), Is.EqualTo(MapTile.Obstacle));
            Assert.That(layout.IsWalkable(new IntVector2(2, 4)), Is.False, "a prop's tiles block as any obstacle does");
            Assert.That(RuleErrorsOf(With((2, 4, "#:big"), (6, 4, "#:tall"), (7, 4, "#:tall"))), Is.Empty);
        }

        [Test]
        public void ALayoutWithoutProps_HasNone()
        {
            Assert.That(ParseGood(Cells(Layout)).Props, Is.Empty);
        }

        [Test]
        public void APropCellThatNamesNoProp_OrABadId_IsAnError()
        {
            Parse(With((2, 4, "#:")), out List<string> errors);
            Assert.That(errors, Has.Some.Contains("the prop tile at column 2 of map row 4 names no prop"));

            Parse(With((2, 4, "#:big tree")), out errors);
            Assert.That(errors, Has.Some.Contains("the prop tile at column 2 of map row 4 names the prop 'big tree', but a prop id may only have"));
        }

        [Test]
        public void AFootprintThatRunsOffTheMap_IsAnError()
        {
            // A 2 x 2 prop at the bottom-right corner of the map would reach past both edges.
            Assert.That(RuleErrorsOf(With((11, 7, "#:big"))),
                Has.Some.Contains("the prop 'big' at column 11 of map row 7 is 2 x 2 tiles, so it runs off the map, which is 12 x 8"));
        }

        [Test]
        public void ACoveredTileThatIsntAnObstacle_IsAnError()
        {
            // The block of obstacles at (6, 4) is 2 x 2, so a 2 x 2 prop placed at its right-hand column reaches onto the open ground
            // beside it.
            List<string> errors = RuleErrorsOf(With((7, 4, "#:big")));
            Assert.That(errors, Has.Some.Contains("the prop 'big' at column 7 of map row 4 covers the tile at column 8 of map row 4, which is Grass"));
            Assert.That(errors, Has.Some.Contains("the prop 'big' at column 7 of map row 4 covers the tile at column 8 of map row 5"));
        }

        [Test]
        public void TwoPropsThatOverlap_AreAnError()
        {
            Assert.That(RuleErrorsOf(With((2, 4, "#:big"), (3, 4, "#:tall"))),
                Has.Some.Contains("the prop 'tall' at column 3 of map row 4 overlaps the prop 'big' at column 2 of map row 4, on the tile at column 3 of map row 4"));
        }
    }
}
