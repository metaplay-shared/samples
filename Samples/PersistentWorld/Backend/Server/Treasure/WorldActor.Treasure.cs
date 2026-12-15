using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System;
using System.Threading.Tasks;

namespace Game.Server.World
{
    /// <summary>
    /// Asks a world for its treasure's status, for the LiveOps Dashboard.
    /// The world answers with <see cref="InternalWorldTreasureResponse"/>.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldTreasureStatusRequest, MessageDirection.ServerInternal)]
    public class InternalWorldTreasureStatusRequest : EntityAskRequest<InternalWorldTreasureResponse>
    {
    }

    /// <summary>
    /// Asks a world to bury a treasure now, whatever its timer says, for the LiveOps Dashboard.
    /// The world refuses while a treasure is already waiting to be found.
    /// It answers with <see cref="InternalWorldTreasureResponse"/>, after it has saved the change.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldBuryTreasureRequest, MessageDirection.ServerInternal)]
    public class InternalWorldBuryTreasureRequest : EntityAskRequest<InternalWorldTreasureResponse>
    {
        /// <summary>
        /// A tile to bury the treasure as near to as the layout allows, or null for anywhere.
        /// <para>
        /// This is used for testing: for convenience, tests bury the treasure next to a player (<c>TreasureAdminApi.BuryAsync</c>).
        /// Normal usage via dashboard doesn't use this.
        /// </para>
        /// </summary>
        public IntVector2? Near { get; private set; }

        InternalWorldBuryTreasureRequest() { }

        public InternalWorldBuryTreasureRequest(IntVector2? near)
        {
            Near = near;
        }
    }

    /// <summary>
    /// Asks a world to remove the treasure waiting to be found and start the timer for the next one, for the LiveOps Dashboard.
    /// The world refuses if no treasure is waiting.
    /// It answers with <see cref="InternalWorldTreasureResponse"/>, after it has saved the change.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldRemoveTreasureRequest, MessageDirection.ServerInternal)]
    public class InternalWorldRemoveTreasureRequest : EntityAskRequest<InternalWorldTreasureResponse>
    {
    }

    /// <summary>
    /// Asks a world to set its own treasure burial interval, or to clear it, for the LiveOps Dashboard.
    /// It answers with <see cref="InternalWorldTreasureResponse"/>, after it has saved the change.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldSetTreasureIntervalRequest, MessageDirection.ServerInternal)]
    public class InternalWorldSetTreasureIntervalRequest : EntityAskRequest<InternalWorldTreasureResponse>
    {
        /// <summary>
        /// The interval, or null to use the configured one.
        /// It is from <see cref="TreasureConfigValidation.MinBurialInterval"/> to <see cref="TreasureConfigValidation.MaxBurialInterval"/>,
        /// which the admin API checks.
        /// </summary>
        public MetaDuration? IntervalOverride { get; private set; }

        InternalWorldSetTreasureIntervalRequest() { }

        public InternalWorldSetTreasureIntervalRequest(MetaDuration? intervalOverride)
        {
            IntervalOverride = intervalOverride;
        }
    }

    /// <summary>A world's treasure as an operator sees it: everything, the server-only part included.</summary>
    [MetaSerializable]
    public class TreasureStatus
    {
        [MetaMember(1)]  public bool           IsBuried         { get; private set; }
        [MetaMember(2)]  public int            TreasureId       { get; private set; }
        [MetaMember(3)]  public TreasureHintId HintLabel        { get; private set; }
        [MetaMember(4)]  public TreasureRegion Region           { get; private set; }
        [MetaMember(5)]  public MetaTime?      BuriedAt         { get; private set; }
        [MetaMember(6)]  public IntVector2?    Tile             { get; private set; }
        [MetaMember(7)]  public ItemBundle     Contents         { get; private set; }
        [MetaMember(8)]  public MetaTime?      NextBurialAt     { get; private set; }
        [MetaMember(9)]  public MetaDuration?  IntervalOverride { get; private set; }

        /// <summary>How many tiles of the world's layout a treasure can be buried on.</summary>
        [MetaMember(10)] public int            NumCandidates    { get; private set; }

        TreasureStatus() { }

