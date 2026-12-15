using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Cloud.Sharding;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using Metaplay.Core.Serialization;
using Metaplay.Server;
using Metaplay.Server.MultiplayerEntity;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Threading.Tasks;

namespace Game.Server.World
{
    [EntityConfig]
    public class WorldEntityConfig : PersistedEntityConfig
    {
        public override EntityKind        EntityKind           => EntityKindGame.World;
        public override Type              EntityActorType      => typeof(WorldActor);
        public override NodeSetPlacement  NodeSetPlacement     => NodeSetPlacement.Logic;
        public override IShardingStrategy ShardingStrategy     => ShardingStrategies.CreateStaticSharded();
        public override TimeSpan          ShardShutdownTimeout => TimeSpan.FromSeconds(30);
    }

    /// <summary>
    /// The database row of one world.
    /// The Metaplay SDK discovers it based on the <c>[Table]</c> attribute.
    /// <para>
    /// Besides the saved state, the row has "summary columns" that the world list is queried from (<see cref="WorldDatabase"/>).
    /// The world writes them every time it saves (<see cref="WorldActor.CreatePersisted"/>), so they are as fresh as
    /// <see cref="PersistedMultiplayerEntityBase.PersistedAt"/>, which says when the row was last written.
    /// A row that was created but not yet set up has them empty.
    /// </para>
    /// </summary>
    [Table("Worlds")]
    [Index(nameof(VacantAllotments))]
    public class PersistedWorld : PersistedMultiplayerEntityBase
    {
        /// <summary>
        /// The world's name (<see cref="WorldModel.Name"/>).
        /// The config build keeps generated names within this length (<see cref="WorldNameGenerator.MaxNameLength"/>), and a rename refuses a
        /// longer name.
        /// </summary>
        [MaxLength(WorldNameGenerator.MaxNameLength)]
        [Column(TypeName = "varchar(64)")]
        public string Name { get; set; }

        [MaxLength(64)]
        [Column(TypeName = "varchar(64)")]
        public string LayoutId { get; set; }

        public int AllotmentCount { get; set; }

        public int VacantAllotments { get; set; }

        /// <summary>
        /// How many players' characters were in the world when the row was written.
        /// A session still waiting for its check-in has no character yet, so it isn't counted here, though it takes up room
        /// (<see cref="WorldAdmissions.IterateOccupants"/>).
        /// </summary>
        public int PlayersOnline { get; set; }

        /// <summary>
        /// How many of the players online (<see cref="PlayersOnline"/>) own no allotment in the world, and so take up its room for
        /// visitors.
        /// </summary>
        public int VisitorsOnline { get; set; }

        /// <summary>
        /// <see cref="WorldModel.PlayerLimitOverride"/>: The world's own player limit, or 0 when it uses the configured one.
        /// </summary>
        public int PlayerLimitOverride { get; set; }

        /// <summary>
        /// When the world was created (<see cref="Metaplay.Core.MultiplayerEntity.MultiplayerModelBase{TModel}.CreatedAt"/>).
        /// </summary>
        [Column(TypeName = "DateTime")]
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// What a new world is set up with.
    /// It is sent in the <see cref="InternalEntitySetupRequest"/> that creates the world.
    /// </summary>
    [MetaSerializableDerived(1)]
    public class WorldSetupParams : IMultiplayerEntitySetupParams
    {
        public string      Name                { get; private set; }
        public MapLayoutId LayoutId            { get; private set; }
        public int         PlayerLimitOverride { get; private set; }

        WorldSetupParams() { }

        public WorldSetupParams(string name, MapLayoutId layoutId, int playerLimitOverride)
        {
            Name                = name;
            LayoutId            = layoutId;
            PlayerLimitOverride = playerLimitOverride;
        }
    }

