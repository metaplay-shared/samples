using Game.Logic;
using Game.Server.Custody;
using Metaplay.Cloud.Application;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core.Client;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;
using Metaplay.Core;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using Metaplay.Server;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;
using System;

namespace Game.Server.World
{
    /// <summary>
    /// The world's actor's side of custody (<see cref="CustodyRules"/>):
    /// <list type="bullet">
    /// <item>accepting the check-ins of players' belongings (<see cref="ReceiveCheckIn"/>);</item>
    /// <item>checking them out as the players' sessions leave, or the custody is otherwise stale (<see cref="CheckOut"/>,
    /// <see cref="CheckOutUnattended"/>);</item>
    /// <item>telling each player, after each save, what its belongings in custody were, for its mirror (<see cref="TellMirrors"/>);</item>
    /// <item>delivering the check-outs to the players (<see cref="DeliverCheckOut"/>),
    /// retrying periodically until each is answered (<see cref="RetryCustodyPeriodically"/>), and
    /// handling the check-ins that players deliver (<see cref="HandleInternalCheckInRequest"/>).</item>
    /// </list>
    /// </summary>
    public sealed partial class WorldActor
    {
        /// <summary>
        /// The checksum of the belongings in custody that each player's mirror was last told of (<see cref="InternalCustodyMirror"/>), so
        /// that a save that changed nothing of a player's belongings in custody sends the player nothing.
        /// </summary>
        readonly Dictionary<EntityId, uint> _mirroredCustodyChecksums = new Dictionary<EntityId, uint>();

        /// <summary>
        /// The players whose belongings in custody have changed since the debug check last compared their private copy
        /// (<see cref="CheckOwnBelongingsInCustody"/>).
        /// </summary>
        readonly HashSet<EntityId> _custodyChecksDue = new HashSet<EntityId>();

        /// <summary>
        /// Whether the world checks the owners' private copies of their belongings in custody against the server's after each change
        /// (<see cref="WorldCheckOwnBelongingsInCustody"/>).
        /// It does where the environment's development features are on: locally, and in Develop.
        /// </summary>
        static bool IsCustodyCheckOn => RuntimeOptionsRegistry.Instance.GetCurrent<EnvironmentOptions>().EnableDevelopmentFeatures;

        /// <summary>
        /// Returns whether the player has a session here, whether its character has arrived or not, or a place reserved for a session that is
        /// on its way, from any join.
        /// The world checks out the belongings in custody of a player who has neither (<see cref="CheckOutUnattended"/>).
        /// </summary>
        bool HasPlaceForPlayer(EntityId playerId)
        {
            _admissions.RemoveExpired(MetaTime.Now);
            return _admissions.IterateOccupants().Contains(playerId);
        }

        /// <summary>
        /// Returns whether the player has the place reserved here, or the session here, of the join that <paramref name="token"/> was made
        /// for (<see cref="WorldAdmissions.HasPlaceForCustody"/>).
        /// The world accepts a new check-in only if this is true for its token (<see cref="CustodyRules.DecideCheckIn"/>).
        /// </summary>
        bool HasPlaceForCustody(CustodyToken token)
        {
            _admissions.RemoveExpired(MetaTime.Now);
            return _admissions.HasPlaceForCustody(token);
        }

        /// <summary>
        /// Decides on a check-in delivered to the world, by its custody token (<see cref="CustodyRules.DecideCheckIn"/>), and accepts it
        /// if it is new.
        /// Returns the answer for the player, and whether the check-in was accepted just now.
        /// </summary>
        (InternalCheckInResponse Answer, bool IsNewlyAccepted) ReceiveCheckIn(CheckIn checkIn)
        {
            (CheckInOutcome outcome, bool isNewlyAccepted, ItemTypeId unknown) = CustodyRules.DecideCheckIn(Model, checkIn, HasPlaceForCustody(checkIn.Token));
            (InternalCheckInResponse Answer, bool IsNewlyAccepted) result = (new InternalCheckInResponse(outcome), isNewlyAccepted);

            if (outcome != CheckInOutcome.Accepted)
            {
                if (outcome == CheckInOutcome.UnknownItems)
                {
                    // This happens when a new config with a new item type has been published, and the world hasn't restarted onto it yet.
                    // It does so at its next config check (WorldActor.Config.cs).
                    _log.Info("Refused {CheckIn}: the world's config ({ConfigId}) can't represent item type '{ItemType}'", checkIn, _activeGameConfig.BaselineStaticGameConfigId, unknown);
                }
                else
                    _log.Info("Refused {CheckIn}: {Outcome}", checkIn, outcome);

                return result;
            }

            if (!isNewlyAccepted)
            {
                _log.Info("Received {CheckIn}: a re-delivery of an already accepted check-in; not changing anything", checkIn);
                return result;
            }

            CustodyRules.AcceptCheckIn(Model, checkIn);
            // Send the owner's client the custody state of this player.
            // This is what populates Model.Custody.ByPlayer[playerId] on the client
            // in the typical case where the check-in arrived after the session subscribed to the world.
            // It is sent before the character arrives (TryArrive below), so that the owner's client never has its character without
            // its belongings in custody.
            EntityId playerId = checkIn.PlayerId;
            ExecuteActionPerMember(playerId, new WorldSetOwnBelongingsInCustody(playerId, MetaSerialization.CloneTagged(Model.Custody.ByPlayer[playerId], MetaSerializationFlags.IncludeAll, Model.LogicVersion, Model.GameConfig)));
            // The character arrives if the player's current session entered with this token and is waiting for the check-in.
            TryArrive(checkIn.Token);
            return result;
        }

