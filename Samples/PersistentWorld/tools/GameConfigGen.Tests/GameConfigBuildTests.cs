using Game.GameConfigGen;
using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Math;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using static System.FormattableString;

namespace Game.Logic.Tests
{
    /// <summary>
    /// The game config build, run for real over the sheets the game ships in <c>GameConfigSource/</c>.
    /// <para>
    /// What this fixture asserts is the seam rather than the balance — that the CSV content becomes an archive,
    /// that the archive is the one a client would be handed, and that the committed archives are the ones those
    /// sheets build. It runs the build with the same parameters <c>tools/GameConfigGen</c> uses, so a sheet that
    /// only this fixture can read would be a bug in the fixture.
    /// </para>
    /// </summary>
    [TestFixture]
    public partial class GameConfigBuildTests
    {
        const string SourcesDirName      = "GameConfigSource";
        const string StaticArchivePath   = "Backend/Server/GameConfig/StaticGameConfig.mpa";
        const string ClientArchivePath   = "WebClient/wwwroot/Assets/SharedGameConfig.mpa";
        const string ArtManifestPath     = "GameAssets/Clearing/manifest.json";
        const string MapRendererPath     = "WebClient/wwwroot/js/world-map.js";

        [Test]
        public async Task TheSheetsBuildIntoACleanArchive()
        {
            ConfigArchive archive = await BuildArchiveAsync(SourcesDir());

            // The gate the build tool applies, asserted here as well: the SDK's own item validators report
            // into the build report rather than throwing, so a build can succeed and still hand back an
            // archive with an error inside it.
            Assert.That(GameConfigBuildTool.ArchiveIsClean(archive), Is.True, "the built archive carries an error-level build message");
        }

        [Test]
        public async Task TheCommittedServerArchiveMatchesTheSheets()
        {
            // Editing a sheet and forgetting to rebuild would otherwise leave every test green while the server
            // boots a stale archive. This is the check that makes the committed archive part of the source it
            // was built from.
            //
            // Both halves of the static archive are compared. The shared half is what a client is served; the
            // server half holds the entries a ServerGameConfig declares, and comparing only the shared one
            // would exempt the first server-only entry a game adds from this whole check.
            // The shared half is compared as the server takes it, so that its [ServerOnly] members, such as the
            // treasure's contents, are compared too.
            ConfigArchive committed = await ReadCommittedArchiveAsync(StaticArchivePath);
            ConfigArchive fresh     = await BuildArchiveAsync(SourcesDir());

            AssertMatchesTheSources(
                ImportSharedForServer(committed),
                ImportSharedForServer(fresh),
                typeof(SharedGameConfig),
                "server archive, shared half");

            AssertMatchesTheSources(
                ImportServerConfig(committed),
                ImportServerConfig(fresh),
                GameConfigRepository.Instance.ServerGameConfigType,
                "server archive, server half");
        }

        [Test]
        public async Task TheCommittedClientArchiveMatchesTheSheets()
        {
            // The same trap one step further along: offline mode loads this copy, so a rebuild that wrote only
            // the server's archive would leave the client running yesterday's content.
            AssertMatchesTheSources(
                await ImportCommittedArchiveAsync(ClientArchivePath),
                await BuildAndImportClientConfigAsync(),
                typeof(SharedGameConfig),
                "client archive");
        }

        /// <summary>
        /// Content that breaks a rule stops the archive, through the build report rather than by throwing.
        /// <para>
        /// This is the negative control for <see cref="GameConfigBuildTool.ArchiveIsClean"/>.
        /// Item validators report into the build report instead of failing the build, so without that check, the build would succeed
        /// here and hand back an archive with the error inside it.
        /// </para>
        /// </summary>
        [Test]
        public async Task AContentErrorIsReportedAndStopsTheArchive()
        {
            // An allotment limit of zero parses, so the build succeeds, and only SharedGameConfig's own BuildTimeValidate
            // objects to it.
            string sourcesDir = await SourcesWithAsync("broken-config-sources", "Global.csv",
                "Member,Value",
                "MaxPlayersPerWorld,50",
                "MaxAllotmentsPerPlayerPerWorld,1",
                "MaxAllotmentsPerPlayer,0");

            ConfigArchive archive = await BuildArchiveAsync(sourcesDir);

            AssertBuildReportedAnError(archive);
        }

        /// <summary>
        /// A world keeps room for every allotment owner within its player limit, so a player limit below a layout's allotment count
        /// is a content error.
        /// </summary>
        [Test]
        public async Task APlayerLimitBelowALayoutsAllotmentCountIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("too-low-player-limit-sources", "Global.csv",
                "Member,Value",
                "MaxPlayersPerWorld,29",
                "MaxAllotmentsPerPlayerPerWorld,1",
                "MaxAllotmentsPerPlayer,5");

            ConfigArchive archive = await BuildArchiveAsync(sourcesDir);

            AssertBuildReportedAnError(archive);
        }

        /// <summary>A layout that breaks one of its rules fails the build; <c>MapLayoutTests</c> covers each rule.</summary>
        [Test]
        public async Task ABrokenMapLayoutFailsTheBuild()
        {
            // One allotment tile is written without its label.
            string sourcesDir = await SourcesWithAsync("broken-layout-sources", "MapLayouts.csv",
                "Id #key,Rows[].Tiles[0],Rows[].Tiles[1],Rows[].Tiles[2],Rows[].Tiles[3],Rows[].Tiles[4]",
                "Broken,#,#,#,#,#",
                ",#,A:1,A,T,#",
                ",#,S,.,.,#",
                ",#,#,#,#,#");

            await AssertBuildFailsAsync(sourcesDir);
        }

