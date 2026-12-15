using Game.GameConfigGen;
using Metaplay.Core;
using Metaplay.Core.Config;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the E2E suite's variant of the config: the shipped sheets, with the overrides in <c>GameConfigSource/E2EOverrides/</c>
    /// applied (<see cref="ConfigOverrides"/>).
    /// The E2E harness builds this variant, and boots its server from it (<c>e2e.toml</c>).
    /// The committed archives stay the shipped sheets' own, as <see cref="TheCommittedServerArchiveMatchesTheSheets"/> and
    /// <see cref="TheCommittedClientArchiveMatchesTheSheets"/> check.
    /// </summary>
    public partial class GameConfigBuildTests
    {
        const string E2EOverridesDirName = "GameConfigSource/E2EOverrides";

        [Test]
        public async Task TheE2EOverrides_BuildIntoACleanArchive_WithTheirValues()
        {
            string merged = MergedE2ESources("e2e-sources");
            ConfigArchive archive = await BuildArchiveAsync(merged);
            Assert.That(GameConfigBuildTool.ArchiveIsClean(archive), Is.True, "the E2E variant carries an error-level build message");

            // The variant holds the values that the overrides give, member by member and crop by crop.
            // Each cell is compared as the config parser reads it, so that a duration such as 0.25s matches its value.
            SharedGameConfig config = ImportSharedForClient(archive);
            foreach (List<string> row in OverrideRows("Global.csv"))
            {
                FieldInfo field = typeof(GlobalConfig).GetField(row[0])!;
                Assert.That(field.GetValue(config.Global), Is.EqualTo(ParseCell(field.FieldType, row[1])), row[0]);
            }
            foreach (List<string> row in OverrideRows("Crops.csv"))
                Assert.That(config.Crops[ItemTypeId.FromString(row[0])].GrowTime, Is.EqualTo(ParseCell(typeof(MetaDuration), row[1])), row[0]);
        }

        /// <summary>Returns a sheet's cell read as a value of <paramref name="type"/>, as the config build reads it.</summary>
        static object ParseCell(Type type, string cell)
        {
            ConfigLexer lexer = new ConfigLexer(cell);
            Assert.That(ConfigParser.Instance.TryParse(type, lexer, out object value), Is.True, $"the config parser reads a {type.Name}");
            Assert.That(lexer.IsAtEnd, Is.True, $"the config parser reads all of '{cell}'");
            return value;
        }

        /// <summary>
        /// The variant differs from the shipped sheets only in the cells that the overrides name.
        /// Every sheet without overrides is the same file, byte for byte, and every other cell of an overridden sheet has the same value.
        /// </summary>
        [Test]
        public void TheE2EOverrides_ChangeOnlyTheCellsTheyName()
        {
            string merged = MergedE2ESources("e2e-sources-diff");
            HashSet<string> overridden = Directory.GetFiles(E2EOverridesDir(), "*.csv").Select(Path.GetFileName).ToHashSet();
            Assert.That(overridden, Is.Not.Empty);

            foreach (string sheet in Directory.GetFiles(SourcesDir(), "*.csv"))
            {
                string name = Path.GetFileName(sheet);
                if (!overridden.Contains(name))
                {
                    Assert.That(File.ReadAllBytes(Path.Combine(merged, name)), Is.EqualTo(File.ReadAllBytes(sheet)), name);
                    continue;
                }

                List<List<string>> original = ConfigOverrides.Csv.Parse(File.ReadAllText(sheet));
                List<List<string>> variant  = ConfigOverrides.Csv.Parse(File.ReadAllText(Path.Combine(merged, name)));
                List<List<string>> changes  = ConfigOverrides.Csv.Parse(File.ReadAllText(Path.Combine(E2EOverridesDir(), name)));
                HashSet<(string, string)> named = changes.Skip(1).SelectMany(row => changes[0].Skip(1).Select(column => (row[0], column))).ToHashSet();

                Assert.That(variant.Count, Is.EqualTo(original.Count), name);
                for (int rowIndex = 0; rowIndex < original.Count; rowIndex++)
                {
                    for (int column = 0; column < original[rowIndex].Count; column++)
                    {
                        if (rowIndex > 0 && named.Contains((original[rowIndex][0], original[0][column])))
                            continue;
                        Assert.That(variant[rowIndex][column], Is.EqualTo(original[rowIndex][column]), $"{name}, row {rowIndex}, column {original[0][column]}");
                    }
                }
            }
        }

        [TestCase("Global.csv", "Member,Value", "NoSuchMember,1", "a row 'NoSuchMember'")]
        [TestCase("Crops.csv", "Seed #key,GrowSeconds", "carrot-seeds,1s", "a column 'GrowSeconds'")]
        [TestCase("Crops.csv", "Seed,GrowTime", "carrot-seeds,1s", "must start with its key column 'Seed #key'")]
        [TestCase("NoSuchSheet.csv", "Id #key,Value", "x,1", "doesn't have")]
        public void AnOverride_TheSheetsCantTake_IsRefused(string sheetName, string header, string row, string messagePart)
        {
            string overridesDir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "bad-overrides-" + Path.GetFileNameWithoutExtension(sheetName) + "-" + header.GetHashCode().ToString("x"));
            Directory.CreateDirectory(overridesDir);
            File.WriteAllText(Path.Combine(overridesDir, sheetName), header + "\n" + row + "\n");

            InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() =>
                ConfigOverrides.Apply(SourcesDir(), overridesDir, overridesDir + "-merged"));
            Assert.That(refused.Message, Does.Contain(messagePart));
        }

        [Test]
        public void TheSheetsCsv_ReadsBackWhatItWrites_QuotesAndLineBreaksIncluded()
        {
            List<List<string>> rows = new List<List<string>>
            {
                new List<string> { "Id #key", "Text" },
                new List<string> { "a", "plain" },
                new List<string> { "b", "with, a comma and \"quotes\"" },
                new List<string> { "c", "two\nlines" },
                new List<string> { "d", "" },
            };
            Assert.That(ConfigOverrides.Csv.Parse(ConfigOverrides.Csv.Write(rows)), Is.EqualTo(rows));

            // Every shipped sheet survives a round trip through parsing and writing, which the variant's untouched cells rely on.
            foreach (string sheet in Directory.GetFiles(SourcesDir(), "*.csv"))
            {
                List<List<string>> parsed = ConfigOverrides.Csv.Parse(File.ReadAllText(sheet));
                Assert.That(ConfigOverrides.Csv.Parse(ConfigOverrides.Csv.Write(parsed)), Is.EqualTo(parsed), Path.GetFileName(sheet));
            }
        }

        static string E2EOverridesDir() => Path.Combine(RepoRoot(), E2EOverridesDirName);

        static string MergedE2ESources(string dirName)
        {
            string merged = Path.Combine(TestContext.CurrentContext.WorkDirectory, dirName);
            if (Directory.Exists(merged))
                Directory.Delete(merged, recursive: true);
            ConfigOverrides.Apply(SourcesDir(), E2EOverridesDir(), merged);
            return merged;
        }

        static IEnumerable<List<string>> OverrideRows(string sheetName)
        {
            string path = Path.Combine(E2EOverridesDir(), sheetName);
            return File.Exists(path) ? ConfigOverrides.Csv.Parse(File.ReadAllText(path)).Skip(1) : Enumerable.Empty<List<string>>();
        }
    }
}
