using Metaplay.Core.Math;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the rules that every shipped map layout follows beyond the config build's own checks (those of
    /// <see cref="MapLayoutParser"/> and <see cref="PropRules"/>).
    /// Movement, arrivals, the merchant and the E2E tests rely on these rules.
    /// <para>
    /// The build checks that every allotment, every treasure tile and the merchant can be reached from the spawn point with straight
    /// steps.
    /// These tests check that the game's own route finder gets there within its caps, and that each layout has the places that the
    /// game and the tests use.
    /// </para>
    /// <para>
    /// <see cref="TreasureTests"/> checks that every layout's treasure tiles are marked by the rule of the marking script.
    /// </para>
    /// </summary>
    [TestFixture]
    public class ShippedLayoutTests
    {
        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        static IEnumerable<MapLayoutInfo> Layouts => TestModels.Config.MapLayouts.Values;

        /// <summary>Returns whether the tile is "open ground": walkable, and not on any allotment.</summary>
        static bool IsOpenGround(MapLayoutInfo layout, IntVector2 tile) => layout.IsWalkable(tile) && layout.TryGetAllotmentAt(tile) == null;

        /// <summary>Returns the tiles next to <paramref name="tile"/>, in <see cref="PositionRules.Neighbours"/> order.</summary>
        static IEnumerable<IntVector2> Neighbours(IntVector2 tile) => PositionRules.Neighbours.Select(offset => tile + offset);

        /// <summary>
        /// Returns the route from the spawn point to <paramref name="to"/>.
        /// Asserts that the route finder finds it within its caps.
        /// </summary>
        static List<IntVector2> RouteFromSpawn(MapLayoutInfo layout, IntVector2 to, string what)
        {
            RouteSearchResult search = RouteFinder.Find(layout, layout.Spawn, to);
            Assert.That(search.Outcome, Is.EqualTo(RouteOutcome.Found), $"{layout.Id}: no route from the spawn point to {what} at {to}");
            Assert.That(search.Tiles.Count - 1, Is.LessThanOrEqualTo(RouteFinder.MaxRouteSteps), $"{layout.Id}: the route to {what} at {to}");
            return search.Tiles;
        }

        [Test]
        public void TheConfig_HasSeveralLayouts_ForNewWorldsToBePickedFrom()
        {
            Assert.That(Layouts.Count(), Is.GreaterThanOrEqualTo(2));
            Assert.That(Layouts.Select(layout => layout.Id.Value).Distinct().Count(), Is.EqualTo(Layouts.Count()));
        }

        /// <summary>
        /// Every layout has at most <see cref="RouteFinder.MaxSearchedTiles"/> walkable tiles, so one route search can search all
        /// of it.
        /// A route search gives up after that many tiles, so on a map with more walkable tiles, a player could be unable to walk to
        /// a destination that the search reaches last.
        /// </summary>
        [Test]
        public void EveryLayout_CanBeSearchedWhole_ByOneRouteSearch()
        {
            foreach (MapLayoutInfo layout in Layouts)
            {
                int walkable = Enumerable.Range(0, layout.Width * layout.Height).Count(ndx => layout.IsWalkable(new IntVector2(ndx % layout.Width, ndx / layout.Width)));
                Assert.That(walkable, Is.LessThanOrEqualTo(RouteFinder.MaxSearchedTiles), $"{layout.Id} ({layout.Width} x {layout.Height}) has more walkable tiles than one search looks at");
            }
        }

        /// <summary>
        /// The spawn point is grass and open ground, with at least four tiles of open ground next to it.
        /// Every arriving player stands on the spawn point, so this keeps the place open, and lets players walk off it in several
        /// directions.
        /// </summary>
        [Test]
        public void EveryLayout_SpawnPoint_IsOpenGround_WithRoomBesideIt()
        {
            foreach (MapLayoutInfo layout in Layouts)
            {
                Assert.That(layout.TileAt(layout.Spawn), Is.EqualTo(MapTile.Grass), $"{layout.Id}: the spawn point is grass");
                Assert.That(IsOpenGround(layout, layout.Spawn), Is.True, $"{layout.Id}: the spawn point is on no allotment");
                Assert.That(Neighbours(layout.Spawn).Count(next => IsOpenGround(layout, next)), Is.GreaterThanOrEqualTo(4), $"{layout.Id}: open ground around the spawn point for arrivals");
            }
        }

        /// <summary>
        /// The game's own route finder finds a route from the spawn point to the first tile of every allotment, within its caps.
        /// </summary>
        [Test]
        public void EveryLayout_HasARouteFromTheSpawnPoint_ToEveryAllotment()
        {
            foreach (MapLayoutInfo layout in Layouts)
            {
                foreach (AllotmentId allotment in layout.AllotmentIds)
                {
                    List<IntVector2> tiles = layout.GetAllotmentTiles(allotment);
                    Assert.That(tiles, Is.Not.Empty, $"{layout.Id}: allotment {allotment} has tiles");
                    RouteFromSpawn(layout, tiles[0], $"allotment {allotment}");
                }
            }
        }

        /// <summary>
        /// The game's own route finder finds a route from the spawn point to every tile that a treasure can be buried on.
        /// </summary>
        [Test]
        public void EveryLayout_HasARouteFromTheSpawnPoint_ToEveryTreasureTile()
        {
            foreach (MapLayoutInfo layout in Layouts)
            {
                foreach (TreasureSpot spot in layout.TreasureSpots)
                    RouteFromSpawn(layout, spot.Tile, "a treasure tile");
            }
        }

        /// <summary>
        /// A player uses the merchant from a tile next to it (<see cref="MapLayoutInfo.IsNearMerchant"/>).
        /// At least three of those tiles are open ground, and the game's own route finder finds a route from the spawn point to one
        /// of them.
        /// </summary>
        [Test]
        public void EveryLayout_Merchant_HasOpenGroundNextToIt_OnARouteFromTheSpawnPoint()
        {
            foreach (MapLayoutInfo layout in Layouts)
            {
                List<IntVector2> useTiles = new List<IntVector2>();
                for (int y = layout.Merchant.Y - 1; y <= layout.Merchant.Y + MapLayoutInfo.MerchantSize; y++)
                {
                    for (int x = layout.Merchant.X - 1; x <= layout.Merchant.X + MapLayoutInfo.MerchantSize; x++)
                    {
                        IntVector2 tile = new IntVector2(x, y);
                        if (!layout.IsMerchantTile(tile) && layout.IsNearMerchant(tile) && IsOpenGround(layout, tile))
                            useTiles.Add(tile);
                    }
                }
                Assert.That(useTiles, Has.Count.GreaterThanOrEqualTo(3), $"{layout.Id}: open ground next to the merchant");
                RouteFromSpawn(layout, useTiles[0], "the merchant");
            }
        }

        /// <summary>
        /// A tap on any of the merchant's tiles walks to a tile beside the merchant (<see cref="MapLayoutInfo.TryGetTileBesideMerchant"/>),
        /// and the game's own route finder finds a route there from the spawn point.
        /// </summary>
        [Test]
        public void EveryLayout_ATapOnTheMerchant_WalksToATileOnARouteFromTheSpawnPoint()
        {
            foreach (MapLayoutInfo layout in Layouts)
            {
                for (int y = layout.Merchant.Y; y < layout.Merchant.Y + MapLayoutInfo.MerchantSize; y++)
                {
                    for (int x = layout.Merchant.X; x < layout.Merchant.X + MapLayoutInfo.MerchantSize; x++)
                    {
                        IntVector2  tapped = new IntVector2(x, y);
                        IntVector2? beside = layout.TryGetTileBesideMerchant(tapped);
                        Assert.That(beside, Is.Not.Null, $"{layout.Id}: a tap on the merchant at {tapped}");
                        Assert.That(layout.IsNearMerchant(beside.Value), Is.True, $"{layout.Id}: the tile for a tap at {tapped}");
                        RouteFromSpawn(layout, beside.Value, $"the tile for a tap on the merchant at {tapped}");
                    }
                }
            }
        }

        /// <summary>
        /// Every layout places a prop, drawn over several tiles, that a character can stand right in front of and right behind.
        /// That is how the map's depth order is shown and tested (<c>BigPropTests</c>).
        /// "In front of" is the tile just below the middle of the prop's footprint, and "behind" is the tile just above it.
        /// Both must be open ground.
        /// </summary>
        [Test]
        public void EveryLayout_PlacesABigProp_WithOpenGroundInFrontOfAndBehindIt()
        {
            foreach (MapLayoutInfo layout in Layouts)
            {
                bool any = layout.Props.Any(placed =>
                {
                    PropInfo prop = placed.Prop.GetItem(TestModels.Config);
                    if (prop.Width * prop.Height < 2)
                        return false;
                    IntVector2 inFront = new IntVector2(placed.Tile.X + prop.Width / 2, placed.Tile.Y + prop.Height);
                    IntVector2 behind  = new IntVector2(placed.Tile.X + prop.Width / 2, placed.Tile.Y - 1);
                    return IsOpenGround(layout, inFront) && IsOpenGround(layout, behind);
                });
                Assert.That(any, Is.True, $"{layout.Id}: a prop over several tiles with open ground in front of and behind it");
            }
        }
    }
}