        /// <summary>
        /// A layout's allotment labels come through the sheet as written: any label text, allotments of any shape, even in separate
        /// parts, and allotments that touch each other.
        /// </summary>
        [Test]
        public async Task AllotmentLabelsComeThroughTheSheet()
        {
            string sourcesDir = await SourcesWithAsync("labelled-layout-sources", "MapLayouts.csv",
                "Id #key,Rows[].Tiles[0],Rows[].Tiles[1],Rows[].Tiles[2],Rows[].Tiles[3],Rows[].Tiles[4],Rows[].Tiles[5],Rows[].Tiles[6],Rows[].Tiles[7]",
                "Labelled,#,#,#,#,#,#,#,#",
                ",#,A:north,A:north,A:7,.,T,T,#",
                ",#,A:north,A:7,A:7,.,T,T,#",
                ",#,S,.,.,A:north,.,.,#",
                ",#,#,#,#,#,#,#,#");

            ConfigArchive archive = await BuildArchiveAsync(sourcesDir);
            Assert.That(GameConfigBuildTool.ArchiveIsClean(archive), Is.True, "the built archive carries an error-level build message");

            MapLayoutInfo layout = ImportSharedForClient(archive).MapLayouts[MapLayoutId.FromString("Labelled")];
            AllotmentId   north  = AllotmentId.FromString("north");
            AllotmentId   seven  = AllotmentId.FromString("7");
            Assert.That(layout.AllotmentIds, Is.EqualTo(new[] { north, seven }));
            Assert.That(layout.GetAllotmentTiles(north), Is.EqualTo(new[] { new IntVector2(1, 1), new IntVector2(2, 1), new IntVector2(1, 2), new IntVector2(4, 3) }));
            Assert.That(layout.GetAllotmentTiles(seven), Is.EqualTo(new[] { new IntVector2(3, 1), new IntVector2(2, 2), new IntVector2(3, 2) }));
        }

        /// <summary>World name parts with no starts, or as here no ends, can't name any world, which is an error.</summary>
        [Test]
        public async Task NoWorldNamePartsIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("no-name-parts-sources", "WorldNames.csv",
                "Member,Value",
                "Starts[],Fern",
                "Ends[],");

