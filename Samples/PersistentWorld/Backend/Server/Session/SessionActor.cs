using Game.Logic;
using Game.Server.World;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Message;
using Metaplay.Server;
using System;
using System.Threading.Tasks;

namespace Game.Server
{
    [EntityConfig]
    public class SessionConfig : SessionConfigBase
    {
        public override Type EntityActorType => typeof(SessionActor);
    }

    /// <summary>
    /// The server side of one client connection.
    /// The game adds its own channel to the world that the player is in (<see cref="WorldChannelManager"/>), which ends the session with
    /// the right reason when the world restarts onto a new game config.
    /// </summary>
    public class SessionActor : SessionActorBase
    {
        public SessionActor()
        {
        }

        /// <summary>
        /// Makes the session's channel to an entity that the session has subscribed to.
        /// The channel to a world is a <see cref="WorldChannelManager"/>; every other channel is the SDK's.
        /// </summary>
        protected override EntityChannelManager CompleteSubscribeToAssociatedEntity(PendingAssociatedEntitySubscription subscription, bool isActiveOnClient)
        {
            if (subscription.State.ClientData.ClientSlot != ClientSlotGame.World)
                return base.CompleteSubscribeToAssociatedEntity(subscription, isActiveOnClient);

            EntityChannelManager parentManager = TryGetChannelForSubscription(subscription.ParentSubscription);
            return new WorldChannelManager(_log, subscription.Actor, subscription.State.ChannelId, ClientSlotGame.World, isActiveOnClient, parentManager);
        }

        /// <summary>
        /// The session's channel to the world that the player is in.
        /// It decides what the session does when the world kicks it.
        /// <list type="bullet">
        /// <item>When the world restarts onto a newly published game config (<see cref="InternalWorldConfigRestartKick"/>), the session ends
        /// with the SDK's <see cref="SessionForceTerminateReason.GameConfigUpdated"/>.
        /// The player's client then says that the game config was updated, and waits for the player to reconnect.</item>
        /// <item>Any other kick ends the session as the SDK's channel does.</item>
        /// </list>
        /// </summary>
        sealed class WorldChannelManager : EntityChannelManager
        {
            public WorldChannelManager(IMetaLogger log, EntitySubscription actor, int channelId, ClientSlot clientSlot, bool isActiveOnClient, EntityChannelManager parentManager)
                : base(log, actor, channelId, clientSlot, isActiveOnClient, parentManager)
            {
            }

            public override Task<SubscriptionEndResolution> OnSubscriptionKicked(MetaMessage msg)
            {
                if (msg is InternalWorldConfigRestartKick)
                    return Task.FromResult(SubscriptionEndResolution.FatalError(new SessionForceTerminateReason.GameConfigUpdated()));
                return base.OnSubscriptionKicked(msg);
            }
        }
    }
}
