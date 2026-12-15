using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of farming: planting seeds on an allotment, crops growing, and harvesting them.
    /// Farming happens in a world, on the player's belongings, which the world has in custody while the player is in it
    /// (<see cref="CustodyRules"/>): seeds come from the inventory in custody, and the produce goes into it.
    /// The tests cover:
    /// <list type="bullet">
    /// <item>planting, and every reason it is refused, including two plantings on one tile and a planting after the allotment was
    /// sold;</item>
    /// <item>crops growing correctly whenever anyone looks at them, however long nobody did;</item>
    /// <item>harvesting, and every reason it is refused;</item>
    /// <item>selling an allotment, which clears its crops;</item>
    /// <item>crops surviving a save.</item>
    /// </list>
    /// Planting and harvesting also run on the server's copy, the owner's client's copy and another client's copy, which must agree.
    /// </summary>
    [TestFixture]
    public class FarmingTests
    {
        static readonly EntityId    Alice      = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId    Bob        = EntityId.Create(EntityKindCore.Player, 2);
        static ItemTypeId  Seeds      => TestModels.Seed;
        static ItemTypeId  Produce    => TestModels.Produce;
        static AllotmentId One        => TestModels.Allotment(0);
        static AllotmentId Two        => TestModels.Allotment(1);
        static AllotmentId Three      => TestModels.Allotment(2);

        static CropInfo     SeedCrop => TestModels.Config.Crops[Seeds];
        static MetaDuration GrowTime   => SeedCrop.GrowTime;

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        /// <summary>
        /// Creates a world where Alice owns allotment <see cref="One"/> and stands on its first tile.
        /// The world has her belongings in custody, with <paramref name="seeds"/> seeds and nothing else.
        /// </summary>
        static (WorldModel World, IntVector2 Tile) AliceOnHerAllotment(int seeds = 5)
        {
            WorldModel world = TestModels.CreateWorld();
            if (seeds > 0)
                TestModels.PutInCustody(world, Alice, (Seeds, seeds));
            else
                TestModels.PutInCustody(world, Alice);
            TestModels.GiveAllotment(world, Alice, One);
            IntVector2 tile = TestModels.AllotmentTile(world, One);
            TestModels.StandAt(world, Alice, tile);
            return (world, tile);
        }

        /// <summary>
        /// Returns a tile of <paramref name="allotment"/> at least two tiles from <paramref name="from"/>, so out of reach from there.
        /// </summary>
        static IntVector2 FarTileOf(WorldModel world, AllotmentId allotment, IntVector2 from)
            => world.Layout.GetAllotmentTiles(allotment).First(t => !PositionRules.AreTilesAdjacent(t, from));

        /// <summary>
        /// Returns a tile of <paramref name="allotment"/> that is next to <paramref name="from"/>, other than <paramref name="from"/>
        /// itself.
        /// </summary>
        static IntVector2 NextTileOf(WorldModel world, AllotmentId allotment, IntVector2 from)
            => world.Layout.GetAllotmentTiles(allotment).First(t => t != from && PositionRules.AreTilesAdjacent(t, from));

        /// <summary>
        /// Runs a planting that the player sent, as the server does: the server fills in the sender, and then the action runs.
        /// </summary>
        static MetaActionResult Plant(WorldModel world, EntityId playerId, IntVector2 tile, ItemTypeId seed = null)
            => TestModels.ExecuteFrom(world, playerId, new WorldPlantSeed(seed ?? Seeds, tile));

        static MetaActionResult Harvest(WorldModel world, EntityId playerId, IntVector2 tile)
            => TestModels.ExecuteFrom(world, playerId, new WorldHarvestCrop(tile));

        /// <summary>
        /// Puts a crop of <see cref="Seeds"/> straight onto <paramref name="tile"/>, without a planting action, as if
        /// <paramref name="plantedBy"/> had planted it at <paramref name="at"/>.
        /// </summary>
        static Crop PutCrop(WorldModel world, IntVector2 tile, EntityId plantedBy, MetaTime at)
        {
            Crop crop = Crop.Plant(SeedCrop, TestModels.Config, tile, plantedBy, at);
            world.Crops[tile] = crop;
            return crop;
        }

        // Planting

        [Test]
        public void Planting_OnYourOwnAllotment_PutsTheCropThere_AndSpendsTheSeedFromTheInventory()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment(seeds: 2);
            MetaTime now = world.CurrentTime;

            Assert.That(Plant(world, Alice, tile), Is.EqualTo(MetaActionResult.Success));

            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(1), "the seed leaves the inventory as the crop goes in");
            Crop crop = world.Crops.GetValueOrDefault(tile);
            Assert.That(crop, Is.Not.Null);
            Assert.That((crop.Seed, crop.PlantedBy, crop.PlantedAt, crop.RipeAt), Is.EqualTo((Seeds, Alice, now, now + GrowTime)));
            Assert.That((crop.Produce, crop.ProduceCount), Is.EqualTo((Produce, SeedCrop.ProduceCount)));
        }

        [Test]
        public void Planting_FromTheTileNextToIt_IsInReach()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment();
            IntVector2 next = NextTileOf(world, One, tile);
            Assert.That(Plant(world, Alice, next), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Crops.GetValueOrDefault(next), Is.Not.Null);
        }

        [Test]
        public void Planting_IsRefused_ForAnythingButASeedInTheInventory_AndChangesNothing()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment(seeds: 1);
            TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Add(TestModels.Garment, 1);

            Assert.That(Plant(world, Alice, tile, TestModels.Garment), Is.EqualTo(ActionResults.UnknownSeed), "not a seed");
            Assert.That(Plant(world, Alice, tile, ItemTypeId.FromString("turnip-seeds")), Is.EqualTo(ActionResults.UnknownSeed), "not in the config");
            Assert.That(Plant(world, Alice, tile, TestModels.OtherSeed), Is.EqualTo(ActionResults.NotEnoughItems), "none held");
            Assert.That(world.Crops, Is.Empty);
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(1));
        }

        [Test]
        public void Planting_IsRefused_OnSomeoneElsesAllotment_AVacantOne_OrOpenGround_AndTheSeedStaysInTheInventory()
        {
            (WorldModel world, IntVector2 _) = AliceOnHerAllotment(seeds: 3);

            // Alice stands on Bob's allotment.
            TestModels.GiveAllotment(world, Bob, Two);
            IntVector2 bobs = TestModels.AllotmentTile(world, Two);
            TestModels.StandAt(world, Alice, bobs);
            Assert.That(Plant(world, Alice, bobs), Is.EqualTo(ActionResults.NotYourAllotment));

            // Alice stands on an allotment that nobody owns.
            IntVector2 vacant = TestModels.AllotmentTile(world, Three);
            TestModels.StandAt(world, Alice, vacant);
            Assert.That(Plant(world, Alice, vacant), Is.EqualTo(ActionResults.NotYourAllotment));

            // Alice stands on open ground.
            IntVector2 open = TestModels.OpenGroundTile(world);
            TestModels.StandAt(world, Alice, open);
            Assert.That(Plant(world, Alice, open), Is.EqualTo(ActionResults.NotOnAllotment));

            Assert.That(world.Crops, Is.Empty);
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(3), "every seed is still in the inventory");
        }

        [Test]
        public void Planting_IsRefused_OnATileWithACrop()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment(seeds: 1);
            Crop standing = PutCrop(world, tile, Alice, world.CurrentTime);

            Assert.That(Plant(world, Alice, tile), Is.EqualTo(ActionResults.TileNotEmpty));
            Assert.That(world.Crops.GetValueOrDefault(tile), Is.SameAs(standing), "the crop there is left alone");
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(1));
        }

        [Test]
        public void Planting_OnATile_WithItemsLyingOnIt_GoesIn()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment();
            world.AddGroundItem(TestModels.Garment, 1, tile, Bob, world.CurrentTime);

            Assert.That(Plant(world, Alice, tile), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.GetGroundItemsAt(tile, world.CurrentTime), Has.Count.EqualTo(1), "the stack stays where it lies");
        }

        [Test]
        public void Planting_IsRefused_OutOfReach()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment(seeds: 2);
            Assert.That(Plant(world, Alice, FarTileOf(world, One, tile)), Is.EqualTo(ActionResults.CropOutOfReach));

            Assert.That(world.Crops, Is.Empty);
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(2));
        }

        /// <summary>
        /// The owner can send a second planting for a tile while the first is still on its way, because the tile still looks empty.
        /// The world runs the plantings in turn: the first one's crop goes in, and the second is refused, with its seed left in the
        /// inventory.
        /// </summary>
        [Test]
        public void TwoPlantingsOnOneTile_OneAfterTheOther_TheFirstToReachTheWorldGrows_AndTheOtherSeedStaysInTheInventory()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment(seeds: 2);

            Assert.That(Plant(world, Alice, tile), Is.EqualTo(MetaActionResult.Success));
            Assert.That(Plant(world, Alice, tile), Is.EqualTo(ActionResults.TileNotEmpty));

            Assert.That(world.Crops, Has.Count.EqualTo(1));
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(1));
        }

        [Test]
        public void APlanting_RunAfterTheAllotmentWasSold_IsRefused()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment(seeds: 1);
            Assert.That(TestModels.ExecuteFrom(world, Alice, new WorldSellAllotment(One)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(Plant(world, Alice, tile), Is.EqualTo(ActionResults.NotYourAllotment));
            Assert.That(world.Crops, Is.Empty);
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(1));
        }

        [Test]
        public void APlanting_OnTheServer_TheOwnersCopy_AndAnotherClients_Agrees_AndTakesFromTheOwnersInventoryOnly()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment(seeds: 2);
            WorldModel       alices   = TestModels.OwnerCopyOf(world, Alice);
            WorldModel       others   = TestModels.ClientCopyOf(world);
            FarmingListener  listener = new FarmingListener();
            alices.ClientListener = listener;

            WorldPlantSeed plant = new WorldPlantSeed(Seeds, tile);
            Assert.That(TestModels.ExecuteFrom(world, Alice, plant), Is.EqualTo(MetaActionResult.Success));
            WorldAction sent = TestModels.AsSent(plant);
            Assert.That(TestModels.Execute(alices, sent), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(others, sent), Is.EqualTo(MetaActionResult.Success));

            Assert.That(TestModels.InCustodyOf(alices, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(1));
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(alices, Alice), MetaSerializationFlags.ComputeChecksum, alices.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(world, Alice), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(others), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(others.Crops.GetValueOrDefault(tile), Is.Not.Null);
            Assert.That(listener.Planted.Single(), Is.EqualTo((Alice, tile)));
        }

        [Test]
        public void ARefusedPlanting_GoesBackToItsSender_WhoseCopyRefusesItAlike_AndHears()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment(seeds: 1);
            PutCrop(world, tile, Alice, world.CurrentTime);
            WorldModel      alices   = TestModels.OwnerCopyOf(world, Alice);
            FarmingListener listener = new FarmingListener();
            alices.ClientListener = listener;

            WorldPlantSeed plant = new WorldPlantSeed(Seeds, tile);
            Assert.That(TestModels.ExecuteFrom(world, Alice, plant), Is.EqualTo(ActionResults.TileNotEmpty));
            Assert.That(TestModels.Execute(alices, TestModels.AsSent(plant)), Is.EqualTo(ActionResults.TileNotEmpty));

            Assert.That(listener.RefusedPlantings.Single(), Is.EqualTo((Seeds, tile, ActionResults.TileNotEmpty)));
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
        }

        // The tile or crop that the client offers from where the player stands

        [Test]
        public void ThePlantTileOffered_IsTheOneUnderfoot_ThenTheFirstFreeOneNextToIt_OnlyOnYourOwnAllotment()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment();
            Assert.That(CropRules.TryFindPlantTile(world, Alice, tile, new List<IntVector2>(), out IntVector2 found), Is.True);
            Assert.That(found, Is.EqualTo(tile));

            // When the tile underfoot has a crop, or a planting that Alice has sent but that hasn't run yet, the client offers the first
            // free tile next to it, in PositionRules.Neighbours order.
            IntVector2 expected = PositionRules.Neighbours.Select(o => tile + o).First(t => world.Layout.TryGetAllotmentAt(t) == One);
            PutCrop(world, tile, Alice, world.CurrentTime);
            Assert.That(CropRules.TryFindPlantTile(world, Alice, tile, new List<IntVector2>(), out found), Is.True);
            Assert.That(found, Is.EqualTo(expected));
            Assert.That(CropRules.TryFindPlantTile(world, Alice, tile, new List<IntVector2> { expected }, out found), Is.True);
            Assert.That(found, Is.Not.EqualTo(expected));

            // Nothing is offered to Bob on Alice's allotment, nor to anyone on open ground.
            Assert.That(CropRules.TryFindPlantTile(world, Bob, NextTileOf(world, One, tile), new List<IntVector2>(), out _), Is.False);
            Assert.That(CropRules.TryFindPlantTile(world, Alice, TestModels.OpenGroundTile(world), new List<IntVector2>(), out _), Is.False);
        }

        [Test]
        public void TheCropOffered_IsTheOwnersNearestRipeOne_OrElseTheNearestGrowingOne()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment();
            IntVector2 next = NextTileOf(world, One, tile);
            Crop growing = PutCrop(world, tile, Alice, world.CurrentTime);
            Crop ripe    = PutCrop(world, next, Alice, world.CurrentTime - GrowTime);
            MetaTime now = world.CurrentTime;

            Assert.That(CropRules.TryFindOwnCropInReach(world, Alice, tile, now, ripe: true), Is.SameAs(ripe));
            Assert.That(CropRules.TryFindOwnCropInReach(world, Alice, tile, now, ripe: false), Is.SameAs(growing));
            Assert.That(CropRules.TryFindOwnCropInReach(world, Bob, tile, now, ripe: true), Is.Null, "not Bob's");
            Assert.That(CropRules.TryFindOwnCropInReach(world, Alice, FarTileOf(world, One, next), now, ripe: true), Is.Null, "out of reach");
        }

        // Growth

        /// <summary>
        /// A crop's grow time is split into equal parts, one for each of the config's growing stages, and the crop is ripe once the
        /// grow time has passed.
        /// </summary>
        [Test]
        public void ACrop_GrowsThroughItsStages_AndIsRipeOnceItsGrowTimeHasPassed()
        {
            SharedGameConfig config  = TestModels.Config;
            int              stages  = config.Global.CropGrowingStages;
            MetaTime         planted = TestModels.T0;
            Crop             crop    = Crop.Plant(SeedCrop, config, new IntVector2(1, 1), Alice, planted);
            long             total   = GrowTime.Milliseconds;

            Assert.That(crop.StageAt(config, planted), Is.EqualTo(0));
            for (int stage = 0; stage < stages; stage++)
            {
                MetaTime starts = planted + MetaDuration.FromMilliseconds(total * stage / stages);
                MetaTime ends   = planted + MetaDuration.FromMilliseconds(total * (stage + 1) / stages);
                Assert.That(crop.StageAt(config, starts + MetaDuration.FromMilliseconds(1)), Is.EqualTo(stage), $"just after stage {stage} starts");
                Assert.That(crop.StageAt(config, ends - MetaDuration.FromMilliseconds(1)), Is.EqualTo(stage), $"just before stage {stage} ends");
            }
            Assert.That(crop.IsRipe(planted + GrowTime - MetaDuration.FromMilliseconds(1)), Is.False);
            Assert.That(crop.TimeToRipe(planted + GrowTime - MetaDuration.FromSeconds(1)), Is.EqualTo(MetaDuration.FromSeconds(1)));

            Assert.That(crop.IsRipe(planted + GrowTime), Is.True);
            Assert.That(crop.StageAt(config, planted + GrowTime), Is.EqualTo(stages));
            Assert.That(crop.TimeToRipe(planted + GrowTime), Is.EqualTo(MetaDuration.Zero));
        }

        /// <summary>
        /// The time that <see cref="Crop.NextStageAt"/> gives is exactly when the crop's stage changes, for every stage up to ripe.
        /// So a client that looks at the crop again only at that time misses nothing.
        /// This holds for the shipped config's number of growing stages, and for the fewest and the most that a config can have.
        /// </summary>
        [Test]
        public void TheNextStageTime_IsExactlyWhereTheStageChanges_ThroughToRipe()
        {
            foreach (int stages in new[] { TestModels.Config.Global.CropGrowingStages, 1, SharedGameConfig.MaxCropGrowingStages })
            {
                SharedGameConfig config = TestModels.ConfigWithGlobal(global => global.CropGrowingStages = stages);
                foreach (CropInfo info in config.Crops.Values.Append(new CropInfo(Seeds, Produce, produceCount: 1, growTime: MetaDuration.Second)))
                {
                    string   what = $"{info.Seed} in {stages} stages";
                    Crop     crop = Crop.Plant(info, config, new IntVector2(1, 1), Alice, TestModels.T0);
                    MetaTime at   = TestModels.T0;
                    for (int stage = 0; stage < stages; stage++)
                    {
                        Assert.That(crop.StageAt(config, at), Is.EqualTo(stage), what);
                        MetaTime next = crop.NextStageAt(config, at).Value;
                        Assert.That(next, Is.GreaterThan(at));
                        Assert.That(crop.StageAt(config, next - MetaDuration.FromMilliseconds(1)), Is.EqualTo(stage), $"{what}: still stage {stage} just before");
                        Assert.That(crop.StageAt(config, next), Is.EqualTo(stage + 1), $"{what}: past stage {stage} at it");
                        at = next;
                    }
                    Assert.That(at, Is.EqualTo(crop.RipeAt), $"{what}: the last change is ripening");
                    Assert.That(crop.StageAt(config, at), Is.EqualTo(stages), what);
                    Assert.That(crop.NextStageAt(config, at), Is.Null, $"{what}: nothing changes once ripe");
                }
            }
        }

        /// <summary>
        /// A crop's growth depends only on the time that it is asked about, so the crop is right whenever anyone looks at it:
        /// a year after it ripened, or a moment before it was planted.
        /// </summary>
        [Test]
        public void ACrop_IsRipeAtAnyTimeAfterItsGrowTime_HoweverLongNobodyLooked()
        {
            // Look at the slowest crop from a day to a year after it ripened.
            CropInfo slowest = TestModels.Config.Crops.Values.OrderByDescending(info => info.GrowTime).First();
            Crop     crop    = Crop.Plant(slowest, TestModels.Config, new IntVector2(1, 1), Alice, TestModels.T0);
            foreach (MetaDuration after in new[] { MetaDuration.FromDays(1), MetaDuration.FromDays(7), MetaDuration.FromDays(365) }.Select(days => slowest.GrowTime + days))
            {
                Assert.That(crop.IsRipe(TestModels.T0 + after), Is.True, after.ToString());
                Assert.That(crop.StageAt(TestModels.Config, TestModels.T0 + after), Is.EqualTo(TestModels.Config.Global.CropGrowingStages), after.ToString());
            }
            Assert.That(crop.StageAt(TestModels.Config, TestModels.T0 - MetaDuration.FromSeconds(5)), Is.EqualTo(0), "a clock a little behind the planting");
        }

        /// <summary>
        /// A world is saved with a growing crop, and nobody visits it until a week after the crop ripened.
        /// When the world is restored, the crop is ripe, and its owner can harvest it.
        /// </summary>
        [Test]
        public void AWorldNobodyVisitedForAWeek_HasItsCropRipe_AndItsOwnerCanHarvest()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment();
            Assert.That(Plant(world, Alice, tile), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Crops[tile].IsRipe(world.CurrentTime), Is.False);
            byte[] saved = TestModels.Save(world);

            WorldModel restored = TestModels.RestoreWorld(saved, world.CurrentTime + GrowTime + MetaDuration.FromDays(7));
            Assert.That(restored.Crops[tile].IsRipe(restored.CurrentTime), Is.True);
            TestModels.StandAt(restored, Alice, tile);
            Assert.That(Harvest(restored, Alice, tile), Is.EqualTo(MetaActionResult.Success));
        }

        /// <summary>
        /// A crop stores the grow time and produce that the config gave when it was planted, so a later change to the config doesn't
        /// affect it.
        /// </summary>
        [Test]
        public void ACrop_KeepsItsGrowTimeAndProduce_FromWhenItWasPlanted()
        {
            CropInfo quick = new CropInfo(Seeds, Produce, produceCount: 7, growTime: MetaDuration.Second);
            Crop     crop  = Crop.Plant(quick, TestModels.Config, new IntVector2(1, 1), Alice, TestModels.T0);
            Assert.That((crop.RipeAt, crop.Produce, crop.ProduceCount), Is.EqualTo((TestModels.T0 + MetaDuration.FromSeconds(1), Produce, 7)));
        }

        // Harvesting

        [Test]
        public void Harvesting_ARipeCrop_TakesItOffTheTile_AndPutsItsProduceInTheOwnersInventory()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment();
            Assert.That(Plant(world, Alice, tile), Is.EqualTo(MetaActionResult.Success));
            TestModels.SetTime(world, world.CurrentTime + GrowTime);

            Assert.That(Harvest(world, Alice, tile), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.Crops, Is.Empty);
            Assert.That(TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(SeedCrop.ProduceCount));
            Assert.That(world.CheckOuts, Is.Empty, "nothing crosses to the player: the world has the inventory in custody");
        }

        [Test]
        public void Harvesting_IsRefused_ToAnyoneButTheOwner_BeforeItIsRipe_OutOfReach_WithNoCrop_OrNoRoom_AndTheClientHears()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment();
            FarmingListener listener = new FarmingListener();
            world.ClientListener = listener;
            Crop crop = PutCrop(world, tile, Alice, world.CurrentTime);
            IntVector2 empty = NextTileOf(world, One, tile);

            // The crop isn't ripe yet.
            Assert.That(Harvest(world, Alice, tile), Is.EqualTo(ActionResults.CropNotRipe));
            TestModels.SetTime(world, crop.RipeAt);

            // Bob stands on the crop's tile, but he isn't the owner.
            TestModels.StandAt(world, Bob, tile);
            TestModels.PutInCustody(world, Bob);
            Assert.That(Harvest(world, Bob, tile), Is.EqualTo(ActionResults.NotYourAllotment));

            // Nothing grows on the empty tile.
            Assert.That(Harvest(world, Alice, empty), Is.EqualTo(ActionResults.NoCropThere));

            // Alice is out of reach.
            TestModels.StandAt(world, Alice, FarTileOf(world, One, tile));
            Assert.That(Harvest(world, Alice, tile), Is.EqualTo(ActionResults.CropOutOfReach));

            // Alice's inventory has no room for the produce.
            TestModels.StandAt(world, Alice, tile);
            TestModels.InCustodyOf(world, Alice).Belongings.Inventory.Add(Produce, Inventory.MaxCount);
            Assert.That(Harvest(world, Alice, tile), Is.EqualTo(ActionResults.InventoryFull));

            Assert.That(world.Crops.GetValueOrDefault(tile), Is.SameAs(crop), "every refusal leaves the crop");
            Assert.That(listener.RefusedHarvests.Select(r => r.Result), Is.EqualTo(new[]
            {
                ActionResults.CropNotRipe, ActionResults.NotYourAllotment, ActionResults.NoCropThere, ActionResults.CropOutOfReach, ActionResults.InventoryFull,
            }));
        }

        [Test]
        public void AHarvest_OnTheServer_TheOwnersCopy_AndAnotherClients_Agrees_AndFillsTheOwnersInventoryOnly()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment();
            PutCrop(world, tile, Alice, world.CurrentTime - GrowTime);
            WorldModel      alices   = TestModels.OwnerCopyOf(world, Alice);
            WorldModel      others   = TestModels.ClientCopyOf(world);
            FarmingListener listener = new FarmingListener();
            others.ClientListener = listener;
            Assert.That(others.Crops.Keys, Is.EqualTo(new[] { tile }), "crops are sent to clients");

            WorldHarvestCrop harvest = new WorldHarvestCrop(tile);
            Assert.That(TestModels.ExecuteFrom(world, Alice, harvest), Is.EqualTo(MetaActionResult.Success));
            WorldAction sent = TestModels.AsSent(harvest);
            Assert.That(TestModels.Execute(alices, sent), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(others, sent), Is.EqualTo(MetaActionResult.Success));

            Assert.That(TestModels.InCustodyOf(alices, Alice).Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(SeedCrop.ProduceCount));
            Assert.That(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(alices, Alice), MetaSerializationFlags.ComputeChecksum, alices.LogicVersion),
                Is.EqualTo(ChecksumUtil.ComputeHashForMetaSerialized(TestModels.InCustodyOf(world, Alice), MetaSerializationFlags.ComputeChecksum, world.LogicVersion)));
            Assert.That(others.Crops, Is.Empty);
            Assert.That(others.Custody.ByPlayer, Is.Empty);
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(TestModels.Checksummed(others), Is.EqualTo(TestModels.Checksummed(world)));
            Assert.That(listener.Harvested.Single(), Is.EqualTo((Alice, tile)), "every client hears it");
        }

        // Selling

        [Test]
        public void Selling_ClearsTheCropsOnTheAllotment_AndLeavesOthersAlone()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment();
            PutCrop(world, tile, Alice, world.CurrentTime);
            PutCrop(world, NextTileOf(world, One, tile), Alice, world.CurrentTime - GrowTime);
            TestModels.GiveAllotment(world, Bob, Two);
            IntVector2 bobs = TestModels.AllotmentTile(world, Two);
            PutCrop(world, bobs, Bob, world.CurrentTime);
            Assert.That(CountCropsOn(world, One), Is.EqualTo(2));

            Assert.That(TestModels.ExecuteFrom(world, Alice, new WorldSellAllotment(One)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(CountCropsOn(world, One), Is.EqualTo(0), "growing and ripe alike are lost");
            Assert.That(world.Crops.Keys, Is.EqualTo(new[] { bobs }));
        }

        // Saved state

        [Test]
        public void Crops_AreSaved_WithTheInventoryTheHarvestsWentInto()
        {
            (WorldModel world, IntVector2 tile) = AliceOnHerAllotment();
            PutCrop(world, tile, Alice, world.CurrentTime - GrowTime);
            IntVector2 next = NextTileOf(world, One, tile);
            Assert.That(Harvest(world, Alice, tile), Is.EqualTo(MetaActionResult.Success));
            Assert.That(Plant(world, Alice, next), Is.EqualTo(MetaActionResult.Success));

            WorldModel restored = TestModels.RestoreWorld(TestModels.Save(world), world.CurrentTime);
            Crop saved = restored.Crops[next];
            Assert.That((saved.Tile, saved.Seed, saved.PlantedBy, saved.PlantedAt, saved.RipeAt, saved.Produce, saved.ProduceCount),
                Is.EqualTo((next, Seeds, Alice, world.CurrentTime, world.CurrentTime + GrowTime, Produce, SeedCrop.ProduceCount)));
            Assert.That(TestModels.InCustodyOf(restored, Alice).Belongings.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(SeedCrop.ProduceCount));
            Assert.That(TestModels.InCustodyOf(restored, Alice).Belongings.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(4));
        }

        sealed class FarmingListener : IWorldModelClientListener
        {
            public readonly List<(EntityId PlayerId, IntVector2 Tile)> Planted = new List<(EntityId, IntVector2)>();
            public readonly List<(ItemTypeId Seed, IntVector2 Tile, MetaActionResult Result)> RefusedPlantings = new List<(ItemTypeId, IntVector2, MetaActionResult)>();
            public readonly List<(EntityId PlayerId, IntVector2 Tile)> Harvested = new List<(EntityId, IntVector2)>();
            public readonly List<(EntityId PlayerId, IntVector2 Tile, MetaActionResult Result)> RefusedHarvests = new List<(EntityId, IntVector2, MetaActionResult)>();

            public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }
            public void OnPlanted(EntityId playerId, Crop crop) => Planted.Add((playerId, crop.Tile));
            public void OnPlantRefused(EntityId playerId, ItemTypeId seed, IntVector2 tile, MetaActionResult result) => RefusedPlantings.Add((seed, tile, result));
            public void OnHarvested(EntityId playerId, Crop crop) => Harvested.Add((playerId, crop.Tile));
            public void OnHarvestRefused(EntityId playerId, IntVector2 tile, MetaActionResult result) => RefusedHarvests.Add((playerId, tile, result));
        }

        /// <summary>Returns how many crops stand on <paramref name="allotmentId"/>.</summary>
        static int CountCropsOn(WorldModel world, AllotmentId allotmentId)
        {
            int count = 0;
            foreach (IntVector2 tile in world.Crops.Keys)
            {
                if (world.Layout.TryGetAllotmentAt(tile) == allotmentId)
                    count++;
            }
            return count;
        }
    }
}