            await AssertBuildFailsAsync(sourcesDir);
        }

        /// <summary>
        /// Every world name that the parts can make must fit the worlds table's name column, so parts that make a longer name are an
        /// error.
        /// </summary>
        [Test]
        public async Task NamePartsTooLongForTheNameColumnAreAnError()
        {
            string sourcesDir = await SourcesWithAsync("too-long-name-parts-sources", "WorldNames.csv",
                "Member,Value",
                "Starts[],Fern," + new string('x', 33),
                "Ends[],hollow," + new string('y', 32));

            await AssertBuildFailsAsync(sourcesDir);
        }

        /// <summary>A layout with a blank sheet row in the middle fails the build, rather than silently losing a map row.</summary>
        [Test]
        public async Task ABlankRowInsideAMapLayoutFailsTheBuild()
        {
            string sourcesDir = await SourcesWithAsync("blank-layout-row-sources", "MapLayouts.csv",
                "Id #key,Rows[].Tiles[0],Rows[].Tiles[1],Rows[].Tiles[2],Rows[].Tiles[3],Rows[].Tiles[4]",
                "Gap,#,#,#,#,#",
                ",#,A:1,A:1,T,#",
                ",,,,,",
                ",#,S,.,.,#",
                ",#,#,#,#,#");

            await AssertBuildFailsAsync(sourcesDir);
        }

        /// <summary>
        /// A layout of the largest size, <see cref="MapLayoutParser.MaxMapSide"/> tiles a side, builds and comes back from the archive as
        /// it was drawn: its tiles, allotments and props on the server and on a client, and its treasure tiles on the server, the only
        /// side that has them.
        /// Its allotments, treasure tiles and props each have a few thousand more items than the serializer's default limit for one
        /// collection.
        /// </summary>
        [Test]
        public async Task ALayoutOfTheLargestSize_BuildsAndComesBackFromTheArchive()
        {
            List<IReadOnlyList<string>> cells  = LargestLayoutCells();
            List<string>                errors = new List<string>();
            MapLayoutInfo               drawn  = MapLayoutParser.TryParse(MapLayoutId.FromString("Largest"), cells, errors);
            Assert.That(errors, Is.Empty);
            int defaultLimit = MetaSerializationContext.DefaultMaxCollectionSize;
            Assert.That(drawn.Tiles, Has.Length.EqualTo(MapLayoutParser.MaxMapTiles));
            Assert.That(drawn.AllotmentCount, Is.GreaterThan(defaultLimit));
            Assert.That(drawn.TreasureSpots, Has.Count.GreaterThan(defaultLimit));
            Assert.That(drawn.Props, Has.Count.GreaterThan(defaultLimit));

            // Make the layout the sheet's only one, define its prop as one tile, and raise the player limit to cover its allotments.
            List<string> lines = new List<string> { "Id #key," + string.Join(",", Enumerable.Range(0, MapLayoutParser.MaxMapSide).Select(x => Invariant($"Rows[].Tiles[{x}]"))) };
            for (int y = 0; y < cells.Count; y++)
                lines.Add((y == 0 ? "Largest," : ",") + string.Join(",", cells[y]));
            string sourcesDir = await SourcesWithAsync("largest-layout-sources", "MapLayouts.csv", lines.ToArray());
            await WriteSheetAsync(sourcesDir, "Props.csv", "Id #key,Art,Width,Height,Hint", "stone,stone,1,1,");
            await WriteSheetAsync(sourcesDir, "Global.csv", ShippedSheetWith("Global.csv", "MaxPlayersPerWorld,", Invariant($"MaxPlayersPerWorld,{drawn.AllotmentCount}")));

            ConfigArchive archive = await BuildArchiveAsync(sourcesDir);
            Assert.That(GameConfigBuildTool.ArchiveIsClean(archive), Is.True, "the built archive carries an error-level build message");

            // The server's copy has the treasure tiles, which are server-only; a client's has none.
            SharedGameConfig server = (SharedGameConfig)GameConfigUtil.ImportSharedConfig(ConfigArchive.FromBytes(archive.GetEntryByName("Shared.mpa").Bytes));
            SharedGameConfig client = ImportSharedForClient(archive);
            foreach ((string side, SharedGameConfig config) in new[] { ("server", server), ("client", client) })
            {
                MapLayoutInfo built = config.MapLayouts[drawn.Id];
                Assert.That(built.Tiles, Is.EqualTo(drawn.Tiles), side);
                Assert.That(built.TileAllotments, Is.EqualTo(drawn.TileAllotments), side);
                Assert.That(built.AllotmentIds, Is.EqualTo(drawn.AllotmentIds), side);
                Assert.That(built.Props.Select(prop => (prop.Tile, prop.Prop)), Is.EqualTo(drawn.Props.Select(prop => (prop.Tile, prop.Prop))), side);
            }
            Assert.That(server.MapLayouts[drawn.Id].TreasureSpots.Select(spot => (spot.Tile, spot.Label)), Is.EqualTo(drawn.TreasureSpots.Select(spot => (spot.Tile, spot.Label))));
            Assert.That(client.MapLayouts[drawn.Id].TreasureSpots, Is.Empty);
        }

        /// <summary>
        /// Returns the cells of a layout of the largest size, whose allotments, treasure tiles and props each outnumber the serializer's
        /// default limit for one collection:
        /// <list type="bullet">
        /// <item>Two rows in every sixteen are path. The first two of them also hold the spawn point and the merchant.</item>
        /// <item>The rows between are made of columns that take turns: one-tile allotments, treasure tiles, and one-tile props
        /// (<c>stone</c>).</item>
        /// </list>
        /// So every allotment and treasure tile can be reached along its column.
        /// </summary>
        static List<IReadOnlyList<string>> LargestLayoutCells()
        {
            const int Side = MapLayoutParser.MaxMapSide;
            List<IReadOnlyList<string>> cells = new List<IReadOnlyList<string>>();
            int label = 0;
            for (int y = 0; y < Side; y++)
            {
                List<string> row = new List<string>(Side);
                for (int x = 0; x < Side; x++)
                {
                    if (y % 16 < 2)
                        row.Add(x == 0 && y == 0 ? "S" : x >= 2 && x < 2 + MapLayoutInfo.MerchantSize && y < MapLayoutInfo.MerchantSize ? "T" : "_");
                    else
                        row.Add((x % 3) switch { 0 => Invariant($"A:{++label}"), 1 => "D:rock", _ => "#:stone" });
                }
                cells.Add(row);
            }
            return cells;
        }

        /// <summary>Every crop gives at least one item, and takes at least a second to grow.</summary>
        [Test]
        public async Task EveryCropGivesSomething_AndTakesTimeToGrow()
        {
            SharedGameConfig config = await BuildAndImportClientConfigAsync();

            Assert.That(config.Crops, Is.Not.Empty);
            foreach ((ItemTypeId seed, CropInfo crop) in config.Crops)
            {
                Assert.That(crop.ProduceCount, Is.GreaterThanOrEqualTo(1), seed.ToString());
                Assert.That(crop.GrowTime, Is.GreaterThanOrEqualTo(MetaDuration.Second), seed.ToString());
            }
        }

        /// <summary>
        /// Every crop names its art, and the clearing art pack (<c>GameAssets/Clearing/manifest.json</c>, which the web client serves)
        /// has that art's growing and ripe sprites.
        /// The pack also has the sprout that crops without a sprout of their own share.
        /// Without these sprites, the client would draw a crop with plain shapes; this test keeps the shipped crops from falling back to
        /// that unnoticed.
        /// </summary>
        [Test]
        public async Task EveryCropHasItsArtInTheArtPack()
        {
            SharedGameConfig config = await BuildAndImportClientConfigAsync();
            string manifestPath = Path.Combine(RepoRoot(), ArtManifestPath);
            Assert.That(File.Exists(manifestPath), Is.True, $"{ArtManifestPath} is missing");
            using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath));
            JsonElement assets = manifest.RootElement.GetProperty("assets");
            bool HasSprite(string id) => assets.TryGetProperty(id, out JsonElement _);

            Assert.That(HasSprite("crop.sprout"), Is.True, "the shared sprout, crop.sprout, is not in the art pack");
            Assert.Multiple(() =>
            {
                foreach ((ItemTypeId seed, CropInfo crop) in config.Crops)
                {
                    Assert.That(crop.Art, Is.Not.Null.And.Not.Empty, $"the crop of '{seed}' has no Art in Crops.csv");
                    if (string.IsNullOrEmpty(crop.Art))
                        continue;
                    foreach (string stage in new[] { "growing", "ripe" })
                        Assert.That(HasSprite($"crop.{crop.Art}-{stage}"), Is.True, $"the crop of '{seed}' has Art '{crop.Art}', but the art pack has no crop.{crop.Art}-{stage}");
                }
            });
        }

        /// <summary>
        /// Every prop sprite that the map renderer (<c>WebClient/wwwroot/js/world-map.js</c>) names, including the merchant's, is in the
        /// clearing art pack, with an anchor that places it on its tile.
        /// The renderer would draw a missing sprite with plain shapes, or not at all; this test keeps a renamed or dropped sprite from
        /// going unnoticed.
        /// </summary>
        [Test]
        public async Task EveryPropTheMapDrawsIsInTheArtPack()
        {
            string manifestPath = Path.Combine(RepoRoot(), ArtManifestPath);
            Assert.That(File.Exists(manifestPath), Is.True, $"{ArtManifestPath} is missing");
            using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath));
            JsonElement assets = manifest.RootElement.GetProperty("assets");

            string renderer = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), MapRendererPath));
            string[] props = System.Text.RegularExpressions.Regex.Matches(renderer, @"'(prop\.[a-z0-9-]+)'")
                .Select(match => match.Groups[1].Value).Distinct().ToArray();
            Assert.That(props, Does.Contain("prop.merchant"), $"{MapRendererPath} no longer names the merchant's sprite");
            Assert.Multiple(() =>
            {
                foreach (string id in props)
                {
                    Assert.That(assets.TryGetProperty(id, out JsonElement asset), Is.True, $"{MapRendererPath} draws {id}, but the art pack has no such sprite");
                    if (asset.ValueKind == JsonValueKind.Object)
                        Assert.That(asset.TryGetProperty("anchor", out JsonElement _), Is.True, $"{id} has no anchor to stand on its tile by");
                }
            });
        }

        /// <summary>A crop's seed refers to the <c>Items</c> sheet, so the build itself refuses one that the sheet doesn't have.</summary>
        [Test]
        public async Task ACropGrownFromAnUnknownItem_FailsTheBuild()
        {
            string sourcesDir = await SourcesWithAsync("crop-unknown-seed-sources", "Crops.csv",
                "Seed #key,Produce,ProduceCount,GrowTime",
                "carrot-seeds,carrot,2,20s",
                "tomato-seeds,tomato,3,3m",
                "pumpkin-seeds,pumpkin,1,10m",
                "pink-flower-seeds,pink-flower,2,5m",
                "turnip-seeds,carrot,1,20s");

            AssertBuildRefusesAReference(sourcesDir, "unknown item 'turnip-seeds'");
        }

        /// <summary>A crop's produce refers to the <c>Items</c> sheet, so the build itself refuses one that the sheet doesn't have.</summary>
        [Test]
        public async Task ACropWhoseProduceIsUnknown_FailsTheBuild()
        {
            string sourcesDir = await SourcesWithAsync("crop-unknown-produce-sources", "Crops.csv",
                ShippedSheetWithRows("Crops.csv", "carrot-seeds,turnip,2,20s,carrot"));

            AssertBuildRefusesAReference(sourcesDir, "unknown item 'turnip'");
        }

        [Test]
        public async Task ACropWithAGrowTimeBelowOneSecondIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("crop-zero-grow-sources", "Crops.csv",
                "Seed #key,Produce,ProduceCount,GrowTime",
                "carrot-seeds,carrot,2,0s",
                "tomato-seeds,tomato,3,3m",
                "pumpkin-seeds,pumpkin,1,10m",
                "pink-flower-seeds,pink-flower,2,5m");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "grows in 0.000s;");
        }

        [Test]
        public async Task ACropThatGivesNothingIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("crop-no-produce-sources", "Crops.csv",
                "Seed #key,Produce,ProduceCount,GrowTime",
                "carrot-seeds,carrot,0,20s",
                "tomato-seeds,tomato,3,3m",
                "pumpkin-seeds,pumpkin,1,10m",
                "pink-flower-seeds,pink-flower,2,5m");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "gives 0");
        }

        /// <summary>The seed is the sheet's key, so a second crop of one seed is a duplicate key, which the build refuses.</summary>
        [Test]
        public async Task TwoCropsOfOneSeedAreAnError()
        {
            string sourcesDir = await SourcesWithAsync("crop-duplicate-sources", "Crops.csv",
                "Seed #key,Produce,ProduceCount,GrowTime",
                "carrot-seeds,carrot,2,20s",
                "carrot-seeds,tomato,1,20s",
                "tomato-seeds,tomato,3,3m",
                "pumpkin-seeds,pumpkin,1,10m",
                "pink-flower-seeds,pink-flower,2,5m");

            await AssertBuildFailsAsync(sourcesDir);
        }

        [TestCase(0)]
        [TestCase(SharedGameConfig.MaxCropGrowingStages + 1)]
        public async Task ANumberOfCropGrowingStagesOutOfRangeIsAnError(int value)
        {
            string[] global = File.ReadAllLines(Path.Combine(SourcesDir(), "Global.csv"))
                .Where(line => !line.StartsWith("CropGrowingStages,", StringComparison.Ordinal))
                .Append(Invariant($"CropGrowingStages,{value}"))
                .ToArray();
            string sourcesDir = await SourcesWithAsync(Invariant($"crop-stages-{value}-sources"), "Global.csv", global);

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir),
                Invariant($"CropGrowingStages is {value}; it must be from 1 to {SharedGameConfig.MaxCropGrowingStages}."));
        }

        /// <summary>
        /// The starter kit names only item types that exist, each with a count from 1 to <see cref="SharedGameConfig.MaxStarterKitCount"/>,
        /// and it includes coins.
        /// The test also checks that items on the ground have a positive lifetime, and a positive limit per world.
        /// </summary>
        [Test]
        public async Task TheStarterKitIsMadeOfItemTypesThatExist()
        {
            SharedGameConfig config = await BuildAndImportClientConfigAsync();

            Assert.That(config.StarterKit.Count, Is.GreaterThan(0));
            foreach ((ItemTypeId id, StarterKitItem kitItem) in config.StarterKit)
            {
                Assert.That(config.Items.ContainsKey(id), Is.True, id.ToString());
                Assert.That(kitItem.Count, Is.InRange(1, SharedGameConfig.MaxStarterKitCount), id.ToString());
            }
            Assert.That(config.StarterKit.ContainsKey(config.CoinType.Id), Is.True, "the kit's coins are a row of it");
            Assert.That(config.Global.GroundItemLifetime, Is.GreaterThan(MetaDuration.Zero));
            Assert.That(config.Global.MaxGroundItemsPerWorld, Is.GreaterThan(0));
        }

        /// <summary>A starter kit row's item type refers to the <c>Items</c> sheet, so the build itself refuses one that the sheet doesn't have.</summary>
        [Test]
        public async Task AStarterKitItemThatIsNotAnItemType_FailsTheBuild()
        {
            string sourcesDir = await SourcesWithAsync("unknown-starter-item-sources", "StarterKit.csv",
                "Item #key,Count",
                "carrot-seeds,5",
                "golden-carrot,1");

            AssertBuildRefusesAReference(sourcesDir, "unknown item 'golden-carrot'");
        }

        [Test]
        public async Task AStarterKitCountBelowOneIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("zero-starter-count-sources", "StarterKit.csv",
                "Item #key,Count",
                "carrot-seeds,0");

            await AssertBuildFailsAsync(sourcesDir);
        }

        [Test]
        public async Task TwoItemTypesWithOneIdAreAnError()
        {
            string sourcesDir = await SourcesWithAsync("duplicate-item-sources", "Items.csv",
                File.ReadAllLines(Path.Combine(SourcesDir(), "Items.csv")).Append("carrot-seeds,More carrot seeds,seeds,🌱,,,").ToArray());

            await AssertBuildFailsAsync(sourcesDir);
        }

        [Test]
        public async Task AnItemTypeWithoutAnIconIsAnError()
        {
            string sourcesDir = await ItemsSourcesAsync("no-icon-sources", "carrot-seeds,Carrot seeds,seeds,,,,carrot-seeds");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "Item type 'carrot-seeds' has no Icon");
        }

        /// <summary>
        /// The build refuses only what would break the game, so combinations that are unusual but work build clean:
        /// <list type="bullet">
        /// <item>a seed that grows into trousers, and a hat that is planted and grows coins;</item>
        /// <item>a seed that can be worn;</item>
        /// <item>a seed as the item that players dig with;</item>
        /// <item>a merchant that sells produce.</item>
        /// </list>
        /// </summary>
        [Test]
        public async Task UnusualCombinationsThatWork_BuildClean()
        {
            string sourcesDir = await ItemsSourcesAsync("unusual-sources", "carrot-seeds,Carrot seeds,seeds,🌱,head,straw-hat,carrot-seeds");
            await WriteSheetAsync(sourcesDir, "Crops.csv", ShippedSheetWithRows("Crops.csv",
                "pumpkin-seeds,blue-overalls,1,10m,pumpkin",
                "straw-hat,coin,3,20s,"));
            await WriteSheetAsync(sourcesDir, "Global.csv", File.ReadAllLines(Path.Combine(SourcesDir(), "Global.csv"))
                .Select(line => line.StartsWith("ShovelItem,", StringComparison.Ordinal) ? "ShovelItem,tomato-seeds" : line).ToArray());
            await WriteSheetAsync(sourcesDir, "MerchantPrices.csv", ShippedSheetWithRows("MerchantPrices.csv", "carrot,4,2,"));

            ConfigArchive archive = await BuildArchiveAsync(sourcesDir);
            Assert.That(GameConfigBuildTool.ArchiveIsClean(archive), Is.True);
            SharedGameConfig config = ImportSharedForClient(archive);
            Assert.That(config.Crops[ItemTypeId.FromString("pumpkin-seeds")].Produce.GetItem(config).ClothingSlot, Is.Not.Null, "the pumpkin seeds grow trousers");
            Assert.That(config.ShovelType.Id, Is.EqualTo(ItemTypeId.FromString("tomato-seeds")));
            Assert.That(config.MerchantPrices[ItemTypeId.FromString("carrot")].BuyPrice, Is.EqualTo(4));
        }

        [Test]
        public async Task AGroundItemLifetimeBelowOneMinuteIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("zero-lifetime-sources", "Global.csv",
                "Member,Value",
                "MaxPlayersPerWorld,50",
                "MaxAllotmentsPerPlayerPerWorld,1",
                "MaxAllotmentsPerPlayer,5",
                "GroundItemLifetime,59s");

            await AssertBuildFailsAsync(sourcesDir);
        }

        [Test]
        public async Task ASalePriceNotBelowTheBuyingPriceIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("sale-price-sources", "Global.csv",
                "Member,Value",
                "MaxPlayersPerWorld,50",
                "MaxAllotmentsPerPlayerPerWorld,1",
                "MaxAllotmentsPerPlayer,5",
                "AllotmentPrice,15",
                "AllotmentSalePrice,15");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "not less than AllotmentPrice");
        }

        [Test]
        public async Task AnAllotmentPriceBelowOneIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("zero-price-sources", "Global.csv",
                "Member,Value",
                "MaxPlayersPerWorld,50",
                "MaxAllotmentsPerPlayerPerWorld,1",
                "MaxAllotmentsPerPlayer,5",
                "AllotmentPrice,0",
                "AllotmentSalePrice,1");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "AllotmentPrice is 0");
        }

        [TestCase("ChatMaxMessageLength", 0)]
        [TestCase("ChatRecentMessages", 0)]
        [TestCase("ChatRecentMessages", ChatConfigValidation.MaxRecentMessages + 1)]
        [TestCase("ChatMessagesPerMinute", 0)]
        [TestCase("ChatBurst", 0)]
        public async Task AChatLimitOutOfRangeIsAnError(string member, int value)
        {
            string sourcesDir = await SourcesWithAsync($"chat-{member}-{value}-sources", "Global.csv",
                "Member,Value",
                "MaxPlayersPerWorld,50",
                "MaxAllotmentsPerPlayerPerWorld,1",
                "MaxAllotmentsPerPlayer,5",
                $"{member},{value}");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), $"{member} is {value}");
        }

        [Test]
        public async Task ATradeConfirmDelayOutOfRangeIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("trade-delay-sources", "Global.csv",
                "Member,Value",
                "MaxPlayersPerWorld,50",
                "MaxAllotmentsPerPlayerPerWorld,1",
                "MaxAllotmentsPerPlayer,5",
                "TradeConfirmDelay,1m");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "TradeConfirmDelay is 1m 0.000s; it must be from 0s to 10.000s.");
        }

        [Test]
        public async Task ATradeProposalCooldownOutOfRangeIsAnError()
        {
            string sourcesDir = await SourcesWithAsync("trade-cooldown-sources", "Global.csv",
                "Member,Value",
                "MaxPlayersPerWorld,50",
                "MaxAllotmentsPerPlayerPerWorld,1",
                "MaxAllotmentsPerPlayer,5",
                "TradeProposalCooldown,-1s");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "TradeProposalCooldown is -1.000s; it must be from 0s to 5m 0.000s.");
        }

        [TestCase(0)]
        [TestCase(SharedGameConfig.MaxTradeGoodsMaxItemTypes + 1)]
        public async Task ATradeGoodsMaxItemTypesOutOfRangeIsAnError(int value)
        {
            string sourcesDir = await SourcesWithAsync(Invariant($"trade-goods-types-{value}-sources"), "Global.csv",
                "Member,Value",
                "MaxPlayersPerWorld,50",
                "MaxAllotmentsPerPlayerPerWorld,1",
                "MaxAllotmentsPerPlayer,5",
                Invariant($"TradeGoodsMaxItemTypes,{value}"));

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir),
                Invariant($"TradeGoodsMaxItemTypes is {value}; it must be from 1 to {SharedGameConfig.MaxTradeGoodsMaxItemTypes}."));
        }

        [Test]
        public async Task TheShippedAllotmentPrices_SellForLessThanTheyBuy_AndAStarterCanAffordOne()
        {
            SharedGameConfig config = await LoadCommittedServerConfigAsync();
            Assert.That(config.Global.AllotmentSalePrice, Is.InRange(1, config.Global.AllotmentPrice - 1));
            Assert.That(config.StarterKit[config.CoinType.Id].Count, Is.GreaterThanOrEqualTo(config.Global.AllotmentPrice),
                "a new player can buy an allotment before they have anything to sell");
        }

        /// <summary>
        /// Every entry declared in <see cref="SharedGameConfig"/> has a sheet behind it.
        /// <para>
        /// With a default source configured, the SDK reads every declared entry from the CSV file of the same name.
        /// A missing file fails the build from inside that entry's own build step, which shows up as a stack trace rather than as a
        /// build message.
        /// Adding an entry and forgetting its sheet is the usual way to get there, and this test reports it in one line instead.
        /// </para>
        /// </summary>
        [Test]
        public void EveryConfigEntryHasASheetBehindIt()
        {
            Assert.That(GameConfigBuildTool.AllEntriesHaveASheet(SourcesDir()), Is.True, "a declared config entry has no CSV file");
        }

        #region Helpers

        /// <summary>
        /// Copies the shipped sheets into a directory of the test's own, and replaces one sheet with the given lines.
        /// Every entry needs its sheet, so a test that breaks one sheet still needs all the others.
        /// </summary>
        static async Task<string> SourcesWithAsync(string dirName, string sheetName, params string[] lines)
        {
            string sourcesDir = Path.Combine(TestContext.CurrentContext.WorkDirectory, dirName);
            Directory.CreateDirectory(sourcesDir);
            foreach (string sheet in Directory.GetFiles(SourcesDir(), "*.csv"))
                File.Copy(sheet, Path.Combine(sourcesDir, Path.GetFileName(sheet)), overwrite: true);

            await WriteSheetAsync(sourcesDir, sheetName, lines);
            return sourcesDir;
        }

        /// <summary>Replaces one more sheet in a directory made by <see cref="SourcesWithAsync"/>.</summary>
        static async Task WriteSheetAsync(string sourcesDir, string sheetName, params string[] lines)
        {
            await File.WriteAllTextAsync(Path.Combine(sourcesDir, sheetName), string.Join(Environment.NewLine, lines) + Environment.NewLine);
        }

        /// <summary>
        /// Returns the lines of the shipped sheet <paramref name="sheetName"/>, with <paramref name="rows"/> in place of the rows that have
        /// the same key (the first cell), and any row whose key the sheet doesn't have added at the end.
        /// The rows are written in the shipped sheet's columns.
        /// </summary>
        static string[] ShippedSheetWithRows(string sheetName, params string[] rows)
        {
            static string KeyOf(string line) => line.Split(',')[0];
            Dictionary<string, string> byKey   = rows.ToDictionary(KeyOf);
            List<string>               lines   = File.ReadAllLines(Path.Combine(SourcesDir(), sheetName)).ToList();
            List<string>               result  = lines.Select(line => byKey.Remove(KeyOf(line), out string row) ? row : line).ToList();
            result.AddRange(rows.Where(row => byKey.ContainsKey(KeyOf(row))));
            return result.ToArray();
        }

        /// <summary>
        /// Asserts that the build fails, in one of two ways.
        /// Either it fails outright, as it does when an item can't be built, or it reports an error for which the build tool refuses the
        /// archive, as it does for a validator's error.
        /// Either way, no archive would be written.
        /// </summary>
        static async Task AssertBuildFailsAsync(string sourcesDir)
        {
            ConfigArchive archive;
            try
            {
                archive = await BuildArchiveAsync(sourcesDir);
            }
            catch (GameConfigBuildFailed)
            {
                return;
            }
            AssertBuildReportedAnError(archive);
        }

        /// <summary>
        /// Asserts that the build fails outright because the config refers to an item that it doesn't have, and that one of the build's
        /// messages contains <paramref name="messagePart"/>.
        /// The SDK checks every reference from one config item to another (a <c>MetaConfigId</c>) before the game's own checks run, and
        /// fails the build if one names an item that the config doesn't have.
        /// </summary>
        static void AssertBuildRefusesAReference(string sourcesDir, string messagePart)
        {
            GameConfigBuildFailed failed = Assert.ThrowsAsync<GameConfigBuildFailed>(async () => await BuildArchiveAsync(sourcesDir), "the build accepted a reference to an item that the config doesn't have");
            List<string> messages = (failed.BuildReport?.BuildMessages ?? Array.Empty<GameConfigBuildMessage>()).Select(m => m.Message).ToList();
            Assert.That(messages, Has.Some.Contains("reference to unknown item"), "the build failed for another reason");
            Assert.That(messages, Has.Some.Contains(messagePart), "the reference under test was not reported");
        }

        /// <summary>
        /// Asserts that the build reported an error-level message, and that the build tool would refuse the archive.
        /// This is the negative control for <see cref="GameConfigBuildTool.ArchiveIsClean"/>.
        /// </summary>
        static void AssertBuildReportedAnError(ConfigArchive archive)
        {
            GameConfigMetaData metaData = GameConfigMetaData.FromArchive(archive);
            Assert.That(metaData, Is.Not.Null, "a full archive should carry build metadata");
            Assert.That(metaData.BuildSummary?.HighestMessageLevel, Is.EqualTo(GameConfigLogLevel.Error),
                "the build reported no error, so the content rule did not fire");
            Assert.That(GameConfigBuildTool.ArchiveIsClean(archive), Is.False,
                "the build tool would have written an archive carrying a content error");
        }

        /// <summary>
        /// Asserts the same as <see cref="AssertBuildReportedAnError(ConfigArchive)"/>, and also that one of the build's messages contains
        /// <paramref name="messagePart"/>.
        /// This way, a test proves that its own rule fired, not merely that something did.
        /// </summary>
        static void AssertBuildReportedAnError(ConfigArchive archive, string messagePart)
        {
            AssertBuildReportedAnError(archive);
            GameConfigBuildReport report = GameConfigMetaData.FromArchive(archive).BuildReport;
            List<string> messages = (report?.ValidationMessages ?? Array.Empty<GameConfigValidationMessage>()).Select(m => m.Message).ToList();
            Assert.That(messages, Has.Some.Contains(messagePart), "the rule under test did not report");
        }

        /// <summary>
        /// The real config build over a directory of sheets, with the same parameters and the same fetcher
        /// <c>tools/GameConfigGen</c> uses, so what this fixture reads is what a build writes.
        /// </summary>
        static async Task<ConfigArchive> BuildArchiveAsync(string sourcesDir)
        {
            DefaultGameConfigBuildParameters buildParams = new DefaultGameConfigBuildParameters
            {
                DefaultSource = new FileSystemBuildSource(FileSystemBuildSource.Format.Csv),
            };

            try
            {
                return await StaticFullGameConfigBuilder.BuildArchiveAsync(
                    MetaTime.Now,
                    parentId:      MetaGuid.None,
                    parent:        null,
                    buildParams:   buildParams,
                    fetcherConfig: GameConfigSourceFetcherConfigCore.Create().WithLocalFileSourcesPath(sourcesDir));
            }
            catch (GameConfigBuildFailed failed)
            {
                // GameConfigBuildFailed carries no message of its own, so an uncaught one fails the suite with
                // nothing but a stack trace. The report is what names the sheet, row and column.
                failed.BuildReport?.PrintToConsole();
                throw;
            }
        }

        static async Task<SharedGameConfig> BuildAndImportClientConfigAsync()
            => ImportSharedForClient(await BuildArchiveAsync(SourcesDir()));

        static async Task<SharedGameConfig> ImportCommittedArchiveAsync(string relativePath)
            => ImportSharedForClient(await ReadCommittedArchiveAsync(relativePath));

        /// <summary>Returns the config that the server boots from: the shared half of the committed static archive.</summary>
        static async Task<SharedGameConfig> LoadCommittedServerConfigAsync()
            => ImportSharedForServer(await ReadCommittedArchiveAsync(StaticArchivePath));

        static async Task<ConfigArchive> ReadCommittedArchiveAsync(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath);
            Assert.That(File.Exists(path), Is.True, $"{relativePath} is missing");
            return await ConfigArchive.FromFileAsync(path);
        }

        /// <summary>
        /// The shared half of a full archive, as the server itself takes it, with its <c>[ServerOnly]</c> members.
        /// </summary>
        static SharedGameConfig ImportSharedForServer(ConfigArchive fullArchive)
        {
            ReadOnlyMemory<byte> sharedBytes = fullArchive.GetEntryByName("Shared.mpa").Bytes;
            return (SharedGameConfig)GameConfigUtil.ImportSharedConfig(ConfigArchive.FromBytes(sharedBytes));
        }

        /// <summary>
        /// The shared half of an archive, as a client gets it: the way a live server takes the one it hands out, with its
        /// <c>[ServerOnly]</c> members stripped. Accepts a full archive or a shared one on its own.
        /// </summary>
        static SharedGameConfig ImportSharedForClient(ConfigArchive archive)
        {
            if (archive.ContainsEntryWithName("Shared.mpa"))
            {
                (ContentHash _, byte[] sharedBytes) = GameConfigUtil.GetSharedArchiveFromFullArchiveForClient(archive);
                archive = ConfigArchive.FromBytes(sharedBytes);
            }

            return (SharedGameConfig)GameConfigUtil.ImportSharedConfig(archive);
        }

        /// <summary>The server half of a full archive, which no client ever receives.</summary>
        static IServerGameConfig ImportServerConfig(ConfigArchive fullArchive)
        {
            ConfigArchive serverArchive = ConfigArchive.FromBytes(fullArchive.GetEntryBytes("Server.mpa"));
            return GameConfigUtil.ImportServerConfig(serverArchive);
        }

        /// <summary>
        /// Compares every entry of a committed archive, item by item, against a fresh build of the CSV sources.
        /// <para>
        /// Each item is compared whole, serialized with every member, rather than as a chosen list of fields.
        /// That makes the comparison complete: a value that changed in a sheet but not in the archive is caught wherever it is, including
        /// in fields that nobody thought to assert on, however large the item is.
        /// </para>
        /// <para>
        /// The archives themselves aren't compared as bytes, because every build stamps its own timestamp and version hash, so identical
        /// content produces different files.
        /// A mismatch is reported with both versions of the item printed, but the print is only for reading: <see cref="PrettyPrint"/>
        /// shortens long output, so the print is never what is compared.
        /// </para>
        /// </summary>
        static void AssertMatchesTheSources(IGameConfig committed, IGameConfig fresh, Type configType, string what)
        {
            GameConfigTypeInfo typeInfo = GameConfigRepository.Instance.GetGameConfigTypeInfo(configType);

            Assert.Multiple(() =>
            {
                foreach ((string entryName, GameConfigEntryInfo entryInfo) in typeInfo.Entries)
                {
                    string stale = $"{what}: {entryName} is not what the sheets in {SourcesDirName} build. Run: dotnet run --project tools/GameConfigGen";
                    Dictionary<string, object> committedItems = ItemsOf(entryInfo.GetEntry(committed));
                    Dictionary<string, object> freshItems     = ItemsOf(entryInfo.GetEntry(fresh));

                    Assert.That(committedItems.Keys.OrderBy(key => key, StringComparer.Ordinal), Is.EqualTo(freshItems.Keys.OrderBy(key => key, StringComparer.Ordinal)),
                        $"{stale} (the items differ)");
                    foreach ((string key, object freshItem) in freshItems)
                    {
                        if (!committedItems.TryGetValue(key, out object committedItem))
                            continue;
                        if (!Serialized(committedItem).AsSpan().SequenceEqual(Serialized(freshItem)))
                        {
                            Assert.Fail($"{stale} (item {key} differs)\ncommitted: {PrettyPrint.Verbose(committedItem)}\nfresh:     {PrettyPrint.Verbose(freshItem)}");
                        }
                    }
                }
            });
        }

        /// <summary>
        /// Returns a config entry's items by key.
        /// An entry that is a single object counts as one item, keyed by the empty string.
        /// </summary>
        static Dictionary<string, object> ItemsOf(IGameConfigEntry entry)
        {
            if (entry is not IGameConfigLibrary library)
                return new Dictionary<string, object> { [""] = entry };

            Dictionary<string, object> items = new Dictionary<string, object>();
            foreach ((object key, object value) in library.EnumerateAll())
                items.Add(key.ToString(), value);
            return items;
        }

        /// <summary>
        /// Returns an item's serialized bytes, with every member included.
        /// A library item is serialized through <see cref="GameConfigDataContent{TConfigData}"/>, because on its own, a config item
        /// serializes as a reference, which is only its key.
        /// </summary>
        static byte[] Serialized(object item)
        {
            if (item is not IGameConfigData)
                return MetaSerialization.SerializeTagged(item.GetType(), item, MetaSerializationFlags.IncludeAll, logicVersion: null);

            Type   contentType = typeof(GameConfigDataContent<>).MakeGenericType(item.GetType());
            object content     = Activator.CreateInstance(contentType, item);
            return MetaSerialization.SerializeTagged(contentType, content, MetaSerializationFlags.IncludeAll, logicVersion: null);
        }

        static string SourcesDir() => Path.Combine(RepoRoot(), SourcesDirName);

        /// <summary>
        /// The repo root, found by walking up from the test working directory. <c>TestHelper.SetupForTests()</c>
        /// makes that the test project's own directory, so nothing here depends on how deep it sits.
        /// </summary>
        static string RepoRoot()
        {
            DirectoryInfo directory = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "metaplay-project.yaml")))
                directory = directory.Parent;

            Assert.That(directory, Is.Not.Null, "could not find the repo root above the test working directory");
            return directory.FullName;
        }

        #endregion // Helpers
    }
}