    /// <summary>
    /// Sent by a player's actor to ask the world for a place, before it associates the player's session with the world.
    /// The world answers with <see cref="InternalWorldJoinResponse"/>.
    /// If it lets the player in, it reserves a place for a short while, so that the session that follows can take it.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldJoinRequest, MessageDirection.ServerInternal)]
    public class InternalWorldJoinRequest : EntityAskRequest<InternalWorldJoinResponse>
    {
        /// <summary>
        /// The player's name, visible to other players in the world.
        /// </summary>
        public string PlayerName { get; private set; }

        InternalWorldJoinRequest() { }

        public InternalWorldJoinRequest(string playerName)
        {
            PlayerName = playerName;
        }
    }

    /// <summary>The world's answer to <see cref="InternalWorldJoinRequest"/>.</summary>
    [MetaMessage(MessageCodes.InternalWorldJoinResponse, MessageDirection.ServerInternal)]
    public class InternalWorldJoinResponse : EntityAskResponse
    {
        /// <summary><see cref="WorldJoinFailure.None"/> if the player was let in, otherwise why not.</summary>
        public WorldJoinFailure Refusal { get; private set; }

        /// <summary>
        /// True if the world couldn't answer because its actor is shutting down.
        /// The player actor will retry.
        /// </summary>
        public bool TryAgain { get; private set; }

        /// <summary>
        /// If the player was let in, the custody token of the join (<see cref="WorldCustody.NewToken"/>); otherwise null.
        /// The player uses this for the world association (<see cref="WorldAssociationRef"/>) and the custody check-in.
        /// </summary>
        public CustodyToken Token { get; private set; }

        /// <summary>Available regardless of join success.</summary>
        public string WorldName { get; private set; }

        InternalWorldJoinResponse() { }

        InternalWorldJoinResponse(WorldJoinFailure refusal, bool tryAgain, CustodyToken token, string worldName)
        {
            Refusal   = refusal;
            TryAgain  = tryAgain;
            Token     = token;
            WorldName = worldName;
        }

        public static InternalWorldJoinResponse Admitted(CustodyToken token, string worldName) => new InternalWorldJoinResponse(WorldJoinFailure.None, tryAgain: false, token, worldName);
        public static InternalWorldJoinResponse Refused(WorldJoinFailure refusal, string worldName) => new InternalWorldJoinResponse(refusal, tryAgain: false, token: null, worldName);
        public static InternalWorldJoinResponse ShuttingDown(string worldName) => new InternalWorldJoinResponse(WorldJoinFailure.Unavailable, tryAgain: true, token: null, worldName);
    }

    /// <summary>
    /// The association of a player's session with a world.
    /// This carries the <see cref="Token"/> that the player got from <see cref="InternalWorldJoinResponse"/>;
    /// the world refuses the association if the token doesn't match.
    /// </summary>
    [MetaSerializableDerived(1)]
    public sealed class WorldAssociationRef : AssociatedEntityRefBase
    {
        /// <summary>
        /// The custody token the player got from <see cref="InternalWorldJoinResponse"/>.
        /// </summary>
        public CustodyToken Token { get; private set; }

        public override ClientSlot GetClientSlot() => ClientSlotGame.World;

        WorldAssociationRef() { }

        public WorldAssociationRef(EntityId playerId, EntityId worldId, CustodyToken token) : base(playerId, worldId)
        {
            Token = token;
        }
    }

