using Game.GameConfigGen;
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
    /// Tests of the config's clothing slots, clothes and item art:
    /// <list type="bullet">
    /// <item>Every slot, every garment's art, and every item's icon art, are checked against the art pack's manifest.</item>
    /// <item>The build refuses a slot that the art pack couldn't name, or without its texts; an item type with a clothing slot but no
    /// clothing art, with clothing art but no slot, or in a slot that the config doesn't have; and a starter kit that wears an item
    /// type without a clothing slot, or two garments in one slot.</item>
    /// </list>
    /// </summary>
    public partial class GameConfigBuildTests
    {
        /// <summary>
        /// Copies the shipped sheets, with the <c>Items</c> sheet's rows for some item types replaced by <paramref name="rows"/>, which
        /// are written in the shipped sheet's columns (<c>Id #key,DisplayName,Category,Icon,ClothingSlot,ClothingArt,IconArt</c>).
        /// The other rows stay, so the rest of the config still names only item types that the config has.
        /// </summary>
        static async Task<string> ItemsSourcesAsync(string dirName, params string[] rows)
            => await SourcesWithAsync(dirName, "Items.csv", ShippedSheetWithRows("Items.csv", rows));

        /// <summary>
        /// Every slot is a layer of the art pack, and every garment's art is in the pack, in all four directions, in the same slot as the
        /// config's.
        /// The build can't check this, because it doesn't see the pack; a garment whose art or layer is missing would be drawn without it.
        /// </summary>
        [Test]
        public async Task EveryGarmentsArt_IsInTheArtPack_InItsSlot()
        {
            SharedGameConfig config = await ImportCommittedArchiveAsync(StaticArchivePath);
            using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(RepoRoot(), ArtManifestPath)));
            JsonElement assets     = manifest.RootElement.GetProperty("assets");
            string[]    directions = manifest.RootElement.GetProperty("directions").EnumerateArray().Select(d => d.GetString()).ToArray();
            string[]    layers     = manifest.RootElement.GetProperty("layerOrder").EnumerateArray().Select(d => d.GetString()).ToArray();

            Assert.That(directions, Is.EquivalentTo(new[] { "south", "west", "east", "north" }));
            Assert.That(config.ClothingSlots, Is.Not.Empty);
            foreach (ClothingSlotId slot in config.ClothingSlots.Keys)
                Assert.That(layers, Does.Contain(slot.Value), $"the pack draws the '{slot}' slot");

            List<ItemInfo> clothes = config.Items.Values.Where(item => item.ClothingSlot != null).ToList();
            Assert.That(clothes, Is.Not.Empty);
            foreach (ItemInfo item in clothes)
            {
                foreach (string direction in directions)
                {
                    string assetId = $"{item.ClothingArt}.{direction}";
                    Assert.That(assets.TryGetProperty(assetId, out JsonElement asset), Is.True, $"{item.Id}: the pack has no {assetId}");
                    Assert.That(asset.GetProperty("slot").GetString(), Is.EqualTo(item.ClothingSlot.GetItem(config).Id.Value), $"{item.Id}: the pack wears {assetId} in another slot");
                }
            }
        }

        /// <summary>
        /// Every item's icon art is an icon in the art pack: <c>icon.&lt;IconArt&gt;</c> in the manifest, with its file at
        /// <c>icons/&lt;IconArt&gt;.webp</c>, where the page loads it from.
        /// The build can't check this, because it doesn't see the pack; an icon that the pack lacks would be a broken image in the page.
        /// </summary>
        [Test]
        public async Task EveryItemsIconArt_IsAnIconInTheArtPack()
        {
            SharedGameConfig config = await ImportCommittedArchiveAsync(StaticArchivePath);
            string manifestPath = Path.Combine(RepoRoot(), ArtManifestPath);
            using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath));
            JsonElement assets = manifest.RootElement.GetProperty("assets");

            List<ItemInfo> withArt = config.Items.Values.Where(item => !string.IsNullOrEmpty(item.IconArt)).ToList();
            Assert.That(withArt, Is.Not.Empty, "some item has icon art");
            foreach (ItemInfo item in withArt)
            {
                string assetId = $"icon.{item.IconArt}";
                Assert.That(assets.TryGetProperty(assetId, out JsonElement asset), Is.True, $"{item.Id}: the pack has no {assetId}");
                string file = asset.GetProperty("file").GetString();
                Assert.That(file, Is.EqualTo($"icons/{item.IconArt}.webp"), $"{item.Id}: the page loads the icon from icons/<IconArt>.webp");
                Assert.That(File.Exists(Path.Combine(Path.GetDirectoryName(manifestPath), file)), Is.True, $"{item.Id}: {file} is missing");
                Assert.That(item.Icon, Is.Not.Empty, $"{item.Id}: the emoji stays as the fallback");
            }
        }

        [Test]
        public async Task IconArtThatIsNotAnArtId_IsAnError()
        {
            string sourcesDir = await ItemsSourcesAsync("bad-icon-art-sources",
                "carrot,Carrot,produce,🥕,,,icons/Carrot.png");

            ConfigArchive archive = await BuildArchiveAsync(sourcesDir);
            AssertBuildReportedAnError(archive, "The IconArt 'icons/Carrot.png' of item type 'carrot' isn't an art pack id");
        }

        /// <summary>An item type without a clothing slot is never worn, so clothing art on it is an error.</summary>
        [Test]
        public async Task ClothingArtWithoutAClothingSlot_IsAnError()
        {
            string sourcesDir = await ItemsSourcesAsync("art-without-slot-sources",
                "tomato-seeds,Tomato seeds,seeds,🌿,,straw-hat,tomato-seeds");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "Item type 'tomato-seeds' has the ClothingArt 'straw-hat' but no ClothingSlot");
        }

        /// <summary>A garment's slot refers to the <c>ClothingSlots</c> sheet, so the build itself refuses a slot that the sheet doesn't have.</summary>
        [Test]
        public async Task AGarmentInASlotThatTheConfigDoesntHave_FailsTheBuild()
        {
            string sourcesDir = await ItemsSourcesAsync("unknown-slot-sources",
                "straw-hat,Straw hat,clothing,👒,hat,straw-hat,straw-hat");

            AssertBuildRefusesAReference(sourcesDir, "unknown item 'hat'");
        }

        /// <summary>A character wearing an item type with a clothing slot is drawn with its clothing art, so the art is required.</summary>
        [Test]
        public async Task AClothingSlotWithoutClothingArt_IsAnError()
        {
            string sourcesDir = await ItemsSourcesAsync("no-art-sources",
                "straw-hat,Straw hat,clothing,👒,head,,straw-hat");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "Item type 'straw-hat' has a ClothingSlot but no ClothingArt");
        }

        [Test]
        public async Task AGarmentWithArtThatIsNotAnArtId_IsAnError()
        {
            string sourcesDir = await ItemsSourcesAsync("bad-art-sources",
                "straw-hat,Straw hat,clothing,👒,head,clothing/Straw Hat.png,straw-hat");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "isn't an art pack id");
        }

        /// <summary>
        /// A slot's id names its layer in the art pack, so it must be written as an art pack id, and a slot needs its name and the text
        /// that the wardrobe shows when it is empty.
        /// </summary>
        [Test]
        public async Task ASlotThatIsNotAnArtIdOrHasNoTexts_IsAnError()
        {
            string sourcesDir = await SourcesWithAsync("bad-slot-sources", "ClothingSlots.csv",
                ShippedSheetWithRows("ClothingSlots.csv",
                    "top,,Plain gown",
                    "bottom,Bottom,",
                    "Hands,Hands,Bare hands"));

            ConfigArchive archive = await BuildArchiveAsync(sourcesDir);
            AssertBuildReportedAnError(archive, "The slot id 'Hands' isn't an art pack id");
            AssertBuildReportedAnError(archive, "The slot 'top' has no DisplayName");
            AssertBuildReportedAnError(archive, "The slot 'bottom' has no EmptyText");
        }

        /// <summary>
        /// A config with no slots is an error, since nothing could be worn.
        /// The test leaves the clothing out of every sheet, since a garment in a slot that the config doesn't have would fail the build
        /// before its checks run.
        /// </summary>
        [Test]
        public async Task NoSlots_IsAnError()
        {
            string[] clothing = File.ReadAllLines(Path.Combine(SourcesDir(), "Items.csv")).Skip(1).Where(line => line.Split(',')[4] != "").Select(line => line.Split(',')[0]).ToArray();
            string[] WithoutClothing(string sheetName) => File.ReadAllLines(Path.Combine(SourcesDir(), sheetName)).Where(line => !clothing.Contains(line.Split(',')[0])).ToArray();

            string sourcesDir = await SourcesWithAsync("no-slots-sources", "ClothingSlots.csv", "Id #key,DisplayName,EmptyText");
            foreach (string sheetName in new[] { "Items.csv", "StarterKit.csv", "MerchantPrices.csv" })
                await WriteSheetAsync(sourcesDir, sheetName, WithoutClothing(sheetName));

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "There are no clothing slots");
        }

        [Test]
        public async Task AStarterKitWearingAnItemTypeWithoutAClothingSlot_IsAnError()
        {
            string sourcesDir = await SourcesWithAsync("wear-seeds-sources", "StarterKit.csv",
                "Item #key,Count,Wear",
                "coin,20,",
                "carrot-seeds,5,true",
                "straw-hat,1,true");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "The starter kit wears 'carrot-seeds', which has no ClothingSlot");
        }

        [Test]
        public async Task AStarterKitWearingTwoGarmentsInOneSlot_IsAnError()
        {
            string sourcesDir = await SourcesWithAsync("wear-two-hats-sources", "StarterKit.csv",
                "Item #key,Count,Wear",
                "coin,20,",
                "straw-hat,1,true",
                "blue-cap,1,true");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "wears both 'straw-hat' and 'blue-cap' in the 'head' slot");
        }

        /// <summary>
        /// The negative control for the starter kit tests above: a kit that wears one garment per slot, and holds another garment without
        /// wearing it, builds clean.
        /// </summary>
        [Test]
        public async Task AStarterKitWearingOnePerSlot_BuildsClean()
        {
            string sourcesDir = await SourcesWithAsync("wear-one-per-slot-sources", "StarterKit.csv",
                "Item #key,Count,Wear",
                "coin,20,",
                "straw-hat,1,true",
                "blue-cap,1,",
                "rain-boots,2,true");

            Assert.That(GameConfigBuildTool.ArchiveIsClean(await BuildArchiveAsync(sourcesDir)), Is.True);
        }
    }
}