        /// <summary>
        /// Starts the check-out procedure for the player.
        /// Updates the world's bookkeeping and starts delivering the check-out, after saving the state (<see cref="DeliverCheckOut"/>).
        /// </summary>
        void CheckOut(EntityId playerId, string why)
        {
            BelongingsInCustody inCustody = Model.Custody.ByPlayer.GetValueOrDefault(playerId);
            if (inCustody == null)
                return;
            if (_checkOutsHeld)
            {
                _numCheckOutsHeldBack++;
                _log.Warning("Holding back the check-out of {PlayerId} ({Why}): check-outs are held, for testing", playerId, why);
                return;
            }
            _log.Info("Checking out the belongings of {PlayerId}: {Why}", playerId, why);
            ExecuteAction(new WorldCheckOut(playerId));
            _saveBeforeDeliveringCheckOuts = true;
            DeliverCheckOut(inCustody.Token);
            _mirroredCustodyChecksums.Remove(playerId);
        }

        /// <summary>
        /// Checks out the belongings in custody of every player who has neither a session here nor a place reserved for one.
        /// This can happen for example if:
        /// <list type="bullet">
        /// <item>A player's check-in was delivered, but the session never subscribed to the world.
        /// This is rare but possible, if the session ended during the check-in procedure.
        /// In this case, the check-out happens when the reserved admission expires.</item>
        /// <item>The world actor had crashed while there were still players in it.
        /// In this case, it'll check out those players the next time it wakes up.</item>
        /// </list>
        /// </summary>
        void CheckOutUnattended(string why)
        {
            if (Model == null || Model.Custody.ByPlayer.Count == 0)
                return;
            foreach (EntityId playerId in Model.Custody.ByPlayer.Keys.ToList())
            {
                if (!HasPlaceForPlayer(playerId))
                    CheckOut(playerId, why);
            }
        }

        /// <summary>
        /// Custody's retries, every <see cref="CustodyRules.RetryIntervalSeconds"/> seconds while the actor runs.
        /// <list type="bullet">
        /// <item>The world checks out the belongings of every player who has neither a session nor a place here
        /// (<see cref="CheckOutUnattended"/>).
        /// This catches a reservation that lapsed after the belongings were checked in, with no session ever arriving.</item>
        /// <item>It delivers again each check-out that hasn't been answered, unless a delivery of it is still in flight
        /// (<see cref="DeliverCheckOuts"/>).</item>
        /// </list>
        /// </summary>
        [PeriodicTimerHandler(intervalSeconds: CustodyRules.RetryIntervalSeconds)]
        void RetryCustodyPeriodically()
        {
            // A row that was created but never set up has no model, and nothing in custody.
            if (Model == null)
                return;
            CheckOutUnattended("no session or place here");
            DeliverCheckOuts();
        }

        /// <summary>
        /// Called after each action.
        /// Used for the debug check of comparing a player's belongings in custody between server and client (<see cref="WorldCheckOwnBelongingsInCustody"/>).
        /// </summary>
        protected override void OnAfterAction(ModelAction action, MetaActionResult result)
        {
            if (!result.IsSuccess)
                return;

            if (IsCustodyCheckOn)
            {
                // An action that may have changed belongings in custody: the check compares the owners' copies soon.
                if (action is IBelongingsInCustodyAction custodyAction)
                {
                    foreach (EntityId owner in custodyAction.GetOwnersOfBelongingsInCustody())
                        ScheduleCustodyCheck(owner);
                }
            }
        }