    /// <summary>
    /// The server side of one world.
    /// It owns the authoritative <see cref="WorldModel"/>, decides who may enter, and keeps the model's characters in step with the
    /// sessions subscribed to it and the belongings that it has in custody.
    /// <para>
    /// Entering takes three steps:
    /// <list type="number">
    /// <item>The player's actor asks for a place with <see cref="InternalWorldJoinRequest"/>.
    /// If the world lets the player in, it reserves a place and makes a custody token for the join (<see cref="WorldCustody.NewToken"/>).
    /// Only then does the player's actor associate the player's session with the world, passing on the token, and check the player's
    /// belongings in.</item>
    /// <item>The session subscribes to the world with the token, and takes the place.</item>
    /// <item>The world accepts the player's check-in (<see cref="ReceiveCheckIn"/>).</item>
    /// </list>
    /// The check-in usually arrives after the session has subscribed, but it may come first.
    /// The player's character arrives once both have happened (<see cref="TryArrive"/>), so a character in the world always has its
    /// player's belongings in custody here.
    /// Until then, the session "waits": its client has the world's model, without the player's character in it.
    /// The world waits for the check-in for as long as the session lasts.
    /// A session without a valid token is refused, so the join request is the only way in.
    /// The bookkeeping is in <see cref="WorldAdmissions"/>, and who gets a place is decided by the capacity rule
    /// (<see cref="WorldModel.CanAdmit"/>).
    /// </para>
    /// <para>
    /// The world list that players see is read from the worlds' database rows, so a running world keeps its row fresh.
    /// It saves every <see cref="SnapshotInterval"/> or so, and again soon after players come or go, at most once per
    /// <see cref="MinScheduledPersistInterval"/>.
    /// </para>
    /// </summary>
    public sealed partial class WorldActor : PersistedMultiplayerEntityActorBase<WorldModel, WorldAction, PersistedWorld>, IWorldModelServerListener
    {
        /// <summary>
        /// How long the world reserves a place, given by a join request, for the session that is to follow.
        /// When the backend is healthy, the session subscribes very soon, and the reservation only has to outlast that.
        /// <para>
        /// If the reservation expires before the session subscribes, the subscription will fail and the session will terminate.
        /// </para>
        /// </summary>
        static readonly MetaDuration ReservationDuration = MetaDuration.FromSeconds(30);

        /// <summary>
        /// The interval of the periodic save, which keeps the row's player count fresh.
        /// The SDK checks only every 30 seconds whether a periodic save is due, so with anything shorter than that, every check saves.
        /// </summary>
        protected override TimeSpan SnapshotInterval => TimeSpan.FromSeconds(20);

        /// <summary>
        /// The shortest time between two saves made because players came or went (<see cref="GameTimingOptions.MinScheduledPersistInterval"/>).
        /// It keeps a busy world from saving on every arrival, while still getting its row's player count right within seconds.
        /// </summary>
        static TimeSpan MinScheduledPersistInterval => RuntimeOptionsRegistry.Instance.GetCurrent<GameTimingOptions>().MinScheduledPersistInterval;

        /// <summary>
        /// How often the world runs the world model timeline ticks that have come due and sends them to its players.
        /// <para>
        /// When there are no players in the world, this is every 5 seconds, the SDK's default.
        /// </para>
        /// <para>
        /// When there are players, this is every <see cref="GameTimingOptions.WorldTickIntervalWithClients"/>.
        /// This is meant to set a lower rate (higher interval) than the model's tick rate <see cref="WorldModel.TicksPerSecond"/>
        /// in order to reduce busywork for the world actor as well as network traffic.
        /// This means the server sends the model timeline advancements in batches
        /// rather than at the model's formal tick rate.
        /// This only matters for "idle" ticking; when an action is run, it's run right away (along with the ticks due by then).
        /// So the interval matters more when there's only low traffic (infrequent actions) in the world.
        /// </para>
        /// <para>
        /// Why is <see cref="WorldModel.TicksPerSecond"/> high, if we actually want to flush ticks at a lower rate?
        /// Briefly, the reason is that the model's ticks define the resolution of the world's time,
        /// and it turns out to be convenient to have a somewhat high resolution.
        /// Note that the client does not rely on that to achieve visually smooth movement,
        /// but rather it extrapolates from the model time using the client clock.
        /// Instead, it affects what moment in time is recorded as the starting time
        /// of each new action, such as the action of a player starting a movement.
        /// At a low tick rate, if a player changes the movement multiple times per tick,
        /// in a naive implementation the character will abruptly jump to the starting
        /// point of a new path. The workarounds are elaborate.
        /// So in this project, we've ended up at this middle ground that seems the least complicated
        /// and avoids large abrupt jumps while allowing a fairly low idle tick rate for the actor.
        /// </para>
        /// <para>
        /// Naively, this would add up to one <see cref="TickRate"/> interval's worth of latency
        /// to the client's rendering and would also make the movement choppier.
        /// To mitigate that, the client has a concept of "drawing time" (see <c>WorldDrawingTime</c> in client code),
        /// effectively a simple kind of client prediction.
        /// For rendering purposes, it extrapolates from the last confirmed world model time,
        /// and also applies smoothing to mitigate network jitter.
        /// </para>
        /// </summary>
        protected override TickRateSetting TickRate => new TickRateSetting(
            whenNoClientsConnected: TimeSpan.FromSeconds(5),
            withClientsConnected:   RuntimeOptionsRegistry.Instance.GetCurrent<GameTimingOptions>().WorldTickIntervalWithClients);

