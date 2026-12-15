using Metaplay.Core;
using Metaplay.Core.Math;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of <see cref="MapLayoutParser"/>: how the cells of a layout become a <see cref="MapLayoutInfo"/>, and the rules for a
    /// layout's tiles, allotments, merchant and spawn point.
    /// <see cref="TreasureLayoutTests"/> and <see cref="PropTests"/> test the rules for treasure tiles and props.
    /// <para>
    /// The layouts here are written as one string per map row, with one character per cell, which is how the sheet looks with one
    /// tile code per cell.
    /// A digit stands for an allotment tile with that digit as its label (<c>1</c> stands for the cell <c>A:1</c>).
    /// A test that needs any other cell sets it with <see cref="WithCell"/>.
    /// </para>
    /// </summary>
    [TestFixture]
    public class MapLayoutTests
    {
        static readonly MapLayoutId TestLayoutId = MapLayoutId.FromString("Test");

        static readonly AllotmentId One = AllotmentId.FromString("1");
        static readonly AllotmentId Two = AllotmentId.FromString("2");

        /// <summary>
        /// A small layout that follows every rule, with two allotments of 3 x 2 tiles, a merchant of 2 x 2 tiles and a spawn point.
        /// </summary>
        static readonly string[] GoodLayout =
        {
            "##########",
            "#111.222.#",
            "#111.222.#",
            "#..#..TT.#",
            "#.S._.TT~#",
            "####_#####",
        };

        [OneTimeSetUp]
        public void TheMapsHereDrawA2x2Merchant()
            => Assert.That(MapLayoutInfo.MerchantSize, Is.EqualTo(2), "the layouts here draw the merchant as a 2 x 2 block of T");

        static List<IReadOnlyList<string>> Cells(params string[] mapRows)
            => mapRows.Select(row => (IReadOnlyList<string>)row.Select(code => char.IsDigit(code) ? $"A:{code}" : code.ToString()).ToList()).ToList();

        /// <summary>Replaces the cell at (x, y) with <paramref name="cell"/>, and returns the cells.</summary>
        static List<IReadOnlyList<string>> WithCell(List<IReadOnlyList<string>> cells, int x, int y, string cell)
        {
            List<string> row = cells[y].ToList();
            row[x] = cell;
            cells[y] = row;
            return cells;
        }

        static MapLayoutInfo Parse(List<IReadOnlyList<string>> cells, out List<string> errors)
        {
            errors = new List<string>();
            return MapLayoutParser.TryParse(TestLayoutId, cells, errors);
        }

        static MapLayoutInfo Parse(string[] mapRows, out List<string> errors) => Parse(Cells(mapRows), out errors);

        static List<string> ErrorsOf(List<IReadOnlyList<string>> cells)
        {
            MapLayoutInfo layout = Parse(cells, out List<string> errors);
            Assert.That(layout, Is.Null, "a layout with errors is not built");
            return errors;
        }

        static List<string> ErrorsOf(string[] mapRows) => ErrorsOf(Cells(mapRows));

        static MapLayoutInfo ParseGood(string[] mapRows)
        {
            MapLayoutInfo layout = Parse(mapRows, out List<string> errors);
            Assert.That(errors, Is.Empty);
            return layout;
        }

        /// <summary>Returns the good layout with one map row replaced.</summary>
        static string[] GoodLayoutWith(int y, string mapRow)
        {
            string[] rows = (string[])GoodLayout.Clone();
            rows[y] = mapRow;
            return rows;
        }

        static IntVector2 V(int x, int y) => new IntVector2(x, y);

        [Test]
        public void GoodLayout_IsBuiltWithItsTilesAllotmentsAndPlaces()
        {
            MapLayoutInfo layout = ParseGood(GoodLayout);

            Assert.That(layout.Id, Is.EqualTo(TestLayoutId));
            Assert.That(layout.Width, Is.EqualTo(10));
            Assert.That(layout.Height, Is.EqualTo(6));
            Assert.That(layout.AllotmentCount, Is.EqualTo(2));
            Assert.That(layout.AllotmentIds, Is.EqualTo(new[] { One, Two }));
            Assert.That(layout.GetAllotmentTiles(One), Is.EqualTo(new[] { V(1, 1), V(2, 1), V(3, 1), V(1, 2), V(2, 2), V(3, 2) }));
            Assert.That(layout.GetAllotmentTiles(Two), Is.EqualTo(new[] { V(5, 1), V(6, 1), V(7, 1), V(5, 2), V(6, 2), V(7, 2) }));
            Assert.That(layout.Merchant, Is.EqualTo(V(6, 3)), "the merchant's top-left tile");
            Assert.That(layout.Spawn, Is.EqualTo(V(2, 4)));

            Assert.That(layout.TileAt(V(0, 0)), Is.EqualTo(MapTile.Obstacle), "the edge");
            Assert.That(layout.TileAt(V(1, 1)), Is.EqualTo(MapTile.Allotment));
            Assert.That(layout.TileAt(V(3, 3)), Is.EqualTo(MapTile.Obstacle));
            Assert.That(layout.TileAt(V(4, 4)), Is.EqualTo(MapTile.Path));
            Assert.That(layout.TileAt(V(8, 4)), Is.EqualTo(MapTile.Water));
            Assert.That(layout.TileAt(V(2, 4)), Is.EqualTo(MapTile.Grass), "the spawn point stands on grass");
            foreach (IntVector2 tile in new[] { V(6, 3), V(7, 3), V(6, 4), V(7, 4) })
            {
                Assert.That(layout.TileAt(tile), Is.EqualTo(MapTile.Merchant), $"{tile}");
                Assert.That(layout.IsMerchantTile(tile), Is.True, $"{tile}");
            }
            Assert.That(layout.IsMerchantTile(V(5, 3)), Is.False);
            Assert.That(layout.IsMerchantTile(V(8, 4)), Is.False);
            Assert.That(layout.MerchantCentre, Is.EqualTo((7.0, 4.0)), "the middle of the footprint");
        }

        /// <summary>
        /// A tile is "at the merchant" if it is next to any of the merchant's tiles, diagonals included.
        /// No tile further away is.
        /// The merchant's own tiles count too, although no character can stand on them.
        /// </summary>
        [Test]
        public void NearTheMerchant_IsNextToAnyOfItsTiles()
        {
            MapLayoutInfo layout = ParseGood(GoodLayout);

            // The merchant covers columns 6-7 of rows 3-4.
            // So the tiles next to it, together with its own, are columns 5-8 of rows 2-5.
            for (int y = 0; y < layout.Height; y++)
            {
                for (int x = 0; x < layout.Width; x++)
                {
                    bool inRing = x >= 5 && x <= 8 && y >= 2 && y <= 5;
                    Assert.That(layout.IsNearMerchant(V(x, y)), Is.EqualTo(inRing), $"({x}, {y})");
                }
            }
        }

        /// <summary>
        /// A tap on the merchant walks to the walkable tile beside it that is nearest the tapped tile.
        /// "Nearest" is by the distance that route finding estimates, in which a diagonal step is longer than a straight one.
        /// Of tiles equally near, the first in reading order wins.
        /// </summary>
        [Test]
        public void TheTileBesideTheMerchant_IsTheWalkableOneNearestTheTappedTile()
        {
            MapLayoutInfo layout = ParseGood(GoodLayout);

            // The merchant covers columns 6-7 of rows 3-4.
            // Beside it, columns 5-8 of row 2 are walkable (allotment 2, then grass), and so are column 5 of rows 3-4 and column 8 of
            // row 3.
            // Column 8 of row 4 is water, and row 5 is the map's edge.

            // From the top-left tile, the tile above and the tile to the left are both one straight step away.
            // The tile above comes first in reading order.
            Assert.That(layout.TryGetTileBesideMerchant(V(6, 3)), Is.EqualTo(V(6, 2)));
            // From the top-right tile, the tile above wins over the tile to the right in the same way.
            Assert.That(layout.TryGetTileBesideMerchant(V(7, 3)), Is.EqualTo(V(7, 2)));
            // From the bottom-left tile, only the tile to the left is one straight step away.
            Assert.That(layout.TryGetTileBesideMerchant(V(6, 4)), Is.EqualTo(V(5, 4)));
            // From the bottom-right tile, the water to the right and the edge below leave the tile one diagonal step up and to the
            // right, which is nearer than any tile two straight steps away.
            Assert.That(layout.TryGetTileBesideMerchant(V(7, 4)), Is.EqualTo(V(8, 3)));
        }

        /// <summary>With no walkable tile beside the merchant, a tap on it has no tile to walk to.</summary>
        [Test]
        public void TheTileBesideTheMerchant_IsNone_WhenNoTileBesideItIsWalkable()
        {
            // A map of 4 by 4 tiles, with the merchant in the middle and obstacles all around it.
            // The config build would refuse such a layout, so the test builds it directly.
            MapTile[] tiles = new MapTile[4 * 4];
            for (int ndx = 0; ndx < tiles.Length; ndx++)
            {
                int x = ndx % 4;
                int y = ndx / 4;
                tiles[ndx] = x >= 1 && x <= 2 && y >= 1 && y <= 2 ? MapTile.Merchant : MapTile.Obstacle;
            }
            MapLayoutInfo layout = new MapLayoutInfo(TestLayoutId, 4, 4, tiles, new AllotmentId[4 * 4], merchant: V(1, 1), spawn: V(0, 0));

            Assert.That(layout.TryGetTileBesideMerchant(V(1, 1)), Is.Null);
        }

        [Test]
        public void Walkability_FollowsTheTiles_AndTheMapEdge()
        {
            MapLayoutInfo layout = ParseGood(GoodLayout);

            Assert.That(layout.IsWalkable(V(1, 1)), Is.True, "allotment");
            Assert.That(layout.IsWalkable(V(4, 4)), Is.True, "path");
            Assert.That(layout.IsWalkable(V(2, 4)), Is.True, "spawn point");
            Assert.That(layout.IsWalkable(V(3, 3)), Is.False, "obstacle");
            Assert.That(layout.IsWalkable(V(8, 4)), Is.False, "water");
            Assert.That(layout.IsWalkable(V(0, 0)), Is.False, "the edge");
            foreach (IntVector2 tile in new[] { V(6, 3), V(7, 3), V(6, 4), V(7, 4) })
                Assert.That(layout.IsWalkable(tile), Is.False, $"merchant at {tile}");
            Assert.That(layout.IsWalkable(V(-1, 3)), Is.False, "outside the map");
            Assert.That(layout.IsWalkable(V(10, 3)), Is.False, "outside the map");
        }

        [Test]
        public void TheAllotmentATileIsIn_IsFoundByTile()
        {
            MapLayoutInfo layout = ParseGood(GoodLayout);

            Assert.That(layout.TryGetAllotmentAt(V(1, 1)), Is.EqualTo(One));
            Assert.That(layout.TryGetAllotmentAt(V(3, 2)), Is.EqualTo(One));
            Assert.That(layout.TryGetAllotmentAt(V(5, 1)), Is.EqualTo(Two));
            Assert.That(layout.TryGetAllotmentAt(V(7, 2)), Is.EqualTo(Two));
            Assert.That(layout.TryGetAllotmentAt(V(4, 1)), Is.Null, "grass between them");
            Assert.That(layout.TryGetAllotmentAt(V(0, 0)), Is.Null, "the edge");
            Assert.That(layout.TryGetAllotmentAt(V(-1, 1)), Is.Null, "outside the map");
            Assert.That(layout.TryGetAllotmentAt(V(10, 1)), Is.Null, "outside the map");
            Assert.That(layout.GetAllotmentTiles(AllotmentId.FromString("3")), Is.Empty, "no such allotment");
            Assert.That(layout.GetAllotmentTiles(null), Is.Empty);
        }

        /// <summary>
        /// Each tile names its allotment directly, by the label written on it, and a tile on no allotment names none.
        /// The layout's list of allotments has each label once, in the order that their first tiles come in.
        /// </summary>
        [Test]
        public void EachTile_NamesItsAllotment_AndTheListHasEachOnce()
        {
            MapLayoutInfo layout = ParseGood(GoodLayout);

            Assert.That(layout.TileAllotments, Has.Length.EqualTo(layout.Width * layout.Height));
            for (int y = 0; y < layout.Height; y++)
            {
                for (int x = 0; x < layout.Width; x++)
                {
                    AllotmentId allotment = layout.TileAllotments[y * layout.Width + x];
                    Assert.That(allotment, Is.EqualTo(layout.TryGetAllotmentAt(V(x, y))), $"({x}, {y})");
                    Assert.That(allotment != null, Is.EqualTo(layout.TileAt(V(x, y)) == MapTile.Allotment), $"({x}, {y}) is soil exactly when it has an allotment");
                }
            }
            Assert.That(layout.AllotmentIds, Is.EqualTo(new[] { One, Two }));
        }

        /// <summary>
        /// Counting an allotment's tiles, and asking whether the layout has an allotment, find only the layout's own allotments.
        /// A null id finds nothing, although the tiles that are on no allotment hold null.
        /// </summary>
        [Test]
        public void TheTilesOfAnAllotment_AreCounted_AndOnlyTheLayoutsAllotmentsAreThere()
        {
            MapLayoutInfo layout = ParseGood(GoodLayout);

            Assert.That(layout.CountAllotmentTiles(One), Is.EqualTo(6));
            Assert.That(layout.CountAllotmentTiles(Two), Is.EqualTo(6));
            Assert.That(layout.CountAllotmentTiles(AllotmentId.FromString("3")), Is.Zero, "no such allotment");
            Assert.That(layout.CountAllotmentTiles(null), Is.Zero, "not the tiles on no allotment");
            Assert.That(layout.HasAllotment(One), Is.True);
            Assert.That(layout.HasAllotment(AllotmentId.FromString("3")), Is.False);
            Assert.That(layout.HasAllotment(null), Is.False);
        }

        [Test]
        public void TheLabel_IsTheAllotmentsId_AsWritten()
        {
            List<IReadOnlyList<string>> cells = Cells(GoodLayout);
            foreach ((int x, int y) in new[] { (5, 1), (6, 1), (7, 1), (5, 2), (6, 2), (7, 2) })
                WithCell(cells, x, y, "A:North_field-2.b");

            MapLayoutInfo layout = Parse(cells, out List<string> errors);

            Assert.That(errors, Is.Empty);
            Assert.That(layout.TryGetAllotmentAt(V(6, 2)), Is.EqualTo(AllotmentId.FromString("North_field-2.b")));
            Assert.That(layout.AllotmentIds, Is.EqualTo(new[] { One, AllotmentId.FromString("North_field-2.b") }));
        }

        [Test]
        public void TheLabels_NotTheirPlaces_AreTheIds()
        {
            // The same two allotments, but labelled 7 and 3, so the left one has the higher label.
            MapLayoutInfo layout = ParseGood(new[]
            {
                "##########",
                "#777.333.#",
                "#777.333.#",
                "#..#..TT.#",
                "#.S._.TT~#",
                "####_#####",
            });

            Assert.That(layout.TryGetAllotmentAt(V(1, 1)), Is.EqualTo(AllotmentId.FromString("7")));
            Assert.That(layout.TryGetAllotmentAt(V(5, 1)), Is.EqualTo(AllotmentId.FromString("3")));
        }

        [Test]
        public void AnAllotment_CanBeAnyShape()
        {
            MapLayoutInfo layout = ParseGood(new[]
            {
                "##########",
                "#1111....#",
                "#1..1....#",
                "#11.1TT2.#",
                "#.S._TT~.#",
                "####_#####",
            });

            Assert.That(layout.GetAllotmentTiles(One), Is.EqualTo(new[] { V(1, 1), V(2, 1), V(3, 1), V(4, 1), V(1, 2), V(4, 2), V(1, 3), V(2, 3), V(4, 3) }));
            Assert.That(layout.GetAllotmentTiles(Two), Is.EqualTo(new[] { V(7, 3) }), "a single tile");
        }

        [Test]
        public void AnAllotment_CanBeInPieces()
        {
            MapLayoutInfo layout = ParseGood(new[]
            {
                "##########",
                "#11....11#",
                "#........#",
                "#..#.TT2.#",
                "#.S._TT~1#",
                "####_#####",
            });

            Assert.That(layout.AllotmentCount, Is.EqualTo(2));
            Assert.That(layout.GetAllotmentTiles(One), Is.EqualTo(new[] { V(1, 1), V(2, 1), V(7, 1), V(8, 1), V(8, 4) }));
            Assert.That(layout.TryGetAllotmentAt(V(8, 4)), Is.EqualTo(One));
        }

        [Test]
        public void AllotmentsThatTouch_AreToldApartByTheirLabels()
        {
            MapLayoutInfo layout = ParseGood(new[]
            {
                "##########",
                "#11122223#",
                "#11122233#",
                "#..#..TT.#",
                "#.S._.TT~#",
                "####_#####",
            });

            Assert.That(layout.AllotmentCount, Is.EqualTo(3));
            Assert.That(layout.TryGetAllotmentAt(V(3, 1)), Is.EqualTo(One));
            Assert.That(layout.TryGetAllotmentAt(V(4, 1)), Is.EqualTo(Two));
            Assert.That(layout.TryGetAllotmentAt(V(7, 2)), Is.EqualTo(AllotmentId.FromString("3")));
            Assert.That(layout.GetAllotmentTiles(Two), Is.EqualTo(new[] { V(4, 1), V(5, 1), V(6, 1), V(7, 1), V(4, 2), V(5, 2), V(6, 2) }));
        }

        [Test]
        public void AnAllotmentTileWithoutALabel_IsAnError()
        {
            Assert.That(ErrorsOf(GoodLayoutWith(3, "#..#.A...#")), Has.Some.Contains("the allotment tile at column 5 of map row 3 has no label; write it as A:<label>"));
            Assert.That(ErrorsOf(WithCell(Cells(GoodLayout), 5, 3, "A:")), Has.Some.Contains("the allotment tile at column 5 of map row 3 has no label"));
        }

        [Test]
        public void ABadLabel_IsAnError()
        {
            foreach (string label in new[] { "north field", "a:b", "x/y", "é", "=1" })
            {
                List<string> errors = ErrorsOf(WithCell(Cells(GoodLayout), 5, 3, "A:" + label));
                Assert.That(errors, Has.Some.Contains($"the allotment tile at column 5 of map row 3 has the label '{label}', but a label may only have"), label);
            }

            List<string> tooLong = ErrorsOf(WithCell(Cells(GoodLayout), 5, 3, "A:" + new string('x', IStringId.MaxLength + 1)));
            Assert.That(tooLong, Has.Some.Contains($"has a label of {IStringId.MaxLength + 1} characters"));
        }

        [Test]
        public void ALowercaseAllotmentCode_IsNotOne()
        {
            Assert.That(ErrorsOf(WithCell(Cells(GoodLayout), 5, 3, "a:1")), Has.Some.Contains("'a:1', which is not a tile code"));
        }

        [Test]
        public void LabelsThatDifferOnlyInCase_AreTwoAllotments()
        {
            List<IReadOnlyList<string>> cells = Cells(GoodLayout);
            foreach ((int x, int y) in new[] { (1, 1), (2, 1), (3, 1), (1, 2), (2, 2), (3, 2) })
                WithCell(cells, x, y, "A:north");
            foreach ((int x, int y) in new[] { (5, 1), (6, 1), (7, 1), (5, 2), (6, 2), (7, 2) })
                WithCell(cells, x, y, "A:North");

            MapLayoutInfo layout = Parse(cells, out List<string> errors);

            Assert.That(errors, Is.Empty);
            Assert.That(layout.AllotmentIds, Is.EqualTo(new[] { AllotmentId.FromString("north"), AllotmentId.FromString("North") }));
            Assert.That(layout.TryGetAllotmentAt(V(1, 1)), Is.EqualTo(AllotmentId.FromString("north")));
            Assert.That(layout.TryGetAllotmentAt(V(5, 1)), Is.EqualTo(AllotmentId.FromString("North")));
        }

        [Test]
        public void CodesAreTrimmed()
        {
            List<IReadOnlyList<string>> cells = Cells(GoodLayout);
            WithCell(cells, 0, 0, " # ");
            WithCell(cells, 1, 1, " A:1 ");

            MapLayoutInfo layout = Parse(cells, out List<string> errors);

            Assert.That(errors, Is.Empty);
            Assert.That(layout.TryGetAllotmentAt(V(1, 1)), Is.EqualTo(One));
        }

        [Test]
        public void RowsOfDifferentWidths_AreAnError()
        {
            List<string> errors = ErrorsOf(GoodLayoutWith(3, "#..#....#"));

            Assert.That(errors, Has.Some.Contains("map row 3 has 9 tiles, but the first row has 10"));
        }

        [Test]
        public void ABlankMapRowInTheMiddle_IsAnError_NotADroppedRow()
        {
            // The sheet gives a blank row either no cells or only empty ones.
            // Both must be errors, rather than make the map one row shorter.
            List<IReadOnlyList<string>> noCells = Cells(GoodLayout);
            noCells.Insert(3, new List<string>());
            List<IReadOnlyList<string>> emptyCells = Cells(GoodLayout);
            emptyCells.Insert(3, Enumerable.Repeat("", 10).ToList());

            foreach (List<IReadOnlyList<string>> cells in new[] { noCells, emptyCells })
                Assert.That(ErrorsOf(cells), Has.Some.Contains("map row 3 is blank"));
        }

        [Test]
        public void AnEmptyCell_IsAnError()
        {
            Assert.That(ErrorsOf(WithCell(Cells(GoodLayout), 2, 3, "")), Has.Some.Contains("the tile at column 2 of map row 3 is empty"));
        }

        [Test]
        public void AnUnknownCode_IsAnError()
        {
            List<string> errors = ErrorsOf(GoodLayoutWith(3, "#..#..x..#"));

            Assert.That(errors, Has.Some.Contains("'x', which is not a tile code"));
        }

        [Test]
        public void NoMapRows_IsAnError()
        {
            Assert.That(ErrorsOf(new string[0]), Has.Some.Contains("no map rows"));
        }

        [Test]
        public void AMapTooLarge_IsAnError()
        {
            string   wide = new string('.', MapLayoutParser.MaxMapSide + 1);
            string[] rows = GoodLayout.Select(row => row + wide).ToArray();

            Assert.That(ErrorsOf(rows), Has.Some.Contains("neither side may be more than"));
        }

        /// <summary>Returns the good layout with map rows 3 and 4, where its merchant is, replaced.</summary>
        static string[] GoodLayoutWithMerchantRows(string row3, string row4) => GoodLayoutWith(4, row4).Select((row, y) => y == 3 ? row3 : row).ToArray();

        [Test]
        public void NoMerchant_IsAnError()
        {
            Assert.That(ErrorsOf(GoodLayoutWithMerchantRows("#..#.....#", "#.S._...~#")), Has.Some.Contains("the layout has no merchant; write it as a block of 2 x 2 T tiles"));
        }

        [Test]
        public void AMerchantThatIsNot2x2_IsAnError_NamingTheMissingTile()
        {
            string Message(int x, int y, int missingX, int missingY)
                => $"the merchant at column {x} of map row {y} must be a block of 2 x 2 T tiles, but the tile at column {missingX} of map row {missingY} isn't a T";

            // The merchant is one tile, a row of two, a column of two, and three of the four.
            Assert.That(ErrorsOf(GoodLayoutWithMerchantRows("#..#..T..#", "#.S._...~#")), Has.Some.Contains(Message(6, 3, 7, 3)));
            Assert.That(ErrorsOf(GoodLayoutWithMerchantRows("#..#..TT.#", "#.S._...~#")), Has.Some.Contains(Message(6, 3, 6, 4)));
            Assert.That(ErrorsOf(GoodLayoutWithMerchantRows("#..#..T..#", "#.S._.T.~#")), Has.Some.Contains(Message(6, 3, 7, 3)));
            Assert.That(ErrorsOf(GoodLayoutWithMerchantRows("#..#..TT.#", "#.S._.T.~#")), Has.Some.Contains(Message(6, 3, 7, 4)));
            // The merchant is two diagonal tiles, which touch only at a corner.
            Assert.That(ErrorsOf(GoodLayoutWithMerchantRows("#..#..T..#", "#.S._..T~#")), Has.Some.Contains(Message(6, 3, 7, 3)));
        }

        [Test]
        public void ATInTheLayoutOutsideTheMerchant_IsAnError()
        {
            string Message(int x, int y)
                => $"the T at column {x} of map row {y} is outside the merchant at column 6 of map row 3; a layout has exactly one merchant, a block of 2 x 2 T tiles";

            // The cases are a T before the block in reading order, a third column on the block, a T beside the block, and a
            // second block.
            Assert.That(ErrorsOf(WithCell(Cells(GoodLayout), 8, 1, "T")), Has.Some.Contains("the merchant at column 8 of map row 1 must be a block of 2 x 2 T tiles"));
            Assert.That(ErrorsOf(GoodLayoutWithMerchantRows("#..#.TTT.#", "#.S._TTT~#")), Has.Some.Contains(
                "the T at column 7 of map row 3 is outside the merchant at column 5 of map row 3"));
            Assert.That(ErrorsOf(GoodLayoutWithMerchantRows("#..#..TTT#", "#.S._.TT~#")), Has.Some.Contains(Message(8, 3)));
            Assert.That(ErrorsOf(GoodLayoutWith(5, "####_#TT##").Concat(new[] { "####_#TT##" }).ToArray()), Has.Some.Contains(Message(6, 5)));
        }

        [Test]
        public void NoSpawnPoint_OrTwo_IsAnError()
        {
            Assert.That(ErrorsOf(GoodLayoutWith(4, "#..._.TT~#")), Has.Some.Contains("exactly one spawn point (S), but has 0"));
            Assert.That(ErrorsOf(GoodLayoutWith(4, "#.SS_.TT~#")), Has.Some.Contains("exactly one spawn point (S), but has 2"));
        }

        [Test]
        public void NoAllotments_IsAnError()
        {
            string[] rows =
            {
                "######",
                "#S.TT#",
                "#..TT#",
                "######",
            };

            Assert.That(ErrorsOf(rows), Has.Some.Contains("no allotments"));
        }

        [Test]
        public void AnAllotmentNotReachableFromTheSpawnPoint_IsAnError()
        {
            string[] rows =
            {
                "##########",
                "#111#222.#",
                "#111#222.#",
                "#####.TT.#",
                "#.S...TT.#",
                "##########",
            };

            Assert.That(ErrorsOf(rows), Has.Some.Contains("6 tiles of allotment '1', the first at column 1, map row 1, can't be reached from the spawn point"));
        }

        [Test]
        public void OneUnreachableTileOfAnAllotment_IsAnError()
        {
            // Allotment 2 is reachable, except for its one tile walled in at the top right.
            string[] rows =
            {
                "##########",
                "#111.222#2",
                "#111.222##",
                "#..#..TT.#",
                "#.S._.TT~#",
                "####_#####",
            };

            List<string> errors = ErrorsOf(rows);

            Assert.That(errors, Has.Some.Contains("the tile at column 9, map row 1 of allotment '2' can't be reached from the spawn point"));
            Assert.That(errors, Has.None.Contains("allotment '1'"));
        }

        [Test]
        public void AMerchantNotReachableFromTheSpawnPoint_IsAnError()
        {
            // The merchant has open ground to its right, but water walls that ground off from the spawn point.
            string[] rows =
            {
                "##########",
                "#111.~~~~#",
                "#111.~TT.#",
                "#....~TT.#",
                "#.S..~~~~#",
                "##########",
            };

            Assert.That(ErrorsOf(rows), Has.Some.Contains("the merchant at column 6, map row 2 can't be reached from the spawn point"));
        }

        [Test]
        public void ManyBadCells_AreReportedAsTheFirstFewAndACount()
        {
            string[] rows = GoodLayout.Select(row => new string('x', row.Length)).ToArray();

            List<string> errors = ErrorsOf(rows);

            Assert.That(errors.Count(error => error.Contains("which is not a tile code")), Is.EqualTo(10));
            Assert.That(errors, Has.Some.Contains("and 50 more problems with tiles"));
        }
    }
}
