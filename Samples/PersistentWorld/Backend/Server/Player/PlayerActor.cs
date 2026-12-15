using Game.Logic;
using Game.Server.Custody;
using Game.Server.World;
using Metaplay.Cloud.Application;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.Persistence;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Cloud.Sharding;
using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Model;
using Metaplay.Server;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static System.FormattableString;

namespace Game.Server.Player
{
    [EntityConfig]
    public class PlayerConfig : PlayerConfigBase
    {
        public override Type EntityActorType => typeof(PlayerActor);
    }

    /// <summary>
    /// Server-side entity actor representing a single player. Owns the authoritative <see cref="PlayerModel"/>
    /// and reacts to player actions via <see cref="IPlayerModelServerListener"/>.
    /// <para>
    /// The actor also decides which world, if any, the player's session is in.
    /// The session is "associated" with that world on <see cref="ClientSlotGame.World"/>, and the association is what delivers the world
    /// to the client.
    /// The player goes into a world only from "home", meaning that all of its belongings are in the player's model rather than in a
    /// world's custody (<see cref="PlayerJoinWorld"/>).
    /// </para>
    /// <para>
    /// The association ends when the session ends, so every session starts outside any world.
    /// If the last session ended in a world, the client takes the player back into it with an ordinary join, once the world has given
    /// the belongings back (<see cref="PlayerModel.WorldToRejoin"/>).
    /// </para>
    /// </summary>
    public sealed partial class PlayerActor : PlayerActorBase<PlayerModel>, IPlayerModelServerListener
    {
        /// <summary>
        /// When the actor starts, it picks up custody's work where its last run left off:
        /// <list type="bullet">
        /// <item>If the saved model has a check-in that was still unanswered when the actor stopped, the actor delivers it now
        /// (<see cref="DeliverCheckIn"/>).</item>
        /// <item>If a world has the player's belongings in custody, the actor wakes it at once, so that it checks them out
        /// (<see cref="AskCustodianToCheckOut"/>).</item>
        /// </list>
        /// From then on, the actor's periodic retries deliver the check-in again until it is answered, and ask the world again until the
        /// belongings are home (<see cref="RetryCustodyPeriodically"/>).
        /// </summary>
        protected override async Task Initialize()
        {
            await base.Initialize();
            DeliverCheckIn();
            AskCustodianToCheckOut();
        }

        /// <summary>
        /// The SharedGameConfig that contains any A/B tests that affect this user player.
        /// This is the same instance as <c>Model.GameConfig</c>.
        /// This is only available after PostLoad has been invoked, or rather in most methods outside Initialize, InitializePersisted, PostLoad, and the constructor!
        /// </summary>
        private SharedGameConfig SharedGameConfig => (SharedGameConfig)SpecializedGameConfig.SharedConfig;

        /// <summary>
        /// The world that this actor last associated the player's session with, or <see cref="EntityId.None"/>.
        /// It is reset when the player leaves the world, when the session ends, and when a new session starts.
        /// </summary>
        EntityId _worldInSession = EntityId.None;

        protected override string RandomNewPlayerName()
        {
            return Invariant($"Guest {new Random().Next(100_000)}");
        }

        /// <summary>
        /// Called when the actor takes up a model: a loaded, created or replaced one.
        /// The SDK also calls this mid-actor, with a copy of the model, when a session starts on a new game config or logic version.
        /// Each call comes before the client gets the model.
        /// </summary>
        protected override void OnSwitchedToModel(PlayerModel model)
        {
            model.ServerListener = this;
        }

        /// <summary>
        /// Called when a session starts.
        /// <list type="bullet">
        /// <item>The actor tells the client whether development actions are allowed.</item>
        /// <item>The session starts outside any world: the last session's world association ended with that session
        /// (<c>removeOnSessionEnd</c>), and the SDK drops any association left over as a session forms.</item>
        /// <item>If a check-in from an earlier session is still unanswered, the actor delivers it again now, without waiting out its
        /// retry delay (<see cref="DeliverCheckIn"/>).</item>
        /// <item>If a world has the player's belongings in custody, the actor wakes it at once, without waiting for the periodic ask, so
        /// that it checks them out (<see cref="AskCustodianToCheckOut"/>).</item>
        /// </list>
        /// </summary>
        protected override Task OnSessionStartAsync(PlayerSessionParams sessionParams, bool isFirstLogin)
        {
            Model.DevelopmentFeaturesEnabled = RuntimeOptionsRegistry.Instance.GetCurrent<EnvironmentOptions>().EnableDevelopmentFeatures;
            _worldInSession = EntityId.None;

            DeliverCheckIn();
            AskCustodianToCheckOut();
            return Task.CompletedTask;
        }

