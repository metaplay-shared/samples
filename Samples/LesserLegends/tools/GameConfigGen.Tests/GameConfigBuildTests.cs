using Game.GameConfigGen;
using Metaplay.Core;
using Metaplay.Core.Config;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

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
    /// <para>
    /// Assertions about what the numbers ought to be belong here too, as the game grows: a fixture that only
    /// proves the pipeline works will not notice a price that moved by a factor of ten.
    /// </para>
    /// </summary>
    [TestFixture]
    public class GameConfigBuildTests
    {
        const string SourcesDirName      = "GameConfigSource";
        const string StaticArchivePath   = "Backend/Server/GameConfig/StaticGameConfig.mpa";
        const string ClientArchivePath   = "WebClient/wwwroot/Assets/SharedGameConfig.mpa";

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
            ConfigArchive committed = await ReadCommittedArchiveAsync(StaticArchivePath);
            ConfigArchive fresh     = await BuildArchiveAsync(SourcesDir());

            AssertMatchesTheSources(
                ImportSharedForClient(committed),
                ImportSharedForClient(fresh),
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

        [Test]
        public async Task TheBuiltConfigHoldsEverySheet()
        {
            // A sheet that builds into an empty library is as broken as one that does not build, and the
            // pipeline checks above would not notice it.
            SharedGameConfig config = await BuildAndImportClientConfigAsync();

            Assert.That(config.Heroes.Keys.Select(id => id.ToString()), Is.EquivalentTo(new[] { "thessa", "evadne" }));
            Assert.That(config.Cards.Count, Is.GreaterThanOrEqualTo(2 * config.Global.DeckSize));
            Assert.That(config.Deeds.Count, Is.GreaterThan(0));
            Assert.That(config.Enemies.Count, Is.GreaterThan(0));
            Assert.That(config.Islands.Count, Is.GreaterThan(0));
            Assert.That(config.Levels.ContainsKey(1), Is.True);
            Assert.That(config.Global.DeckSize, Is.EqualTo(7));
            Assert.That(config.Global.HandSize, Is.EqualTo(5));

            // The step notation of the Cards sheet becomes steps.
            CardInfo card = config.Cards[CardId.FromString("ic2")];
            Assert.That(card.Steps.Select(step => (step.Op, step.Amount)), Is.EqualTo(new[] { (StepOp.Move, 4), (StepOp.Draw, 1) }));
            Assert.That(card.Steps[0].Jump, Is.True);

            // An island's Rows[] and Waves[] columns become one string per row.
            IslandInfo agora = config.Islands[IslandId.FromString("agora")];
            Assert.That(agora.Rows, Is.Not.Empty);
            Assert.That(agora.Waves, Has.Count.GreaterThanOrEqualTo(config.Global.RoundCap));
            // Each wave cell becomes enemies the config has, on spawn points the map has.
            Assert.That(agora.WaveFor(1), Is.Not.Empty);
            foreach (WaveSpawn spawn in agora.WaveFor(1))
            {
                Assert.That(config.Enemies.ContainsKey(spawn.Enemy), spawn.Enemy.ToString());
                Assert.That(agora.Rows.Any(row => row.Contains(spawn.SpawnPoint)), spawn.SpawnPoint.ToString());
            }
        }

        /// <summary>A wave cell that spawns 63 enemies at once: more than a battle's figure list holds.</summary>
        const string GuardsAtC = "guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c guard@c";

        /// <summary>
        /// The negative controls of the content rules. Each takes the shipped sheets, breaks one cell, builds them,
        /// and expects the build to refuse with a message that names the problem. A rule that rejects nothing
        /// would pass the shipped sheets too, so only these show that the rules are in force.
        /// </summary>
        [TestCase("Cards.csv",   "move 3; attack 2,",                  "move 3; attak 2,",                  "unknown op 'attak'")]
        [TestCase("Cards.csv",   "Measured Force,None,1,attack 3 range 3,", "Measured Force,None,1,attack 3 range 0,", "'range' on an attack step must be at least 1")]
        [TestCase("Cards.csv",   "move 1; attack 2 targets 2,",        "move 1; attack 2 targets 0,",       "'targets' on an attack step must be at least 1")]
        [TestCase("Cards.csv",   "move 4 jump; draw 1,",               "move 4 jump; draw 1 range 2,",      "'range' does not apply to a draw step")]
        [TestCase("Deeds.csv",   "doorholds,thessa,1,",                "doorholds,thesa,1,",                "Hero 'thesa' is not in the Heroes sheet")]
        [TestCase("Deeds.csv",   "doorholds,thessa,1,",                "doorholds,thessa,11,",              "UnlockLevel 11 must be between 1 and the highest level, 10")]
        [TestCase("Levels.csv",  "6,250,2",                            "6,250,1",                           "Level 6 must have at least the Deed slots of level 5")]
        [TestCase("Levels.csv",  "10,640,2",                           "10,640,5",                          "DeedSlots 5 must be between 0 and 4")]
        [TestCase("Cards.csv",   "Long Measure,None,,",                "Long Measure,North,,",              "keeps its base card's Hero, Wind and Exhaust")]
        [TestCase("Cards.csv",   "ic3,ic3a,2,60,2,5",                  "ic3,ic3a,3,60,2,5",                 "must be one above the tier")]
        [TestCase("Global.csv",  "DeckSize,7",                         "DeckSize,11",                       "cards at level 1 but a deck needs")]
        [TestCase("Islands.csv", "boss@b",                             "boss@z",                            "names a spawn point the map does not have")]
        [TestCase("Islands.csv", "guard@c",                            "ghost@c",                           "names an enemy that is not in the Enemies sheet")]
        [TestCase("Islands.csv", "___1....eT.a",                       "___1....eT.a%",                     "unknown map character '%'")]
        [TestCase("Islands.csv", "___1....eT.a",                       "___.....eT.a",                      "exactly one start hex")]
        [TestCase("Islands.csv", "guard@c",                            GuardsAtC,                           "rounds but a battle holds at most 62")]
        [TestCase("Global.csv",  "HistoryLength,20",                   "HistoryLength,65",                  "HistoryLength 65 must be between 1 and 64")]
        [TestCase("Global.csv",  "HandSize,5",                         "HandSize,11",                       "HandSize 11 must be between 1 and DeckSize")]
        [TestCase("Global.csv",  "MaxHandSize,10",                     "MaxHandSize,4",                     "MaxHandSize 4 must be at least HandSize 5")]
        [TestCase("Global.csv",  "CardsPerTurn,2",                     "CardsPerTurn,0",                    "CardsPerTurn must be at least 1")]
        [TestCase("Levels.csv",  "1,0",                                "1,5",                               "Level 1 must exist and need 0 Renown")]
        [TestCase("Levels.csv",  "3,70",                               "3,25",                              "Level 3 must need more Renown than level 2")]
        [TestCase("Levels.csv",  "3,70",                               "33,70",                             "level 3 is not there")]
        [TestCase("Global.csv",  "PointsPerLevel,1",                   "PointsPerLevel,-1",                 "PointsPerLevel must not be negative")]
        [TestCase("Enemies.csv", "45,10,,100,2",                       "45,10,,100,-2",                     "Gold must not be negative")]
        [TestCase("Enemies.csv", "guard,122,5,,1",                     "guard,122,5,,-1",                   "Rally must not be negative")]
        [TestCase("Enemies.csv", "guard,122,5,,1",                     "guard,122,5,,2",                    "Text must state the Rally amount 2")]
        [TestCase("Global.csv",  "CollisionDamage,1",                  "CollisionDamage,-1",                "CollisionDamage must not be negative")]
        public async Task ABrokenSheetFailsTheBuild(string sheet, string cell, string broken, string expected)
        {
            string sourcesDir = CopyOfTheSheets();
            try
            {
                string path = Path.Combine(sourcesDir, sheet);
                string text = File.ReadAllText(path);
                int at = text.IndexOf(cell, StringComparison.Ordinal);
                Assert.That(at, Is.GreaterThanOrEqualTo(0), $"test setup: '{cell}' is not in {sheet}");
                File.WriteAllText(path, text.Substring(0, at) + broken + text.Substring(at + cell.Length));

                List<string> errors = await BuildErrorsAsync(sourcesDir);

                Assert.That(errors, Is.Not.Empty, "the broken sheet built cleanly");
                Assert.That(errors.Any(error => error.Contains(expected, StringComparison.Ordinal)), Is.True,
                    $"no error mentioned '{expected}'. Reported:\n{string.Join("\n", errors)}");
            }
            finally
            {
                Directory.Delete(sourcesDir, recursive: true);
            }
        }

        #region Helpers

        /// <summary>A temporary copy of the shipped sheets that a test may edit.</summary>
        static string CopyOfTheSheets()
        {
            string copy = Directory.CreateTempSubdirectory("gameconfig-sheets-").FullName;
            foreach (string file in Directory.GetFiles(SourcesDir(), "*.csv"))
                File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
            return copy;
        }

        /// <summary>
        /// The error-level messages of a build: from the report of a build that threw, or from the report inside
        /// the archive of a build that finished.
        /// </summary>
        static async Task<List<string>> BuildErrorsAsync(string sourcesDir)
        {
            GameConfigBuildReport report;
            try
            {
                ConfigArchive archive = await BuildArchiveAsync(sourcesDir, printFailure: false);
                report = GameConfigMetaData.FromArchive(archive)?.BuildReport;
            }
            catch (GameConfigBuildFailed failed)
            {
                report = failed.BuildReport;
            }

            List<string> errors = new List<string>();
            if (report == null)
                return errors;
            foreach (GameConfigBuildMessage message in report.BuildMessages)
            {
                if (message.Level >= GameConfigLogLevel.Error)
                    errors.Add($"{message.Message} {message.Exception}");
            }
            foreach (GameConfigValidationMessage message in report.ValidationMessages ?? Array.Empty<GameConfigValidationMessage>())
            {
                if (message.MessageLevel >= GameConfigLogLevel.Error)
                    errors.Add($"{message.SheetName} '{message.ConfigKey}': {message.Message}");
            }
            return errors;
        }

        /// <summary>
        /// The real config build over a directory of sheets, through the same <c>tools/GameConfigGen</c> code
        /// that writes the archives, so what this fixture reads is what a build writes.
        /// </summary>
        static async Task<ConfigArchive> BuildArchiveAsync(string sourcesDir, bool printFailure = true)
        {
            // With a default source configured, the SDK reads every declared entry from the file of the same name,
            // and a missing one fails the build from inside that entry's own build step, which surfaces as a stack
            // trace rather than as a build message. Adding an entry and forgetting its sheet is the ordinary way
            // into that, so it is checked first and said in one line.
            Assert.That(GameConfigBuildTool.AllEntriesHaveASheet(sourcesDir), Is.True, "a declared config entry has no CSV file");

            try
            {
                return await GameConfigBuildTool.BuildFullArchiveAsync(sourcesDir);
            }
            catch (GameConfigBuildFailed failed)
            {
                // GameConfigBuildFailed carries no message of its own, so an uncaught one fails the suite with
                // nothing but a stack trace. The report is what names the sheet, row and column.
                if (printFailure)
                    failed.BuildReport?.PrintToConsole();
                throw;
            }
        }

        static async Task<SharedGameConfig> BuildAndImportClientConfigAsync()
            => ImportSharedForClient(await BuildArchiveAsync(SourcesDir()));

        static async Task<SharedGameConfig> ImportCommittedArchiveAsync(string relativePath)
            => ImportSharedForClient(await ReadCommittedArchiveAsync(relativePath));

        static async Task<ConfigArchive> ReadCommittedArchiveAsync(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath);
            Assert.That(File.Exists(path), Is.True, $"{relativePath} is missing");
            return await ConfigArchive.FromFileAsync(path);
        }

        /// <summary>
        /// The shared half of an archive, taken the way a live server takes the one it hands out. Accepts a full
        /// archive or a shared one on its own.
        /// <para>
        /// Going through <c>GetSharedArchiveFromFullArchiveForClient</c> rather than unwrapping the raw
        /// <c>Shared.mpa</c> entry matters: the client's half has <c>[ServerOnly]</c> members stripped, and both
        /// sides of every comparison here are filtered the same way. Unwrapping raw on one side would fail on
        /// the first server-only value anybody adds.
        /// </para>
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
        /// Every entry of a committed archive, item by item, against a fresh build of the CSV sources.
        /// <para>
        /// The comparison is the whole printed item rather than a chosen list of fields, which is what makes it
        /// total: a value that moved in a sheet and not in the archive is caught wherever it lives, including
        /// in the fields nobody thought to assert on. What it cannot say is whether the numbers are the right
        /// ones. Note that the archives are not compared as bytes — every build stamps its own timestamp and
        /// version hash, so identical content produces different files.
        /// </para>
        /// <para>
        /// Two blind spots are worth knowing about, both inherited from <see cref="PrettyPrint"/>: a member
        /// hidden from printing (<c>[IgnoreDataMember]</c>, <c>[PrettyPrint(PrettyPrintFlag.Hide)]</c>,
        /// <c>[Sensitive]</c>) is not compared, and a <c>byte[]</c> is rendered as its length rather than its
        /// contents. A config item carrying either needs an assertion of its own.
        /// </para>
        /// </summary>
        static void AssertMatchesTheSources(IGameConfig committed, IGameConfig fresh, Type configType, string what)
        {
            GameConfigTypeInfo typeInfo = GameConfigRepository.Instance.GetGameConfigTypeInfo(configType);

            Assert.Multiple(() =>
            {
                foreach ((string entryName, GameConfigEntryInfo entryInfo) in typeInfo.Entries)
                {
                    Assert.That(
                        Describe(entryInfo.GetEntry(committed)),
                        Is.EqualTo(Describe(entryInfo.GetEntry(fresh))),
                        $"{what}: {entryName} is not what the sheets in {SourcesDirName} build. Run: dotnet run --project tools/GameConfigGen");
                }
            });
        }

        /// <summary>One config entry as comparable text: every item it holds, printed in full.</summary>
        static string Describe(IGameConfigEntry entry)
        {
            if (entry is not IGameConfigLibrary library)
                return PrettyPrint.Verbose(entry).ToString();

            return string.Join("\n", library.EnumerateAll().Select(item => $"{item.Key}: {PrettyPrint.Verbose(item.Value)}"));
        }

        static string SourcesDir() => Path.Combine(RepoRoot(), SourcesDirName);

        /// <summary>
        /// The repo root, found by walking up from the test working directory. <c>TestHelper.SetupForTests()</c>
        /// makes that the test project's own directory, so nothing here depends on how deep it sits.
        /// </summary>
        static string RepoRoot()
        {
            string root = GameConfigBuildTool.TryFindRepoRoot();
            Assert.That(root, Is.Not.Null, "could not find the repo root above the test working directory");
            return root;
        }

        #endregion // Helpers
    }
}
