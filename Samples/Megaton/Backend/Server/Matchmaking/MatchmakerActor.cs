using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Cloud.Sharding;
using Metaplay.Core;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Server
{
    [EntityConfig]
    public class MatchmakerConfig : EphemeralEntityConfig
    {
        public override EntityKind        EntityKind           => EntityKindGame.Matchmaker;
        public override Type              EntityActorType      => typeof(MatchmakerActor);
        // Singleton service: exactly one matchmaker exists across the whole cluster.
        public override NodeSetPlacement  NodeSetPlacement     => NodeSetPlacement.Service;
        public override IShardingStrategy ShardingStrategy     => ShardingStrategies.CreateSingletonService();
        public override TimeSpan          ShardShutdownTimeout => TimeSpan.FromSeconds(5);
    }

    /// <summary>
    /// Holds the queue of players waiting for a match and forms matches from it by the rules in
    /// <see cref="MatchmakingPolicy"/>. The design is described in <c>docs/design/matchmaking.md</c>.
    /// <para>
    /// The queue is in memory only. A matchmaker that restarts starts with an empty queue, and each waiting player's
    /// actor then ends its own search after <see cref="MatchmakingOptions.SearchTimeout"/>.
    /// </para>
    /// <para>
    /// The matchmaker never awaits an ask. The answer to a match's setup is handled on the actor context when it
    /// arrives, so the matchmaker keeps handling messages meanwhile. The matchmaker and the player actors only cast
    /// to each other, so they can never wait on each other.
    /// </para>
    /// </summary>
    public sealed class MatchmakerActor : EphemeralEntityActor
    {
        /// <summary>
        /// The id of the only matchmaker. The singleton sharding strategy creates only the entity whose id value is zero.
        /// </summary>
        public static readonly EntityId SingletonId = EntityId.Create(EntityKindGame.Matchmaker, 0);

        /// <summary>How long the matchmaker waits before forming again after a match could not be set up.</summary>
        static readonly MetaDuration FormRetryDelay = MetaDuration.FromSeconds(1);

        /// <summary>
        /// How far past the time it computed the matchmaker schedules its wake-up. A timer that fires slightly early
        /// would find the wait not yet over and schedule itself for the same time again.
        /// </summary>
        static readonly TimeSpan TimerPadding = TimeSpan.FromMilliseconds(50);

        static MatchmakingOptions Options => RuntimeOptionsRegistry.Instance.GetCurrent<MatchmakingOptions>();

        readonly MatchmakingQueue _queue = new MatchmakingQueue();

        /// <summary>
        /// The players of the matches being set up, and whether each has cancelled since. A match whose setup fails
        /// puts its players back in the queue, except those who cancelled meanwhile.
        /// </summary>
        readonly Dictionary<EntityId, bool> _cancelledByPlayerInSetup = new Dictionary<EntityId, bool>();

        /// <summary>The time the wake-up is scheduled for, so that scheduling the same time again adds no second timer.</summary>
        MetaTime? _wakeUpAt;

        /// <summary>No match forms before this time. Set after a match could not be set up, so the retry is not a busy loop.</summary>
        MetaTime _earliestFormTime = MetaTime.Epoch;

        /// <summary>
        /// A matchmaker that shut down would lose the queue and its wake-up timer.
        /// </summary>
        protected override AutoShutdownPolicy ShutdownPolicy => AutoShutdownPolicy.ShutdownNever();

        protected override Task Initialize()
        {
            _log.Info("Matchmaker up. A match forms after at most {FillWait}.", Options.FillWait);
            return Task.CompletedTask;
        }

        [MessageHandler]
        void HandleEnqueue(EntityId playerId, MatchmakerEnqueueMessage message)
        {
            // The player cancelled and pressed Play again while their match is being set up. They are still in that
            // match, and their seat will find them searching.
            if (_cancelledByPlayerInSetup.ContainsKey(playerId))
            {
                _cancelledByPlayerInSetup[playerId] = false;
                return;
            }

            if (_queue.TryEnqueue(new MatchmakingTicket(new MatchSeat(playerId, message.PlayerName), MetaTime.Now)))
                CheckQueue();
        }

        [MessageHandler]
        void HandleCancel(EntityId playerId, MatchmakerCancelMessage _)
        {
            if (_cancelledByPlayerInSetup.ContainsKey(playerId))
                _cancelledByPlayerInSetup[playerId] = true;

            if (_queue.Remove(playerId))
                CheckQueue();
        }

        [MessageHandler]
        void HandleStartNow(EntityId playerId, MatchmakerStartNowMessage _)
        {
            FormMatch(mustSeat: playerId);
            CheckQueue();
        }

        /// <summary>
        /// Forms the matches that are due (<see cref="MatchmakingPolicy.ComputeFormTime"/>), then schedules the wake-up
        /// for the next one.
        /// </summary>
        void CheckQueue()
        {
            MetaTime? formsAt;
            while ((formsAt = MatchmakingPolicy.ComputeFormTime(_queue.Tickets, Options.FillWaitDuration, _earliestFormTime)) <= MetaTime.Now)
                FormMatch(mustSeat: null);

            ScheduleWakeUp(formsAt);
        }

        void ScheduleWakeUp(MetaTime? time)
        {
            if (time == _wakeUpAt)
                return;

            _wakeUpAt = time;
            if (time is MetaTime wakeUpAt)
                // The MetaTime overload, so that the wake-up follows the game's clock when a developer has skipped it forward.
                ScheduleExecuteOnActorContext(wakeUpAt + MetaDuration.FromTimeSpan(TimerPadding), () => OnWakeUp(wakeUpAt));
        }

        /// <summary>
        /// A wake-up whose time is not the scheduled one any more still checks the queue. An extra check is harmless,
        /// because the policy reads only the queue and the clock.
        /// </summary>
        void OnWakeUp(MetaTime scheduledFor)
        {
            if (_wakeUpAt == scheduledFor)
                _wakeUpAt = null;

            CheckQueue();
        }

        /// <summary>
        /// Forms a match with the seats from <see cref="MatchmakingPolicy.PickSeats"/>. The seated players leave the
        /// queue before the match is set up, so the next check does not seat them again.
        /// </summary>
        void FormMatch(EntityId? mustSeat)
        {
            MatchSeat[] seats = MatchmakingPolicy.PickSeats(_queue.Tickets, mustSeat, MatchSeat.CreateCpuId);
            if (seats.Length == 0)
                return;

            List<MatchmakingTicket> tickets = _queue.Tickets.Where(ticket => seats.Any(seat => seat.PlayerId == ticket.PlayerId)).ToList();
            foreach (MatchmakingTicket ticket in tickets)
            {
                _queue.Remove(ticket.PlayerId);
                _cancelledByPlayerInSetup[ticket.PlayerId] = false;
            }

            SetUpMatch(seats, tickets, numRetries: 3);
        }

        void SetUpMatch(MatchSeat[] seats, List<MatchmakingTicket> tickets, int numRetries)
        {
            EntityId matchId = EntityId.CreateRandom(EntityKindGame.Match);
            ContinueTaskOnActorContext(
                EntityAskAsync<InternalEntitySetupResponse>(matchId, new InternalEntitySetupRequest(new MatchSetupParams(seats)), MatchmakingOptions.MatchSetupTimeout),
                handleSuccess: _ =>
                {
                    _log.Info("Created match {MatchId} with {HumanCount} player(s)", matchId, tickets.Count);
                    foreach (MatchmakingTicket ticket in tickets)
                    {
                        _cancelledByPlayerInSetup.Remove(ticket.PlayerId);
                        CastMessage(ticket.PlayerId, new PlayerSeatOfferMessage(matchId));
                    }
                },
                handleFailure: ex =>
                {
                    if (ex is InternalEntitySetupRefusal && numRetries > 0)
                    {
                        // EntityId collision (extremely unlikely): retry with a fresh id.
                        SetUpMatch(seats, tickets, numRetries - 1);
                        return;
                    }

                    // The players who did not cancel meanwhile go back to the front of the queue.
                    _log.Error(ex, "Failed to set up match {MatchId}; returning the players to the queue", matchId);
                    List<MatchmakingTicket> stillWaiting = tickets.Where(ticket => !_cancelledByPlayerInSetup[ticket.PlayerId]).ToList();
                    foreach (MatchmakingTicket ticket in tickets)
                        _cancelledByPlayerInSetup.Remove(ticket.PlayerId);

                    _queue.RequeueAtFront(stillWaiting);
                    _earliestFormTime = MetaTime.Now + FormRetryDelay;
                    CheckQueue();
                });
        }
    }
}