        /// <summary>
        /// Called when the session ends, for any reason.
        /// The session's world association ends with it, so the world checks the player's belongings out, and the actor's periodic asks
        /// take over if they don't come (<see cref="RetryCustodyPeriodically"/>).
        /// </summary>
        protected override void OnOwnerSessionEnded(EntitySubscriber subscriber, bool wasKicked)
        {
            _worldInSession = EntityId.None;
        }

        protected override void OnAfterAction(ModelAction action, MetaActionResult result)
        {
            OnAfterActionForCustody(action, result);
        }

        #region IPlayerModelServerListener

        public void CreateWorld(int playerLimitOverride) => EnqueueOnActorContext(() => CreateWorldImplAsync(playerLimitOverride));

        public void JoinWorld(EntityId worldId) => EnqueueOnActorContext(() => JoinWorldImplAsync(worldId));

        public void LeaveWorld() => EnqueueOnActorContext(LeaveCurrentWorld);

        public void SendWorldList()
        {
            // The allotments are read now, while the action has just found all of the player's belongings at home, so that the
            // allotments at home are all of the player's allotments.
            HashSet<EntityId> worldsWithAllotments = new HashSet<EntityId>(Model.Belongings.Allotments.Select(owned => owned.WorldId));
            EnqueueOnActorContext(() => SendWorldListToClient(worldsWithAllotments));
        }

        #endregion

        /// <summary>
        /// Creates a world and joins it, if the join can start (<see cref="CanStartJoin"/>).
        /// </summary>
        async Task CreateWorldImplAsync(int playerLimitOverride)
        {
            if (!CanStartJoin(EntityId.None))
                return;

            EntityId worldId;
            try
            {
                worldId = (await WorldCreation.CreateWorldAsync(this, SharedGameConfig, playerLimitOverride)).WorldId;
            }
            catch (Exception ex)
            {
                _log.Error(ex, "Creating a world failed");
                SendToClient(new WorldJoinFailed(EntityId.None, WorldJoinFailure.Unavailable, worldName: null));
                return;
            }

            _log.Info("Created world {WorldId}", worldId);
            await JoinAsync(worldId);
        }

        /// <summary>
        /// Joins a world, if the join can start (<see cref="CanStartJoin"/>) and the world gives the player a place.
        /// </summary>
        async Task JoinWorldImplAsync(EntityId worldId)
        {
            if (!CanStartJoin(worldId))
                return;
            await JoinAsync(worldId);
        }

        /// <summary>
        /// Returns whether a join that the client asked for can start, and tells the client why not if the player's belongings aren't
        /// home (<see cref="IsHomeForJoin"/>).
        /// <para>
        /// A join runs after the message that asked for it, so the session may have ended in between, and then there is no one to take
        /// into the world.
        /// Once the join has started, neither can change before it ends: its awaits hold the actor's mailbox, so no other message runs.
        /// </para>
        /// </summary>
        bool CanStartJoin(EntityId worldId)
        {
            if (TryGetSession() == null)
                return false;
            if (!IsHomeForJoin)
            {
                RefuseJoinWhileAway(worldId);
                return false;
            }
            return true;
        }

        /// <summary>
        /// Asks the world for a place for the session, and takes the session into the world if it gives one.
        /// Call this only after <see cref="CanStartJoin"/> has allowed the join.
        /// </summary>
        async Task JoinAsync(EntityId worldId)
        {
            WorldPlace place = await AskForPlaceInWorldAsync(worldId);
            if (place.Failure != WorldJoinFailure.None)
            {
                SendToClient(new WorldJoinFailed(worldId, place.Failure, place.WorldName));
                return;
            }

            AddWorldAssociation(worldId, place.Token, place.WorldName);
        }

        void RefuseJoinWhileAway(EntityId worldId)
        {
            _log.Warning("Refusing to go into {WorldId}: the player's belongings aren't home ({Custody}, check-in queued: {CheckInQueued})",
                worldId == EntityId.None ? "a new world" : worldId.ToString(), Model.Custody, _pendingCustody.IsCheckInQueued);
            SendToClient(new WorldJoinFailed(worldId, WorldJoinFailure.BelongingsAway, worldName: null));
        }

        /// <summary>
        /// Takes the session out of the world it is in.
        /// The world checks the player's belongings out as the session leaves, and the actor's periodic asks take over if they don't come
        /// (<see cref="RetryCustodyPeriodically"/>).
        /// </summary>
        void LeaveCurrentWorld()
        {
            if (_worldInSession == EntityId.None)
                return;

            RemoveEntityAssociation(ClientSlotGame.World);
            _worldInSession = EntityId.None;
        }