        void ScheduleCustodyCheck(EntityId playerId)
        {
            if (_custodyChecksDue.Count == 0)
                EnqueueOnActorContext(CheckOwnBelongingsInCustody);
            _custodyChecksDue.Add(playerId);
        }

        /// <summary>
        /// The debug check: sends each owner whose belongings in custody have changed on the server
        /// (<see cref="WorldCheckOwnBelongingsInCustody"/>).
        /// The owner's client compares it with its own copy.
        /// </summary>
        void CheckOwnBelongingsInCustody()
        {
            if (Model == null)
                return;
            foreach (EntityId playerId in _custodyChecksDue)
            {
                if (!Model.Characters.ContainsKey(playerId))
                    continue;
                BelongingsInCustody inCustody = Model.Custody.ByPlayer.GetValueOrDefault(playerId);
                uint                expected  = ChecksumUtil.ComputeHashForMetaSerialized(inCustody, MetaSerializationFlags.ComputeChecksum, Model.LogicVersion);
                ExecuteActionPerMember(playerId, new WorldCheckOwnBelongingsInCustody(playerId, expected));
            }
            _custodyChecksDue.Clear();
        }

        /// <summary>
        /// Called when a save has been written.
        /// Tells each player who is here (whose character is in the world), and whose belongings the world has in custody, what those
        /// belongings were, so the player can update its mirror (<see cref="PlayerCustody.RefreshMirror"/>),
        /// if the belongings have changed since the player was last told.
        /// </summary>
        void TellMirrors()
        {
            if (Model == null)
                return;
            MetaTime asOf = MetaTime.Now;
            foreach ((EntityId playerId, BelongingsInCustody inCustody) in Model.Custody.ByPlayer)
            {
                if (!Model.Characters.ContainsKey(playerId))
                    continue;
                uint checksum = ChecksumUtil.ComputeHashForMetaSerialized(inCustody, MetaSerializationFlags.ComputeChecksum, Model.LogicVersion);
                if (_mirroredCustodyChecksums.TryGetValue(playerId, out uint told) && told == checksum)
                    continue;
                _mirroredCustodyChecksums[playerId] = checksum;
                CastMessage(playerId, new InternalCustodyMirror(inCustody.Token, asOf, MetaSerialization.CloneTagged(inCustody.Belongings, MetaSerializationFlags.IncludeAll, Model.LogicVersion, Model.GameConfig)));
            }
        }

        #region Delivering check-outs to players, and receiving players' check-ins

        /// <summary>
        /// After the SDK's final save, as the actor stops, tells the players who are here what their belongings in custody were at that
        /// save, for their mirrors, as after any other save.
        /// </summary>
        protected override async Task OnShutdown()
        {
            await base.OnShutdown();
            TellMirrors();
        }

        /// <summary>
        /// Whether the model has to be saved before the next check-out is delivered.
        /// A player must never take a check-out that isn't in the world's saved state.
        /// Otherwise a crash of the world could undo what went into the check-out after the player had taken it.
        /// For example, a stack that the player picked up just before leaving would be back on the ground, and also in the belongings
        /// that came home.
        /// <para>
        /// If the check-out delivery is a retry, a save is not needed before the delivery.
        /// It's only needed for new check-outs.
        /// </para>
        /// </summary>
        bool _saveBeforeDeliveringCheckOuts;

        /// <summary>
        /// The check-outs whose delivery is in flight, by custody token: from the call to <see cref="DeliverCheckOut"/> until the player's
        /// answer or the ask's failure.
        /// The periodic retries don't start a second delivery of one meanwhile.
        /// It is kept only in memory, so a world that starts has none in flight, and delivers all of its check-outs.
        /// </summary>
        readonly HashSet<CustodyToken> _checkOutsInFlight = new HashSet<CustodyToken>();

        /// <summary>
        /// Starts delivering each of the world's check-outs that has no delivery in flight (<see cref="DeliverCheckOut"/>).
        /// The world does this as it starts, when a player's actor wakes it (<see cref="HandleInternalCheckOutPoke"/>), and every
        /// <see cref="CustodyRules.RetryIntervalSeconds"/> seconds (<see cref="RetryCustodyPeriodically"/>).
        /// </summary>
        void DeliverCheckOuts()
        {
            foreach (CheckOut checkOut in Model.CheckOuts)
                DeliverCheckOut(checkOut.Token);
        }

        /// <summary>
        /// Starts delivering the check-out identified by <paramref name="token"/> now, unless a delivery of it is already in flight.
        /// </summary>
        void DeliverCheckOut(CustodyToken token)
        {
            if (!_checkOutsInFlight.Add(token))
                return;
            // Actual delivery is split into an async method because it may need to persist the state.
            EnqueueOnActorContext(() => DeliverCheckOutImplAsync(token));
        }

