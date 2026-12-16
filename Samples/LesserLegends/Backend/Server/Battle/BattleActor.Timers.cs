using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.Server.Battle
{
    public sealed partial class BattleActor
    {
        readonly BattleTimer    _timer    = new BattleTimer();
        readonly ResultDelivery _delivery = new ResultDelivery();
        Wakelock                _deliveryWakelock;

        /// <summary>The earliest stamp the host has to act on (<see cref="BattleAttention.NextAttentionAt"/>).</summary>
        MetaTime? NextAttentionAt() => BattleAttention.NextAttentionAt(Model, _delivery.RetryAt);

        /// <summary>Arm one timer for the earliest stamp (<see cref="BattleTimer"/>).</summary>
        void Rearm()
        {
            MetaTime? next = NextAttentionAt();
            MetaTime? at = _timer.Arm(next, _options.TimerPadding);
            if (at.HasValue)
                ScheduleExecuteOnActorContext(at.Value, () => OnTimerFired(next.Value));
        }

        void OnTimerFired(MetaTime armedFor)
        {
            if (!_timer.Fire(armedFor, NextAttentionAt()))
                return;

            int actionsBefore = Model.ActionCount;
            Dispatch(armedFor);

            TimeSpan? again = _timer.Acted(armedFor, NextAttentionAt(), moved: Model.ActionCount != actionsBefore);
            if (again.HasValue)
            {
                _log.Warning("The stamp {Stamp} lapsed without moving the battle; looking again in a second", armedFor);
                ScheduleExecuteOnActorContext(again.Value, () => OnTimerFired(armedFor));
            }
            AfterActions();
        }

        void Dispatch(MetaTime stamp)
        {
            Attention due = BattleAttention.Due(Model, _delivery.RetryAt, stamp);
            switch (due.Kind)
            {
                case AttentionKind.Deadline:
                    OnDeadlineLapsed(Model.Pacing.DeadlineKind);
                    break;

                case AttentionKind.Grace:
                    foreach (int seat in due.GraceSeats)
                    {
                        _log.Info("Seat {Seat}'s grace ran out; the sidekick takes the seat", seat);
                        Publish(new BattleCoverSeat(seat));
                    }
                    break;

                case AttentionKind.ResultRetry:
                    DeliverResults();
                    break;
            }
        }

        void OnDeadlineLapsed(BattleDeadlineKind kind)
        {
            switch (kind)
            {
                case BattleDeadlineKind.Muster:
                    _log.Info("The muster closed on its deadline");
                    Publish(new BattleDeadlineLapsed(BattleDeadlineKind.Muster, NewSeed()));
                    break;

                case BattleDeadlineKind.Turn:
                    // A retreat nobody answered goes through. Otherwise the sidekick policy finishes every hero
                    // still acting, and the last one to end its turn lets the enemies act.
                    if (Model.RetreatCalledBy != BattleSeats.None)
                    {
                        Publish(new BattleDeadlineLapsed(BattleDeadlineKind.Turn, NewSeed()));
                        break;
                    }
                    int round = Model.Round;
                    for (int seat = 0; seat < BattleSeats.Count; seat++)
                    {
                        if (Model.Round == round && Model.IsHeroActing(seat))
                        {
                            _log.Info("Seat {Seat} did not finish its turn in time; the sidekick policy finishes it", seat);
                            PlayOut(seat);
                        }
                    }
                    break;
            }
        }

        #region Result delivery

        void StartResultDelivery()
        {
            if (!_delivery.TryStart())
                return;
            _log.Info("The battle is over: {Outcome}, score {Score}, {Tier}", Model.Result.Outcome, Model.Result.FinalScore, Model.Result.Tier);
            try
            {
                _deliveryWakelock = CreateWakelock(ResultDelivery.WakelockDuration(_options.ResultRetryInterval, _options.ResultDeliveryAttempts));
            }
            catch (EntityAlreadyShuttingDownException)
            {
                // The battle ended while its host was already stopping, as when the last session left during a node's
                // shutdown. Nothing can keep the host up for the retries, so the results go out until it stops.
                _log.Warning("The battle ended while its host was stopping; its results may not reach every player");
            }
            EnqueueOnActorContext(DeliverResults);
        }

        /// <summary>
        /// Offer the result to every account still owed one. The battle goes on handling messages while the offers are
        /// out: a player's account can be asking the battle whether the player is still seated at that moment
        /// (<see cref="InternalBattleProbeRequest"/>), and it takes the offer only after the battle has answered.
        /// </summary>
        void DeliverResults()
        {
            _delivery.BeginAttempt();

            List<ResultRecipient> recipients = ResultDelivery.Recipients(Model);
            List<Task<Exception>> offers     = new List<Task<Exception>>();
            foreach (ResultRecipient recipient in recipients)
            {
                BattleSeat partner = recipient.Partner;
                offers.Add(CatchFailureAsync(EntityAskAsync(recipient.Roster.PlayerId, new InternalBattleRecordResultRequest(
                    _entityId, recipient.Roster.Hero, Model.Result, partner?.Name, partner?.Kind == SeatKind.Sidekick, recipient.Roster.TestDrive, recipient.OtherHeroes))));
            }

            ContinueTaskOnActorContext(Task.WhenAll(offers), failures => OnResultsOffered(recipients, failures), handleFailure: null);
        }

        /// <summary>The failure an offer ended with, or null when the account took it.</summary>
        static async Task<Exception> CatchFailureAsync(Task offer)
        {
            try
            {
                await offer.ConfigureAwait(false);
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }

        void OnResultsOffered(List<ResultRecipient> recipients, Exception[] failures)
        {
            for (int ndx = 0; ndx < recipients.Count; ndx++)
            {
                ResultRecipient recipient = recipients[ndx];
                EntityId        playerId  = recipient.Roster.PlayerId;
                if (failures[ndx] != null)
                {
                    _log.Warning("Offering the result to {PlayerId} failed ({Error})", playerId, failures[ndx].Message);
                    continue;
                }
                foreach (int seat in recipient.Seats)
                    Publish(new BattleSetResultAck(seat));
                _log.Info("{PlayerId} has recorded the result for seats {Seats}", playerId, string.Join(", ", recipient.Seats));
            }

            DeliveryOutcome outcome = _delivery.EndAttempt(Model.AllSeatsAcked, MetaTime.Now, _options.ResultDeliveryAttempts, _options.ResultRetryInterval);
            if (outcome == DeliveryOutcome.GaveUp)
                _log.Error("Gave up delivering the result of {BattleId} after {Attempts} attempts", _entityId, _delivery.Attempts);
            if (outcome != DeliveryOutcome.Retry)
            {
                _deliveryWakelock?.Dispose();
                _deliveryWakelock = null;
            }

            Rearm();
        }

        #endregion
    }
}
