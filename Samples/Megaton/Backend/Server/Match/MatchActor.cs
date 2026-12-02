using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Cloud.Sharding;
using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Server;
using Metaplay.Server.MultiplayerEntity;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Server
{
    /// <summary>
    /// One seat of a match: a queued player, or a CPU nation. A CPU nation has a <see cref="EntityKindGame.CpuNation"/>
    /// id, so it cannot collide with a player id. No actor exists for that id.
    /// </summary>
    [MetaSerializable]
    public class MatchSeat
    {
        [MetaMember(1)] public EntityId PlayerId { get; private set; }
        [MetaMember(2)] public string   Name     { get; private set; }

        public bool IsCpu => MatchModel.IsCpuNation(PlayerId);

        MatchSeat() { }
        public MatchSeat(EntityId playerId, string name)
        {
            PlayerId = playerId;
            Name = name;
        }

        public static EntityId CreateCpuId() => EntityId.CreateRandom(EntityKindGame.CpuNation);

        /// <summary>
        /// Throws if an id is seated twice.
        /// </summary>
        public static void Validate(IReadOnlyList<MatchSeat> seats)
        {
            HashSet<EntityId> seen = new HashSet<EntityId>();
            foreach (MatchSeat seat in seats)
            {
                if (!seen.Add(seat.PlayerId))
                    throw new InvalidOperationException($"{seat.PlayerId} is seated twice");
            }
        }
    }

    [MetaSerializableDerived(1)]
    public class MatchSetupParams : IMultiplayerEntitySetupParams
    {
        [MetaMember(1)] public MatchSeat[] Seats { get; private set; }

        MatchSetupParams() { }
        public MatchSetupParams(MatchSeat[] seats)
        {
            Seats = seats;
        }
    }

    [EntityConfig]
    public class MatchConfig : EphemeralEntityConfig
    {
        public override EntityKind        EntityKind           => EntityKindGame.Match;
        public override Type              EntityActorType      => typeof(MatchActor);
        // The number of matches grows with the number of players, so matches are sharded across the logic nodes.
        public override NodeSetPlacement  NodeSetPlacement     => NodeSetPlacement.Logic;
        public override IShardingStrategy ShardingStrategy     => ShardingStrategies.CreateStaticSharded();
        public override TimeSpan          ShardShutdownTimeout => TimeSpan.FromSeconds(5);
    }

    /// <summary>
    /// Server actor for a single match. Ticks the <see cref="MatchModel"/> until the round ends, and validates the
    /// actions that clients send.
    /// </summary>
    public class MatchActor : EphemeralMultiplayerEntityActorBase<MatchModel, MatchAction>
    {
        /// <summary>
        /// How long the match keeps running with no player's session in it. It covers the whole round, so a player who
        /// closes the tab and comes back rejoins the match.
        /// </summary>
        static readonly TimeSpan LingerAfterLastPlayer = TimeSpan.FromSeconds(MatchModel.StartDelaySeconds + MatchModel.RoundDurationSeconds + 30);

        /// <summary>
        /// The same time applies before the first session joins as after the last one leaves. The SDK's default
        /// before the first session is 30 seconds, which would end the match of a player who took a seat and closed
        /// the tab before their session joined.
        /// </summary>
        protected override AutoShutdownPolicy ShutdownPolicy =>
            AutoShutdownPolicy.ShutdownAfterSubscribersGone(LingerAfterLastPlayer, initialWaitDuration: LingerAfterLastPlayer);

        /// <summary>
        /// An ended round does not change any more, so the match stops ticking.
        /// </summary>
        protected override bool IsTicking => Model?.Phase != MatchPhase.Ended;

        /// <summary>
        /// In a local or development environment, checksum every operation, so that a desync report names the action
        /// or tick that caused it instead of only the batch that contained it. It costs CPU and memory, so staging and
        /// production environments use the SDK default.
        /// </summary>
        protected override EntityDebugOptions DebugOptions =>
            RuntimeOptionsBase.IsLocalEnvironment || RuntimeOptionsBase.IsDevelopmentEnvironment
                ? new EntityDebugOptions(EntityChecksumMode.PerOperation(), EntityConsistencyChecks.None, checkInitialModelChecksum: true)
                : base.DebugOptions;

        protected override Task SetUpModelAsync(MatchModel model, IMultiplayerEntitySetupParams setupParams)
        {
            // A random seed is safe here: this setup runs once on the server, and clients receive its result in the
            // snapshot.
            MatchSeat[] seats = ((MatchSetupParams)setupParams).Seats;
            MatchSeat.Validate(seats);

            RandomPCG rng = RandomPCG.CreateNew();
            foreach (MatchSeat seat in seats)
            {
                MatchNationState nation = new MatchNationState(
                    name:            seat.Name,
                    cityPopulations: MatchModel.SplitPopulationRandomly(
                        MatchModel.TotalPopulationPerNation, MatchModel.CitiesPerNation, rng));

                // The CPU plays a player's nation until the player's session joins (OnClientSessionStart). A player
                // who never takes their seat therefore needs no message from anyone: their nation is the CPU's from
                // the round's first tick. No nation launches during the briefing, in which the players join.
                nation.IsCpuControlled = !seat.IsCpu;
                model.AddNation(seat.PlayerId, nation);
            }

            return Task.CompletedTask;
        }

        protected override bool ValidateClientOriginatingAction(ClientPeerState client, MatchAction action)
        {
            if (action is MatchClientAction clientAction)
                return clientAction.ValidateOnServer(client.PlayerId);
            return true;
        }

        /// <summary>Whether the match's players have been told that the round ended.</summary>
        bool _hasToldPlayersRoundEnded;

        /// <summary>
        /// When the round ends, tells each player's actor, which then forgets the match
        /// (<see cref="PlayerMatchEndedMessage"/>). The players' sessions stay in the match and keep the result screen.
        /// A player whose actor does not get the message still points at the match, and forgets it when a later
        /// session is refused. A match whose players have all left shuts down here (<see cref="ShutDownIfEndedAndEmpty"/>).
        /// </summary>
        protected override void OnAfterTick()
        {
            if (Model.Phase != MatchPhase.Ended || _hasToldPlayersRoundEnded)
                return;

            _hasToldPlayersRoundEnded = true;
            foreach (EntityId nationId in Model.Nations.Keys)
            {
                if (!MatchModel.IsCpuNation(nationId))
                    CastMessage(nationId, new PlayerMatchEndedMessage());
            }
            ShutDownIfEndedAndEmpty(leavingSession: null);
        }

        /// <summary>
        /// A player whose session joins takes their nation from the CPU, which plays it until then
        /// (<see cref="SetUpModelAsync"/>). A player who leaves and comes back finds the nation still theirs.
        /// </summary>
        protected override Task<InternalEntitySubscribeResponseBase> OnClientSessionStart(
            EntityId sessionId,
            EntityId playerId,
            InternalEntitySubscribeRequestBase requestBase,
            List<AssociatedEntityRefBase> associatedEntities)
        {
            if (Model.Nations.TryGetValue(playerId, out MatchNationState nation) && nation.IsCpuControlled)
            {
                _log.Info("Player {PlayerId} joined; taking their nation from the CPU", playerId);
                ExecuteAction(new MatchSetCpuControl(playerId, isCpuControlled: false));
            }
            return base.OnClientSessionStart(sessionId, playerId, requestBase, associatedEntities);
        }

        protected override void OnParticipantSessionEnded(EntitySubscriber session) =>
            ShutDownIfEndedAndEmpty(leavingSession: session);

        /// <summary>
        /// An ended match has nothing left to rejoin, so it shuts down once the round has ended and no player's session
        /// is in it, whichever comes last, instead of lingering for <see cref="LingerAfterLastPlayer"/>.
        /// </summary>
        /// <param name="leavingSession">A session that is leaving and still counted in the subscribers, or null.</param>
        void ShutDownIfEndedAndEmpty(EntitySubscriber leavingSession)
        {
            bool hasPlayers = _subscribers.Values.Any(subscriber => subscriber != leavingSession && subscriber.Topic == EntityTopic.Participant);
            if (Model.Phase == MatchPhase.Ended && !hasPlayers)
            {
                _log.Info("The round has ended and no player is in the match; shutting down");
                RequestShutdown();
            }
        }

        /// <summary>
        /// Only the match's players may subscribe. The refusal also makes the player actor forget the match, so later
        /// logins do not fail the same way.
        /// </summary>
        protected override Task OnClientSessionHandshake(EntityId sessionId, EntityId playerId, InternalEntitySubscribeRequestBase requestBase)
        {
            // The SDK refuses a subscribe to a match with no model before calling this, so Model is set here.
            if (!Model.Nations.ContainsKey(playerId))
            {
                _log.Warning("Player {PlayerId} is not in this match; refusing the subscribe", playerId);
                throw new InternalEntitySubscribeRefusedBase.Builtins.NotAParticipant();
            }

            return Task.CompletedTask;
        }
    }
}
