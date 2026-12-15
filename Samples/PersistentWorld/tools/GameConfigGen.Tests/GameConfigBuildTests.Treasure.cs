using Game.GameConfigGen;
using Metaplay.Core;
using Metaplay.Core.Config;
using NUnit.Framework;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the buried treasure's config: the hints that the layouts' treasure tiles (<c>D:</c>) name, what a treasure holds, the
    /// shovel and the dig cooldown, and that a client's config holds none of the treasure's secrets.
    /// </summary>
    public partial class GameConfigBuildTests
    {
        /// <summary>
        /// Returns the lines of the shipped sheet <paramref name="sheetName"/>, with each line that starts with <paramref name="prefix"/>
        /// replaced by <paramref name="replacement"/>.
        /// </summary>
        static string[] ShippedSheetWith(string sheetName, string prefix, string replacement)
            => File.ReadAllLines(Path.Combine(SourcesDir(), sheetName)).Select(line => line.StartsWith(prefix) ? replacement : line).ToArray();

        /// <summary>
        /// A layout's treasure tile refers to the <c>TreasureHints</c> sheet by its label, so the build itself refuses a label that the
        /// sheet doesn't have.
        /// </summary>
        [Test]
        public async Task ATreasureTileWithALabelTheHintsDontHave_FailsTheBuild()
        {
            // The shipped layouts mark tiles "rock", "pond" and "tree". With only "rock" left in the hints, the "pond" and "tree"
            // tiles name a label that the hints don't have.
            string sourcesDir = await SourcesWithAsync("unknown-hint-sources", "TreasureHints.csv",
                "Label #key,Text",
                "rock,next to a rock");
            AssertBuildRefusesAReference(sourcesDir, "MetaConfigId<TreasureHintInfo> reference to unknown item 'pond'");
        }

        [Test]
        public async Task AHintWithNoText_IsAnError()
        {
            string sourcesDir = await SourcesWithAsync("empty-hint-sources", "TreasureHints.csv", ShippedSheetWithRows("TreasureHints.csv", "pond,"));
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "has no Text");
        }

        [Test]
        public async Task TreasureContentsWithASmallestAboveTheLargest_IsAnError()
        {
            string sourcesDir = await SourcesWithAsync("bad-range-sources", "TreasureContents.csv",
                "Member,Value",
                "Entries[].Item,coin",
                "Entries[].Min,5",
                "Entries[].Max,2");
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "the smallest must be at least 1");
        }

        /// <summary>A treasure's contents refer to the <c>Items</c> sheet, so the build itself refuses an item type that the sheet doesn't have.</summary>
        [Test]
        public async Task TreasureContentsOfAnUnknownItem_FailsTheBuild()
        {
            string sourcesDir = await SourcesWithAsync("unknown-content-sources", "TreasureContents.csv",
                "Member,Value",
                "Entries[].Item,gold-bar",
                "Entries[].Min,1",
                "Entries[].Max,2");
            AssertBuildRefusesAReference(sourcesDir, "unknown item 'gold-bar'");
        }

        [Test]
        public async Task ATreasureThatHoldsNothing_IsAnError()
        {
            string sourcesDir = await SourcesWithAsync("empty-contents-sources", "TreasureContents.csv", "Member,Value");
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "A treasure holds nothing");
        }

        /// <summary>The shovel refers to the <c>Items</c> sheet, so the build itself refuses an item type that the sheet doesn't have.</summary>
        [Test]
        public async Task AShovelThatIsntAnItemType_FailsTheBuild()
        {
            string sourcesDir = await SourcesWithAsync("unknown-shovel-sources", "Global.csv", ShippedSheetWith("Global.csv", "ShovelItem,", "ShovelItem,spade"));
            AssertBuildRefusesAReference(sourcesDir, "unknown item 'spade'");
        }

        [Test]
        public async Task ADigCooldownOfZero_IsAnError()
        {
            string sourcesDir = await SourcesWithAsync("zero-cooldown-sources", "Global.csv", ShippedSheetWith("Global.csv", "TreasureDigCooldown,", "TreasureDigCooldown,0s"));
            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "TreasureDigCooldown is 0.000s; it must be from 1.000s to 1m 0.000s.");
        }

        /// <summary>
        /// The config that a client is served, and the one built into the web client, hold neither the treasure's contents nor the
        /// layouts' treasure tiles, where a treasure could be buried.
        /// The SDK strips <c>[ServerOnly]</c> config members from the served config, and <c>tools/GameConfigGen</c> writes the built-in
        /// copy the same way.
        /// The server's config has both, and the clients still get the hints, which are theirs to show.
        /// </summary>
        [Test]
        public async Task AClientsConfig_NeverHoldsTheTreasuresContents_NorWhereOneCouldBe()
        {
            SharedGameConfig server = await LoadCommittedServerConfigAsync();
            Assert.That(server.TreasureContents.Entries, Is.Not.Empty, "the server's config has them");

            ConfigArchive staticArchive = await ReadCommittedArchiveAsync(StaticArchivePath);
            (ContentHash _, byte[] served) = GameConfigUtil.GetSharedArchiveFromFullArchiveForClient(staticArchive);
            SharedGameConfig servedConfig = (SharedGameConfig)GameConfigUtil.ImportSharedConfig(ConfigArchive.FromBytes(served));
            Assert.That(servedConfig.TreasureContents.Entries, Is.Empty, "the config a server serves clients");
            foreach (MapLayoutInfo layout in servedConfig.MapLayouts.Values)
            {
                Assert.That(layout.TreasureSpots, Is.Empty, $"the served config lists no candidate tiles of {layout.Id}");
                Assert.That(server.MapLayouts[layout.Id].TreasureSpots, Is.Not.Empty, $"the server's config has {layout.Id}'s candidates");
            }

            ConfigArchive    builtIn       = await ReadCommittedArchiveAsync(ClientArchivePath);
            SharedGameConfig builtInConfig = (SharedGameConfig)GameConfigUtil.ImportSharedConfig(builtIn);
            Assert.That(builtInConfig.TreasureContents.Entries, Is.Empty, "the web client's built-in config");
            foreach (MapLayoutInfo layout in builtInConfig.MapLayouts.Values)
                Assert.That(layout.TreasureSpots, Is.Empty, $"the built-in config lists no candidate tiles of {layout.Id}");
            Assert.That(builtInConfig.TreasureHints.Count, Is.EqualTo(server.TreasureHints.Count), "the hints are the client's to show");
        }
    }
}
