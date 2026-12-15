using Metaplay.Core;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the world's capacity rule (<see cref="WorldModel.GetVisitorRoom()"/> and <see cref="WorldModel.CanAdmit"/>), the rule for
    /// who can get into a world:
    /// <list type="bullet">
    /// <item>Allotment owners always get in.</item>
    /// <item>Visitors share the room that is left: the player limit minus the number of allotments that have an owner.</item>
    /// </list>
    /// On the server, the world's actor passes the players who have a place in the world to the rule (<c>WorldAdmissions.IterateOccupants</c>).
    /// The server's tests (<c>WorldAdmissionsTests</c>) check that those places count against the capacity.
    /// </summary>
    [TestFixture]
    public class WorldCapacityTests
    {
        static EntityId Player(int n) => EntityId.Create(EntityKindCore.Player, (ulong)n);

        static IEnumerable<EntityId> Players(int from, int count) => Enumerable.Range(from, count).Select(Player);

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        /// <summary>Returns a world with a player limit of <paramref name="playerLimit"/>, where each of <paramref name="owners"/> owns an allotment.</summary>
        static WorldModel World(int playerLimit, params EntityId[] owners)
        {
            WorldModel world = TestModels.CreateWorld();
            world.PlayerLimitOverride = playerLimit;
            for (int ndx = 0; ndx < owners.Length; ndx++)
                TestModels.GiveAllotment(world, owners[ndx], TestModels.Allotment(world, ndx));
            return world;
        }

        [Test]
        public void VisitorRoom_IsTheLimitMinusOwnedAllotments_NeverBelowZero()
        {
            Assert.That(WorldModel.GetVisitorRoom(playerLimit: 50, numOwnedAllotments: 0), Is.EqualTo(50));
            Assert.That(WorldModel.GetVisitorRoom(playerLimit: 50, numOwnedAllotments: 30), Is.EqualTo(20));
            Assert.That(WorldModel.GetVisitorRoom(playerLimit: 5, numOwnedAllotments: 8), Is.EqualTo(0));
            Assert.That(World(playerLimit: 3, Player(201), Player(202)).GetVisitorRoom(), Is.EqualTo(1), "a world's own");
        }

        [Test]
        public void Visitors_GetInUpToTheVisitorRoom()
        {
            WorldModel world = World(playerLimit: 3);

            Assert.That(world.CanAdmit(Player(100), Players(1, 2)), Is.True, "two in, room for three");
            Assert.That(world.CanAdmit(Player(100), Players(1, 3)), Is.False, "three in, room for three");
        }

        [Test]
        public void OwnedAllotments_TakeRoomFromVisitors_EvenWhenTheOwnersAreAway()
        {
            // Two allotments have owners, and neither owner is in the world; still, only one place is left for visitors.
            WorldModel world = World(playerLimit: 3, Player(201), Player(202));

            Assert.That(world.CanAdmit(Player(100), new EntityId[0]), Is.True);
            Assert.That(world.CanAdmit(Player(100), Players(1, 1)), Is.False);
        }

        [Test]
        public void AnOwner_AlwaysGetsIn_EvenWhenVisitorsFillTheWorld()
        {
            EntityId   owner = Player(100);
            WorldModel world = World(playerLimit: 3, owner);

            Assert.That(world.CanAdmit(owner, Players(1, 5)), Is.True);
        }

        [Test]
        public void OwnersInTheWorld_DontUseVisitorRoom()
        {
            WorldModel world = World(playerLimit: 3, Player(1), Player(2));

            // Both owners are in the world, and the one place for visitors is still free.
            Assert.That(world.CanAdmit(Player(100), Players(1, 2)), Is.True);
            Assert.That(world.CanAdmit(Player(100), Players(1, 3)), Is.False);
        }

        [Test]
        public void APlayerComingBack_IsNotCountedAgainstThemselves()
        {
            // A reservation from the player's earlier join is still here and fills the world, but the player gets back in all the same.
            WorldModel world = World(playerLimit: 2);

            Assert.That(world.CanAdmit(Player(1), Players(1, 2)), Is.True);
        }

        [Test]
        public void APlayerWithSeveralPlaces_CountsOnce()
        {
            WorldModel world = World(playerLimit: 2);

            Assert.That(world.CanAdmit(Player(100), new[] { Player(1), Player(1), Player(1) }), Is.True);
        }

        [Test]
        public void ALimitOfZeroVisitorRoom_AdmitsOnlyOwners()
        {
            EntityId   owner = Player(1);
            WorldModel world = World(playerLimit: 2, owner, Player(2));

            Assert.That(world.CanAdmit(Player(100), new EntityId[0]), Is.False);
            Assert.That(world.CanAdmit(owner, new EntityId[0]), Is.True);
        }
    }
}
