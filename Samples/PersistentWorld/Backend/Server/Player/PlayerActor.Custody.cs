using Game.Logic;
using Game.Server.Custody;
using Game.Server.World;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.Persistence;
using Metaplay.Cloud.Sharding;
using Metaplay.Core.Client;
using Metaplay.Core.Config;
using Metaplay.Core.Model;
using Metaplay.Core;
using Metaplay.Server;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System;

namespace Game.Server.Player
{
    /// <summary>
    /// The player's actor's side of custody (<see cref="CustodyRules"/>):
    /// <list type="bullet">
    /// <item>checking the player's belongings in to the world that the player's session goes into, once per join, and only when all of
    /// its belongings are at home (<see cref="CheckIn"/>, <see cref="IsHomeForJoin"/>);</item>
    /// <item>waking the custodian world when the player isn't there (<see cref="AskCustodianToCheckOut"/>),
    /// asking again periodically until the belongings are home (<see cref="RetryCustodyPeriodically"/>);</item>
    /// <item>updating the mirror (<see cref="PlayerCustody.BelongingsMirror"/>) when the world says that it has saved;</item>
    /// <item>an operator's release, when the custodian world is gone (<see cref="HandleInternalPlayerReleaseFromCustodyRequest"/>);</item>
    /// <item>delivering the check-in to its world (<see cref="DeliverCheckIn"/>), retrying periodically until the world answers, and
    /// handling the check-outs that worlds deliver (<see cref="HandleInternalCheckOutRequest"/>).</item>
    /// </list>
    /// What reaches home while a world has the belongings in custody stays there (<see cref="Belongings"/>).
    /// </summary>
    public sealed partial class PlayerActor
    {
        /// <summary>
        /// The custody actions that this actor has queued, until they run on the server's model (<see cref="OnAfterAction"/>).
        /// See <see cref="PendingCustodyActions"/> for explanation.
        /// </summary>
        readonly PendingCustodyActions _pendingCustody = new PendingCustodyActions();

        /// <summary>
        /// Starts checking in the player's belongings to the world that the session has just joined.
        /// <para>
        /// This merely enqueues the check-in action on the player model.
        /// The check-in will be sent to the world in <see cref="DeliverCheckIn"/>,
        /// after the check-in action has been run (<see cref="OnAfterActionForCustody"/>).
        /// The world's response will be handled in <see cref="ResolveCheckIn"/>.
        /// </para>
        /// </summary>
        void CheckIn(string worldName, CustodyToken token)
        {
            _log.Info("Checking the player's belongings in to {WorldId} under {Token}", token.WorldId, token);
            PlayerCheckIn checkIn = new PlayerCheckIn(worldName, token);
            _pendingCustody.OnCheckInQueued(checkIn);
            EnqueueServerAction(checkIn);
        }

        /// <summary>
        /// Returns whether the player's belongings are at home (required for creating or joining a world).
        /// <para>
        /// This is based on both the model as well as check-in actions that the server has enqueued
        /// but haven't been executed yet. We count those queued actions as "not home" as well.
        /// Otherwise, a second join could be started while a check-in was just enqueued.
        /// </para>
        /// </summary>
        bool IsHomeForJoin => Model.Custody.IsHome && !_pendingCustody.IsCheckInQueued;

        /// <summary>
        /// Called after an action has run on the server's model.
        /// If it was a queued custody action, it is no longer pending (<see cref="_pendingCustody"/>).
        /// For <see cref="PlayerCheckIn"/>, this starts delivering the check-in to the world.
        /// </summary>
        void OnAfterActionForCustody(ModelAction action, MetaActionResult result)
        {
            _pendingCustody.OnAfterAction(action);

            if (action is PlayerCheckIn && result.IsSuccess)
            {
                _saveBeforeDeliveringCheckIn = true;
                DeliverCheckIn();
            }
        }

        /// <summary>
        /// Wakes the custodian world (<see cref="InternalCheckOutPoke"/>) to trigger it to check the player's belongings out.
        /// The world will check out the belongings of any players that it no longer should have;
        /// namely, those that don't have a session or a reserved place there.
        /// <para>
        /// In particular, when a world actor wakes up, it'll check out everything it has
        /// (which it might have due to e.g. a crash), because at that time there is nobody there.
        /// </para>
        /// <para>
        /// If the world was already running, this serves the purpose of retrying the check-out
        /// in case the original check-out failed to be delivered.
        /// </para>
        /// The actor doesn't ask when the belongings are home, counting a homecoming that it has queued, or when the player's session is
        /// in the custodian world.
        /// </summary>
        void AskCustodianToCheckOut()
        {
            EntityId custodian = PlayerCustodyRules.TryGetCustodianWorld(Model, _pendingCustody);
            // A world keeps the belongings of a player whose session is in it, so asking that world would do nothing.
            if (custodian == EntityId.None || custodian == _worldInSession)
                return;

            _log.Info("The player's belongings are in the custody of {WorldId}; asking it to check them out", custodian);
            CastMessage(custodian, new InternalCheckOutPoke());
        }

