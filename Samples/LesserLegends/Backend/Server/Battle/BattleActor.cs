using Game.Logic;
using Game.Server.SeaChart;
using Metaplay.Cloud.Application;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Cloud.Sharding;
using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Server.MultiplayerEntity;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace Game.Server.Battle
{
    [EntityConfig]
    public class BattleEntityConfig : EphemeralEntityConfig
    {
        public override EntityKind        EntityKind           => EntityKindGame.Battle;
        public override Type              EntityActorType      => typeof(BattleActor);
        public override NodeSetPlacement  NodeSetPlacement     => NodeSetPlacement.Logic;
        public override IShardingStrategy ShardingStrategy     => ShardingStrategies.CreateStaticSharded();
        public override TimeSpan          ShardShutdownTimeout => TimeSpan.FromSeconds(30);
    }

    /// <summary>
    /// The host of one battle. It is the only writer of the battle's timeline: it checks each seat's intent
    /// against the model as it stands, publishes accepted ones as actions, plays the seats nobody is playing
    /// with the sidekick policy, enforces the deadlines the rules stamped on the model, and delivers the
    /// result to the players' accounts.
    /// <para>
    /// A battle is ephemeral: it lives in memory until it ends and is not stored. What must last,
    /// the result, is recorded on each <see cref="PlayerModel"/>.
    /// </para>
    /// </summary>
    public sealed partial class BattleActor : EphemeralMultiplayerEntityActorBase<BattleModel, BattleAction>, IBattleModelClientListener
    {
        // Both windows are set: the default wait for a first subscriber is too short for a player on a slow connection.
        protected override AutoShutdownPolicy ShutdownPolicy => AutoShutdownPolicy.ShutdownAfterSubscribersGone(
            lingerDuration:      _options.ActorLinger,
            initialWaitDuration: _options.ActorLinger);

        protected override string LogChannelName => "battle";

        readonly BattleOptions _options = RuntimeOptionsRegistry.Instance.GetCurrent<BattleOptions>();

        protected override Task SetUpModelAsync(BattleModel model, IMultiplayerEntitySetupParams setupParamsBase)
        {
            BattleSetupParams setup = (BattleSetupParams)setupParamsBase;
            if (setup.Seats == null || setup.Seats.Count != BattleSeats.Count)
                throw new InvalidOperationException($"A battle has exactly {BattleSeats.Count} seats; got {setup.Seats?.Count ?? 0}.");

            BattleRules.Setup(model, setup.Seats, _options.ToTimings());
            return Task.CompletedTask;
        }

        protected override Task OnEntityInitialized()
        {
            AfterActions();
            return Task.CompletedTask;
        }

        /// <summary>Only the host writes the timeline. A client that sends an action directly is refused.</summary>
        protected override bool ValidateClientOriginatingAction(ClientPeerState client, BattleAction action) => false;

        #region Sessions

        protected override Task OnClientSessionHandshake(EntityId sessionId, EntityId playerId, InternalEntitySubscribeRequestBase requestBase)
        {
            if (!IsParticipant(playerId))
            {
                _log.Warning("Player {PlayerId} tried to join a battle they have no seat in, or left for good", playerId);
                throw new InternalEntitySubscribeRefusedBase.Builtins.NotAParticipant();
            }
            return Task.CompletedTask;
        }

        /// <summary>The seats a player holds here and has not left for good.</summary>
        List<int> ActiveSeatsOf(EntityId playerId)
            => Model.SeatsOfPlayer(playerId).FindAll(seat => !_leftForGood[seat]);

        /// <summary>Whether a player has a seat here and has not left it for good.</summary>
        bool IsParticipant(EntityId playerId) => ActiveSeatsOf(playerId).Count > 0;

        protected override async Task<InternalEntitySubscribeResponseBase> OnClientSessionStart(EntityId sessionId, EntityId playerId, InternalEntitySubscribeRequestBase requestBase, List<AssociatedEntityRefBase> associatedEntities)
        {
            // Note the arrival before the snapshot is taken, so the joining client sees itself as connected.
            // A seat whose player left for good stays with the sidekick policy, so it is never handed back here.
            foreach (int seat in ActiveSeatsOf(playerId))
            {
                Publish(new BattleSetPresence(seat, isConnected: true, NewSeed()));
                _log.Info("Seat {Seat} ({PlayerId}) is at the battle", seat, playerId);
            }
            InternalEntitySubscribeResponseBase response = await base.OnClientSessionStart(sessionId, playerId, requestBase, associatedEntities);
            EnqueueOnActorContext(() =>
            {
                SendHeldSignalsTo(sessionId);
                AfterActions();
            });
            return response;
        }

        protected override void OnParticipantSessionEnded(EntitySubscriber session)
        {
            ClientPeerState peer = TryGetClientPeer(session);
            if (peer == null)
                return;

            foreach (int seat in Model.SeatsOfPlayer(peer.PlayerId))
            {
                Publish(new BattleSetPresence(seat, isConnected: false, NewSeed()));
                if (!Model.IsEnded && !Model.Seats[seat].IsCovered)
                {
                    // The seat is held for its player for a while before the sidekick policy takes it.
                    Publish(new BattleSetGrace(seat, MetaDuration.FromTimeSpan(_options.DisconnectGrace)));
                    _log.Info("Seat {Seat} disconnected and is on {Grace} of grace", seat, _options.DisconnectGrace);
                }
            }
            AfterActions();
        }

        #endregion

        #region Intents

        /// <summary>A seed for one action: <see cref="BattleOptions.FixedSeed"/> where development features are on, else a random one.</summary>
        ulong NewSeed()
        {
            if (_options.FixedSeed != 0 && RuntimeOptionsRegistry.Instance.GetCurrent<EnvironmentOptions>().EnableDevelopmentFeatures)
                return _options.FixedSeed;
            return BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));
        }

        /// <summary>Publish a host action if it applies to the battle as it stands.</summary>
        BattleRefusal Publish(BattleAction action)
        {
            BattleRefusal refusal = action.Check(Model);
            if (refusal == BattleRefusal.None)
            {
                // The events it emits are what the players' boards play back next (OnBattleEvent).
                Model.ClientListener = this;
                try
                {
                    ExecuteAction(action);
                }
                finally
                {
                    Model.ClientListener = EmptyBattleModelClientListener.Instance;
                }
                DateTime now      = DateTime.UtcNow;
                DateTime busy     = Util.Max(_boardsBusyUntil, now) + _options.BoardPlaybackPerEvent * _boardEvents;
                _boardsBusyUntil  = Util.Min(busy, now + _options.BoardPlaybackLimit);
                _boardEvents      = 0;
            }
            else
                _log.Debug("Did not publish {Action}: {Refusal}", action.GetType().Name, refusal);
            return refusal;
        }

        BattleRefusal Submit(int seat, BattleIntent intent, int requestId)
            => Publish(new BattleSeatAction(seat, NewSeed(), intent, requestId));

        /// <summary>The seats the session's player holds, or none if the session has no player here.</summary>
        List<int> SeatsHeldBy(EntitySubscriber session)
        {
            ClientPeerState peer = TryGetClientPeer(session);
            return peer == null ? new List<int>() : Model.SeatsOfPlayer(peer.PlayerId);
        }

        [PubSubMessageHandler]
        void HandleBattleIntentMessage(EntitySubscriber session, BattleIntentMessage message)
        {
            int seat = message.Seat;
            if (!SeatsHeldBy(session).Contains(seat) || message.Intent == null)
            {
                SendToClient(session, new BattleIntentRefused(message.RequestId, BattleRefusal.NotASeat));
                return;
            }

            BattleRefusal refusal = Submit(seat, message.Intent, message.RequestId);
            if (refusal != BattleRefusal.None)
            {
                _log.Debug("Seat {Seat}'s {Intent} was refused: {Refusal}", seat, message.Intent.GetType().Name, refusal);
                SendToClient(session, new BattleIntentRefused(message.RequestId, refusal));
            }
            AfterActions();
        }

        [PubSubMessageHandler]
        void HandleBattleLeaveRequest(EntitySubscriber session, BattleLeaveRequest _)
        {
            if (Model.IsEnded)
                return;
            foreach (int seat in SeatsHeldBy(session))
            {
                _log.Info("Seat {Seat} left the battle for good", seat);
                Publish(new BattleCoverSeat(seat));
                _leftForGood[seat] = true;
            }
            AfterActions();
        }

        readonly SignalBudget _signalBudget = new SignalBudget();

        /// <summary>The pointers and raised cards the host keeps, shows to a player who joins, and takes away.</summary>
        readonly HeldSignals _held = new HeldSignals();

        /// <summary>
        /// Relay a player's signal to the other players in the battle. The model is not touched, so nothing else follows
        /// from it: no timer is armed again and the sidekick's decision stands. A signal that fails a check or is over the
        /// seat's budget is dropped without a reply.
        /// </summary>
        [PubSubMessageHandler]
        void HandleBattleSignalMessage(EntitySubscriber session, BattleSignalMessage message)
        {
            int seat = message.Seat;
            if (!SeatsHeldBy(session).Contains(seat) || _leftForGood[seat])
                return;
            if (!BattleSignals.Check(Model, message))
                return;
            if (!_signalBudget.TrySpend(seat, message.Kind, DateTime.UtcNow))
                return;
            _held.FromPlayer(message);
            SendToAllClients(new BattleSignalNotice(message), excludingSession: session);
        }

        /// <summary>Send a notice of a held signal that changed to every session. Null is no change.</summary>
        void SendHeld(BattleSignalNotice notice)
        {
            if (notice != null)
                SendToAllClients(notice);
        }

        /// <summary>Take away the signals nobody is behind any more (<see cref="HeldSignals.ClearStale"/>).</summary>
        void ClearStaleSignals()
        {
            foreach (BattleSignalNotice notice in _held.ClearStale(Model))
                SendToAllClients(notice);
        }

        /// <summary>Show a session that has just joined the pointers and raised cards already shown.</summary>
        void SendHeldSignalsTo(EntityId sessionId)
        {
            EntitySubscriber session = _subscribers.Values.FirstOrDefault(subscriber => subscriber.EntityId == sessionId);
            if (session == null)
                return;
            foreach (BattleSignalNotice notice in _held.Current())
                SendToClient(session, notice);
        }

        /// <summary>
        /// Per seat: the player sent <see cref="BattleLeaveRequest"/>. The sidekick policy keeps the seat for the
        /// rest of the battle: the player's sessions are refused, and the probe tells the account it has no seat here.
        /// </summary>
        readonly bool[] _leftForGood = new bool[BattleSeats.Count];

        /// <summary>
        /// Everything that follows a change to the battle: end a battle no person is left in, start delivering
        /// a result, tell the Sea Chart, give the sidekick its next decision and re-arm the timer.
        /// </summary>
        void AfterActions()
        {
            if (!Model.IsEnded && Model.Phase != BattlePhase.Muster && BattleAttention.NobodyIsPlaying(Model))
            {
                _log.Info("No person is left in the battle; ending it");
                Publish(new BattleAbandon());
            }

            if (Model.IsEnded)
                StartResultDelivery();

            ReportToSeaChart();
            ClearStaleSignals();
            DriveSidekick();
            Rearm();
        }

        #endregion

        #region Sea Chart

        /// <summary>The progress last sent to the Sea Chart, or null before the first report.</summary>
        ChartBattleProgress? _reportedProgress;

        /// <summary>
        /// Tell the Sea Chart how the battle stands, if that changed since the last report. Nothing is sent until the
        /// muster has picked the island.
        /// </summary>
        void ReportToSeaChart()
        {
            ChartBattleProgress? progress = SeaChartReports.ProgressOf(Model);
            if (!progress.HasValue || (_reportedProgress.HasValue && _reportedProgress.Value.Same(progress.Value)))
                return;
            _reportedProgress = progress;
            CastMessage(SeaChartActor.EntityId, new InternalSeaChartBattleReport(SeaChartReports.OfBattle(Model, progress.Value)));
        }

        #endregion

        #region Sidekick

        int _sidekickArmedFor = -1;

        /// <summary>
        /// If the battle is waiting for a seat the sidekick policy plays, schedule its next decision. One
        /// decision is armed at a time, tied to the action count, so a decision made for a state that has
        /// since changed is dropped instead of submitted.
        /// </summary>
        void DriveSidekick()
        {
            if (Model.IsEnded || _sidekickArmedFor == Model.ActionCount)
                return;
            int seat = NextSidekickSeat();
            if (seat < 0)
            {
                // Nothing to decide: the sidekick's pointers and raised cards go, and its next decision is pinged afresh.
                for (int other = 0; other < BattleSeats.Count; other++)
                {
                    _sidekickPinged[other] = null;
                    if (Model.Seats[other].IsBotDriven)
                    {
                        SendHeld(_held.SidekickPointer(other, null));
                        SendHeld(_held.SidekickCard(other, null));
                    }
                }
                return;
            }

            // The decision is made now, announced to the players, and submitted after the delay unless the battle has
            // changed meanwhile.
            int          armedFor = Model.ActionCount;
            BattleIntent intent   = Sidekick.Choose(Model, seat);
            _sidekickArmedFor = armedFor;
            AnnounceSidekick(seat, intent);
            DateTime now  = DateTime.UtcNow;
            DateTime due  = Util.Max(_boardsBusyUntil, now) + _options.SidekickDelay;
            // A decision dropped because someone else acted keeps its time when the same seat decides again in the same
            // round, with a moment for the new announcement to show, so a quick partner cannot keep putting
            // the sidekick off.
            var dueFor = (seat, Model.Round);
            if (_sidekickDue is (var before, DateTime beforeDue) && before == dueFor)
            {
                due = Util.Min(due, Util.Max(beforeDue, now + SidekickAnnounceMin));
            }
            _sidekickDue = (dueFor, due);
            TimeSpan delay = due - now;
            ScheduleExecuteOnActorContext(delay, () =>
            {
                if (Model.ActionCount != armedFor || Model.IsEnded)
                    return;
                _sidekickPinged[seat] = null;
                _sidekickDue          = null;
                BattleRefusal refusal = Submit(seat, intent, requestId: 0);
                if (refusal != BattleRefusal.None)
                    _log.Error("The sidekick's {Intent} for seat {Seat} was refused: {Refusal}", intent.GetType().Name, seat, refusal);
                AfterActions();
            });
        }

        /// <summary>
        /// Show the players what the sidekick is about to do, as a person would: raise the card its decision plays, or
        /// point at the hex its decision picks and ping it. The decision follows after the delay, so the players see it
        /// coming.
        /// </summary>
        void AnnounceSidekick(int seat, BattleIntent intent)
        {
            (Hex Hex, BattleSignalKind Ping)? announced = BattleSignals.Announce(Model, intent);
            SendHeld(_held.SidekickCard(seat, BattleSignals.AnnounceCard(intent)));
            SendHeld(_held.SidekickPointer(seat, announced?.Hex));
            // A decision armed again for the same hex, because someone else acted meanwhile, is not pinged again.
            if (announced is (Hex hex, BattleSignalKind ping) && !Nullable.Equals(_sidekickPinged[seat], announced) && BattleSignals.Check(Model, ping, hex))
            {
                _sidekickPinged[seat] = announced;
                SendToAllClients(new BattleSignalNotice(seat, ping, hex));
            }
        }

        /// <summary>
        /// When the players' boards are expected to have caught up with the battle. The host resolves an action at once,
        /// such as a whole enemy phase, while a board plays its events back one beat at a time, so the sidekick acting on
        /// the host's clock would be seen doing its whole turn at once as the board catches up. Each event an action
        /// emits adds <see cref="BattleOptions.BoardPlaybackPerEvent"/>, up to <see cref="BattleOptions.BoardPlaybackLimit"/>
        /// ahead (<see cref="Publish"/>).
        /// </summary>
        DateTime _boardsBusyUntil;
        /// <summary>The events the action executing has emitted so far.</summary>
        int      _boardEvents;

        void IBattleModelClientListener.OnBattleEvent(BattleEvent ev) => _boardEvents++;
        void IBattleModelClientListener.OnActionExecuted() { }

        /// <summary>The seat and round of the sidekick's waiting decision, and when it is due, or null.</summary>
        ((int Seat, int Round) For, DateTime Due)? _sidekickDue;
        /// <summary>The least time between announcing a decision again and making it.</summary>
        static readonly TimeSpan SidekickAnnounceMin = TimeSpan.FromMilliseconds(500);

        /// <summary>Per seat: the ping the sidekick's waiting decision was announced with, or null.</summary>
        readonly (Hex Hex, BattleSignalKind Ping)?[] _sidekickPinged = new (Hex, BattleSignalKind)?[BattleSeats.Count];

        int NextSidekickSeat()
        {
            for (int seat = 0; seat < Model.Seats.Count; seat++)
            {
                if (Model.Seats[seat].IsBotDriven && Sidekick.IsWaitingFor(Model, seat))
                    return seat;
            }
            return BattleSeats.None;
        }

        /// <summary>
        /// Let the sidekick policy make a seat's decisions until the battle stops waiting for it: the hero has
        /// ended its part of the party turn.
        /// </summary>
        void PlayOut(int seat)
        {
            for (int step = 0; step < 100 && !Model.IsEnded; step++)
            {
                BattleIntent intent = Sidekick.Choose(Model, seat);
                if (intent == null || Submit(seat, intent, requestId: 0) != BattleRefusal.None)
                    return;
            }
        }

        #endregion

        /// <summary>A player declined the battle before arriving (<see cref="InternalBattleDeclined"/>): the sidekick takes its seats.</summary>
        [MessageHandler]
        void HandleInternalBattleDeclined(InternalBattleDeclined message)
        {
            if (Model == null)
            {
                StopUnsetUp();
                return;
            }
            foreach (int seat in ActiveSeatsOf(message.PlayerId))
            {
                if (Publish(new BattleSeatDeclined(seat, NewSeed())) == BattleRefusal.None)
                {
                    _leftForGood[seat] = true;
                    _log.Info("Seat {Seat} ({PlayerId}) declined the battle; the sidekick takes the seat", seat, message.PlayerId);
                }
            }
            AfterActions();
        }

        [EntityAskHandler]
        InternalBattleProbeResponse HandleInternalBattleProbeRequest(InternalBattleProbeRequest request)
        {
            if (Model == null)
            {
                StopUnsetUp();
                throw new InternalEntityAskNotSetUpRefusal();
            }
            return new InternalBattleProbeResponse(isParticipant: IsParticipant(request.PlayerId));
        }

        /// <summary>
        /// The matchmaker sets a battle up before any player points at it, so a message that finds no model has started
        /// the host of a battle that is over. Stop it at once, rather than after <see cref="BattleOptions.ActorLinger"/>.
        /// </summary>
        void StopUnsetUp()
        {
            _log.Info("A message reached a battle that is over; stopping its empty host");
            RequestShutdown();
        }
    }
}