        /// <summary>
        /// The world stops once its last player has been gone for <see cref="GameTimingOptions.WorldEmptyLinger"/>, unless a
        /// wakelock keeps it running. The world uses wakelocks for the player admission reservations (<see cref="ReservationDuration"/>).
        /// </summary>
        protected override AutoShutdownPolicy ShutdownPolicy =>
            AutoShutdownPolicy.ShutdownAfterSubscribersGone(lingerDuration: RuntimeOptionsRegistry.Instance.GetCurrent<GameTimingOptions>().WorldEmptyLinger);

        /// <summary>
        /// The world's record of one session in it: the custody token that the session entered with.
        /// </summary>
        sealed class WorldClientPeer : ClientPeerState
        {
            /// <summary>
            /// The custody token of the session's join (<see cref="WorldAssociationRef.Token"/>).
            /// </summary>
            public readonly CustodyToken      Token;

            public WorldClientPeer(AssociatedEntityRefBase associationRef, int clientChannelId, EntityId playerId, CustodyToken token) : base(associationRef, clientChannelId, playerId)
            {
                Token = token;
            }
        }

        /// <summary>
        /// The places given by join requests, and the sessions that took them.
        /// They are kept on the actor rather than in the model, because they are the server's own bookkeeping,
        /// and nothing needs them after the actor stops.
        /// </summary>
        readonly WorldAdmissions _admissions = new WorldAdmissions(ReservationDuration);

        /// <summary>
        /// Each player's chat rate limit (<see cref="ChatRateLimits"/>).
        /// It is kept on the actor, because it is the server's own bookkeeping.
        /// </summary>
        readonly ChatRateLimits _chatLimits = new ChatRateLimits();

        /// <summary>When the database row was last written by this actor. It is the epoch before its first write, which then needs no wait.</summary>
        DateTime _lastPersistedAt = DateTime.UnixEpoch;

        /// <summary>True while a save made because players came or went is waiting to run.</summary>
        bool _scheduledPersistPending;

