using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests that execute <see cref="PlayerAction"/>s against the game-specific <see cref="PlayerModel"/>
    /// without a server, using the game config loaded from the committed archive.
    /// </summary>
    [TestFixture]
    public class PlayerActionTests
    {
        // \note Relative to SharedCode.Tests/ directory
        public const string StaticGameConfigPath = TestModels.StaticGameConfigPath;

        /// <summary> Game config loaded as fixture setup. </summary>
        static SharedGameConfig _gameConfig;

        /// <summary>
        /// Fixture setup to load the game config from disk.
        /// </summary>
        [OneTimeSetUp]
        public async Task SetUp()
        {
            _gameConfig = await LoadSharedGameConfigAsync();
        }

        #region Helpers

        /// <summary>
        /// Load the game config archive file from disk. The <see cref="SharedGameConfig"/> part of
        /// the full archive is returned.
        /// </summary>
        async Task<SharedGameConfig> LoadSharedGameConfigAsync()
        {
            // Read StaticGameConfig.mpa from disk
            ConfigArchive staticGameConfigArchive = await ConfigArchive.FromFileAsync(StaticGameConfigPath);

            // Extract SharedGameConfig.mpa from parent archive
            ReadOnlyMemory<byte> sharedGameConfigBytes = staticGameConfigArchive.GetEntryByName("Shared.mpa").Bytes;
            ConfigArchive sharedGameConfigArchive = ConfigArchive.FromBytes(sharedGameConfigBytes);

            // Create the SharedGameConfig from the bytes
            ISharedGameConfig sharedGameConfig = GameConfigUtil.ImportSharedConfig(sharedGameConfigArchive);
            return (SharedGameConfig)sharedGameConfig;
        }

        /// <summary>
        /// Create a <see cref="PlayerModel"/> to be used in the tests. This method initializes
        /// the model to its initial state.
        /// </summary>
        /// <returns>Newly created PlayerModel</returns>
        PlayerModel CreatePlayerModel()
        {
            PlayerModel playerModel = PlayerModelUtil.CreateNewPlayerModel<PlayerModel>(
                MetaTime.FromDateTime(new DateTime(2021, 5, 30, 19, 57, 17, DateTimeKind.Utc)),
                _gameConfig,
                playerId: EntityId.CreateRandom(EntityKindCore.Player),
                name: "Example name");

            // Initialize logic version to latest supported
            playerModel.LogicVersion = IntegrationRegistry.Get<IMetaplayCoreOptionsProvider>().Options.SupportedLogicVersions.MaxVersion;

            // Simulate initial login to initialize resources
            playerModel.OnInitialLogin();

            // Return the created model
            return playerModel;
        }

        /// <summary>
        /// Helper to execute a <see cref="PlayerAction"/> against the specified <see cref="PlayerModel"/>.
        /// </summary>
        /// <param name="playerModel">Model to execute the action against</param>
        /// <param name="action">Player action to execute</param>
        /// <returns>Result of the execution</returns>
        MetaActionResult ExecuteAction(PlayerModel playerModel, PlayerAction action)
        {
            MetaActionResult result = action.InvokeExecute(playerModel, commit: true);
            return result;
        }

        /// <summary>
        /// Progress the given <paramref name="playerModel"/> by <paramref name="numTicks"/> ticks.
        /// </summary>
        /// <param name="playerModel">Model to execute ticks for</param>
        /// <param name="numTicks">Number of ticks to execute</param>
        void ExecuteTicks(PlayerModel playerModel, int numTicks)
        {
            for (int ndx = 0; ndx < numTicks; ndx++)
                playerModel.Tick(NullChecksumEvaluator.Context);
        }

        #endregion // Helpers

        #region Test cases

        [Test]
        public void NewPlayer_HasTheGivenIdentity()
        {
            PlayerModel playerModel = CreatePlayerModel();

            Assert.That(playerModel.PlayerName, Is.EqualTo("Example name"));
            Assert.That(playerModel.PlayerId.IsOfKind(EntityKindCore.Player), Is.True);
        }

        [Test]
        public void NewPlayer_CanBeTicked()
        {
            PlayerModel playerModel = CreatePlayerModel();
            long        ticksBefore = playerModel.CurrentTick;

            ExecuteTicks(playerModel, PlayerModel.TicksPerSecond);

            Assert.That(playerModel.CurrentTick, Is.EqualTo(ticksBefore + PlayerModel.TicksPerSecond));
        }

        [Test]
        public void JoinWorld_AsksTheServerToJoinThatWorld()
        {
            PlayerModel             playerModel = CreatePlayerModel();
            RecordingServerListener listener    = new RecordingServerListener();
            playerModel.ServerListener = listener;
            EntityId worldId = EntityId.Create(EntityKindGame.World, 42);

            MetaActionResult result = ExecuteAction(playerModel, new PlayerJoinWorld(worldId));

            Assert.That(result, Is.EqualTo(MetaActionResult.Success));
            Assert.That(listener.JoinedWorlds, Is.EqualTo(new[] { worldId }));
        }

        [Test]
        public void JoinWorld_RefusesAnIdThatIsNotAWorld()
        {
            PlayerModel             playerModel = CreatePlayerModel();
            RecordingServerListener listener    = new RecordingServerListener();
            playerModel.ServerListener = listener;

            MetaActionResult result = ExecuteAction(playerModel, new PlayerJoinWorld(playerModel.PlayerId));

            Assert.That(result, Is.EqualTo(ActionResults.InvalidWorldId));
            Assert.That(listener.JoinedWorlds, Is.Empty);
        }

        [Test]
        public void CreateAndLeaveWorld_AskTheServer()
        {
            PlayerModel             playerModel = CreatePlayerModel();
            RecordingServerListener listener    = new RecordingServerListener();
            playerModel.ServerListener = listener;

            ExecuteAction(playerModel, new PlayerCreateWorld(playerLimitOverride: 0));
            ExecuteAction(playerModel, new PlayerLeaveWorld());

            Assert.That(listener.CreatedWithLimits, Is.EqualTo(new[] { 0 }));
            Assert.That(listener.NumLeaves, Is.EqualTo(1));
        }

        /// <summary>
        /// The world list is asked for with an action that changes nothing in the model.
        /// The player's actor builds the list, and sends it to the client.
        /// </summary>
        [Test]
        public void AskingForTheWorldList_AsksTheServer_AndChangesNothingInTheModel()
        {
            PlayerModel             playerModel = CreatePlayerModel();
            RecordingServerListener listener    = new RecordingServerListener();
            playerModel.ServerListener = listener;
            byte[] before = MetaSerialization.SerializeTagged(playerModel, MetaSerializationFlags.ComputeChecksum, logicVersion: playerModel.LogicVersion);

            Assert.That(ExecuteAction(playerModel, new PlayerRequestWorldList()), Is.EqualTo(MetaActionResult.Success));

            Assert.That(listener.NumWorldListAsks, Is.EqualTo(1));
            Assert.That(MetaSerialization.SerializeTagged(playerModel, MetaSerializationFlags.ComputeChecksum, logicVersion: playerModel.LogicVersion), Is.EqualTo(before));
        }

        [Test]
        public void CreateWorld_PassesAPlayerLimitOn_AndRefusesANegativeOne()
        {
            PlayerModel             playerModel = CreatePlayerModel();
            RecordingServerListener listener    = new RecordingServerListener();
            playerModel.ServerListener = listener;

            Assert.That(ExecuteAction(playerModel, new PlayerCreateWorld(playerLimitOverride: 2)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(ExecuteAction(playerModel, new PlayerCreateWorld(playerLimitOverride: -1)), Is.EqualTo(ActionResults.InvalidPlayerLimit));

            Assert.That(listener.CreatedWithLimits, Is.EqualTo(new[] { 2 }));
        }

        [Test]
        public void DevelopmentActions_AreAllowedByTheEnvironmentOrForDevelopers()
        {
            PlayerModel playerModel = CreatePlayerModel();
            Assert.That(playerModel.CanRunDevelopmentActions, Is.False, "neither");

            playerModel.DevelopmentFeaturesEnabled = true;
            Assert.That(playerModel.CanRunDevelopmentActions, Is.True, "development environment");

            playerModel.DevelopmentFeaturesEnabled = false;
            playerModel.IsDeveloper                = true;
            Assert.That(playerModel.CanRunDevelopmentActions, Is.True, "developer player");
        }

        [Test]
        public void DevelopmentFeaturesFlag_IsSentToTheClientButNotSaved()
        {
            PlayerModel playerModel = CreatePlayerModel();
            playerModel.DevelopmentFeaturesEnabled = true;

            PlayerModel saved = MetaSerialization.CloneTagged(playerModel, MetaSerializationFlags.Persisted, logicVersion: playerModel.LogicVersion, resolver: _gameConfig);
            PlayerModel sent  = MetaSerialization.CloneTagged(playerModel, MetaSerializationFlags.SendOverNetwork, logicVersion: playerModel.LogicVersion, resolver: _gameConfig);

            Assert.That(saved.DevelopmentFeaturesEnabled, Is.False);
            Assert.That(sent.DevelopmentFeaturesEnabled, Is.True);
        }

        #endregion // Test cases

        /// <summary>A server listener that records what the actions asked of it.</summary>
        class RecordingServerListener : IPlayerModelServerListener
        {
            public List<int>      CreatedWithLimits = new List<int>();
            public int            NumLeaves;
            public int            NumWorldListAsks;
            public List<EntityId> JoinedWorlds = new List<EntityId>();

            public void CreateWorld(int playerLimitOverride) => CreatedWithLimits.Add(playerLimitOverride);
            public void JoinWorld(EntityId worldId) => JoinedWorlds.Add(worldId);
            public void LeaveWorld() => NumLeaves++;
            public void SendWorldList() => NumWorldListAsks++;
        }
    }
}
