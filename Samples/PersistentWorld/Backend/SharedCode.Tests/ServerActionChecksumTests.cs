using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests that each of the player's server actions is of the kind that can't cause a checksum mismatch.
    /// The SDK has two kinds:
    /// <list type="bullet">
    /// <item>An "unsynchronized" server action runs on the server right away, and on the client at whatever point of its timeline the
    /// client has reached when the action arrives.
    /// The client's ticks and actions from before that point are then checked against a server model that already has the change.
    /// So an unsynchronized action may change only state that checksums leave out (<c>[ServerOnly]</c> or <c>[NoChecksum]</c>);
    /// otherwise the player's session fails with a checksum mismatch.</item>
    /// <item>A "synchronized" server action (<see cref="PlayerSynchronizedServerAction"/>) is enqueued (<c>EnqueueServerAction</c>),
    /// and the server runs it at the point of the timeline that the client picks.</item>
    /// </list>
    /// The game has no unsynchronized server actions: the player's actor enqueues each of its server actions as a synchronized one,
    /// with or without a session.
    /// </summary>
    [TestFixture]
    public class ServerActionChecksumTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        /// <summary>
        /// None of the game's player actions is flagged for the SDK to run unsynchronized (<c>FollowerUnsynchronized</c>).
        /// The SDK's own actions are left out, because the game doesn't issue them.
        /// </summary>
        [Test]
        public void NoPlayerAction_IsRunAtOnce()
        {
            List<Type> runAtOnce = ModelActionRepository.Instance.SpecFromType.Values
                .Where(spec => typeof(PlayerActionBase).IsAssignableFrom(spec.Type)
                    && spec.Type.Assembly == typeof(PlayerModel).Assembly
                    && spec.ExecuteFlags.HasFlag(ModelActionExecuteFlags.FollowerUnsynchronized))
                .Select(spec => spec.Type)
                .ToList();
            Assert.That(runAtOnce, Is.Empty, "a player action flagged FollowerUnsynchronized may change only state left out of checksums, which a test must show");
        }

        /// <summary>
        /// Two of the custody actions that change checksummed state, acting on the world's answer to a check-in and taking a check-out,
        /// are synchronized, and each of them does change that state.
        /// </summary>
        [Test]
        public void TheCustodyActionsThatChangeWhatThePlayerHas_AreSynchronized()
        {
            Assert.That(typeof(PlayerSynchronizedServerAction).IsAssignableFrom(typeof(PlayerResolveCheckIn)), Is.True);
            Assert.That(typeof(PlayerSynchronizedServerAction).IsAssignableFrom(typeof(PlayerAcceptCheckOut)), Is.True);

            PlayerModel player = TestModels.CreatePlayer(Alice);
            TestModels.Execute(player, TestModels.CheckInTo(TestModels.CreateWorld(), Alice));
            CheckIn checkIn = player.Custody.CheckIn;
            byte[] beforeResolve = TestModels.Checksummed(player);
            TestModels.Execute(player, new PlayerResolveCheckIn(checkIn.Token, CheckInOutcome.Accepted));
            Assert.That(TestModels.Checksummed(player), Is.Not.EqualTo(beforeResolve), "resolving takes the check-in out of the player's custody");

            // The world gives the belongings back.
            CheckOut checkOut = new CheckOut(checkIn.Token, MetaSerialization.CloneTagged(checkIn.Belongings, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig));
            byte[] beforeReceive = TestModels.Checksummed(player);
            TestModels.Execute(player, new PlayerAcceptCheckOut(checkOut));
            Assert.That(TestModels.Checksummed(player), Is.Not.EqualTo(beforeReceive), "receiving brings the belongings home");
        }

        /// <summary>
        /// Each of the game's synchronized server actions has the SDK's flag for that (<c>FollowerSynchronized</c>), and no other flag.
        /// The player's actor enqueues it, with or without a session, so the SDK never runs it unsynchronized, and the client can't
        /// issue it.
        /// </summary>
        [Test]
        public void ASynchronizedServerAction_IsNeverRunAtOnce()
        {
            List<ModelActionSpec> synchronized = ModelActionRepository.Instance.SpecFromType.Values
                .Where(spec => typeof(PlayerSynchronizedServerAction).IsAssignableFrom(spec.Type))
                .ToList();
            Assert.That(synchronized.Select(spec => spec.Type), Does.Contain(typeof(PlayerResolveCheckIn)).And.Contain(typeof(PlayerAcceptCheckOut)));

            foreach (ModelActionSpec spec in synchronized)
                Assert.That(spec.ExecuteFlags, Is.EqualTo(ModelActionExecuteFlags.FollowerSynchronized), spec.Type.Name);
        }
    }
}