        /// <summary>
        /// Sets a new world up.
        /// The SDK saves the world as soon as this returns, so a new world is in the database, and in the world list, straight away.
        /// </summary>
        protected override Task SetUpModelAsync(WorldModel model, IMultiplayerEntitySetupParams setupParams)
        {
            WorldSetupParams worldSetupParams = (WorldSetupParams)setupParams;
            model.Name                = worldSetupParams.Name;
            model.LayoutId            = worldSetupParams.LayoutId;
            model.PlayerLimitOverride = worldSetupParams.PlayerLimitOverride;
            ValidateAgainstConfig(model);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Refuses to run a world whose model is inconsistent with the game config.
        /// This guards against config changes that are not supposed to be made,
        /// but if they're made by mistake, it's better to check early than let the world run.
        /// <para>
        /// In particular, requires the <see cref="WorldModel.Layout"/> is found in the config.
        /// </para>
        /// </summary>
        void ValidateAgainstConfig(WorldModel model)
        {
            if (model.LayoutId != null && model.SharedConfig.MapLayouts.ContainsKey(model.LayoutId))
                return;
            _log.Error("World '{WorldName}' has layout '{LayoutId}', which the active game config doesn't have; refusing to start the world", model.Name, model.LayoutId);
            throw new InvalidOperationException($"World {_entityId} ('{model.Name}') has layout '{model.LayoutId}', which the active game config doesn't have");
        }

        /// <summary>
        /// Called when the actor takes up a model: a newly set up one, or a loaded one.
        /// </summary>
        protected override void OnSwitchedToModel(WorldModel model)
        {
            // The server's copy is the one that has players' belongings in custody and queues check-outs.
            // This is used in some world actions where server-only state is involved.
            model.IsServerCopy = true;
            // Start a new epoch for custody tokens. See CustodyToken.
            model.Custody.StartNewEpoch(MetaTime.Now);
            // The actor hears of what the actions do that it reacts to, such as a treasure being found.
            model.ServerListener = this;
        }

        /// <summary>
        /// Called when the actor starts, to catch up on what happened while the world wasn't running.
        /// </summary>
        protected override Task OnEntityInitialized()
        {
            if (Model != null)
            {
                ValidateAgainstConfig(Model);

                // Some of these would be covered also by periodic checks, but it's nicer to do them right away.
                UpdateTreasure();
                RemoveExpiredGroundItems();

                // Nobody has a session or a place in a world that is just starting, so this checks out all the belongings in custody.
                CheckOutUnattended("the world started");
                // This delivers the new check-outs, and those that were still unanswered when the actor stopped.
                DeliverCheckOuts();
            }
            return Task.CompletedTask;
        }

        [PeriodicTimerHandler(intervalSeconds: 30)]
        void CheckGroundItemExpiry()
        {
            if (Model != null)
                RemoveExpiredGroundItems();
        }

        void RemoveExpiredGroundItems()
        {
            if (GroundItemRules.GetExpired(Model, MetaTime.Now).Count > 0)
                ExecuteAction(new WorldRemoveExpiredGroundItems());
        }

        /// <summary>
        /// Makes the row for a save, with the summary columns that the world list is read from.
        /// The final save, as the actor stops, writes nobody online, even while sessions are still attached, as they are when a node
        /// shuts down.
        /// </summary>
        protected override PersistedWorld CreatePersisted(DateTime persistedAt, byte[] payload, int schemaVersion, bool isFinal)
        {
            PersistedWorld persisted = base.CreatePersisted(persistedAt, payload, schemaVersion, isFinal);
            persisted.Name                = Model.Name;
            persisted.LayoutId            = Model.LayoutId.Value;
            persisted.AllotmentCount      = Model.Layout.AllotmentCount;
            persisted.VacantAllotments    = Model.GetNumVacantAllotments();
            persisted.PlayersOnline       = isFinal ? 0 : Model.Characters.Count;
            persisted.VisitorsOnline      = isFinal ? 0 : Model.GetNumVisitorsPresent();
            persisted.PlayerLimitOverride = Model.PlayerLimitOverride;
            persisted.CreatedAt           = Model.CreatedAt.ToDateTime();

            _lastPersistedAt = DateTime.UtcNow;
            return persisted;
        }

        [EntityAskHandler]
        InternalWorldJoinResponse HandleInternalWorldJoinRequest(EntityId playerId, InternalWorldJoinRequest request)
        {
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();

            MetaTime now = MetaTime.Now;
            _admissions.RemoveExpired(now);

            if (!Model.CanAdmit(playerId, _admissions.IterateOccupants()))
            {
                _log.Info("Refusing {PlayerId}: the visitor room is full", playerId);
                return InternalWorldJoinResponse.Refused(WorldJoinFailure.Full, Model.Name);
            }

            // Keep the actor running for a while until the session subscribes.
            // But if the actor is already shutting down, it can't take a wakelock,
            // so the player is told to retry.
            Wakelock wakelock;
            try
            {
                wakelock = CreateWakelock(ReservationDuration.ToTimeSpan());
            }
            catch (EntityAlreadyShuttingDownException)
            {
                return InternalWorldJoinResponse.ShuttingDown(Model.Name);
            }

            CustodyToken token = Model.Custody.NewToken(playerId, _entityId);
            _admissions.Reserve(token, request.PlayerName, now, wakelock);
            return InternalWorldJoinResponse.Admitted(token, Model.Name);
        }

        /// <summary>
        /// Saves as the SDK does, and then tells the players who are here, and whose belongings the world has in custody, what those
        /// belongings were at the save (<see cref="TellMirrors"/>).
        /// </summary>
        public override async Task PersistSnapshot()
        {
            await base.PersistSnapshot();
            TellMirrors();
        }

        /// <summary>
        /// Called when a player's session subscribes to the world.
        /// The session takes the place reserved for it by <see cref="HandleInternalWorldJoinRequest"/>, and becomes the player's current session here.
        /// If the world has already accepted the player's check-in under the session's token, the player's character arrives now.
        /// Otherwise the session waits for the check-in (<see cref="ReceiveCheckIn"/>).
        /// </summary>
        protected override Task<InternalEntitySubscribeResponseBase> OnClientSessionStart(EntityId sessionId, EntityId playerId, InternalEntitySubscribeRequestBase requestBase, List<AssociatedEntityRefBase> associatedEntities)
        {
            MetaTime now = MetaTime.Now;
            _admissions.RemoveExpired(now);

            if (requestBase.AssociationRef is not WorldAssociationRef worldRef)
            {
                _log.Warning("Got unexpected AssociationRef type {AssociationRefType} from {PlayerId}, refusing", requestBase.AssociationRef?.GetType(), playerId);
                throw new InternalEntitySubscribeRefusedBase.Builtins.NotAParticipant();
            }

            // The reserved place might've already expired.
            if (!_admissions.TryEnter(worldRef.Token, now))
            {
                _log.Warning("Refusing the session of {PlayerId}, which has no place in this world", playerId);
                throw new InternalEntitySubscribeRefusedBase.Builtins.NotAParticipant();
            }

            // If the world has already taken the player's check-in (= has its belongings in custody),
            // the joining is complete and this puts the player's character in the world (it "arrives").
            // Otherwise, the character will arrive when the world gets the check-in.
            if (!TryArrive(worldRef.Token))
                _log.Debug("The session of {PlayerId} waits for its check-in", playerId);

            return base.OnClientSessionStart(sessionId, playerId, requestBase, associatedEntities);
        }

        /// <summary>
        /// Brings the player's character into the world once both of these have happened, in either order:
        /// <list type="bullet">
        /// <item>the player's current session has entered with <paramref name="token"/>;</item>
        /// <item>the world has accepted the player's check-in under that token.</item>
        /// </list>
        /// The world calls this when each of them happens, so whichever happens last brings the character in.
        /// It does nothing if the character is already here.
        /// <para>
        /// Returns whether the character arrived.
        /// </para>
        /// </summary>
        bool TryArrive(CustodyToken token)
        {
            EntityId playerId = token.PlayerId;

            // Accepted check-in?
            BelongingsInCustody custody = Model.Custody.ByPlayer.GetValueOrDefault(playerId);
            if (custody == null || custody.Token != token)
                return false;

            // Session has subscribed?
            // _admissions.TryArrive has side-effects so it is checked last (after the above check-in check).
            if (!_admissions.TryArrive(token, out string playerName, out bool isAway))
                return false;

            Outfit outfit = MetaSerialization.CloneTagged(custody.Belongings.Outfit, MetaSerializationFlags.IncludeAll, Model.LogicVersion, Model.GameConfig);
            ExecuteAction(new WorldPlayerArrived(playerId, playerName, outfit, isAway));
            SchedulePersistState();
            return true;
        }

        protected override ClientPeerState CreateClientPeer(EntityId playerId, InternalEntitySubscribeRequestBase requestBase, InternalEntitySubscribeResponseBase responseBase)
        {
            WorldAssociationRef worldRef = (WorldAssociationRef)requestBase.AssociationRef;
            return new WorldClientPeer(worldRef, requestBase.ClientChannelId, playerId, worldRef.Token);
        }

        protected override void OnParticipantSessionEnded(EntitySubscriber session)
        {
            EntityId        playerId = SessionIdUtil.ToPlayerId(session.EntityId);
            WorldClientPeer peer     = TryGetClientPeer(session) as WorldClientPeer;
            if (peer == null)
                return;

            // Note: The `if` is only defensive, this is not expected to ever fail.
            if (!_admissions.EndSession(peer.Token))
            {
                _log.Error("Got OnParticipantSessionEnded for {PlayerId} token {Token} which isn't that player's current session in this world", playerId, peer.Token);
                return;
            }

            if (Model.Characters.ContainsKey(playerId))
            {
                ExecuteAction(new WorldPlayerLeft(playerId));
                SchedulePersistState();
            }
            CheckOut(playerId, "the session ended");
        }

        /// <summary>
        /// Marks a player as "away" when the client is disconnected or has reported being on pause,
        /// and accordingly "not away" otherwise.
        /// </summary>
        protected override void OnClientAppStatusChanged(EntitySubscriber session, EntityId playerId, InternalSessionNotifyClientAppStatusChanged notification)
        {
            if (TryGetClientPeer(session) is not WorldClientPeer peer || !_admissions.IsCurrentSession(peer.Token))
                return;

            bool isAway = !notification.IsClientConnected || notification.PauseStatus == ClientAppPauseStatus.Paused;
            if (_admissions.SetAwayWhileHasSessionWaitingForCheckIn(peer.Token, isAway))
            {
                // This notification arrived before the world received the player entity's check-in,
                // i.e. before the player's character arrived in the world.
                // We've now marked the away status in _admissions, and will copy the status
                // to the world model when the check-in arrives.
                return;
            }
            WorldCharacter character = Model.Characters.GetValueOrDefault(playerId);
            if (character != null && character.IsAway != isAway)
                ExecuteAction(new WorldPlayerAway(playerId, isAway));
        }

        /// <summary>
        /// Every action that a client sends passes here before it runs, and fills in what the server decides
        /// (<see cref="WorldClientAction.ValidateOnServer"/>).
        /// An action of any other kind, which only a modified client sends, is refused.
        /// </summary>
        protected override bool ValidateClientOriginatingAction(ClientPeerState client, WorldAction action)
        {
            if (client is not WorldClientPeer || action is not WorldClientAction clientAction)
                return false;
            return clientAction.ValidateOnServer(Model, client.PlayerId);
        }

        /// <summary>
        /// Schedules a save soon, so that the database row's player count follows a player coming or going.
        /// That count is used for the world list shown on the client.
        /// It's not critical information, so this is only a "best-effort" scheduling
        /// rather than an immediate persist.
        /// <para>
        /// This keeps <see cref="MinScheduledPersistInterval"/> between scheduled persists
        /// (and also between any other persist and the next scheduled persist).
        /// </para>
        /// </summary>
        void SchedulePersistState()
        {
            if (_scheduledPersistPending)
                return;

            _scheduledPersistPending = true;
            TimeSpan delay = _lastPersistedAt + MinScheduledPersistInterval - DateTime.UtcNow;
            ScheduleExecuteOnActorContext(delay > TimeSpan.Zero ? delay : TimeSpan.Zero, async () =>
            {
                _scheduledPersistPending = false;

                // The final save on shutdown writes the row anyway.
                if (IsShutdownEnqueued)
                    return;
                await PersistStateIntermediate();
            });
        }
    }
}
