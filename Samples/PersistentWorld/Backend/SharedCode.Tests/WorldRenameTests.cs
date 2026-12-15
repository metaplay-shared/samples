using Metaplay.Core;
using Metaplay.Core.Model;
using NUnit.Framework;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of <see cref="WorldRename"/>, the action with which an operator renames a world from the LiveOps Dashboard.
    /// The action runs on the server's copy of the world and on the copy of every client in it, so the tests run it on each and compare
    /// the copies' checksums.
    /// The admin API's own checks of a new name, which are those of a new world's name, are tested in
    /// <see cref="WorldNameGeneratorTests"/>, and end to end in <c>WorldRenameAdminApiTests</c>.
    /// </summary>
    [TestFixture]
    public class WorldRenameTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        [Test]
        public void TheRename_ChangesTheName_TheSameWayOnTheServerAndOnClients()
        {
            // Alice is in the world, with her belongings in custody there, so that her client's copy also has her private state.
            WorldModel server = TestModels.CreateWorld();
            TestModels.Execute(server, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            TestModels.PutInCustody(server, Alice, (TestModels.Seed, 3));
            WorldModel alices = TestModels.OwnerCopyOf(server, Alice);
            WorldModel others = TestModels.ClientCopyOf(server);

            WorldRename rename = new WorldRename("Mossvale");
            Assert.That(TestModels.Execute(server, rename), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(alices, TestModels.AsSent(rename)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(others, TestModels.AsSent(rename)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(server.Name, Is.EqualTo("Mossvale"));
            Assert.That(alices.Name, Is.EqualTo("Mossvale"));
            Assert.That(others.Name, Is.EqualTo("Mossvale"));
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(server)));
            Assert.That(TestModels.Checksummed(others), Is.EqualTo(TestModels.Checksummed(server)));
        }

        [Test]
        public void TheNewName_IsSaved_AndAClientJoiningLaterGetsIt()
        {
            WorldModel server = TestModels.CreateWorld();
            TestModels.Execute(server, new WorldRename("Mossvale"));

            Assert.That(TestModels.RestoreWorld(TestModels.Save(server), TestModels.T0).Name, Is.EqualTo("Mossvale"));
            Assert.That(TestModels.ClientCopyOf(server).Name, Is.EqualTo("Mossvale"));
        }

        /// <summary>No name, an empty one, and one a character longer than the name column of the world's database row holds.</summary>
        static readonly string[] RefusedNames = { null, "", new string('a', WorldNameGenerator.MaxNameLength + 1) };

        /// <summary>
        /// The action refuses a name that wouldn't fit the name column of the world's database row, because a longer name would make every
        /// save of the world fail.
        /// The world's actor checks the name the same way before it issues the action (<see cref="WorldRename.CheckName"/>).
        /// </summary>
        [TestCaseSource(nameof(RefusedNames))]
        public void AnEmptyName_OrOneTooLongForTheRow_IsRefused_AndChangesNothing(string name)
        {
            WorldModel server = TestModels.CreateWorld();
            WorldModel client = TestModels.ClientCopyOf(server);
            byte[]     before = TestModels.Checksummed(server);

            Assert.That(WorldRename.CheckName(name), Is.EqualTo(ActionResults.InvalidWorldName));
            Assert.That(TestModels.Execute(server, new WorldRename(name)), Is.EqualTo(ActionResults.InvalidWorldName));
            Assert.That(TestModels.Execute(client, TestModels.AsSent(new WorldRename(name))), Is.EqualTo(ActionResults.InvalidWorldName));

            Assert.That(server.Name, Is.EqualTo("Fernhollow"));
            Assert.That(TestModels.Checksummed(server), Is.EqualTo(before));
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(before));
        }

        [Test]
        public void TheLongestNameTheRowHolds_IsTaken()
        {
            string     longest = new string('a', WorldNameGenerator.MaxNameLength);
            WorldModel server  = TestModels.CreateWorld();

            Assert.That(TestModels.Execute(server, new WorldRename(longest)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(server.Name, Is.EqualTo(longest));
        }
    }
}
