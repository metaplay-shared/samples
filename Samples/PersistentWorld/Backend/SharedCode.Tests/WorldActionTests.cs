using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests that run <see cref="WorldAction"/>s on a <see cref="WorldModel"/> without a server: players arriving in a world and
    /// leaving it, client actions from a player who isn't there, and what of that is saved and sent to clients.
    /// </summary>
    [TestFixture]
    public class WorldActionTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 2);

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        static WorldModel CreateWorldModel()
        {
            WorldModel world = new WorldModel { Name = "Test world", LayoutId = TestModels.ShippedLayoutId };
            world.GameConfig = TestModels.Config;
            return world;
        }

        [Test]
        public void NewWorld_HasNobodyPresent()
        {
            WorldModel world = CreateWorldModel();

            Assert.That(world.Characters, Is.Empty);
        }

        [Test]
        public void PlayerArrived_AddsTheirCharacterWithTheirName()
        {
            WorldModel world = CreateWorldModel();

            MetaActionResult result = TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));

            Assert.That(result, Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Characters[Alice].DisplayName, Is.EqualTo("Alice"));
            Assert.That(world.Characters[Alice].PlayerId, Is.EqualTo(Alice));
        }

        [Test]
        public void PlayerArrived_WhileTheirCharacterIsHere_IsRefused_AndChangesNothing()
        {
            WorldModel world = CreateWorldModel();
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));

            MetaActionResult result = TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice Renamed", new Outfit()));

            Assert.That(result, Is.EqualTo(ActionResults.PlayerAlreadyInWorld));
            Assert.That(world.Characters.Count, Is.EqualTo(1));
            Assert.That(world.Characters[Alice].DisplayName, Is.EqualTo("Alice"));
        }

        [Test]
        public void PlayerArrived_RefusesAnIdThatIsNotAPlayer()
        {
            WorldModel world   = CreateWorldModel();
            EntityId   worldId = EntityId.Create(EntityKindGame.World, 1);

            MetaActionResult result = TestModels.Execute(world, new WorldPlayerArrived(worldId, "Not a player", new Outfit()));

            Assert.That(result, Is.EqualTo(ActionResults.InvalidPlayerId));
            Assert.That(world.Characters, Is.Empty);
        }

        [Test]
        public void PlayerLeft_RemovesOnlyThatPlayer()
        {
            WorldModel world = CreateWorldModel();
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            TestModels.Execute(world, new WorldPlayerArrived(Bob, "Bob", new Outfit()));

            MetaActionResult result = TestModels.Execute(world, new WorldPlayerLeft(Alice));

            Assert.That(result, Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Characters.ContainsKey(Alice), Is.False);
            Assert.That(world.Characters[Bob].DisplayName, Is.EqualTo("Bob"));
        }

        [Test]
        public void PlayerLeft_ForAPlayerNotPresent_ChangesNothing()
        {
            WorldModel world = CreateWorldModel();
            TestModels.Execute(world, new WorldPlayerArrived(Bob, "Bob", new Outfit()));

            MetaActionResult result = TestModels.Execute(world, new WorldPlayerLeft(Alice));

            Assert.That(result, Is.EqualTo(ActionResults.PlayerNotInWorld));
            Assert.That(world.Characters.Count, Is.EqualTo(1));
        }

        /// <summary>
        /// Every client action is refused when its sender's character isn't in the world, and it changes nothing
        /// (<see cref="WorldClientAction"/>).
        /// The server's validation accepts the action, so that the refusal comes from the execution.
        /// Each action type is made with its parameterless constructor, with its members left empty, because the refusal comes before the
        /// action's own checks.
        /// </summary>
        [Test]
        public void EveryClientAction_FromASenderWithNoCharacterHere_IsRefused_AndChangesNothing()
        {
            WorldModel world = CreateWorldModel();
            TestModels.Execute(world, new WorldPlayerArrived(Bob, "Bob", new Outfit()));
            byte[] before = TestModels.Checksummed(world);

            List<Type> actionTypes = typeof(WorldClientAction).Assembly.GetTypes()
                .Where(type => type.IsSubclassOf(typeof(WorldClientAction)) && !type.IsAbstract)
                .ToList();
            Assert.That(actionTypes, Does.Contain(typeof(WorldMoveCharacter)).And.Contain(typeof(WorldConfirmTrade)));

            foreach (Type actionType in actionTypes)
            {
                WorldClientAction action = (WorldClientAction)Activator.CreateInstance(actionType, nonPublic: true);
                Assert.That(action.ValidateOnServer(world, Alice), Is.True, actionType.Name);
                Assert.That(TestModels.Execute(world, action), Is.EqualTo(ActionResults.PlayerNotInWorld), actionType.Name);
            }
            Assert.That(TestModels.Checksummed(world), Is.EqualTo(before));
        }

        [Test]
        public void SavedWorld_KeepsItsNameButNotWhoWasPresent()
        {
            WorldModel world = CreateWorldModel();
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));

            byte[]     saved    = MetaSerialization.SerializeTagged(world, MetaSerializationFlags.Persisted, logicVersion: null);
            WorldModel restored = MetaSerialization.DeserializeTagged<WorldModel>(saved, MetaSerializationFlags.Persisted, resolver: null, logicVersion: null);

            Assert.That(restored.Name, Is.EqualTo("Test world"));
            Assert.That(restored.Characters, Is.Empty);
        }

        [Test]
        public void WorldSentToClients_IncludesWhoIsPresent()
        {
            WorldModel world = CreateWorldModel();
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));

            byte[]     sent     = MetaSerialization.SerializeTagged(world, MetaSerializationFlags.SendOverNetwork, logicVersion: null);
            WorldModel received = MetaSerialization.DeserializeTagged<WorldModel>(sent, MetaSerializationFlags.SendOverNetwork, resolver: null, logicVersion: null);

            Assert.That(received.Characters[Alice].DisplayName, Is.EqualTo("Alice"));
        }
    }
}
