using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of what a <see cref="WorldModel"/> tells about itself from its layout and the game config: its allotments, who is a
    /// visitor, and its capacity.
    /// </summary>
    [TestFixture]
    public class WorldModelTests
    {
        /// <summary>The map layout that the worlds here get: the config's first.</summary>
        static MapLayoutId Layout        => _gameConfig.MapLayouts.Keys.First();
        /// <summary>The number of allotments in <see cref="Layout"/>.</summary>
        static int         NumAllotments => _gameConfig.MapLayouts[Layout].AllotmentCount;
        static SharedGameConfig _gameConfig;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            ConfigArchive        staticArchive = await ConfigArchive.FromFileAsync(PlayerActionTests.StaticGameConfigPath);
            ReadOnlyMemory<byte> sharedBytes   = staticArchive.GetEntryByName("Shared.mpa").Bytes;
            _gameConfig = (SharedGameConfig)GameConfigUtil.ImportSharedConfig(ConfigArchive.FromBytes(sharedBytes));
        }

        static WorldModel CreateWorld(MapLayoutId layoutId, int playerLimitOverride = 0)
        {
            WorldModel world = new WorldModel { Name = "Fernhollow", LayoutId = layoutId, PlayerLimitOverride = playerLimitOverride };
            world.GameConfig = _gameConfig;
            return world;
        }

        static void AddCharacter(WorldModel world, EntityId playerId, string name)
            => world.Characters[playerId] = new WorldCharacter(playerId, name, CharacterRoute.StandingAt(Metaplay.Core.Math.IntVector2.Zero, MetaTime.Epoch), Facing.South, new Outfit());

        [Test]
        public void AWorld_CountsItsLayoutsAllotments_AllVacant()
        {
            WorldModel world = CreateWorld(Layout);

            Assert.That(world.Layout.Id, Is.EqualTo(Layout));
            Assert.That(world.Layout.AllotmentCount, Is.EqualTo(NumAllotments));
            Assert.That(world.AllotmentOwners.Count, Is.EqualTo(0));
            Assert.That(world.GetNumVacantAllotments(), Is.EqualTo(NumAllotments));
        }

        /// <summary>
        /// The game assumes that a world's layout is in the config, because the world's actor refuses to start a world whose layout isn't.
        /// So asking for a missing layout is an error.
        /// </summary>
        [Test]
        public void TheLayout_OfAWorldWhoseLayoutTheConfigHasnt_Throws()
        {
            WorldModel world = CreateWorld(MapLayoutId.FromString("NoSuchLayout"));

            Assert.That(() => world.Layout, Throws.TypeOf<System.Collections.Generic.KeyNotFoundException>().With.Message.Contains("NoSuchLayout"));
        }

        /// <summary>The coin type is the Global sheet's CoinItem.</summary>
        [Test]
        public void TheCoinType_IsTheCoinItem()
        {
            Assert.That(_gameConfig.CoinType, Is.SameAs(_gameConfig.Global.CoinItem.GetItem(_gameConfig)));
        }

        [Test]
        public void PlayerLimit_IsTheConfiguredOne_UnlessTheWorldHasItsOwn()
        {
            Assert.That(CreateWorld(Layout).GetPlayerLimit(), Is.EqualTo(_gameConfig.Global.MaxPlayersPerWorld));
            Assert.That(CreateWorld(Layout, playerLimitOverride: 2).GetPlayerLimit(), Is.EqualTo(2));
            Assert.That(CreateWorld(Layout, playerLimitOverride: 2).GetVisitorRoom(), Is.EqualTo(2));
        }

        [Test]
        public void EveryonePresent_IsAVisitor_WhileNobodyOwnsAnAllotment()
        {
            WorldModel world = CreateWorld(Layout);
            AddCharacter(world, EntityId.Create(EntityKindCore.Player, 1), "Alice");
            AddCharacter(world, EntityId.Create(EntityKindCore.Player, 2), "Bob");

            Assert.That(world.GetNumVisitorsPresent(), Is.EqualTo(2));
        }

        [Test]
        public void TheLayoutAndPlayerLimit_AreSaved()
        {
            WorldModel world = CreateWorld(Layout, playerLimitOverride: 3);

            WorldModel saved = MetaSerialization.CloneTagged(world, MetaSerializationFlags.Persisted, logicVersion: null, resolver: _gameConfig);

            Assert.That(saved.LayoutId, Is.EqualTo(Layout));
            Assert.That(saved.PlayerLimitOverride, Is.EqualTo(3));
        }
    }
}