        /// <summary>
        /// Custody's retries, every <see cref="CustodyRules.RetryIntervalSeconds"/> seconds while the actor runs, with or without a session:
        /// <list type="bullet">
        /// <item>The actor delivers the check-in again if the world hasn't answered it, unless a delivery of it is still in flight
        /// (<see cref="DeliverCheckIn"/>).</item>
        /// <item>It asks the custodian world for the player's belongings (<see cref="AskCustodianToCheckOut"/>).
        /// This wakes a world that stopped before it delivered its check-out, and tries again to start one that can't start.</item>
        /// </list>
        /// </summary>
        [PeriodicTimerHandler(intervalSeconds: CustodyRules.RetryIntervalSeconds)]
        void RetryCustodyPeriodically()
        {
            DeliverCheckIn();
            AskCustodianToCheckOut();
        }

        /// <summary>
        /// When the custodian world saves, it tells each player what it has in custody for this player.
        /// This records it in the custody mirror in the player model.
        /// </summary>
        [MessageHandler]
        void HandleInternalCustodyMirror(EntityId sender, InternalCustodyMirror message)
        {
            if (Model == null || PlayerCustodyRules.TryGetCustodianWorld(Model, _pendingCustody) != sender || Model.Custody.Token != message.Token)
                return;
            EnqueueServerAction(new PlayerSetCustodyMirror(message.Token, message.AsOf, message.Belongings));
        }

        /// <summary>
        /// An operator's release: brings home the belongings that a world has in custody, because that world no longer exists.
        /// This is meant for abnormal situations only, because worlds aren't normally removed.
        /// <para>
        /// The actor queues the mirror's copy to come home (<see cref="PlayerReleaseFromCustody"/>).
        /// That is a synchronized server action, which runs on the server's model only after the answer, so the actor counts the stay as
        /// ended from the moment it queues it (<see cref="_pendingCustody"/>). That way, a check-out from that world can never be taken as well.
        /// The actor saves before it answers, so the queued action is in the save.
        /// </para>
        /// </summary>
        [EntityAskHandler]
        async Task<InternalPlayerReleaseFromCustodyResponse> HandleInternalPlayerReleaseFromCustodyRequest(InternalPlayerReleaseFromCustodyRequest _)
        {
            EntityId custodian = PlayerCustodyRules.TryGetCustodianWorld(Model, _pendingCustody);
            if (custodian == EntityId.None)
                return InternalPlayerReleaseFromCustodyResponse.Refused("No world has this player's belongings in custody: they are all at home.", EntityId.None);
            CustodyToken token = Model.Custody.Token;
            if (Model.Custody.CheckIn?.Token == token)
                return InternalPlayerReleaseFromCustodyResponse.Refused($"The check-in to {custodian} hasn't been answered yet. If the world is gone, it is refused and the belongings come back by themselves.", custodian);

            PersistedWorld row = await MetaDatabase.Get(QueryPriority.Normal).TryGetAsync<PersistedWorld>(custodian.ToString());
            if (row != null)
                return InternalPlayerReleaseFromCustodyResponse.Refused($"The world {custodian} still exists: it gives the belongings back itself, as the player leaves it or as it starts.", custodian);

            PlayerCustody custody = Model.Custody;
            if (custody.BelongingsMirror == null)
                return InternalPlayerReleaseFromCustodyResponse.Refused($"The player has no copy of what {custodian} had in custody, so there is nothing to give back.", custodian);

            string released = custody.BelongingsMirror.ToString();
            _log.Warning("An operator is releasing the belongings {WorldId} had in custody ({Token}), which no longer exists: {Released}", custodian, token, released);
            PlayerReleaseFromCustody release = new PlayerReleaseFromCustody(token);
            _pendingCustody.OnHomecomingQueued(release, token);
            EnqueueServerAction(release);
            await PersistStateIntermediate();
            return InternalPlayerReleaseFromCustodyResponse.Done(custodian, token, released);
        }

