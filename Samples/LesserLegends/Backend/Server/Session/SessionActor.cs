using Game.Logic;
using Game.Server.GuestHandover;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Message;
using Metaplay.Server;
using Metaplay.Server.Authentication;
using Metaplay.Server.PublicWebApi;
using System;
using System.Threading.Tasks;

namespace Game.Server
{
    [EntityConfig]
    public class SessionConfig : SessionConfigBase
    {
        public override Type EntityActorType => typeof(SessionActor);
    }

    public class SessionActor : SessionActorBase
    {
        protected override async Task<bool> GameTryHandleIncomingPayloadMessage(MessageRoutingRule routingRule, MetaMessage message)
        {
            if (routingRule is MessageRoutingRuleSession && message is SessionMetaRequestMessage { Payload: GuestHandoverMintRequest mint } request)
            {
                SendResponse(request.Id, await MintGuestHandoverAsync(mint));
                return true;
            }
            return await base.GameTryHandleIncomingPayloadMessage(routingRule, message);
        }

        /// <summary>Park the credential the client sent under a new handover code (docs/design/installed-web-app.md), while the handover and the public web API are on.</summary>
        Task<GuestHandoverMintResponse> MintGuestHandoverAsync(GuestHandoverMintRequest mint)
        {
            GuestHandoverOptions options = RuntimeOptionsRegistry.Instance.GetCurrent<GuestHandoverOptions>();
            // The exchange answers on the public web API, so with the API off no code could ever be exchanged.
            bool enabled = options.Enabled && RuntimeOptionsRegistry.Instance.GetCurrent<PublicWebApiOptions>().IsEnabled;
            return GuestHandovers.InDatabase().MintForSessionAsync(PlayerId, mint, enabled, options.CodeLifetime,
                async (deviceId, authToken) => (await Authenticator.AuthenticateAccountByDeviceIdAsync(_log, deviceId, authToken)).ExistingPlayerId, _log);
        }

        /// <summary>
        /// The Sea Chart's channel closes when the chart's host is lost, and the session goes on without it. Every
        /// other entity keeps the SDK's default, which ends the session.
        /// </summary>
        class SeaChartChannelManager : EntityChannelManager
        {
            public SeaChartChannelManager(IMetaLogger log, EntitySubscription actor, int channelId, ClientSlot clientSlot, bool isActiveOnClient, EntityChannelManager parentManager)
                : base(log, actor, channelId, clientSlot, isActiveOnClient, parentManager)
            {
            }

            public override Task<SubscriptionEndResolution> OnSubscriptionTerminated()
                => Task.FromResult(SubscriptionEndResolution.CloseChannel());
        }

        protected override EntityChannelManager CompleteSubscribeToAssociatedEntity(PendingAssociatedEntitySubscription subscription, bool isActiveOnClient)
        {
            if (subscription.State.ClientData.ClientSlot != ClientSlotGame.SeaChart)
                return base.CompleteSubscribeToAssociatedEntity(subscription, isActiveOnClient);
            return new SeaChartChannelManager(_log, subscription.Actor, subscription.State.ChannelId, subscription.State.ClientData.ClientSlot, isActiveOnClient, TryGetChannelForSubscription(subscription.ParentSubscription));
        }
    }
}
