using Metaplay.Core.Config;
using NUnit.Framework;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the config's "props", the objects that a layout places on the map, each drawn with its own art over one or more tiles.
    /// Every prop's art is in the art pack, the build checks the <c>Props</c> sheet, and a layout that places a prop the sheet doesn't
    /// have, or a prop whose hint the <c>TreasureHints</c> sheet doesn't have, fails the build.
    /// <c>PropTests</c> covers each rule that a layout's props follow.
    /// </summary>
    public partial class GameConfigBuildTests
    {
        /// <summary>
        /// Every prop's art is a prop in the art pack (<c>prop.&lt;Art&gt;</c> in the manifest) with the same footprint, and its file
        /// exists.
        /// The build can't check this, because it doesn't see the pack; a prop whose art is missing would be drawn tile by tile.
        /// </summary>
        [Test]
        public async Task EveryPropsArt_IsAPropInTheArtPack_WithItsFootprint()
        {
            SharedGameConfig config = await ImportCommittedArchiveAsync(StaticArchivePath);
            string manifestPath = Path.Combine(RepoRoot(), ArtManifestPath);
            using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath));
            JsonElement assets = manifest.RootElement.GetProperty("assets");

            Assert.That(config.Props, Is.Not.Empty, "the config has props");
            foreach ((PropId id, PropInfo prop) in config.Props)
            {
                string assetId = $"prop.{prop.Art}";
                Assert.That(assets.TryGetProperty(assetId, out JsonElement asset), Is.True, $"{id}: the pack has no {assetId}");
                int[] footprint = asset.GetProperty("footprint").EnumerateArray().Select(n => n.GetInt32()).ToArray();
                Assert.That(footprint, Is.EqualTo(new[] { prop.Width, prop.Height }), $"{id}: the pack draws {assetId} over another footprint");
                string file = asset.GetProperty("file").GetString();
                Assert.That(File.Exists(Path.Combine(Path.GetDirectoryName(manifestPath), file)), Is.True, $"{id}: {file} is missing");
            }
        }

        /// <summary>Every prop that a shipped layout places is one that the config has, and the layouts place at least one.</summary>
        [Test]
        public async Task TheShippedLayouts_PlaceOnlyPropsTheConfigHas()
        {
            SharedGameConfig config = await ImportCommittedArchiveAsync(StaticArchivePath);
            List<PlacedProp> placed = config.MapLayouts.Values.SelectMany(layout => layout.Props).ToList();
            Assert.That(placed, Is.Not.Empty, "some layout places a prop");
            foreach (PlacedProp prop in placed)
                Assert.That(prop.Prop.TryGetItem(config), Is.Not.Null, $"{prop.Prop} at {prop.Tile}");
        }

        /// <summary>A layout's props refer to the <c>Props</c> sheet, so the build itself refuses a prop that the sheet doesn't have.</summary>
        [Test]
        public async Task ALayoutPlacingAPropThePropsSheetDoesntHave_FailsTheBuild()
        {
            // The shipped layouts place props, and with the sheet empty none of them is known.
            string sourcesDir = await SourcesWithAsync("unknown-prop-sources", "Props.csv", "Id #key,Art,Width,Height,Hint");
            AssertBuildRefusesAReference(sourcesDir, "MetaConfigId<PropInfo> reference to unknown item");
        }

        /// <summary>The test's props are added to the shipped ones, which the shipped layouts place.</summary>
        [Test]
        public async Task APropsBadFootprintOrArt_IsAnError()
        {
            string sourcesDir = await SourcesWithAsync("bad-prop-sources", "Props.csv", ShippedSheetWithRows("Props.csv", "flat,flat-art,0,2,", "huge,huge-art,2,99,"));
            ConfigArchive archive = await BuildArchiveAsync(sourcesDir);
            AssertBuildReportedAnError(archive, "The prop 'flat' is 0 tiles wide");
            AssertBuildReportedAnError(archive, "The prop 'huge' is 99 tiles tall");

            sourcesDir = await SourcesWithAsync("bad-prop-art-sources", "Props.csv", ShippedSheetWithRows("Props.csv", "odd,props/Odd.png,1,1,"));
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "isn't an art pack id");

            // A prop's hint refers to the TreasureHints sheet, so the build itself refuses a hint that the sheet doesn't have.
            sourcesDir = await SourcesWithAsync("bad-prop-hint-sources", "Props.csv", ShippedSheetWithRows("Props.csv", "odd,odd,1,1,no-such-hint"));
            AssertBuildRefusesAReference(sourcesDir, "unknown item 'no-such-hint'");
        }
    }
}
