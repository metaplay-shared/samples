using Metaplay.Core.Math;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the layout sheet's "treasure tiles", which the sheet writes as <c>D:&lt;label&gt;</c>
    /// (<see cref="MapLayoutParser"/>).
    /// A treasure tile is grass that a treasure can be buried on.
    /// Its label says what the tile is near, such as a rock or a pond, and is the key of the hint's text in the
    /// <c>TreasureHints</c> sheet.
    /// Every treasure tile must be reachable from the spawn point.
    /// <para>
    /// The layouts are written as in <see cref="MapLayoutTests"/>, with one character per cell, and the treasure cells are set
    /// on top.
    /// </para>
    /// </summary>
    [TestFixture]
    public class TreasureLayoutTests
    {
        static readonly string[] GoodLayout =
        {
            "##########",
            "#111.222.#",
            "#111.222.#",
            "#..#.TT..#",
            "#.S._TT~.#",
            "####_#####",
        };

        static List<IReadOnlyList<string>> Cells(string[] mapRows, params (int X, int Y, string Cell)[] set)
        {
            List<List<string>> rows = mapRows.Select(row => row.Select(code => char.IsDigit(code) ? $"A:{code}" : code.ToString()).ToList()).ToList();
            foreach ((int x, int y, string cell) in set)
                rows[y][x] = cell;
            return rows.Select(row => (IReadOnlyList<string>)row).ToList();
        }

        static MapLayoutInfo Parse(List<IReadOnlyList<string>> cells, out List<string> errors)
        {
            errors = new List<string>();
            return MapLayoutParser.TryParse(MapLayoutId.FromString("Test"), cells, errors);
        }

        [Test]
        public void ATreasureTile_IsGrass_WithItsLabel()
        {
            MapLayoutInfo layout = Parse(Cells(GoodLayout, (2, 3, "D:rock"), (8, 4, "D:pond")), out List<string> errors);
            Assert.That(errors, Is.Empty);
            Assert.That(layout.TileAt(new IntVector2(2, 3)), Is.EqualTo(MapTile.Grass));
            Assert.That(layout.IsWalkable(new IntVector2(2, 3)), Is.True);
            Assert.That(layout.TreasureSpots.Select(spot => (spot.Tile, spot.Label.ToString())),
                Is.EqualTo(new[] { (new IntVector2(2, 3), "rock"), (new IntVector2(8, 4), "pond") }), "in the order they come, row by row");
        }

        [Test]
        public void ALayoutWithNoTreasureTiles_HasNone()
        {
            MapLayoutInfo layout = Parse(Cells(GoodLayout), out List<string> errors);
            Assert.That(errors, Is.Empty);
            Assert.That(layout.TreasureSpots, Is.Empty);
        }

        [TestCase("D:")]
        [TestCase("D:two words")]
        [TestCase("D:a:b")]
        public void ATreasureTileWithABadLabel_IsAnError(string cell)
        {
            MapLayoutInfo layout = Parse(Cells(GoodLayout, (2, 3, cell)), out List<string> errors);
            Assert.That(layout, Is.Null);
            Assert.That(errors, Has.Some.Contains("treasure tile at column 2 of map row 3"));
        }

        [Test]
        public void ATreasureTileNobodyCanWalkTo_IsAnError()
        {
            // The treasure tile is walled in by obstacles, in the corner by the water.
            string[] rows =
            {
                "##########",
                "#111.222##",
                "#111.222#.",
                "#..#.TT.##",
                "#.S._TT~.#",
                "####_#####",
            };
            MapLayoutInfo layout = Parse(Cells(rows, (9, 2, "D:rock")), out List<string> errors);
            Assert.That(layout, Is.Null);
            Assert.That(errors, Has.Some.Contains("the treasure tile at column 9, map row 2 can't be reached from the spawn point"));
        }
    }
}
