using Game.GameConfigGen;
using Metaplay.Core.Config;
using NUnit.Framework;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static System.FormattableString;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the config's item categories:
    /// <list type="bullet">
    /// <item>The build refuses an item type without a category, or in a category that the config doesn't have, and a category without
    /// a name, or with one too long for the merchant's group heading.</item>
    /// <item>It accepts a category that no item type is in, and two categories with the same name, because neither breaks the game.</item>
    /// </list>
    /// </summary>
    public partial class GameConfigBuildTests
    {
        [Test]
        public async Task AnItemTypeWithoutACategory_IsAnError()
        {
            string sourcesDir = await ItemsSourcesAsync("no-category-sources", "carrot-seeds,Carrot seeds,,🌱,,,carrot-seeds");

            AssertBuildReportedAnError(await BuildArchiveAsync(sourcesDir), "Item type 'carrot-seeds' has no Category");
        }

        /// <summary>
        /// An item type's category refers to the <c>ItemCategories</c> sheet, so the build itself refuses a category that the sheet doesn't
        /// have.
        /// </summary>
        [Test]
        public async Task AnItemTypeInACategoryThatTheConfigDoesntHave_FailsTheBuild()
        {
            string sourcesDir = await ItemsSourcesAsync("unknown-category-sources", "carrot-seeds,Carrot seeds,vegetables,🌱,,,carrot-seeds");

            AssertBuildRefusesAReference(sourcesDir, "unknown item 'vegetables'");
        }

        /// <summary>
        /// A category's name is what players see it as, so it is required, and it is the heading of the category's group at the
        /// merchant, so it can have at most <see cref="SharedGameConfig.MaxItemCategoryNameLength"/> characters.
        /// </summary>
        [Test]
        public async Task ACategoryWithoutANameOrWithOneTooLong_IsAnError()
        {
            string tooLong    = new string('a', SharedGameConfig.MaxItemCategoryNameLength + 1);
            string sourcesDir = await SourcesWithAsync("bad-category-name-sources", "ItemCategories.csv",
                ShippedSheetWithRows("ItemCategories.csv",
                    "seeds,",
                    $"tools,{tooLong}"));

            ConfigArchive archive = await BuildArchiveAsync(sourcesDir);
            AssertBuildReportedAnError(archive, "The item category 'seeds' has no DisplayName");
            AssertBuildReportedAnError(archive, Invariant($"The DisplayName of item category 'tools' is {tooLong.Length} characters; it can have at most {SharedGameConfig.MaxItemCategoryNameLength}."));
        }

        /// <summary>
        /// The build refuses only what would break the game, so a category that no item type is in, and two categories with the same name,
        /// build clean.
        /// The categories come out of the archive in the sheet's order, which is the order of the merchant's groups.
        /// </summary>
        [Test]
        public async Task AnUnusedCategory_AndTwoCategoriesWithOneName_BuildClean()
        {
            string sourcesDir = await SourcesWithAsync("unusual-category-sources", "ItemCategories.csv",
                ShippedSheetWithRows("ItemCategories.csv",
                    "tools,Seeds",
                    "decorations,Decorations"));

            ConfigArchive archive = await BuildArchiveAsync(sourcesDir);
            Assert.That(GameConfigBuildTool.ArchiveIsClean(archive), Is.True);
            SharedGameConfig config = ImportSharedForClient(archive);
            Assert.That(config.ItemCategories[ItemCategoryId.FromString("tools")].DisplayName, Is.EqualTo("Seeds"));
            Assert.That(config.Items.Values.Any(item => item.Category.GetItem(config).Id == ItemCategoryId.FromString("decorations")), Is.False);
            Assert.That(config.ItemCategories.Keys.Select(id => id.Value),
                Is.EqualTo(File.ReadAllLines(Path.Combine(SourcesDir(), "ItemCategories.csv")).Skip(1).Select(line => line.Split(',')[0]).Append("decorations")));
        }
    }
}