        #region Delivering the player's check-in to its world

        /// <summary>
        /// Whether the model has to be saved before the check-in is next delivered.
        /// A world must never accept a check-in that isn't in the player's saved state.
        /// Otherwise a crash of the player's actor could undo the check-in after the world had accepted it: the belongings would be at home
        /// again as well as in the world, and anything that the player had dropped or traded away in the world would exist twice.
        /// <para>
        /// This is set when a check-in is made (<see cref="OnAfterActionForCustody"/>)
        /// and unset when the save is made.
        /// </para>
        /// </summary>
        bool _saveBeforeDeliveringCheckIn;

        /// <summary>
        /// True while a delivery of the check-in to the world is in flight, from the call to <see cref="DeliverCheckIn"/> until the
        /// world's answer or the ask's failure.
        /// The periodic retries don't start a second delivery meanwhile.
        /// </summary>
        bool _checkInInFlight;

        /// <summary>
        /// Starts delivering the player's check-in to its world now, unless a delivery is already in flight.
        /// The player has at most one check-in to deliver (<see cref="PlayerCustodyRules.TryGetCheckInToDeliver"/>), so there is at most one
        /// delivery in flight.
        /// <para>
        /// The actor calls this when a check-in is made, when the actor starts, when a session starts, and every
        /// <see cref="CustodyRules.RetryIntervalSeconds"/> seconds (<see cref="RetryCustodyPeriodically"/>).
        /// </para>
        /// <para>
        /// The delivery itself runs after the current message (<see cref="DeliverCheckInImplAsync"/>), because it may save first, and a save
        /// can't run in the middle of an action.
        /// It reads the model only then: during a load, the SDK runs the queued actions before the actor has the model.
        /// </para>
        /// </summary>
        void DeliverCheckIn()
        {
            if (_checkInInFlight)
                return;
            _checkInInFlight = true;
            EnqueueOnActorContext(DeliverCheckInImplAsync);
        }

        /// <summary>
        /// Delivers the player's check-in to its world, if there is one to deliver, and acts on the world's answer
        /// (<see cref="ResolveCheckIn"/>).
        /// </summary>
        async Task DeliverCheckInImplAsync()
        {
            CheckIn checkIn = PlayerCustodyRules.TryGetCheckInToDeliver(Model, _pendingCustody);
            if (checkIn == null)
            {
                _checkInInFlight = false;
                return;
            }

            if (_saveBeforeDeliveringCheckIn)
            {
                _saveBeforeDeliveringCheckIn = false;
                await PersistStateIntermediate();
            }

            // Note: we avoid plainly `await`ing asks between the player and the world,
            // to avoid deadlocks if both ask each other at the same time.
            ContinueTaskOnActorContext(
                EntityAskAsync(checkIn.WorldId, new InternalCheckInRequest(checkIn)),
                (InternalCheckInResponse response) =>
                {
                    if (ResolveCheckIn(checkIn, response.Outcome))
                        EndJoinIfRefusedByWorld(checkIn, response);
                    OnCheckInDeliveryDone(checkIn);
                },
                (Exception ex) =>
                {
                    if (CustodyAskErrors.IsNoSuchReceiver(ex))
                    {
                        // A world that doesn't exist can't have had anything in custody.
                        _log.Warning("The world of {CheckIn} doesn't exist; its belongings come home", checkIn);
                        ResolveCheckIn(checkIn, CheckInOutcome.NoSuchWorld);
                    }
                    else
                        _log.Warning("Delivering {CheckIn} failed, will retry: {Error}", checkIn, ex.Message);

                    OnCheckInDeliveryDone(checkIn);
                });
        }

        /// <summary>
        /// Called when a delivery of <paramref name="checkIn"/> is over, whether the world answered or not.
        /// <list type="bullet">
        /// <item>A new check-in, made while this delivery was in flight, goes at once.
        /// For example, the player may have taken the check-out of the same stay, come home and joined another world while this delivery
        /// waited for its timeout.</item>
        /// <item>The same check-in, if the world hasn't answered it, is delivered again by the next periodic retry
        /// (<see cref="RetryCustodyPeriodically"/>).</item>
        /// </list>
        /// </summary>
        void OnCheckInDeliveryDone(CheckIn checkIn)
        {
            _checkInInFlight = false;
            CheckIn toDeliver = PlayerCustodyRules.TryGetCheckInToDeliver(Model, _pendingCustody);
            if (toDeliver != null && toDeliver.Token != checkIn.Token)
                DeliverCheckIn();
        }

