using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity.Messages;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of buried treasure (<see cref="TreasureRules"/>).
    /// A world buries a treasure on one of its layout's "candidate" tiles from time to time, and tells the players only the treasure's
    /// "region" (one of nine parts of the map) and a "hint" about the tile.
    /// A player finds the treasure by digging on its tile (<see cref="WorldDig"/>) with a shovel from their belongings, which the world
    /// has in custody while the player is in it.
    /// The tests cover:
    /// <list type="bullet">
    /// <item>the layouts' candidate tiles, the region and the hint;</item>
    /// <item>burying on the timer;</item>
    /// <item>who may dig and where, and what a dig turns up;</item>
    /// <item>the operators' controls;</item>
    /// <item>secrecy: a client's copy of the world never holds where a treasure is or what it contains, and a dig doesn't reveal it
    /// either. The client's config is checked by the config build's tests (<c>GameConfigBuildTests</c>).</item>
    /// </list>
    /// The expectations come from the shipped config as it is, never from its particular values.
    /// </summary>
    [TestFixture]
    public class TreasureTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 2);

        static SharedGameConfig Config => TestModels.Config;
        static GlobalConfig     Global => Config.Global;

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        #region Helpers

        /// <summary>
        /// Creates a world with a treasure buried on <paramref name="spot"/>, or on the layout's first candidate tile, as the world's actor
        /// buries one.
        /// </summary>
        static WorldModel WorldWithTreasure(out TreasureBurial burial, TreasureSpot spot = null)
        {
            WorldModel world = TestModels.CreateWorld();
            spot ??= world.Layout.TreasureSpots[0];
            burial = new TreasureBurial(spot.Tile, TestModels.HintOf(spot), world.Layout.TreasureRegionOf(spot.Tile), TreasureRules.GenerateContents(Config, RandomPCG.CreateFromSeed(1)));
            Assert.That(TestModels.Execute(world, new WorldBuryTreasure(burial)), Is.EqualTo(MetaActionResult.Success));
            return world;
        }

        /// <summary>Returns a tile that can be dug but isn't a candidate: the spawn point, which is never marked as one.</summary>
        static IntVector2 DiggableTileNotACandidate(WorldModel world)
        {
            IntVector2 spawn = world.Layout.Spawn;
            Assert.That(world.Layout.TreasureSpots.Any(spot => spot.Tile == spawn), Is.False);
            return spawn;
        }

        static IntVector2 AnAllotmentTile(WorldModel world) => world.Layout.GetAllotmentTiles(world.Layout.AllotmentIds[0])[0];

        /// <summary>
        /// Returns a copy of the action as a client in the world receives it, serialized in a timeline update as the SDK sends it.
        /// </summary>
        static TAction AsSentToClients<TAction>(TAction action) where TAction : WorldAction
        {
            EntityTimelineUpdateMessage message  = new EntityTimelineUpdateMessage(new List<ModelAction> { action }, finalChecksum: 0, debugChecksums: null);
            EntityTimelineUpdateMessage received = MetaSerialization.CloneTagged(message, MetaSerializationFlags.SendOverNetwork, logicVersion: null, resolver: Config);
            return (TAction)received.Operations.Single();
        }

        /// <summary>
        /// Puts the player's character on <paramref name="tile"/>, and the player's belongings in the world's custody, with a shovel or
        /// with nothing.
        /// </summary>
        static void DiggerAt(WorldModel world, EntityId playerId, IntVector2 tile, bool withShovel = true)
        {
            TestModels.StandAt(world, playerId, tile);
            if (withShovel)
                TestModels.PutInCustody(world, playerId, (TestModels.Shovel, 1));
            else
                TestModels.PutInCustody(world, playerId);
        }

        /// <summary>
        /// Runs a dig that the player sent, as the server does: first the server decides what the dig turns up
        /// (<see cref="WorldDig.AugmentOnServer"/>), and then the action runs.
        /// </summary>
        static MetaActionResult Dig(WorldModel world, EntityId playerId, out WorldDig dig)
        {
            dig = new WorldDig();
            return TestModels.ExecuteFrom(world, playerId, dig);
        }

        static MetaActionResult Dig(WorldModel world, EntityId playerId) => Dig(world, playerId, out WorldDig _);

        sealed class DugListener : IWorldModelClientListener
        {
            public readonly List<(EntityId, IntVector2, DigResult)> Dug = new List<(EntityId, IntVector2, DigResult)>();
            public readonly List<ItemBundle> Contents = new List<ItemBundle>();
            public readonly List<MetaActionResult> Refused = new List<MetaActionResult>();
            public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }
            public void OnDug(EntityId playerId, IntVector2 tile, DigResult result, ItemBundle contents)
            {
                Dug.Add((playerId, tile, result));
                Contents.Add(contents);
            }
            public void OnDigRefused(EntityId playerId, MetaActionResult result) => Refused.Add(result);
        }

        /// <summary>Records the finds that the server's listener hears of, as the world's actor would hear of them.</summary>
        sealed class FoundListener : IWorldModelServerListener
        {
            public readonly List<EntityId> Found = new List<EntityId>();
            public void OnTreasureFound(EntityId playerId) => Found.Add(playerId);
        }

        #endregion

        #region The layout and the config

        [Test]
        public void TheShippedLayouts_HaveCandidates_OnTilesThatCanBeDug_WithAHintEach()
        {
            foreach (MapLayoutInfo layout in Config.MapLayouts.Values)
            {
                Assert.That(layout.TreasureSpots, Is.Not.Empty, $"layout {layout.Id} has somewhere to bury treasure");
                foreach (TreasureSpot spot in layout.TreasureSpots)
                {
                    Assert.That(layout.TileAt(spot.Tile), Is.EqualTo(MapTile.Grass), $"{spot.Tile} is drawn as grass");
                    Assert.That(layout.IsDiggable(spot.Tile), Is.True, $"{spot.Tile} can be dug");
                    Assert.That(spot.Label.GetItem(Config).Text, Is.Not.Null.And.Not.Empty, $"{spot.Label} has a hint");
                }
            }
        }

        /// <summary>
        /// Every layout's candidate tiles are marked as the <c>tools/mark-treasure-tiles.py</c> script marks them.
        /// Only plain grass tiles (grass, other than the spawn point) can be candidates, by what is next to them in any of the
        /// 8 directions:
        /// <list type="bullet">
        /// <item>a tile next to water is a <c>pond</c> candidate;</item>
        /// <item>otherwise, a tile next to a prop that has a hint (<see cref="PropInfo.Hint"/>) is a candidate with that hint, such as
        /// <c>rock</c> next to a boulder.</item>
        /// </list>
        /// No other tile is a candidate.
        /// </summary>
        [Test]
        public void EveryLayout_MarksEveryGrassTileNextToWaterOrAHintedProp()
        {
            foreach (MapLayoutInfo layout in Config.MapLayouts.Values)
                AssertMarkedByTheRule(layout);
        }

        static void AssertMarkedByTheRule(MapLayoutInfo layout)
        {
            Dictionary<IntVector2, TreasureHintId> spots = layout.TreasureSpots.ToDictionary(spot => spot.Tile, TestModels.HintOf);

            // The hint of the prop that covers each tile, for the props that have a hint.
            Dictionary<IntVector2, string> propHints = new Dictionary<IntVector2, string>();
            foreach (PlacedProp placed in layout.Props)
            {
                PropInfo prop = placed.Prop.GetItem(Config);
                if (prop.Hint == null)
                    continue;
                for (int dy = 0; dy < prop.Height; dy++)
                {
                    for (int dx = 0; dx < prop.Width; dx++)
                        propHints.TryAdd(placed.Tile + new IntVector2(dx, dy), prop.Hint.ToString());
                }
            }

            for (int y = 0; y < layout.Height; y++)
            {
                for (int x = 0; x < layout.Width; x++)
                {
                    IntVector2 tile = new IntVector2(x, y);
                    bool   water    = false;
                    string propHint = null;
                    // Look at the 8 tiles around the tile row by row, in the order that the script reads them, so that the first prop
                    // with a hint is the same one that the script finds.
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            IntVector2 next = tile + new IntVector2(dx, dy);
                            if ((dx == 0 && dy == 0) || !layout.IsWithinMap(next))
                                continue;
                            water |= layout.TileAt(next) == MapTile.Water;
                            if (propHints.TryGetValue(next, out string hint))
                                propHint ??= hint;
                        }
                    }
                    bool plainGrass = layout.TileAt(tile) == MapTile.Grass && tile != layout.Spawn;
                    string expected = !plainGrass ? null : water ? "pond" : propHint;
                    Assert.That(spots.TryGetValue(tile, out TreasureHintId label) ? label.Value : null, Is.EqualTo(expected), $"tile {tile} of {layout.Id}");
                }
            }
        }

        #endregion

        #region The treasure's region

        [Test]
        public void TheRegion_IsOneOfNine_OnAThreeByThreeGrid()
        {
            MapLayoutInfo     layout = TestModels.ShippedLayout;
            TreasureRegion[,] grid   =
            {
                { TreasureRegion.NorthWest, TreasureRegion.North,  TreasureRegion.NorthEast },
                { TreasureRegion.West,      TreasureRegion.Center, TreasureRegion.East      },
                { TreasureRegion.SouthWest, TreasureRegion.South,  TreasureRegion.SouthEast },
            };
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    TreasureRegion expected = grid[row, column];
                    // Each third of the map starts at the first tile at or past its share of the width or height, rounding up.
                    int left   = (column * layout.Width + 2) / 3;
                    int top    = (row * layout.Height + 2) / 3;
                    int right  = ((column + 1) * layout.Width + 2) / 3 - 1;
                    int bottom = ((row + 1) * layout.Height + 2) / 3 - 1;
                    foreach (IntVector2 corner in new[] { new IntVector2(left, top), new IntVector2(right, top), new IntVector2(left, bottom), new IntVector2(right, bottom) })
                        Assert.That(layout.TreasureRegionOf(corner), Is.EqualTo(expected), $"{corner} in column {column}, row {row}");
                }
            }
            Assert.That(layout.TreasureRegionOf(new IntVector2(0, 0)), Is.EqualTo(TreasureRegion.NorthWest));
            Assert.That(layout.TreasureRegionOf(new IntVector2(layout.Width - 1, layout.Height - 1)), Is.EqualTo(TreasureRegion.SouthEast));
            Assert.That(layout.TreasureRegionOf(new IntVector2(layout.Width / 2, layout.Height / 2)), Is.EqualTo(TreasureRegion.Center));
        }

        [Test]
        public void ABuriedTreasure_ShowsItsHintAndRegion_ToClients()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial burial);
            WorldModel client = TestModels.ClientCopyOf(world);
            Assert.That(client.Treasure.Buried.HintLabel, Is.EqualTo(burial.Label));
            Assert.That(client.Treasure.Buried.Region, Is.EqualTo(world.Layout.TreasureRegionOf(burial.Tile)));
            Assert.That(client.SharedConfig.TreasureHints.GetValueOrDefault(client.Treasure.Buried.HintLabel)?.Text, Is.EqualTo(Config.TreasureHints[burial.Label].Text));
        }

        #endregion

        #region Burying

        [Test]
        public void TheContents_HoldEveryEntry_EachWithinItsRange()
        {
            RandomPCG rng = RandomPCG.CreateFromSeed(42);
            Assert.That(Config.TreasureContents.Entries, Is.Not.Empty);
            for (int round = 0; round < 200; round++)
            {
                ItemBundle contents = TreasureRules.GenerateContents(Config, rng);
                Assert.That(contents.Items.Count, Is.EqualTo(Config.TreasureContents.Entries.Count));
                foreach (TreasureContentEntry entry in Config.TreasureContents.Entries)
                    Assert.That(contents.Items[entry.Item.GetItem(Config).Id], Is.InRange(entry.Min, entry.Max));
            }
        }

        [Test]
        public void TheNextBurial_IsTheIntervalPlusPartOfTheSpread_OrExactlyTheOverride()
        {
            RandomPCG    rng      = RandomPCG.CreateFromSeed(7);
            MetaDuration shortest = Global.TreasureBurialInterval;
            MetaDuration longest  = shortest + Global.TreasureBurialSpread;
            HashSet<long> seen = new HashSet<long>();
            for (int round = 0; round < 200; round++)
            {
                MetaDuration delay = TreasureRules.NextBurialDelay(Config, intervalOverride: null, rng);
                Assert.That(delay >= shortest && delay <= longest, Is.True, $"{delay} is from {shortest} to {longest}");
                seen.Add(delay.Milliseconds);
            }
            if (Global.TreasureBurialSpread > MetaDuration.Zero)
                Assert.That(seen.Count, Is.GreaterThan(1), "the spread is random");
            Assert.That(TreasureRules.NextBurialDelay(Config, intervalOverride: MetaDuration.FromMinutes(3), rng), Is.EqualTo(MetaDuration.FromMinutes(3)));
        }

        [Test]
        public void TheTimer_IsDueOnlyOnceScheduled_AndOnceItsTimeHasCome_AndOnlyWithNoTreasure()
        {
            WorldModel world = TestModels.CreateWorld();
            Assert.That(TreasureRules.IsBurialDue(world, world.CurrentTime), Is.False, "a new world has nothing scheduled");

            MetaTime due = world.CurrentTime + Global.TreasureBurialInterval;
            world.TreasureSecrets.Schedule(due, intervalOverride: null);
            Assert.That(TreasureRules.IsBurialDue(world, due - MetaDuration.FromSeconds(1)), Is.False);
            Assert.That(TreasureRules.IsBurialDue(world, due), Is.True);

            TreasureBurial burial = TreasureRules.TryChooseBurial(world, RandomPCG.CreateFromSeed(3));
            TestModels.Execute(world, new WorldBuryTreasure(burial));
            Assert.That(TreasureRules.IsBurialDue(world, due + MetaDuration.FromDays(1)), Is.False, "none is due while one waits");
            Assert.That(world.TreasureSecrets.NextBurialAt, Is.Null);
        }

        [Test]
        public void ASecondTreasure_IsRefused_WhileOneWaits()
        {
            WorldModel world  = WorldWithTreasure(out TreasureBurial first);
            int        before = world.Treasure.Buried.Id;
            TreasureBurial second = new TreasureBurial(world.Layout.TreasureSpots[1].Tile, TestModels.HintOf(world.Layout.TreasureSpots[1]), TreasureRegion.Center, new ItemBundle(new MetaDictionary<ItemTypeId, int> { [Config.CoinType.Id] = 1 }));

            Assert.That(TestModels.Execute(world, new WorldBuryTreasure(second)), Is.EqualTo(ActionResults.TreasureAlreadyBuried));
            Assert.That(world.Treasure.Buried.Id, Is.EqualTo(before));
            Assert.That(world.TreasureSecrets.Tile, Is.EqualTo(first.Tile));
        }

        [Test]
        public void ABurial_RecordsItsTileAndContents_OnTheServersCopy_AndNumbersTreasures()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial burial);
            Assert.That(world.Treasure.Buried.Id, Is.EqualTo(1));
            Assert.That(world.TreasureSecrets.Tile, Is.EqualTo(burial.Tile));
            Assert.That(world.TreasureSecrets.Contents.Items, Is.EquivalentTo(burial.Contents.Items));

            TestModels.Execute(world, new WorldRemoveTreasure());
            TestModels.Execute(world, new WorldBuryTreasure(burial));
            Assert.That(world.Treasure.Buried.Id, Is.EqualTo(2));
        }

        [Test]
        public void TheCandidate_IsOneOfTheLayouts()
        {
            WorldModel world = TestModels.CreateWorld();
            List<TreasureSpot> spots = world.Layout.TreasureSpots.ToList();
            RandomPCG rng = RandomPCG.CreateFromSeed(11);
            HashSet<IntVector2> chosen = new HashSet<IntVector2>();
            for (int round = 0; round < 50; round++)
            {
                TreasureBurial burial = TreasureRules.TryChooseBurial(world, rng);
                TreasureSpot   spot   = spots.Single(s => s.Tile == burial.Tile);
                Assert.That(burial.Label, Is.EqualTo(TestModels.HintOf(spot)));
                Assert.That(burial.Region, Is.EqualTo(world.Layout.TreasureRegionOf(spot.Tile)));
                chosen.Add(burial.Tile);
            }
            Assert.That(chosen.Count, Is.GreaterThan(1), "the tile is picked at random");
        }

        [Test]
        public void BuryingNear_ATile_ChoosesTheNearestCandidate()
        {
            WorldModel   world  = TestModels.CreateWorld();
            IntVector2   near   = world.Layout.Spawn;
            long         best   = world.Layout.TreasureSpots.Min(spot => (long)(spot.Tile.X - near.X) * (spot.Tile.X - near.X) + (long)(spot.Tile.Y - near.Y) * (spot.Tile.Y - near.Y));
            TreasureBurial burial = TreasureRules.TryChooseBurial(world, RandomPCG.CreateFromSeed(5), near);
            long distance = (long)(burial.Tile.X - near.X) * (burial.Tile.X - near.X) + (long)(burial.Tile.Y - near.Y) * (burial.Tile.Y - near.Y);
            Assert.That(distance, Is.EqualTo(best));
        }

        /// <summary>
        /// A world that nobody visits isn't running, so nothing buries a treasure on time.
        /// When the world starts again, its saved schedule says that a burial is due, and the world buries one treasure, and only one,
        /// however long it was stopped.
        /// </summary>
        [Test]
        public void AWorldThatSleptPastItsBurial_IsDueAsItWakes_AndBuriesOnlyOne()
        {
            WorldModel world = TestModels.CreateWorld();
            MetaTime   due   = world.CurrentTime + Global.TreasureBurialInterval;
            world.TreasureSecrets.Schedule(due, intervalOverride: null);
            byte[] saved = TestModels.Save(world);

            MetaTime   wakesAt = due + MetaDuration.FromDays(3);
            WorldModel woken   = TestModels.RestoreWorld(saved, wakesAt);
            woken.IsServerCopy = true;
            Assert.That(TreasureRules.IsBurialDue(woken, wakesAt), Is.True);

            TestModels.Execute(woken, new WorldBuryTreasure(TreasureRules.TryChooseBurial(woken, RandomPCG.CreateFromSeed(2))));
            Assert.That(TreasureRules.IsBurialDue(woken, wakesAt), Is.False);
            Assert.That(TestModels.Execute(woken, new WorldBuryTreasure(TreasureRules.TryChooseBurial(woken, RandomPCG.CreateFromSeed(3)))), Is.EqualTo(ActionResults.TreasureAlreadyBuried));
        }

        [Test]
        public void ABuriedTreasure_SurvivesASaveAndRestore()
        {
            WorldModel world    = WorldWithTreasure(out TreasureBurial burial);
            WorldModel restored = TestModels.RestoreWorld(TestModels.Save(world), world.CurrentTime);
            Assert.That(restored.Treasure.Buried.Id, Is.EqualTo(world.Treasure.Buried.Id));
            Assert.That(restored.TreasureSecrets.Tile, Is.EqualTo(burial.Tile));
            Assert.That(restored.TreasureSecrets.Contents.Items, Is.EquivalentTo(burial.Contents.Items));
        }

        #endregion

        #region Digging: who may dig, and where

        [Test]
        public void ADig_WithoutAShovelInTheInventory_IsRefused_AndTheClientHears()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial burial);
            DiggerAt(world, Alice, burial.Tile, withShovel: false);
            DugListener listener = new DugListener();
            world.ClientListener = listener;

            Assert.That(Dig(world, Alice, out WorldDig dig), Is.EqualTo(ActionResults.NoShovel));
            Assert.That(dig.Result, Is.EqualTo(DigResult.Nothing), "a refused dig carries nothing back, so it reveals nothing");
            Assert.That(dig.Contents, Is.Null);
            Assert.That(world.Treasure.Buried, Is.Not.Null);
            Assert.That(listener.Refused, Is.EqualTo(new[] { ActionResults.NoShovel }));
        }

        [Test]
        public void ADig_WithAShovel_KeepsTheShovel_AndRecordsItsTime()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial _);
            DiggerAt(world, Alice, DiggableTileNotACandidate(world));

            Assert.That(Dig(world, Alice), Is.EqualTo(MetaActionResult.Success));
            BelongingsInCustody inCustody = world.Custody.ByPlayer.GetValueOrDefault(Alice);
            Assert.That(inCustody.Belongings.Inventory.Items.GetValueOrDefault(TestModels.Shovel), Is.EqualTo(1), "digging doesn't use the shovel up");
            Assert.That(inCustody.Belongings.LastDigAt, Is.EqualTo(world.CurrentTime));
        }

        [Test]
        public void ADig_SoonerThanTheCooldown_IsRefused_AndOneAfterItIsTaken()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial _);
            DiggerAt(world, Alice, DiggableTileNotACandidate(world));
            MetaTime first = world.CurrentTime;
            Assert.That(Dig(world, Alice), Is.EqualTo(MetaActionResult.Success));

            TestModels.SetTime(world, first + Global.TreasureDigCooldown - MetaDuration.FromMilliseconds(100));
            Assert.That(Dig(world, Alice), Is.EqualTo(ActionResults.DigTooSoon));
            TestModels.SetTime(world, first + Global.TreasureDigCooldown);
            Assert.That(Dig(world, Alice), Is.EqualTo(MetaActionResult.Success));
        }

        [Test]
        public void TheDiggersCheck_JudgesTheCooldown_AtTheMomentAskedAbout()
        {
            // The client asks about the time that it draws the world for, which it extrapolates past the model's time between the
            // updates from the server (WorldDrawingTime).
            WorldModel world = WorldWithTreasure(out TreasureBurial _);
            DiggerAt(world, Alice, DiggableTileNotACandidate(world));
            MetaTime first = world.CurrentTime;
            Assert.That(Dig(world, Alice), Is.EqualTo(MetaActionResult.Success));
            MetaTime again = first + Global.TreasureDigCooldown;

            Assert.That(TreasureRules.CheckDigger(world, Alice, again - MetaDuration.FromMilliseconds(1), out IntVector2 _), Is.EqualTo(ActionResults.DigTooSoon));
            Assert.That(TreasureRules.CheckDigger(world, Alice, again, out IntVector2 _), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.CurrentTime, Is.EqualTo(first), "the model's time hasn't moved");
        }

        /// <summary>
        /// A dig on a tile that can't be dug, such as an allotment's, vacant or owned, is refused.
        /// It records no dig time, so the cooldown doesn't start, and no client hears of it as a dig; only the digger hears of the refusal.
        /// </summary>
        [Test]
        public void ADig_OnAnAllotment_IsRefused_RecordsNoDigTime_AndIsntHeardAsADig()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial _);
            IntVector2 tile  = AnAllotmentTile(world);
            DiggerAt(world, Alice, tile);
            DugListener listener = new DugListener();
            world.ClientListener = listener;
            MetaTime lastDigBefore = world.Custody.ByPlayer.GetValueOrDefault(Alice).Belongings.LastDigAt;
            Assert.That(world.Layout.IsDiggable(tile), Is.False);

            Assert.That(Dig(world, Alice, out WorldDig dig), Is.EqualTo(ActionResults.CantDigHere));
            Assert.That((dig.Result, dig.Contents), Is.EqualTo((DigResult.Nothing, (ItemBundle)null)));
            Assert.That(world.Custody.ByPlayer.GetValueOrDefault(Alice).Belongings.LastDigAt, Is.EqualTo(lastDigBefore), "no dig time is recorded");
            Assert.That(listener.Dug, Is.Empty, "it isn't heard as a dig");
            Assert.That(listener.Refused, Is.EqualTo(new[] { ActionResults.CantDigHere }));

            // The player's own allotment can't be dug either.
            TestModels.GiveAllotment(world, Alice, world.Layout.TryGetAllotmentAt(tile));
            Assert.That(Dig(world, Alice), Is.EqualTo(ActionResults.CantDigHere));

            // The cooldown hasn't started, so off the allotment the player can dig at once.
            TestModels.StandAt(world, Alice, DiggableTileNotACandidate(world));
            Assert.That(Dig(world, Alice), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Layout.IsDiggable(world.Layout.Merchant), Is.False, "a blocked tile can't be dug either");
        }

        /// <summary>
        /// The tile is checked last, after the shovel and the cooldown (<see cref="TreasureRules.CheckDigger"/>), so on an allotment a
        /// player without a shovel, or one who has just dug, is told that reason.
        /// </summary>
        [Test]
        public void TheDiggersCheck_JudgesTheTile_AfterTheShovelAndTheCooldown()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial _);
            IntVector2 allotment = AnAllotmentTile(world);

            DiggerAt(world, Alice, allotment, withShovel: false);
            Assert.That(TreasureRules.CheckDigger(world, Alice, world.CurrentTime, out IntVector2 _), Is.EqualTo(ActionResults.NoShovel));

            DiggerAt(world, Alice, DiggableTileNotACandidate(world));
            Assert.That(Dig(world, Alice), Is.EqualTo(MetaActionResult.Success));
            TestModels.StandAt(world, Alice, allotment);
            Assert.That(TreasureRules.CheckDigger(world, Alice, world.CurrentTime, out IntVector2 _), Is.EqualTo(ActionResults.DigTooSoon));
            Assert.That(TreasureRules.CheckDigger(world, Alice, world.CurrentTime + Global.TreasureDigCooldown, out IntVector2 _), Is.EqualTo(ActionResults.CantDigHere));
        }

        #endregion

        #region Digging: what it turns up

        [Test]
        public void ADig_OnTheTreasuresTile_FindsIt()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial burial);
            DiggerAt(world, Alice, burial.Tile);

            Assert.That(Dig(world, Alice, out WorldDig dig), Is.EqualTo(MetaActionResult.Success));
            Assert.That(dig.Result, Is.EqualTo(DigResult.Found));
            Assert.That(dig.Contents.Items, Is.EquivalentTo(burial.Contents.Items));
        }

        [Test]
        public void ADig_ElsewhereOnATileThatCanBeDug_FindsNothing()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial _);
            IntVector2 tile  = DiggableTileNotACandidate(world);
            DiggerAt(world, Alice, tile);
            Assert.That(Dig(world, Alice, out WorldDig dig), Is.EqualTo(MetaActionResult.Success));
            Assert.That(dig.Result, Is.EqualTo(DigResult.Nothing));
        }

        [Test]
        public void ADig_OnAnotherCandidate_OrWithNoTreasure_FindsNothing()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial burial);
            TreasureSpot other = world.Layout.TreasureSpots.First(spot => spot.Tile != burial.Tile);
            DiggerAt(world, Alice, other.Tile);
            Assert.That(Dig(world, Alice, out WorldDig dig), Is.EqualTo(MetaActionResult.Success));
            Assert.That(dig.Result, Is.EqualTo(DigResult.Nothing));

            WorldModel empty = TestModels.CreateWorld();
            DiggerAt(empty, Alice, burial.Tile);
            Assert.That(Dig(empty, Alice, out WorldDig inEmpty), Is.EqualTo(MetaActionResult.Success));
            Assert.That(inEmpty.Result, Is.EqualTo(DigResult.Nothing));
        }

        [Test]
        public void AFind_ClearsTheTreasure_SaysWhoFoundItInChat_AndPutsTheContentsInTheFindersInventory()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial burial);
            DiggerAt(world, Alice, burial.Tile);
            DugListener listener = new DugListener();
            world.ClientListener = listener;
            FoundListener server = new FoundListener();
            world.ServerListener = server;
            int chatBefore = world.Chat.Messages.Count;

            Assert.That(Dig(world, Alice), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.Treasure.Buried, Is.Null);
            Assert.That(world.TreasureSecrets.Tile, Is.Null);
            Assert.That(world.TreasureSecrets.Contents, Is.Null);
            Assert.That(world.TreasureSecrets.NextBurialAt, Is.Null, "the world actor schedules the next one");
            Assert.That(world.Chat.Messages.Count, Is.EqualTo(chatBefore + 1));
            WorldChatMessage line = world.Chat.Messages[^1];
            Assert.That(line.IsSystemLine, Is.True);
            Assert.That(line.Text, Is.EqualTo($"{world.Characters[Alice].DisplayName} found the treasure!"));

            BelongingsInCustody inCustody = world.Custody.ByPlayer.GetValueOrDefault(Alice);
            foreach ((ItemTypeId type, int count) in burial.Contents.Items)
                Assert.That(inCustody.Belongings.Inventory.Items.GetValueOrDefault(type), Is.EqualTo(count + (type == TestModels.Shovel ? 1 : 0)), type.ToString());
            Assert.That(world.CheckOuts, Is.Empty, "nothing crosses to the player: the world has the inventory in custody");
            Assert.That(listener.Dug, Is.EqualTo(new[] { (Alice, burial.Tile, DigResult.Found) }));
            Assert.That(listener.Contents.Single().Items, Is.EquivalentTo(burial.Contents.Items));
            Assert.That(server.Found, Is.EqualTo(new[] { Alice }), "the world's actor hears of the find");
        }

        [Test]
        public void ADigThatFindsNothing_ChangesNothingVisible_ButTellsTheDigger()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial _);
            IntVector2 tile  = DiggableTileNotACandidate(world);
            DiggerAt(world, Alice, tile);
            DugListener listener = new DugListener();
            world.ClientListener = listener;
            FoundListener server = new FoundListener();
            world.ServerListener = server;
            byte[] before = TestModels.Checksummed(world);

            Assert.That(Dig(world, Alice), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Checksummed(world), Is.EqualTo(before));
            Assert.That(world.Treasure.Buried, Is.Not.Null);
            Assert.That(listener.Dug, Is.EqualTo(new[] { (Alice, tile, DigResult.Nothing) }));
            Assert.That(server.Found, Is.Empty);
        }

        /// <summary>
        /// The server decides whether a dig is a find, and the action carries that decision to the clients.
        /// The finder's client, which sees the finder's inventory, and another client, which doesn't, both follow the decision, and end
        /// up the same as the server's copy.
        /// </summary>
        [Test]
        public void AFind_OnTheServer_TheFindersCopy_AndAnotherClients_Agrees()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial burial);
            DiggerAt(world, Alice, burial.Tile);
            WorldModel alices = TestModels.OwnerCopyOf(world, Alice);
            WorldModel others = TestModels.ClientCopyOf(world);
            Assert.That(others.TreasureSecrets.Tile, Is.Null, "the tile is the server's alone");

            WorldDig dig = new WorldDig();
            Assert.That(TestModels.ExecuteFrom(world, Alice, dig), Is.EqualTo(MetaActionResult.Success));
            WorldDig sent = AsSentToClients(dig);
            Assert.That(TestModels.Execute(alices, sent), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(others, sent), Is.EqualTo(MetaActionResult.Success));

            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(alices.Custody.ByPlayer.GetValueOrDefault(Alice), MetaSerializationFlags.ComputeChecksum, alices.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(world.Custody.ByPlayer.GetValueOrDefault(Alice), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(others), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(others.Treasure.Buried, Is.Null);
        }

        #endregion

        #region The operators' controls

        [Test]
        public void Removing_ClearsTheTreasure_AndLeavesTheNextForTheWorldActorToSchedule()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial _);
            Assert.That(TestModels.Execute(world, new WorldRemoveTreasure()), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Treasure.Buried, Is.Null);
            Assert.That(world.TreasureSecrets.Tile, Is.Null);
            Assert.That(world.TreasureSecrets.Contents, Is.Null);
            Assert.That(world.TreasureSecrets.NextBurialAt, Is.Null, "the world actor schedules the next one, as after a find");
            Assert.That(TestModels.Execute(world, new WorldRemoveTreasure()), Is.EqualTo(ActionResults.NoTreasure));
        }

        [Test]
        public void TheOverride_IsSetAndCleared_AndTimesTheNextBurialExactly()
        {
            WorldModel world = TestModels.CreateWorld();
            MetaTime   next  = world.CurrentTime + MetaDuration.FromMinutes(2);
            world.TreasureSecrets.Schedule(next, intervalOverride: MetaDuration.FromMinutes(2));
            Assert.That(world.TreasureSecrets.IntervalOverride, Is.EqualTo(MetaDuration.FromMinutes(2)));
            Assert.That(world.TreasureSecrets.NextBurialAt, Is.EqualTo(next));
            Assert.That(TreasureRules.NextBurialDelay(Config, world.TreasureSecrets.IntervalOverride, RandomPCG.CreateFromSeed(1)), Is.EqualTo(MetaDuration.FromMinutes(2)));

            world.TreasureSecrets.Schedule(next, intervalOverride: null);
            Assert.That(world.TreasureSecrets.IntervalOverride, Is.Null);
        }

        #endregion

        #region Burials that the world actor makes

        [Test]
        public void BuryingNow_IsABurialLikeAnyOther()
        {
            WorldModel world = TestModels.CreateWorld();
            world.TreasureSecrets.Schedule(world.CurrentTime + MetaDuration.FromDays(1), intervalOverride: null);
            TreasureBurial burial = TreasureRules.TryChooseBurial(world, RandomPCG.CreateFromSeed(9));
            Assert.That(TestModels.Execute(world, new WorldBuryTreasure(burial)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Treasure.Buried, Is.Not.Null);
            Assert.That(world.TreasureSecrets.NextBurialAt, Is.Null, "a burial ahead of the timer clears it");
        }

        #endregion

        #region Keeping the treasure secret

        /// <summary>
        /// Nothing that a client receives tells where the treasure is or what it contains:
        /// <list type="bullet">
        /// <item>not the client's copy of the world when it joins;</item>
        /// <item>not the burial action, as the SDK sends it in a timeline update.</item>
        /// </list>
        /// The client still runs the burial action to the same checksummed state as the server.
        /// </summary>
        [Test]
        public void AClientsCopyOfTheWorld_NeverHoldsTheTreasuresTileOrContents()
        {
            WorldModel server = TestModels.CreateWorld();
            WorldModel client = TestModels.ClientCopyOf(server);
            TreasureBurial burial = TreasureRules.TryChooseBurial(server, RandomPCG.CreateFromSeed(4));
            WorldBuryTreasure bury = new WorldBuryTreasure(burial);

            TestModels.Execute(server, bury);
            WorldBuryTreasure received = AsSentToClients(bury);
            Assert.That(received.Tile, Is.Null, "the tile isn't sent");
            Assert.That(received.Contents, Is.Null, "the contents aren't sent");
            Assert.That(received.HintLabel, Is.EqualTo(burial.Label));
            TestModels.Execute(client, received);

            Assert.That(client.Treasure.Buried, Is.Not.Null);
            Assert.That(client.TreasureSecrets.Tile, Is.Null);
            Assert.That(client.TreasureSecrets.Contents, Is.Null);
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(server)), "the secret isn't in the checksum");

            WorldModel joining = TestModels.ClientCopyOf(server);
            Assert.That(joining.TreasureSecrets.Tile, Is.Null);
            Assert.That(joining.TreasureSecrets.Contents, Is.Null);
            Assert.That(joining.TreasureSecrets.NextBurialAt, Is.Null);
        }

        /// <summary>
        /// A dig that finds nothing, and a dig that the server refuses, carry nothing back that tells where the treasure is.
        /// </summary>
        [Test]
        public void ADig_ThatFindsNothing_OrIsRefused_SaysNothingOfWhereTheTreasureIs()
        {
            WorldModel world = WorldWithTreasure(out TreasureBurial burial);
            DiggerAt(world, Alice, DiggableTileNotACandidate(world));
            DiggerAt(world, Bob, burial.Tile, withShovel: false);

            Assert.That(Dig(world, Alice, out WorldDig nothing), Is.EqualTo(MetaActionResult.Success));
            Assert.That((nothing.Result, nothing.Contents), Is.EqualTo((DigResult.Nothing, (ItemBundle)null)));
            Assert.That(Dig(world, Bob, out WorldDig refused), Is.EqualTo(ActionResults.NoShovel));
            Assert.That((refused.Result, refused.Contents), Is.EqualTo((DigResult.Nothing, (ItemBundle)null)), "standing on it, with no shovel");
        }

        #endregion
    }
}
