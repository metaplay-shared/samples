using Game.BotClient;
using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the bot client's decisions that depend only on their inputs (<see cref="BotChoices"/>), and of the
    /// "drop-and-pick-up cycle" (<see cref="DropAndPickUpCycle"/>), in which a bot drops a stack of items and picks the same stack up
    /// again, over and over.
    /// The test project compiles in the bot client's files for them (<c>Backend/BotClient/BotChoices.cs</c> and
    /// <c>DropAndPickUpCycle.cs</c>).
    /// The tests cover:
    /// <list type="bullet">
    /// <item>which world a bot joins from the world list, and which world the <c>BotBehaviour:TargetWorldId</c> option names;</item>
    /// <item>where a bot walks next;</item>
    /// <item>whether a bot drops something, and what;</item>
    /// <item>which "ground stack" (a stack of items lying on the ground) a bot picks up or walks to;</item>
    /// <item>the drop-and-pick-up cycle, driven on the test's own models in place of the server and the bot client.</item>
    /// </list>
    /// The item choices are tried on the tests' own open field (<see cref="TestModels.OpenField"/>), with the shipped config's limits
    /// and starter kit.
    /// </summary>
    [TestFixture]
    public class BotChoicesTests
    {
        static readonly IReadOnlySet<EntityId> NoneRefused = new HashSet<EntityId>();

        static readonly HashSet<int> NoneLeftOut = new HashSet<int>();

        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 11);
        static readonly EntityId Carol = EntityId.Create(EntityKindCore.Player, 12);
        static readonly EntityId Dave  = EntityId.Create(EntityKindCore.Player, 13);

        static SharedGameConfig _fieldConfig;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            await TestModels.LoadConfigAsync();
            _fieldConfig = TestModels.ConfigWith(layouts: TestModels.ParseMap("OpenField", TestModels.OpenField));
        }

        /// <summary>Creates a world on the open field, at <see cref="TestModels.T0"/>.</summary>
        static WorldModel FieldWorld() => TestModels.CreateWorld(_fieldConfig, _fieldConfig.MapLayouts.Keys.Single());

        /// <summary>Puts a stack of one coin on <paramref name="tile"/>, as if <paramref name="by"/> had dropped it just now.</summary>
        static GroundItem Drop(WorldModel world, IntVector2 tile, EntityId by) => world.AddGroundItem(TestModels.Coin, 1, tile, by, world.CurrentTime);

        static List<int> Ids(IEnumerable<GroundItem> stacks) => stacks.Select(stack => stack.Id).ToList();

        static EntityId World(int n) => EntityId.Create(EntityKindGame.World, (ulong)n);

        static WorldListEntry Entry(int n, int online, bool full = false, int limit = 50)
            => new WorldListEntry(World(n), $"World {n}", online, limit, vacantAllotments: 30, allotmentCount: 30, ownsAllotment: false, isFull: full);

        static IntVector2 V(int x, int y) => new IntVector2(x, y);

        [Test]
        public void ChooseWorld_TakesTheWorldWithTheMostPlayersOnline()
        {
            List<WorldListEntry> worlds = new List<WorldListEntry> { Entry(1, online: 3), Entry(2, online: 12), Entry(3, online: 7) };

            Assert.That(BotChoices.ChooseWorld(worlds, NoneRefused)?.WorldId, Is.EqualTo(World(2)));
        }

        [Test]
        public void ChooseWorld_LeavesOutFullWorlds_AndRefusedOnes()
        {
            List<WorldListEntry> worlds = new List<WorldListEntry> { Entry(1, online: 50, full: true), Entry(2, online: 20), Entry(3, online: 9) };

            Assert.That(BotChoices.ChooseWorld(worlds, NoneRefused)?.WorldId, Is.EqualTo(World(2)), "the fullest world that isn't full");
            Assert.That(BotChoices.ChooseWorld(worlds, new HashSet<EntityId> { World(2) })?.WorldId, Is.EqualTo(World(3)), "a refused world is skipped");
        }

        [Test]
        public void ChooseWorld_BreaksATie_TheSameWayWhateverTheListOrder()
        {
            List<WorldListEntry> worlds   = new List<WorldListEntry> { Entry(5, online: 0), Entry(2, online: 0), Entry(9, online: 0) };
            List<WorldListEntry> reversed = Enumerable.Reverse(worlds).ToList();

            EntityId choice = BotChoices.ChooseWorld(worlds, NoneRefused)!.WorldId;

            Assert.That(choice, Is.EqualTo(World(2)), "the lowest id of the tied worlds");
            Assert.That(BotChoices.ChooseWorld(reversed, NoneRefused)!.WorldId, Is.EqualTo(choice), "so that every bot picks the same one");
        }

        [Test]
        public void TryChooseRandomWorld_PicksEveryOpenWorld_AndNoOther()
        {
            List<WorldListEntry> worlds  = new List<WorldListEntry> { Entry(1, online: 50, full: true), Entry(2, online: 20), Entry(3, online: 0), Entry(4, online: 7) };
            HashSet<EntityId>    refused = new HashSet<EntityId> { World(4) };
            RandomPCG            rnd     = RandomPCG.CreateFromSeed(42);

            Dictionary<EntityId, int> picks = new Dictionary<EntityId, int>();
            for (int ndx = 0; ndx < 1000; ndx++)
            {
                EntityId pick = BotChoices.TryChooseRandomWorld(worlds, refused, rnd)!.WorldId;
                picks[pick] = picks.GetValueOrDefault(pick) + 1;
            }

            Assert.That(picks.Keys, Is.EquivalentTo(new[] { World(2), World(3) }), "only the worlds that aren't full and haven't refused the bot");
            Assert.That(picks.Values, Is.All.GreaterThan(400), "each about as often as the other, whatever its players");
        }

        [Test]
        public void TryChooseRandomWorld_IsNull_WhenNoWorldIsOpen()
        {
            List<WorldListEntry> worlds = new List<WorldListEntry> { Entry(1, online: 50, full: true), Entry(2, online: 3) };

            Assert.That(BotChoices.TryChooseRandomWorld(worlds, new HashSet<EntityId> { World(2) }, RandomPCG.CreateFromSeed(1)), Is.Null);
            Assert.That(BotChoices.TryChooseRandomWorld(new List<WorldListEntry>(), NoneRefused, RandomPCG.CreateFromSeed(1)), Is.Null);
        }

        [Test]
        public void ChooseWorld_FollowsTheChoiceItIsGiven()
        {
            List<WorldListEntry> worlds = new List<WorldListEntry> { Entry(1, online: 3), Entry(2, online: 12) };

            Assert.That(BotChoices.ChooseWorld(worlds, NoneRefused, BotWorldChoice.Fullest, RandomPCG.CreateFromSeed(1))?.WorldId, Is.EqualTo(World(2)));
            HashSet<EntityId> randomPicks = new HashSet<EntityId>();
            RandomPCG         rnd         = RandomPCG.CreateFromSeed(5);
            for (int ndx = 0; ndx < 100; ndx++)
                randomPicks.Add(BotChoices.ChooseWorld(worlds, NoneRefused, BotWorldChoice.Random, rnd)!.WorldId);
            Assert.That(randomPicks, Is.EquivalentTo(new[] { World(1), World(2) }), "random reaches the emptier world too");
        }

        [Test]
        public void ChooseWorld_FindsNothing_InAnEmptyList_OrWhenEveryWorldIsOut()
        {
            Assert.That(BotChoices.ChooseWorld(new List<WorldListEntry>(), NoneRefused), Is.Null);
            Assert.That(BotChoices.ChooseWorld(new List<WorldListEntry> { Entry(1, online: 50, full: true) }, NoneRefused), Is.Null);
            Assert.That(BotChoices.ChooseWorld(new List<WorldListEntry> { Entry(1, online: 1) }, new HashSet<EntityId> { World(1) }), Is.Null);
        }

        [Test]
        public void TryPickDestination_PicksAWalkableTileWithinTheRadius_NeverTheCurrentOne()
        {
            TestGrid   grid   = new TestGrid(
                "..........",
                "..#..#....",
                "....#.....",
                "..#.......",
                "..........",
                "...#......");
            IntVector2 from   = V(4, 2);
            int        radius = 2;
            RandomPCG  rnd    = RandomPCG.CreateFromSeed(1234);

            HashSet<IntVector2> picked = new HashSet<IntVector2>();
            for (int n = 0; n < 200; n++)
            {
                Assert.That(BotChoices.TryPickDestination(grid, from, radius, rnd, out IntVector2 destination), Is.True, "an open neighbourhood always offers a tile");
                Assert.That(destination, Is.Not.EqualTo(from));
                Assert.That(Math.Abs(destination.X - from.X), Is.LessThanOrEqualTo(radius));
                Assert.That(Math.Abs(destination.Y - from.Y), Is.LessThanOrEqualTo(radius));
                Assert.That(grid.IsWalkable(destination), Is.True, $"{destination} is blocked");
                picked.Add(destination);
            }

            int walkableInRange = Enumerable.Range(from.X - radius, 2 * radius + 1)
                .SelectMany(x => Enumerable.Range(from.Y - radius, 2 * radius + 1).Select(y => V(x, y)))
                .Count(tile => tile != from && grid.IsWalkable(tile));
            Assert.That(picked, Has.Count.GreaterThan(walkableInRange / 2), "the picks are spread over the neighbourhood rather than repeating one tile");
        }

        [Test]
        public void TryPickDestination_StaysInsideTheMap_NearItsEdge()
        {
            TestGrid  grid = TestGrid.Open(5, 4);
            RandomPCG rnd  = RandomPCG.CreateFromSeed(99);

            for (int n = 0; n < 100; n++)
            {
                Assert.That(BotChoices.TryPickDestination(grid, V(0, 0), radius: 12, rnd, out IntVector2 destination), Is.True);
                Assert.That(destination.X, Is.InRange(0, grid.Width - 1));
                Assert.That(destination.Y, Is.InRange(0, grid.Height - 1));
            }
        }

        [Test]
        public void TryPickDestination_GivesUp_WhenNothingNearbyIsWalkable()
        {
            TestGrid grid = new TestGrid(
                "#####",
                "##.##",
                "#####");

            Assert.That(BotChoices.TryPickDestination(grid, V(2, 1), radius: 1, RandomPCG.CreateFromSeed(7), out _), Is.False, "only the tile stood on is walkable");
            Assert.That(BotChoices.TryPickDestination(grid, V(2, 1), radius: 12, RandomPCG.CreateFromSeed(7), out _), Is.False, "and the map has no other");
        }

        [Test]
        public async Task TryPickDestination_OnTheShippedLayout_PicksTilesTheLayoutCallsWalkable()
        {
            await TestModels.LoadConfigAsync();
            MapLayoutInfo layout = TestModels.ShippedLayout;
            RandomPCG     rnd    = RandomPCG.CreateFromSeed(42);

            for (int n = 0; n < 100; n++)
            {
                Assert.That(BotChoices.TryPickDestination(layout, layout.Spawn, radius: 12, rnd, out IntVector2 destination), Is.True, "the spawn point has open ground around it");
                Assert.That(layout.IsWalkable(destination), Is.True, $"{destination} is {layout.TileAt(destination)}");
            }
        }

        [Test]
        public void MayDrop_HoldsBack_WithTheGroundNearItsLimit()
        {
            int limit    = TestModels.Config.Global.MaxGroundItemsPerWorld;
            int headroom = BotChoices.GroundStacksHeadroom;

            Assert.That(BotChoices.MayDrop(groundStacks: 0, limit), Is.True);
            Assert.That(BotChoices.MayDrop(groundStacks: limit - headroom - 1, limit), Is.True, "just short of the headroom");
            Assert.That(BotChoices.MayDrop(groundStacks: limit - headroom, limit), Is.False, "into the headroom");
        }

        [Test]
        public void TryChooseDrop_DropsFromOneUpToTheMost_OfATypeHeldBeyondTheMinimum_AndNeverAWornGarment()
        {
            PlayerModel player   = TestModels.CreatePlayer(Bob);
            int         minKept  = 1;
            int         maxCount = 5;
            Dictionary<ItemTypeId, int> held  = player.Belongings.Inventory.Items.ToDictionary(entry => entry.Key, entry => entry.Value);
            List<ItemTypeId>            spare = held.Where(entry => entry.Value > minKept).Select(entry => entry.Key).ToList();
            Assume.That(spare, Has.Count.GreaterThan(1), "the starter kit has more than one item type to spare");
            RandomPCG rnd = RandomPCG.CreateFromSeed(5);

            Dictionary<ItemTypeId, HashSet<int>> counts = new Dictionary<ItemTypeId, HashSet<int>>();
            for (int n = 0; n < 500; n++)
            {
                Assert.That(BotChoices.TryChooseDrop(player.Belongings.Inventory, minKept, maxCount, rnd, out ItemTypeId type, out int count), Is.True);
                Assert.That(spare, Does.Contain(type), $"{type} is held beyond the minimum");
                Assert.That(player.Belongings.Outfit.Worn.Values, Does.Not.Contain(type), "not a garment the player wears");
                Assert.That(count, Is.InRange(1, Math.Min(maxCount, held[type] - minKept)), $"of {held[type]} {type}, keeping {minKept}");
                if (!counts.TryGetValue(type, out HashSet<int> seen))
                    counts[type] = seen = new HashSet<int>();
                seen.Add(count);
            }

            Assert.That(counts.Keys, Is.EquivalentTo(spare), "every type held beyond the minimum comes up");
            foreach ((ItemTypeId type, HashSet<int> seen) in counts)
                Assert.That(seen, Is.EquivalentTo(Enumerable.Range(1, Math.Min(maxCount, held[type] - minKept))), $"every count of {type} comes up");
        }

        [Test]
        public void TryChooseDrop_KeepsTheMinimumOfEachType_AndFindsNothingWhenNoTypeIsAboveIt()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Bob);
            RandomPCG   rnd    = RandomPCG.CreateFromSeed(3);

            Assert.That(BotChoices.TryChooseDrop(player.Belongings.Inventory, minKept: 0, maxCount: 5, rnd, out _, out _), Is.False, "an empty inventory");

            player.Belongings.Inventory.Add(TestModels.Coin, 3);
            player.Belongings.Inventory.Add(TestModels.Seed, 1);
            Assert.That(BotChoices.TryChooseDrop(player.Belongings.Inventory, minKept: 3, maxCount: 5, rnd, out _, out _), Is.False, "nothing above three");
            for (int n = 0; n < 20; n++)
            {
                Assert.That(BotChoices.TryChooseDrop(player.Belongings.Inventory, minKept: 2, maxCount: 5, rnd, out ItemTypeId type, out int count), Is.True);
                Assert.That((type, count), Is.EqualTo((TestModels.Coin, 1)), "only the coins are above two, by one");
            }
        }

        [Test]
        public void PickableInReach_IsTheStacksOnAndAroundTheTile_NearestFirst_LeavingOutOwnDropsExpiredOnesAndLeftOut()
        {
            WorldModel world = FieldWorld();
            IntVector2 stand = world.Layout.Spawn;
            Assume.That(Enumerable.Range(-2, 5).All(dx => Enumerable.Range(-2, 5).All(dy => world.Layout.IsWalkable(stand + new IntVector2(dx, dy))
                && world.Layout.TryGetAllotmentAt(stand + new IntVector2(dx, dy)) == null)), Is.True, "open ground two tiles every way of the spawn point");
            MetaDuration lifetime = _fieldConfig.Global.GroundItemLifetime;

            GroundItem corner   = Drop(world, stand + new IntVector2(1, 1), Carol);
            GroundItem beside   = Drop(world, stand + new IntVector2(-1, 0), Carol);
            GroundItem onTile   = Drop(world, stand, Dave);
            GroundItem onTile2  = Drop(world, stand, Carol);
            GroundItem tooFar   = Drop(world, stand + new IntVector2(2, 0), Carol);
            GroundItem ownDrop  = Drop(world, stand + new IntVector2(0, 1), Bob);
            GroundItem expired  = world.AddGroundItem(TestModels.Coin, 1, stand + new IntVector2(0, -1), Carol, world.CurrentTime - lifetime);
            GroundItem leftOut  = Drop(world, stand + new IntVector2(-1, -1), Carol);

            List<GroundItem> inReach = BotChoices.PickableInReach(world, Bob, stand, world.CurrentTime, new HashSet<int> { leftOut.Id });

            Assert.That(Ids(inReach), Is.EqualTo(Ids(new[] { onTile, onTile2, beside, corner })), "the tile itself, by id, then beside it, then a corner");
            Assert.That(Ids(inReach), Does.Not.Contain(tooFar.Id).And.Not.Contain(ownDrop.Id).And.Not.Contain(expired.Id).And.Not.Contain(leftOut.Id));
            Assert.That(BotChoices.WouldPickUp(world, Bob, expired, world.CurrentTime - MetaDuration.FromSeconds(1)), Is.True, "the expired stack before it expired");
        }

        [Test]
        public void PickableInReach_FollowsWhoMayPickUpFromAnAllotment()
        {
            WorldModel  world     = FieldWorld();
            AllotmentId allotment = TestModels.Allotment(world, 0);
            IntVector2  onIt      = TestModels.AllotmentTile(world, allotment);
            IntVector2  stand     = TestModels.OpenGroundNextTo(world, onIt);
            GroundItem  byDave    = Drop(world, onIt, Dave);

            Assert.That(Ids(BotChoices.PickableInReach(world, Bob, stand, world.CurrentTime, NoneLeftOut)), Is.EqualTo(new[] { byDave.Id }), "nobody owns it: open ground");

            TestModels.GiveAllotment(world, Carol, allotment);
            Assert.That(BotChoices.PickableInReach(world, Bob, stand, world.CurrentTime, NoneLeftOut), Is.Empty, "Carol's: neither hers to Bob nor his drop");
            Assert.That(Ids(BotChoices.PickableInReach(world, Carol, stand, world.CurrentTime, NoneLeftOut)), Is.EqualTo(new[] { byDave.Id }), "but Carol may");

            TestModels.GiveAllotment(world, Bob, allotment);
            Assert.That(Ids(BotChoices.PickableInReach(world, Bob, stand, world.CurrentTime, NoneLeftOut)), Is.EqualTo(new[] { byDave.Id }), "Bob's own allotment");
            Assert.That(BotChoices.PickableInReach(world, Carol, stand, world.CurrentTime, NoneLeftOut), Is.Empty, "and no longer Carol's to take");
        }

        [Test]
        public void TryChoosePickUp_GivesEachStackOneChance()
        {
            WorldModel       world   = FieldWorld();
            IntVector2       stand   = world.Layout.Spawn;
            List<GroundItem> inReach = new List<GroundItem> { Drop(world, stand, Carol), Drop(world, stand, Carol), Drop(world, stand, Carol) };
            RandomPCG        rnd     = RandomPCG.CreateFromSeed(17);

            HashSet<int> considered = new HashSet<int>();
            Assert.That(BotChoices.TryChoosePickUp(inReach, considered, chance: 1, rnd), Is.SameAs(inReach[0]), "a sure chance takes the first");
            Assert.That(BotChoices.TryChoosePickUp(inReach, considered, chance: 1, rnd), Is.SameAs(inReach[1]), "then the next one not yet considered");
            Assert.That(BotChoices.TryChoosePickUp(inReach, considered, chance: 1, rnd), Is.SameAs(inReach[2]));
            Assert.That(BotChoices.TryChoosePickUp(inReach, considered, chance: 1, rnd), Is.Null, "each had its chance");

            HashSet<int> passedOver = new HashSet<int>();
            Assert.That(BotChoices.TryChoosePickUp(inReach, passedOver, chance: 0, rnd), Is.Null, "no chance takes none");
            Assert.That(passedOver, Is.EquivalentTo(Ids(inReach)), "but each was considered");
            Assert.That(BotChoices.TryChoosePickUp(inReach, passedOver, chance: 1, rnd), Is.Null, "and isn't considered again");
        }

        [Test]
        public void TryChoosePickUp_TakesAStackAboutAsOftenAsTheChanceSays()
        {
            WorldModel       world   = FieldWorld();
            List<GroundItem> inReach = new List<GroundItem> { Drop(world, world.Layout.Spawn, Carol) };
            RandomPCG        rnd     = RandomPCG.CreateFromSeed(23);
            double           chance  = 0.3;

            int taken = Enumerable.Range(0, 2000).Count(_ => BotChoices.TryChoosePickUp(inReach, new HashSet<int>(), chance, rnd) != null);

            Assert.That(taken / 2000.0, Is.InRange(chance - 0.05, chance + 0.05));
        }

        [Test]
        public void ChooseStackToSeek_IsTheNearestOutOfReachWithinTheRadius_ThatTheBotWouldPickUp()
        {
            WorldModel world = FieldWorld();
            IntVector2 stand = world.Layout.Spawn;
            Assume.That(Enumerable.Range(-6, 13).All(dx => world.Layout.IsWithinMap(stand + new IntVector2(dx, 0)) && world.Layout.IsWithinMap(stand + new IntVector2(dx, 3))), Is.True,
                "six tiles each way along the spawn point's row and the row three below it");

            GroundItem inReach  = Drop(world, stand + new IntVector2(1, 1), Carol);
            GroundItem ownDrop  = Drop(world, stand + new IntVector2(2, 0), Bob);
            GroundItem diagonal = Drop(world, stand + new IntVector2(-3, 3), Carol);
            GroundItem straight = Drop(world, stand + new IntVector2(3, 0), Dave);
            GroundItem further  = Drop(world, stand + new IntVector2(-5, 0), Carol);

            Assert.That(BotChoices.ChooseStackToSeek(world, Bob, stand, radius: 6, world.CurrentTime, NoneLeftOut), Is.SameAs(diagonal),
                "three steps either way (a diagonal step counts one), the lower id; not the one in reach, nor Bob's own two steps off");
            Assert.That(BotChoices.ChooseStackToSeek(world, Bob, stand, radius: 6, world.CurrentTime, new HashSet<int> { diagonal.Id }), Is.SameAs(straight), "the other at three steps when that one is left out");
            Assert.That(BotChoices.ChooseStackToSeek(world, Bob, stand, radius: 6, world.CurrentTime, new HashSet<int> { diagonal.Id, straight.Id }), Is.SameAs(further));
            Assert.That(BotChoices.ChooseStackToSeek(world, Bob, stand, radius: 2, world.CurrentTime, NoneLeftOut), Is.Null, "nothing out of reach within two steps but Bob's own");
            Assert.That(BotChoices.ChooseStackToSeek(world, Carol, stand, radius: 2, world.CurrentTime, NoneLeftOut), Is.SameAs(ownDrop), "which Carol would walk to");
            Assert.That(BotChoices.ChooseStackToSeek(world, Bob, stand, radius: 1, world.CurrentTime, NoneLeftOut), Is.Null, $"never stack {inReach.Id}, in reach: it had its chance");
        }

        [Test]
        public void TryChooseDropToPickUp_DropsTheCount_OfATypeHeldBeyondTheMinimum_OrAllThatIsSpare()
        {
            PlayerModel player = TestModels.CreateEmptyPlayer(Bob);
            player.Belongings.Inventory.Add(TestModels.Coin, 10);
            player.Belongings.Inventory.Add(TestModels.Seed, 2);
            player.Belongings.Inventory.Add(TestModels.OtherSeed, 1);
            RandomPCG rnd = RandomPCG.CreateFromSeed(11);

            Dictionary<ItemTypeId, int> drawn = new Dictionary<ItemTypeId, int>();
            for (int n = 0; n < 200; n++)
            {
                Assert.That(BotChoices.TryChooseDropToPickUp(player.Belongings.Inventory, minKept: 1, count: 3, rnd, out ItemTypeId type, out int count), Is.True);
                drawn[type] = count;
            }

            Assert.That(drawn, Is.EquivalentTo(new Dictionary<ItemTypeId, int> { [TestModels.Coin] = 3, [TestModels.Seed] = 1 }),
                "three coins, or the one seed beyond the one kept; never the other seed, of which only the one kept is held");
            Assert.That(BotChoices.TryChooseDropToPickUp(player.Belongings.Inventory, minKept: 10, count: 1, rnd, out _, out _), Is.False, "nothing beyond ten");
            Assert.That(BotChoices.TryChooseDropToPickUp(TestModels.CreateEmptyPlayer(Carol).Belongings.Inventory, minKept: 0, count: 1, rnd, out _, out _), Is.False, "an empty inventory");
        }

        [Test]
        public void OwnStackInReach_IsTheLowestIdOfTheBotsOwnStacksInReach()
        {
            WorldModel   world     = FieldWorld();
            AllotmentId  allotment = TestModels.Allotment(world, 0);
            IntVector2   onIt      = TestModels.AllotmentTile(world, allotment);
            IntVector2   stand     = TestModels.OpenGroundNextTo(world, onIt);
            MetaDuration lifetime  = _fieldConfig.Global.GroundItemLifetime;

            GroundItem carols      = Drop(world, stand, Carol);
            GroundItem expired     = world.AddGroundItem(TestModels.Coin, 1, stand, Bob, world.CurrentTime - lifetime);
            GroundItem tooFar      = Drop(world, stand + new IntVector2(0, 2), Bob);
            GroundItem onAllotment = Drop(world, onIt, Bob);
            GroundItem onTile      = Drop(world, stand, Bob);
            Assume.That(PositionRules.AreTilesAdjacent(stand, onIt) && !PositionRules.AreTilesAdjacent(stand, tooFar.Tile), Is.True);
            TestModels.GiveAllotment(world, Carol, allotment);

            Assert.That(BotChoices.OwnStackInReach(world, Bob, stand, world.CurrentTime), Is.SameAs(onAllotment),
                $"the lowest id of Bob's in reach, on Carol's allotment, which the dropper may still take; not stack {onTile.Id} (a higher id), {carols.Id} (Carol's), {expired.Id} (expired) or {tooFar.Id} (out of reach)");
            Assert.That(BotChoices.OwnStackInReach(world, Dave, stand, world.CurrentTime), Is.Null, "Dave has dropped nothing");
        }

        /// <summary>
        /// A bot for <see cref="DropAndPickUpCycle"/> that only records the moves, drops and pick-ups that the cycle has it send.
        /// The test then carries them out on the world, as the server would, and tells the cycle the outcome, as the bot client would
        /// (<see cref="CycleTest.Land"/>, <see cref="CycleTest.Receive"/>).
        /// </summary>
        sealed class TestBot : IDropAndPickUpBot
        {
            public readonly List<IntVector2>              Moves   = new List<IntVector2>();
            public readonly List<(ItemTypeId, int)>       Drops   = new List<(ItemTypeId, int)>();
            public readonly List<int>                     PickUps = new List<int>();
            public readonly BotItemTallies                Tallies = new BotItemTallies();

            public void Move(IntVector2 destination) => Moves.Add(destination);

            public void Drop(ItemTypeId type, int count) => Drops.Add((type, count));

            public void PickUp(int stackId) => PickUps.Add(stackId);

            public void Count(Action<BotItemTallies> change) => change(Tallies);
        }

        /// <summary>
        /// The cycle's settings in these tests: drop one item at a time, pause for a second after each pick-up, keep one of each item
        /// type, and make a first walk of at most three tiles.
        /// </summary>
        static readonly DropAndPickUpSettings CycleSettings = new DropAndPickUpSettings(Count: 1, Interval: TimeSpan.FromSeconds(1), MinItemsKept: 1, WalkRadius: 3);

        static readonly DateTime CycleT0 = new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

        /// <summary>
        /// The setup of a cycle test: Bob's world, the belongings in custody that the world keeps for him, his bot and its cycle.
        /// Bob starts on the spawn point.
        /// </summary>
        sealed class CycleTest
        {
            public readonly WorldModel          World = FieldWorld();
            public readonly BelongingsInCustody InCustody;
            public readonly DropAndPickUpCycle  Cycle = new DropAndPickUpCycle();
            public readonly TestBot             Bot   = new TestBot();
            public readonly RandomPCG           Rnd   = RandomPCG.CreateFromSeed(3);
            public int                          MovesRefused;
            public DropAndPickUpSettings        Settings = CycleSettings;

            /// <summary>
            /// Sets up the world to have Bob's belongings in custody, with a new player's inventory (the starter kit), or with nothing at
            /// all if <paramref name="emptyHanded"/> is set.
            /// </summary>
            public CycleTest(bool emptyHanded = false)
            {
                PlayerModel kit = emptyHanded ? TestModels.CreateEmptyPlayer(Bob, _fieldConfig) : TestModels.CreatePlayer(Bob, _fieldConfig);
                InCustody = TestModels.PutInCustody(World, Bob, kit.Belongings.Inventory.Items.Select(entry => (entry.Key, entry.Value)).ToArray());
                TestModels.StandAt(World, Bob, World.Layout.Spawn);
            }

            public CharacterPose Pose => World.GetPose(World.Characters[Bob], World.CurrentTime);

            public void Tick(DateTime now) => Cycle.Tick(now, World, Bob, Pose, MovesRefused, Settings, Rnd, Bot);

            /// <summary>
            /// Starts the cycle and has Bob finish his first move, after which the cycle sends the first drop.
            /// Returns the tile that Bob moved to.
            /// </summary>
            public IntVector2 StartAndSettle(DateTime now)
            {
                Cycle.Start(now);
                Tick(now);
                Assert.That(Bot.Moves, Has.Count.EqualTo(1), "one move, first");
                TestModels.StandAt(World, Bob, Bot.Moves[0]);
                Tick(now);
                return Bot.Moves[0];
            }

            /// <summary>
            /// Runs the bot's last drop on the world, and tells the cycle that it landed, as the bot's copy of the world would.
            /// Returns the stack that the drop landed as.
            /// </summary>
            public GroundItem Land(DateTime now)
            {
                (ItemTypeId type, int count) = Bot.Drops[Bot.Drops.Count - 1];
                Assert.That(TestModels.ExecuteFrom(World, Bob, new WorldDropItems(type, count)), Is.EqualTo(MetaActionResult.Success));
                GroundItem stack = World.GroundItems.Values.Last();
                Cycle.OnDropLanded(stack.Id);
                return stack;
            }

            /// <summary>Tells the cycle that the world refused the bot's last drop.</summary>
            public void RefuseDrop() => Cycle.OnDropRefused();

            /// <summary>
            /// Runs the bot's last pick-up on the world, which takes the stack into Bob's inventory in custody, and tells the cycle that
            /// the pick-up was received.
            /// </summary>
            public void Receive(DateTime now)
            {
                int stackId = Bot.PickUps.Last();
                Assert.That(TestModels.ExecuteFrom(World, Bob, new WorldPickUpItem(stackId)), Is.EqualTo(MetaActionResult.Success));
                Cycle.OnPickUpReceived(stackId, now);
            }
        }

        [Test]
        public void DropAndPickUpCycle_WalksOnce_ThenDropsAndPicksUpTheSameStack_InOnePlace_OverAndOver()
        {
            CycleTest  test  = new CycleTest();
            DateTime   now   = CycleT0;
            Dictionary<ItemTypeId, int> held = test.InCustody.Belongings.Inventory.Items.ToDictionary(entry => entry.Key, entry => entry.Value);

            IntVector2 stand = test.StartAndSettle(now);

            Assert.That(Math.Max(Math.Abs(stand.X - test.World.Layout.Spawn.X), Math.Abs(stand.Y - test.World.Layout.Spawn.Y)), Is.InRange(1, CycleSettings.WalkRadius), "a walk within the radius");
            for (int cycle = 1; cycle <= 3; cycle++)
            {
                Assert.That(test.Bot.Drops, Has.Count.EqualTo(cycle), $"cycle {cycle}: the drop goes as the bot stands still");
                Assert.That(test.Cycle.Current, Is.EqualTo(DropAndPickUpCycle.Step.AwaitingLanding));
                test.Tick(now);
                Assert.That(test.Bot.PickUps, Has.Count.EqualTo(cycle - 1), "nothing to pick up before the stack lands");

                GroundItem stack = test.Land(now);
                Assert.That(stack.Tile, Is.EqualTo(stand), "on the tile the bot stands on");
                Assert.That(stack.Count, Is.EqualTo(CycleSettings.Count));
                now += TimeSpan.FromMilliseconds(300);
                test.Tick(now);
                Assert.That(test.Bot.PickUps.Last(), Is.EqualTo(stack.Id), "the stack it dropped is picked up as soon as it is seen");

                now += TimeSpan.FromMilliseconds(300);
                test.Tick(now);
                Assert.That(test.Bot.Drops, Has.Count.EqualTo(cycle), "no new drop before the pick-up is received");
                test.Receive(now);
                Assert.That(test.InCustody.Belongings.Inventory.Items, Is.EquivalentTo(held), "what was dropped is back");
                test.Tick(now + CycleSettings.Interval - TimeSpan.FromMilliseconds(1));
                Assert.That(test.Bot.Drops, Has.Count.EqualTo(cycle), "the interval first");
                now += CycleSettings.Interval;
                test.Tick(now);
            }

            Assert.That(test.Bot.Moves, Has.Count.EqualTo(1), "no more walking");
            Assert.That(test.World.GroundItems, Is.Empty, "the last drop is still on its way");
            Assert.That(test.Bot.Tallies.ToString(), Does.StartWith("drops sent 4 (4 items), landed 0, refused 0, held back 0; pick-ups sent 3, refused 0, received 0 (0 items)"),
                "the cycle counts what it sends, and the bot client what is answered");
        }

        [Test]
        public void DropAndPickUpCycle_GoesAsFastAsTheAnswersCome_WithNoInterval()
        {
            CycleTest test = new CycleTest { Settings = CycleSettings with { Interval = TimeSpan.Zero } };
            DateTime  now  = CycleT0;
            test.StartAndSettle(now);

            test.Land(now);
            test.Tick(now);
            Assert.That(test.Bot.PickUps, Has.Count.EqualTo(1));
            test.Receive(now);
            test.Tick(now);
            Assert.That(test.Bot.Drops, Has.Count.EqualTo(2), "the next drop at once");

            test.Land(now);
            test.Tick(now);
            Assert.That(test.Bot.PickUps, Has.Count.EqualTo(2), "and the next pick-up as soon as its stack lands");
        }

        [Test]
        public void DropAndPickUpCycle_DropsAgain_WhenAnotherPlayerTakesTheStack()
        {
            CycleTest test = new CycleTest();
            DateTime  now  = CycleT0;
            test.StartAndSettle(now);

            // Carol takes the stack before Bob's next tick: the cycle has heard that the stack landed, but finds it gone.
            GroundItem first = test.Land(now);
            test.World.GroundItems.Remove(first.Id);
            test.Tick(now);
            Assert.That(test.Bot.PickUps, Is.Empty);
            Assert.That(test.Bot.Drops, Has.Count.EqualTo(2), "another drop");
            Assert.That(test.Bot.Tallies.StacksTaken, Is.EqualTo(1));

            // Carol takes the next stack after Bob's pick-up was sent, so the world refuses Bob's pick-up.
            GroundItem second = test.Land(now);
            test.Tick(now);
            Assert.That(test.Bot.PickUps, Is.EqualTo(new[] { second.Id }));
            test.World.GroundItems.Remove(second.Id);
            test.Cycle.OnPickUpRefused(second.Id, now);
            test.Tick(now);
            Assert.That(test.Bot.Drops, Has.Count.EqualTo(3), "another drop at once");
            Assert.That(test.Bot.Tallies.StacksTaken, Is.EqualTo(2));
            Assert.That(test.Bot.PickUps, Has.Count.EqualTo(1), "no pick-up of a stack that is gone");
        }

        [Test]
        public void DropAndPickUpCycle_TriesARefusedPickUpAgain_AfterAPause_WhileTheStackIsThere()
        {
            CycleTest test = new CycleTest();
            DateTime  now  = CycleT0;
            test.StartAndSettle(now);
            GroundItem stack = test.Land(now);
            test.Tick(now);

            test.Cycle.OnPickUpRefused(stack.Id, now);
            test.Tick(now + DropAndPickUpCycle.RefusalBackOff - TimeSpan.FromMilliseconds(1));
            Assert.That(test.Bot.PickUps, Has.Count.EqualTo(1), "a pause first");
            test.Tick(now + DropAndPickUpCycle.RefusalBackOff);
            Assert.That(test.Bot.PickUps, Is.EqualTo(new[] { stack.Id, stack.Id }), "the same stack again");
            Assert.That(test.Bot.Drops, Has.Count.EqualTo(1));
        }

        [Test]
        public void DropAndPickUpCycle_TriesARefusedDropAgain_AfterAPause()
        {
            CycleTest test = new CycleTest();
            DateTime  now  = CycleT0;
            test.StartAndSettle(now);
            Assert.That(test.Bot.Drops, Has.Count.EqualTo(1));

            // The world refuses the drop: the items stay in the inventory, and the bot drops again after a pause.
            test.RefuseDrop();
            test.Tick(now);
            Assert.That(test.Cycle.Current, Is.EqualTo(DropAndPickUpCycle.Step.Ready));
            test.Tick(now + DropAndPickUpCycle.RefusalBackOff - TimeSpan.FromMilliseconds(1));
            Assert.That(test.Bot.Drops, Has.Count.EqualTo(1), "a pause first");
            test.Tick(now + DropAndPickUpCycle.RefusalBackOff);
            Assert.That(test.Bot.Drops, Has.Count.EqualTo(2));
        }

        [Test]
        public void DropAndPickUpCycle_HoldsBack_WithNothingToDrop()
        {
            CycleTest test = new CycleTest(emptyHanded: true);
            DateTime  now  = CycleT0;
            test.StartAndSettle(now);
            Assert.That(test.Bot.Tallies.DropsHeldBack, Is.EqualTo(1), "nothing to drop");
            Assert.That(test.Bot.Drops, Is.Empty);

            test.InCustody.Belongings.Inventory.Add(TestModels.Coin, 5);
            test.Tick(now + DropAndPickUpCycle.RefusalBackOff);
            Assert.That(test.Bot.Drops, Has.Count.EqualTo(1));
        }

        [Test]
        public void DropAndPickUpCycle_WaitsForEachAnswer_HoweverLongItTakes()
        {
            CycleTest test = new CycleTest();
            DateTime  now  = CycleT0;
            test.StartAndSettle(now);

            // The world answers every drop, so the cycle waits for the answer, and sends nothing else meanwhile.
            now += TimeSpan.FromMinutes(5);
            test.Tick(now);
            Assert.That(test.Cycle.Current, Is.EqualTo(DropAndPickUpCycle.Step.AwaitingLanding));
            Assert.That(test.Bot.Drops, Has.Count.EqualTo(1));

            // Likewise for the pick-up.
            GroundItem stack = test.Land(now);
            test.Tick(now);
            Assert.That(test.Bot.PickUps, Is.EqualTo(new[] { stack.Id }));
            now += TimeSpan.FromMinutes(5);
            test.Tick(now);
            Assert.That(test.Cycle.Current, Is.EqualTo(DropAndPickUpCycle.Step.AwaitingReceipt));
            Assert.That((test.Bot.Drops.Count, test.Bot.PickUps.Count), Is.EqualTo((1, 1)));
        }

        [Test]
        public void DropAndPickUpCycle_StartsAfresh_WithAMoveFirst()
        {
            CycleTest test = new CycleTest();
            DateTime  now  = CycleT0;
            test.StartAndSettle(now);
            test.Land(now);
            test.Tick(now);
            Assert.That(test.Cycle.Current, Is.EqualTo(DropAndPickUpCycle.Step.AwaitingReceipt));

            test.Cycle.Start(now);
            test.Tick(now);
            Assert.That(test.Bot.Moves, Has.Count.EqualTo(2), "a switch to the cycle walks once more");
            test.Tick(now + DropAndPickUpCycle.SettleGrace - TimeSpan.FromMilliseconds(1));
            Assert.That(test.Cycle.Current, Is.EqualTo(DropAndPickUpCycle.Step.Settling), "the walk hasn't started yet");
            test.Tick(now + DropAndPickUpCycle.SettleGrace);
            Assert.That(test.Bot.PickUps, Has.Count.EqualTo(2), "a move that never came to anything: the bot stands where it is, and takes up its own stack");
        }

        [Test]
        public void DropAndPickUpCycle_GoesOn_AfterTheWorldRefusesTheFirstMove()
        {
            CycleTest test = new CycleTest();
            DateTime  now  = CycleT0;
            test.Cycle.Start(now);
            test.Tick(now);
            Assert.That(test.Bot.Moves, Has.Count.EqualTo(1));
            test.Tick(now);
            Assert.That(test.Bot.Drops, Is.Empty, "waiting for the walk");

            test.MovesRefused++;
            test.Tick(now);
            Assert.That(test.Bot.Drops, Has.Count.EqualTo(1), "dropping where it stands");
        }

        [Test]
        public void ParseTargetWorld_IsNoneForAnEmptyValue_AWorldIdForAWorld_AndRefusesAnythingElse()
        {
            Assert.That(BotChoices.ParseTargetWorld(null), Is.EqualTo(EntityId.None));
            Assert.That(BotChoices.ParseTargetWorld("  "), Is.EqualTo(EntityId.None));
            Assert.That(BotChoices.ParseTargetWorld(" " + World(123).ToString() + " "), Is.EqualTo(World(123)));
            Assert.That(() => BotChoices.ParseTargetWorld("Player:0000000123"), Throws.Exception, "not a world");
            Assert.That(() => BotChoices.ParseTargetWorld("not-an-id"), Throws.Exception);
        }
    }
}