        /// <summary>The status of <paramref name="model"/>'s treasure. The model's game config must be set, and have its layout.</summary>
        public static TreasureStatus Of(WorldModel model)
        {
            BuriedTreasure  buried  = model.Treasure.Buried;
            TreasureSecrets secrets = model.TreasureSecrets;
            return new TreasureStatus
            {
                IsBuried         = buried != null,
                TreasureId       = buried?.Id ?? 0,
                HintLabel        = buried?.HintLabel,
                Region           = buried?.Region ?? TreasureRegion.Center,
                BuriedAt         = buried?.BuriedAt,
                Tile             = buried != null ? secrets.Tile : null,
                Contents         = buried != null ? secrets.Contents : null,
                NextBurialAt     = buried == null ? secrets.NextBurialAt : null,
                IntervalOverride = secrets.IntervalOverride,
                NumCandidates    = model.Layout.TreasureSpots.Count,
            };
        }
    }

    /// <summary>
    /// The world's answer to each of the operators' treasure requests (<see cref="InternalWorldTreasureStatusRequest"/> and the
    /// changes): the treasure's status, and why a change was refused, if it was.
    /// The world saves a change before it answers, so that a change that the operator is told of is kept even if the world then
    /// crashes.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldTreasureResponse, MessageDirection.ServerInternal)]
    public class InternalWorldTreasureResponse : EntityAskResponse
    {
        public TreasureStatus Status  { get; private set; }

        /// <summary>Why the change asked for wasn't made, or null if it was (or only the status was asked for).</summary>
        public string         Refusal { get; private set; }

        InternalWorldTreasureResponse() { }

        public InternalWorldTreasureResponse(TreasureStatus status, string refusal)
        {
            Status  = status;
            Refusal = refusal;
        }
    }

    /// <summary>
    /// The world's actor's side of the buried treasure (<see cref="TreasureRules"/>).
    /// The treasure's "secret part" is where it is, what it holds and when the next one is buried, and only the server knows it.
    /// <list type="bullet">
    /// <item>When a treasure is due, the actor buries one.
    /// It chooses the tile and draws the contents with a random generator of its own, which no client can predict.
    /// It puts the outcome in an action, which carries the secret part in <c>[ServerOnly]</c> members that the SDK leaves out when it
    /// sends the action to clients.</item>
    /// <item>A dig is a world action (<see cref="WorldDig"/>). Its outcome is decided on the server, based on the secret part.</item>
    /// <item>After a find, the actor schedules the next treasure (<see cref="OnTreasureFound"/>).</item>
    /// <item>The actor also answers the operators' treasure controls.</item>
    /// </list>
    /// </summary>
    public sealed partial class WorldActor
    {
        /// <summary>The server's own randomness for treasure: where it is buried, what it holds, and when the next comes.</summary>
        readonly RandomPCG _treasureRandom = RandomPCG.CreateNew();

        /// <summary>
        /// Updates treasure state every now and then.
        /// </summary>
        [PeriodicTimerHandler(intervalSeconds: 5)]
        void CheckTreasure()
        {
            if (Model != null)
                UpdateTreasure();
        }

        /// <summary>
        /// Schedules the next treasure if none is scheduled, or buries the scheduled one once it is due.
        /// </summary>
        void UpdateTreasure()
        {
            // Nothing changes while a treasure is buried, and a world whose layout has nowhere to bury a treasure never gets one.
            if (Model.Layout.TreasureSpots.Count == 0 || Model.Treasure.Buried != null)
                return;

            MetaTime now = MetaTime.Now;
            // Schedule the next treasure if not scheduled yet.
            if (Model.TreasureSecrets.NextBurialAt == null)
            {
                Model.TreasureSecrets.Schedule(now + NextBurialDelay(), Model.TreasureSecrets.IntervalOverride);
                return;
            }
            // Bury the treasure when the burial time is reached.
            if (TreasureRules.IsBurialDue(Model, now))
                TryBuryTreasure(near: null, out string _);
        }

        MetaDuration NextBurialDelay() => TreasureRules.NextBurialDelay(Model.SharedConfig, Model.TreasureSecrets.IntervalOverride, _treasureRandom);

