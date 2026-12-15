using Game.Server.Custody;
using Game.Server.World;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.Sharding;
using Metaplay.Core;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using NUnit.Framework;
using System;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests which failed custody deliveries are final, because the receiver doesn't exist (<see cref="CustodyAskErrors.IsNoSuchReceiver"/>).
    /// </summary>
    [TestFixture]
    public class CustodyAskErrorsTests
    {
        [Test]
        public void OnlyAReceiverWithNoRowOrNeverSetUp_IsFinal()
        {
            EntityId                          world = EntityId.Create(EntityKindGame.World, 7);
            EntityShard.EntityNotCreatedError noRow = new EntityShard.EntityNotCreatedError(world, new PersistedEntityDatabaseEntryMissingException(world, typeof(PersistedWorld), "Worlds"));

            Assert.That(CustodyAskErrors.IsNoSuchReceiver(noRow), Is.True, "no database row");
            Assert.That(CustodyAskErrors.IsNoSuchReceiver(new AggregateException(noRow)), Is.True);
            Assert.That(CustodyAskErrors.IsNoSuchReceiver(new InternalEntityAskNotSetUpRefusal()), Is.True, "never set up");
            Assert.That(CustodyAskErrors.IsNoSuchReceiver(new AggregateException(new InternalEntityAskNotSetUpRefusal())), Is.True);
            Assert.That(CustodyAskErrors.IsNoSuchReceiver(new TimeoutException()), Is.False, "the delivery may have been applied before the timeout");
        }
    }
}