        /// <summary>
        /// The world's answer to a request for a place: why it refused, or the join's custody token; and the world's name either way.
        /// </summary>
        readonly record struct WorldPlace(WorldJoinFailure Failure, CustodyToken Token, string WorldName);

        /// <summary>
        /// Asks the world for a place for the player's session (<see cref="InternalWorldJoinRequest"/>).
        /// </summary>
        async Task<WorldPlace> AskForPlaceInWorldAsync(EntityId worldId)
        {
            // This retries a few times in case the request is refused with TryAgain=true.
            // Retryable refusals only happen when the world entity was already
            // shutting down when it got the request.
            // The retry (or something else before it) will wake it up again.

            const int NumAttempts = 3;

            for (int attempt = 0; ; attempt++)
            {
                InternalWorldJoinResponse response;
                try
                {
                    response = await EntityAskAsync(worldId, new InternalWorldJoinRequest(Model.PlayerName));
                }
                catch (EntityShard.EntityNotCreatedError)
                {
                    // The world has no database row, so it doesn't exist.
                    return new WorldPlace(WorldJoinFailure.NotFound, null, null);
                }
                catch (InternalEntityAskNotSetUpRefusal)
                {
                    // A row that was created but never set up isn't a world.
                    return new WorldPlace(WorldJoinFailure.NotFound, null, null);
                }
                catch (Exception ex)
                {
                    _log.Error(ex, "Asking world {WorldId} for a place failed", worldId);
                    return new WorldPlace(WorldJoinFailure.Unavailable, null, null);
                }

                if (response.TryAgain && attempt + 1 < NumAttempts)
                {
                    await Task.Delay(1000);
                    continue;
                }

                return new WorldPlace(response.Refusal, response.Token, response.WorldName);
            }
        }

        /// <summary>
        /// Associates the session with the world, passing on the join's custody token (<paramref name="token"/>),
        /// and starts the procedure to check in the player's belongings in to it (<see cref="CheckIn"/>).
        /// </summary>
        void AddWorldAssociation(EntityId worldId, CustodyToken token, string worldName)
        {
            AddEntityAssociation(new WorldAssociationRef(_entityId, worldId, token), removeOnSessionEnd: true);
            _worldInSession = worldId;
            CheckIn(worldName, token);
        }

        /// <summary>
        /// Builds the world list for the player's client, and sends it (<see cref="WorldListAnswer"/>).
        /// The worlds where the player owns allotments (<paramref name="worldsWithAllotments"/>) are always in the list.
        /// If the database queries fail, the message says that the list is unavailable.
        /// </summary>
        void SendWorldListToClient(HashSet<EntityId> worldsWithAllotments)
        {
            // Each ask queries the database afresh.
            // A real game with many players would cache the query across the database shards, and limit how often a client can ask.
            // The queries run off the actor, so the player's actions aren't held up meanwhile.
            int defaultPlayerLimit = SharedGameConfig.Global.MaxPlayersPerWorld;
            ContinueTaskOnActorContext(
                BuildWorldListAsync(worldsWithAllotments, defaultPlayerLimit),
                (List<WorldListEntry> worlds) => SendToClient(new WorldListAnswer(isAvailable: true, worlds)),
                (Exception ex) =>
                {
                    _log.Error(ex, "Fetching the world list failed");
                    SendToClient(new WorldListAnswer(isAvailable: false, new List<WorldListEntry>()));
                });
        }

        /// <summary>
        /// Builds the world list: the worlds with the most vacant allotments across every database shard, plus the worlds where the
        /// player owns allotments.
        /// The worlds with allotments that aren't among the top ones are fetched by id, so that they are always in the list, and they are
        /// pinned to the top (<see cref="WorldList.Compare"/>).
        /// </summary>
        static async Task<List<WorldListEntry>> BuildWorldListAsync(HashSet<EntityId> worldsWithAllotments, int defaultPlayerLimit)
        {
            MetaDatabase       database  = MetaDatabase.Get(QueryPriority.Normal);
            int                maxTop    = RuntimeOptionsRegistry.Instance.GetCurrent<GameTimingOptions>().WorldListSize;
            List<WorldSummary> summaries = await database.QueryWorldsByVacantAllotmentsAsync(maxTop);

            HashSet<EntityId> listed = new HashSet<EntityId>(summaries.Select(summary => summary.WorldId));
            summaries.AddRange(await database.GetWorldsByIdAsync(worldsWithAllotments.Where(worldId => !listed.Contains(worldId))));

            MetaTime             now     = MetaTime.Now;
            List<WorldListEntry> entries = summaries
                .Select(summary => WorldList.CreateEntry(summary, defaultPlayerLimit, ownsAllotment: worldsWithAllotments.Contains(summary.WorldId), now))
                .ToList();
            entries.Sort(WorldList.Compare);
            return entries;
        }
    }
}