        /// <summary>
        /// Resolves the player's check-in with the world's answer, by queuing <see cref="PlayerResolveCheckIn"/>.
        /// If the world rejected the check-in (other than as stale), the action also brings the belongings home.
        /// If the check-in has been settled already (by an earlier copy of the same answer, or by the check-out of the same stay),
        /// it is ignored.
        /// <para>
        /// Returns whether the answer was acted on.
        /// </para>
        /// </summary>
        bool ResolveCheckIn(CheckIn checkIn, CheckInOutcome outcome)
        {
            CheckIn toDeliver = PlayerCustodyRules.TryGetCheckInToDeliver(Model, _pendingCustody);
            if (toDeliver == null || toDeliver.Token != checkIn.Token)
                return false;

            PlayerResolveCheckIn resolve = new PlayerResolveCheckIn(checkIn.Token, outcome);
            if (outcome.GivesBack())
                _pendingCustody.OnHomecomingQueued(resolve, checkIn.Token);
            else
                _pendingCustody.OnCheckInSettlingQueued(resolve, checkIn.Token);
            EnqueueServerAction(resolve);

            _log.Info("The world answered {CheckIn}: {Outcome}", checkIn, outcome);
            if (outcome == CheckInOutcome.Stale)
                _log.Error("{CheckIn} is still pending here, but the world knows a newer custody of this player's: the player's state went back in time. Dropping it without giving it back", checkIn);
            return true;
        }

        /// <summary>
        /// Ends the join that <paramref name="checkIn"/> was for, if the world refused the check-in for a reason that the player is told
        /// of (<see cref="CheckInOutcomeServerExtensions.ToJoinFailure"/>), such as its config not having an item type that the player holds.
        /// The session is then in the world, waiting for its character, which will never arrive.
        /// So the actor takes the session out of the world, and tells the client why the join failed (<see cref="WorldJoinFailed"/>).
        /// The belongings come home with the action that <see cref="ResolveCheckIn"/> has queued.
        /// <para>
        /// Nothing happens if the session has left the world, or ended, meanwhile: the client is no longer waiting for this join.
        /// </para>
        /// </summary>
        void EndJoinIfRefusedByWorld(CheckIn checkIn, InternalCheckInResponse response)
        {
            WorldJoinFailure failure = response.Outcome.ToJoinFailure();
            if (failure == WorldJoinFailure.None || _worldInSession != checkIn.WorldId || TryGetSession() == null)
                return;

            _log.Info("The join of {WorldId} failed: {Failure}", checkIn.WorldId, failure);
            string worldName = Model.Custody.IsCurrent(checkIn.Token) ? Model.Custody.WorldName : null;
            // The client hears why before the session leaves the world, so that it knows the reason when the world goes.
            SendToClient(new WorldJoinFailed(checkIn.WorldId, failure, worldName));
            LeaveCurrentWorld();
        }

        #endregion

        /// <summary>
        /// Handles a check-out that a world delivers.
        /// <para>
        /// If the check-out is of the player's current stay, the actor takes it, and queues <see cref="PlayerAcceptCheckOut"/> to bring
        /// the belongings home. A duplicate check-out of the same stay is refused.
        /// </para>
        /// <para>
        /// In case the check-in hasn't yet been settled (i.e. the player actor hasn't received the check-in answer from the world),
        /// then this check-out also settles the check-in.
        /// </para>
        /// </summary>
        [EntityAskHandler]
        async Task<EntityAskOk> HandleInternalCheckOutRequest(InternalCheckOutRequest request)
        {
            if (RefuseCheckOutForTesting(request.CheckOut))
                throw new InvalidEntityAsk("The player refused the check-out without deciding it, for testing (the admin API's development hook)");

            CheckOut         checkOut = request.CheckOut;
            CheckOutDecision decision = PlayerCustodyRules.DecideCheckOut(Model, checkOut, _pendingCustody);
            if (decision == CheckOutDecision.Take)
            {
                PlayerAcceptCheckOut receive = new PlayerAcceptCheckOut(checkOut);
                _pendingCustody.OnHomecomingQueued(receive, checkOut.Token);
                EnqueueServerAction(receive);

                // The player actor must save before responding.
                // This ensures the belongings taken from the check-out are not lost even if the player actor crashes afterwards;
                // the world drops its check-out, its last copy of the belongings, when it gets the answer.
                await PersistStateIntermediate();
            }
            _log.Info("Received {CheckOut}: {Decision}", checkOut, decision);

            return EntityAskOk.Instance;
        }
    }
}