        /// <summary>
        /// Delivers the check-out identified by <paramref name="token"/>, if the world still has it, and acts on the player's answer.
        /// Should be called only via <see cref="DeliverCheckOut"/> which does the in-flight bookkeeping first.
        /// </summary>
        async Task DeliverCheckOutImplAsync(CustodyToken token)
        {
            CheckOut checkOut = Model.CheckOuts.Find(unanswered => unanswered.Token == token);
            if (checkOut == null)
            {
                _checkOutsInFlight.Remove(token);
                return;
            }

            if (_saveBeforeDeliveringCheckOuts)
            {
                _saveBeforeDeliveringCheckOuts = false;
                await PersistStateIntermediate();
            }

            // Note: we avoid plainly `await`ing asks between the player and the world,
            // to avoid deadlocks if both ask each other at the same time.
            ContinueTaskOnActorContext(
                EntityAskAsync(checkOut.PlayerId, new InternalCheckOutRequest(checkOut)),
                (EntityAskOk _) =>
                {
                    _checkOutsInFlight.Remove(token);
                    DropCheckOut(token);
                },
                (Exception ex) =>
                {
                    _checkOutsInFlight.Remove(token);
                    if (CustodyAskErrors.IsNoSuchReceiver(ex))
                    {
                        // A player that doesn't exist can't take anything, so its check-out is dropped too.
                        _log.Warning("The player of check-out {Token} doesn't exist; dropping it", token);
                        DropCheckOut(token);
                    }
                    else
                    {
                        // The next periodic retry delivers it again (RetryCustodyPeriodically).
                        _log.Warning("Delivering check-out {Token} failed, will retry: {Error}", token, ex.Message);
                    }
                });
        }

        /// <summary>
        /// Drops a check-out that is considered finished and doesn't need to be delivered anymore.
        /// The player may have:
        /// <list type="bullet">
        /// <item>taken it;</item>
        /// <item>refused it because the player took it already, if this was a redelivery after a previous answer was lost;</item>
        /// <item>refused it because the stay had already ended in another way, e.g. this world was restored from an older save;</item>
        /// <item>refused it because the player has been deleted.</item>
        /// </list>
        /// </summary>
        void DropCheckOut(CustodyToken token)
        {
            Model.CheckOuts.RemoveAll(checkOut => checkOut.Token == token);
        }

        /// <summary>
        /// Handles a check-in that a player delivers to the world (<see cref="ReceiveCheckIn"/>).
        /// </summary>
        [EntityAskHandler]
        async Task<InternalCheckInResponse> HandleInternalCheckInRequest(InternalCheckInRequest request)
        {
            // A row that was created but never set up isn't a world, so nothing can be given to it.
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();
            if (RefuseCheckInForTesting(request.CheckIn))
                throw new InvalidEntityAsk("The world refused the check-in without deciding it, for testing (the admin API's development hook)");

            (InternalCheckInResponse answer, bool isNewlyAccepted) = ReceiveCheckIn(request.CheckIn);

            // A newly accepted check-in means the world has taken the belongings into custody.
            // The player reacts to that by dropping its check-in, which carries the belongings.
            // Therefore, we must persist the world's state here to ensure the belongings
            // don't get lost if the world crashes after this.
            // Note that the player does still remember the belongings in its "custody mirror" (PlayerCustody.BelongingsMirror),
            // but that is not meant to be relied on as part of the custody protocol proper.
            if (isNewlyAccepted)
                await PersistStateIntermediate();

            return answer;
        }

        /// <summary>
        /// Handles a player's poke, which asks for the player's belongings back.
        /// <para>
        /// This does the same thing as <see cref="RetryCustodyPeriodically"/>,
        /// but exists for two reasons:
        /// <list type="bullet">
        /// <item>This does it right away instead of waiting for the periodic retry.</item>
        /// <item>The message also serves to wake up this world actor in case it had been shut down.
        /// The periodic retry only runs while the actor is already running.</item>
        /// </list>
        /// </para>
        /// <para>
        /// In effect, this just starts check-outs for players that should no longer be here,
        /// and starts new deliveries of pending check-outs.
        /// It does this for all players involved, regardless of which player sent the poke.
        /// </para>
        /// </summary>
        [MessageHandler]
        void HandleInternalCheckOutPoke(InternalCheckOutPoke _)
        {
            // A row that was created but never set up has no model, and nothing in custody.
            if (Model == null)
                return;
            CheckOutUnattended("asked by a player with no session or place here");
            DeliverCheckOuts();
        }

        #endregion
    }
}