        /// <summary>
        /// Buries a treasure now, unless one is already buried or the map has no tiles that a treasure can be buried on.
        /// Returns whether it was buried, and if not, why not in <paramref name="refusal"/>.
        /// </summary>
        bool TryBuryTreasure(IntVector2? near, out string refusal)
        {
            refusal = null;
            if (Model.Treasure.Buried != null)
            {
                refusal = "A treasure is already buried in this world.";
                return false;
            }
            TreasureBurial burial = TreasureRules.TryChooseBurial(Model, _treasureRandom, near);
            if (burial == null)
            {
                refusal = "This world's map has no tiles a treasure can be buried on.";
                return false;
            }

            _log.Info("Burying treasure {TreasureId}", Model.Treasure.NextId);
            _log.Debug("Treasure {TreasureId} is on {Tile} and holds {Contents}", Model.Treasure.NextId, burial.Tile, burial.Contents);
            ExecuteAction(new WorldBuryTreasure(burial));
            return true;
        }

        /// <summary>
        /// Called when a player has found the treasure (<see cref="WorldDig"/>).
        /// The next treasure will be scheduled.
        /// <para>
        /// The dig action calls this while it runs, so the scheduling waits until the actor has finished handling the action.
        /// </para>
        /// </summary>
        public void OnTreasureFound(EntityId playerId)
        {
            _log.Info("{PlayerId} found the treasure", playerId);
            EnqueueOnActorContext(() =>
            {
                if (Model != null)
                    UpdateTreasure();
            });
        }

        /// <summary>Answers an operator's question about the world's treasure.</summary>
        [EntityAskHandler]
        InternalWorldTreasureResponse HandleInternalWorldTreasureStatusRequest(InternalWorldTreasureStatusRequest _)
        {
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();
            return new InternalWorldTreasureResponse(TreasureStatus.Of(Model), refusal: null);
        }

        /// <summary>Buries a treasure now, for an operator, unless one is already waiting to be found.</summary>
        [EntityAskHandler]
        async Task<InternalWorldTreasureResponse> HandleInternalWorldBuryTreasureRequest(InternalWorldBuryTreasureRequest request)
        {
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();
            if (!TryBuryTreasure(request.Near, out string refusal))
                return new InternalWorldTreasureResponse(TreasureStatus.Of(Model), refusal);

            await PersistStateIntermediate();
            return new InternalWorldTreasureResponse(TreasureStatus.Of(Model), refusal: null);
        }

        /// <summary>Removes the treasure waiting to be found, for an operator, and schedules the next one.</summary>
        [EntityAskHandler]
        async Task<InternalWorldTreasureResponse> HandleInternalWorldRemoveTreasureRequest(InternalWorldRemoveTreasureRequest _)
        {
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();
            if (Model.Treasure.Buried == null)
                return new InternalWorldTreasureResponse(TreasureStatus.Of(Model), "There is no treasure to remove.");

            _log.Info("An operator removed treasure {TreasureId}", Model.Treasure.Buried.Id);
            ExecuteAction(new WorldRemoveTreasure());
            UpdateTreasure();
            await PersistStateIntermediate();
            return new InternalWorldTreasureResponse(TreasureStatus.Of(Model), refusal: null);
        }

        /// <summary>Sets or clears the world's own burial interval, for an operator.</summary>
        [EntityAskHandler]
        async Task<InternalWorldTreasureResponse> HandleInternalWorldSetTreasureIntervalRequest(InternalWorldSetTreasureIntervalRequest request)
        {
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();

            // While no treasure is buried, the next one is rescheduled from now with the new interval.
            // A treasure that is already buried is left alone.
            MetaDuration? interval = request.IntervalOverride;
            MetaTime?     next     = Model.Treasure.Buried != null ? Model.TreasureSecrets.NextBurialAt
                : MetaTime.Now + TreasureRules.NextBurialDelay(Model.SharedConfig, interval, _treasureRandom);
            Model.TreasureSecrets.Schedule(next, interval);
            await PersistStateIntermediate();
            return new InternalWorldTreasureResponse(TreasureStatus.Of(Model), refusal: null);
        }
    }
}
