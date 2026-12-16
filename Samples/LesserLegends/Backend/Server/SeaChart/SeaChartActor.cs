using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Cloud.Sharding;
using Metaplay.Core;
using Metaplay.Server.MultiplayerEntity;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using Metaplay.Server;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.Server.SeaChart
{
    [EntityConfig]
    public class SeaChartEntityConfig : EphemeralEntityConfig
    {
        public override EntityKind        EntityKind           => EntityKindGame.SeaChart;
        public override Type              EntityActorType      => typeof(SeaChartActor);
        public override NodeSetPlacement  NodeSetPlacement     => NodeSetPlacement.Service;
        public override IShardingStrategy ShardingStrategy     => ShardingStrategies.CreateSingletonService();
        public override TimeSpan          ShardShutdownTimeout => TimeSpan.FromSeconds(30);
    }

    /// <summary>
    /// The host of the Sea Chart: one multiplayer entity that every online session subscribes to. Player accounts
    /// and battles cast their reports here when what they show changes. The host gathers them and, at most once
    /// per <see cref="SeaChartOptions.FlushInterval"/>, applies what changed as one action, which the SDK sends to
    /// every subscriber. A ship leaves the chart when its player's session does, or while the session's
    /// client is away.
    /// <para>
    /// The chart is in memory only and keeps nothing a report cannot bring back. If the host is lost, each session
    /// loses the chart and plays on without it, and a new host starts empty: each battle is back with its next
    /// report, and each ship when its player's next session starts.
    /// </para>
    /// <para>
    /// The host runs with the game config that was active when it started. After a new config is published, it
    /// restarts onto that config (<see cref="RestartOnNewGameConfig"/>), so that a new session does not also download
    /// the old config for the chart. The sessions that held the old host go on without the chart, as when the host is
    /// lost, and their players' next sessions hold the new one.
    /// </para>
    /// <para>
    /// This single host is a known bottleneck: see "The scalability limit" in docs/design/sea-chart.md.
    /// </para>
    /// </summary>
    public sealed class SeaChartActor : EphemeralMultiplayerEntityActorBase<SeaChartModel, SeaChartApplyChanges>
    {
        public static EntityId EntityId { get; } = EntityId.Create(EntityKindGame.SeaChart, 0);

        protected override AutoShutdownPolicy ShutdownPolicy => AutoShutdownPolicy.ShutdownNever();

        protected override string LogChannelName => "seachart";

        static SeaChartOptions Options => RuntimeOptionsRegistry.Instance.GetCurrent<SeaChartOptions>();

        // The model's tick only removes what has run its course, so an idle chart sends its clock rarely.
        protected override TickRateSetting TickRate => new TickRateSetting(whenNoClientsConnected: Options.IdleTickInterval, withClientsConnected: Options.IdleTickInterval);

        readonly SeaChartPending   _pending   = new SeaChartPending();
        readonly SeaChartLastShips _lastShips = new SeaChartLastShips();
        bool                       _flushArmed;
        // The players whose client's connection closed and has not come back, each with the number of that loss.
        readonly Dictionary<EntityId, long> _clientLost = new Dictionary<EntityId, long>();
        long                                _lastClientLoss;

        protected override async Task Initialize()
        {
            await base.Initialize();
            // Nothing creates the chart: it sets itself up when its service starts.
            await SetUpEntity(new SeaChartSetupParams());
        }

        protected override Task SetUpModelAsync(SeaChartModel model, IMultiplayerEntitySetupParams setupParams) => Task.CompletedTask;

        /// <summary>Only the host writes the chart. A client that sends an action is refused.</summary>
        protected override bool ValidateClientOriginatingAction(ClientPeerState client, SeaChartApplyChanges action) => false;

        protected override Task<InternalEntitySubscribeResponseBase> OnClientSessionStart(EntityId sessionId, EntityId playerId, InternalEntitySubscribeRequestBase requestBase, List<AssociatedEntityRefBase> associatedEntities)
        {
            // The player's newest report goes back on the chart: the end of the player's previous session may have
            // reached the chart after it, and taken the ship away.
            _clientLost.Remove(playerId);
            _lastShips.SetAway(playerId, false);
            ChartShip lastShip = _lastShips.ShipOf(playerId);
            if (lastShip != null)
                _pending.ReportShip(lastShip);

            // Bring the clock up to now and apply what is gathered before the snapshot is taken, so the arriving
            // client starts from the current time and finds its own ship on the chart.
            UpdateTicksAndFlush();
            Flush();
            return base.OnClientSessionStart(sessionId, playerId, requestBase, associatedEntities);
        }

        protected override void OnParticipantSessionEnded(EntitySubscriber session)
        {
            ClientPeerState peer = TryGetClientPeer(session);
            if (peer == null || HasSession(peer.PlayerId, except: session))
                return;
            _clientLost.Remove(peer.PlayerId);
            _lastShips.SetAway(peer.PlayerId, false);
            _pending.ShipGone(peer.PlayerId);
            ArmFlush();
            // The player's newest report is kept a while, for a next session whose report arrived before this end.
            RemoveShipWithoutSession(peer.PlayerId, _lastShips.NumberOf(peer.PlayerId));
        }

        /// <summary>Whether a session of the player, other than <paramref name="except"/>, holds the chart.</summary>
        bool HasSession(EntityId playerId, EntitySubscriber except = null)
        {
            foreach (EntitySubscriber subscriber in _subscribers.Values)
            {
                if (subscriber == except)
                    continue;
                ClientPeerState peer = TryGetClientPeer(subscriber);
                if (peer != null && peer.PlayerId == playerId)
                    return true;
            }
            return false;
        }

        [MessageHandler]
        void HandleInternalSeaChartShipReport(InternalSeaChartShipReport report)
        {
            long number = _lastShips.Record(report.Ship);
            if (_lastShips.ShownShipOf(report.Ship.PlayerId) != null)
            {
                _pending.ReportShip(report.Ship);
                ArmFlush();
            }

            // A player reports its ship as its session starts, before the session holds the chart. If no session
            // arrives, as when the session start was refused, nothing would ever take the ship away.
            if (!HasSession(report.Ship.PlayerId))
                RemoveShipWithoutSession(report.Ship.PlayerId, number);
        }

        /// <summary>
        /// The SDK keeps a session for a while after its client's connection closes, so the client may resume it. The
        /// ship of a player whose client has stayed away for <see cref="SeaChartOptions.ClientAwayWait"/> leaves the
        /// chart, and is back with its newest report as soon as a client is connected again.
        /// </summary>
        protected override void OnClientAppStatusChanged(EntitySubscriber session, EntityId playerId, InternalSessionNotifyClientAppStatusChanged notification)
        {
            if (notification.IsClientConnected)
            {
                _clientLost.Remove(playerId);
                ShowShip(playerId, away: false);
                return;
            }
            long loss = ++_lastClientLoss;
            _clientLost[playerId] = loss;
            ScheduleExecuteOnActorContext(Options.ClientAwayWait, () =>
            {
                if (_clientLost.TryGetValue(playerId, out long newest) && newest == loss)
                    ShowShip(playerId, away: true);
            });
        }

        /// <summary>Take the ship of a player whose client is away off the chart, or put it back with its newest report.</summary>
        void ShowShip(EntityId playerId, bool away)
        {
            if (!_lastShips.SetAway(playerId, away))
                return;
            ChartShip shown = _lastShips.ShownShipOf(playerId);
            if (shown != null)
                _pending.ReportShip(shown);
            else
                _pending.ShipGone(playerId);
            ArmFlush();
        }

        /// <summary>
        /// After <see cref="SeaChartOptions.SessionWait"/>, take the player's ship off the chart and forget its report,
        /// unless a session of the player holds the chart by then or a report newer than <paramref name="reportNumber"/>
        /// has arrived. A newer report, or the end of a session that held the chart, schedules its own removal.
        /// </summary>
        void RemoveShipWithoutSession(EntityId playerId, long reportNumber)
        {
            ScheduleExecuteOnActorContext(Options.SessionWait, () =>
            {
                if (HasSession(playerId) || !_lastShips.Forget(playerId, reportNumber))
                    return;
                _pending.ShipGone(playerId);
                ArmFlush();
            });
        }

        [PeriodicTimerHandler(intervalSeconds: 5)]
        void RestartOnNewGameConfig()
        {
            ContentHash active = GlobalStateProxyActor.ActiveGameConfig.Get().ClientSharedGameConfigContentHash;
            if (IsShutdownEnqueued || active == _activeGameConfig.ClientSharedGameConfigContentHash)
                return;
            _log.Info("A new game config ({ActiveConfig}) is active; restarting the chart onto it from {Config}, dropping {NumSessions} sessions",
                active, _activeGameConfig.ClientSharedGameConfigContentHash, _subscribers.Count);
            RequestShutdown();
        }

        [MessageHandler]
        void HandleInternalSeaChartBattleReport(InternalSeaChartBattleReport report)
        {
            _pending.ReportBattle(report.Battle);
            ArmFlush();
        }

        /// <summary>Arm one flush for the reports gathered from now on. Reports arriving before it fires ride along.</summary>
        void ArmFlush()
        {
            if (_flushArmed)
                return;
            _flushArmed = true;
            ScheduleExecuteOnActorContext(Options.FlushInterval, () =>
            {
                _flushArmed = false;
                Flush();
            });
        }

        void Flush()
        {
            if (Model == null)
                return;
            SeaChartApplyChanges changes = _pending.Take(Model);
            if (changes != null)
                ExecuteAction(changes);
        }
    }
}
