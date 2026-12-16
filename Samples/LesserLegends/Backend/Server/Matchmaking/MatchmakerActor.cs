using Game.Logic;
using Game.Server.Battle;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Cloud.Sharding;
using Metaplay.Core;
using Metaplay.Server;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.Server.Matchmaking
{
    [EntityConfig]
    public class MatchmakerEntityConfig : EphemeralEntityConfig
    {
        public override EntityKind        EntityKind           => EntityKindGame.Matchmaker;
        public override Type              EntityActorType      => typeof(MatchmakerActor);
        public override NodeSetPlacement  NodeSetPlacement     => NodeSetPlacement.Service;
        public override IShardingStrategy ShardingStrategy     => ShardingStrategies.CreateSingletonService();
        public override TimeSpan          ShardShutdownTimeout => TimeSpan.FromSeconds(60);
    }

    /// <summary>
    /// The co-op queue: a single service that pairs the two players who have waited longest, and forms a
    /// battle with the CPU sidekick for a player nobody joined within <see cref="MatchmakingOptions.FillWait"/>.
    /// <para>
    /// The queue lives in memory. If the service restarts, waiting players' searches go unanswered until the player
    /// actor gives them up as overdue (<see cref="PlayerSearch"/>), and they can queue again. No battle is lost, because
    /// a battle is only announced once it exists.
    /// </para>
    /// </summary>
    public sealed class MatchmakerActor : EphemeralEntityActor
    {
        public static EntityId EntityId { get; } = EntityId.Create(EntityKindGame.Matchmaker, 0);

        protected override AutoShutdownPolicy ShutdownPolicy => AutoShutdownPolicy.ShutdownNever();

        readonly MatchQueue _queue = new MatchQueue();
        /// <summary>The fill wait's end the timer is armed for, or null when none is.</summary>
        MetaTime? _armedFor;

        static MatchmakingOptions Options => RuntimeOptionsRegistry.Instance.GetCurrent<MatchmakingOptions>();

        static MetaDuration FillWait => MetaDuration.FromTimeSpan(Options.FillWait);

        static SharedGameConfig SharedConfig
            => (SharedGameConfig)GlobalStateProxyActor.ActiveGameConfig.Get().BaselineGameConfig.SharedConfig;

        [MessageHandler]
        void HandleInternalMatchmakerEnqueue(InternalMatchmakerEnqueue message)
        {
            _queue.Enqueue(message.Ticket);
            _log.Debug("{PlayerId} joined the queue ({Waiting} waiting)", message.Ticket.PlayerId, _queue.Count);
            Evaluate();
        }

        [MessageHandler]
        void HandleInternalMatchmakerCancel(InternalMatchmakerCancel message)
        {
            MatchmakingTicket ticket = _queue.Take(message.PlayerId);
            if (ticket == null)
                return;
            _log.Debug("{PlayerId} left the queue ({Waiting} waiting)", message.PlayerId, _queue.Count);
            CastMessage(message.PlayerId, new InternalMatchmakerSearchEnded(ticket.ArrivedAt, EntityId.None, cancelled: true));
            Evaluate();
        }

        /// <summary>
        /// Start now: a ticket still waiting is alone in its lane, since the queue pairs two at once, so its battle is formed
        /// with the sidekick. A ticket already taken changes nothing: its battle is the answer.
        /// </summary>
        [MessageHandler]
        void HandleInternalMatchmakerStartNow(InternalMatchmakerStartNow message)
        {
            MatchmakingTicket ticket = _queue.Take(message.PlayerId);
            if (ticket == null)
                return;
            _log.Debug("{PlayerId} starts now with the sidekick ({Waiting} waiting)", message.PlayerId, _queue.Count);
            Form(new List<MatchmakingTicket> { ticket });
            Evaluate();
        }

        /// <summary>Form every battle that can be formed now, then arm the timer for the next wait to run out.</summary>
        void Evaluate()
        {
            MetaDuration fillWait = FillWait;
            foreach (List<MatchmakingTicket> tickets in _queue.TakeFormable(MetaTime.Now, fillWait))
                Form(tickets);

            MetaTime? next = _queue.NextWakeAt(fillWait);
            if (next == _armedFor)
                return;
            _armedFor = next;
            if (!next.HasValue)
                return;
            MetaTime armedFor = next.Value;
            ScheduleExecuteOnActorContext(armedFor + MetaDuration.FromTimeSpan(Options.TimerPadding), () =>
            {
                if (_armedFor == armedFor)
                    _armedFor = null;
                Evaluate();
            });
        }

        /// <summary><see cref="MatchQueue.WaitEndsAt"/> with the fill wait in force.</summary>
        internal static MetaTime WaitEndsAt(MatchmakingTicket ticket) => MatchQueue.WaitEndsAt(ticket, FillWait);

        /// <summary>Mint a battle for one or two tickets and tell their players. A lone ticket gets the sidekick.</summary>
        void Form(List<MatchmakingTicket> tickets)
        {
            SharedGameConfig config = SharedConfig;
            List<BattleSeat> seats  = new List<BattleSeat>();
            foreach (MatchmakingTicket ticket in tickets)
                seats.Add(ticket.Seat);
            if (seats.Count == 1)
                seats.Add(BattleMinting.SidekickSeat(config, seats[0]));
            else
                BattleMinting.JoinAtTheWaitersIsland(config, seats[0], seats[1]);

            Task<EntityId> mint = BattleMinting.MintAsync((id, request) => EntityAskAsync(id, request, BattleMinting.AskTimeout), new BattleSetupParams(seats), _log);
            ContinueTaskOnActorContext(
                mint,
                battleId =>
                {
                    if (battleId.IsValid)
                        _log.Info("Battle {BattleId} formed for {Players} player(s)", battleId, tickets.Count);
                    foreach (MatchmakingTicket ticket in tickets)
                        CastMessage(ticket.PlayerId, new InternalMatchmakerSearchEnded(ticket.ArrivedAt, battleId, cancelled: false));
                },
                error =>
                {
                    _log.Warning("Forming a battle failed: {Error}", error.Message);
                    foreach (MatchmakingTicket ticket in tickets)
                        CastMessage(ticket.PlayerId, new InternalMatchmakerSearchEnded(ticket.ArrivedAt, EntityId.None, cancelled: false));
                });
        }
    }
}
