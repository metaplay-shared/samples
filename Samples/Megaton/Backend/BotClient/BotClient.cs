using Game.Logic;
using Metaplay.BotClient;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Message;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.BotClient
{
    /// <summary>
    /// Where the bot is in the loop a player follows. Only used as the bot's state label.
    /// </summary>
    public enum BotClientState
    {
        Connecting,

        /// <summary>Out of a match, queueing for one.</summary>
        Queueing,

        /// <summary>In a match's briefing, before the round starts.</summary>
        Briefing,

        /// <summary>In a running round, firing.</summary>
        Playing,

        /// <summary>Eliminated, watching the rest of the round.</summary>
        Spectating,

        /// <summary>The round has ended; about to leave the match.</summary>
        Results,
    }

    // BotClient

    [EntityConfig]
    internal class BotClientConfig : BotClientConfigBase
    {
        public override Type EntityActorType => typeof(BotClient);
    }

    /// <summary>
    /// A load-test bot that plays the game's loop: it queues, waits through the briefing, fires its ready warheads
    /// at enemy cities, spectates or leaves when eliminated, leaves after the round ends, and queues again. Now and
    /// then a bot leaves the queue or presses Start now. The bot uses the same messages and match sub-client as the
    /// game's clients. <see cref="BotLaunchPolicy"/> picks its launches.
    /// </summary>
    public class BotClient : BotClientBase
    {
        BotClientState State { get; set; } = BotClientState.Connecting;

        readonly MatchClient _matchClient = new MatchClient();
        readonly RandomPCG   _rnd         = RandomPCG.CreateNew();

        /// <summary>The shortest and longest time the bot looks at the results, or at its own elimination, before it leaves.</summary>
        static readonly MetaDuration MinLeaveDelay = MetaDuration.FromSeconds(2);
        static readonly MetaDuration MaxLeaveDelay = MetaDuration.FromSeconds(6);

        /// <summary>How long the bot waits for the server to take it out of a match it left before it asks again.</summary>
        static readonly MetaDuration LeaveTimeout = MetaDuration.FromSeconds(15);

        /// <summary>The percentage of eliminated bots that stay to watch the rest of the round rather than leave.</summary>
        const int SpectateChancePercent = 50;

        EntityId MyPlayerId => PlayerContext.Model.PlayerId;

        protected override IMetaplaySubClient[] AdditionalSubClients => new IMetaplaySubClient[] { _matchClient };

        protected override string GetCurrentStateLabel() => State.ToString();

        protected override Task OnUpdate()
        {
            if (State == BotClientState.Connecting)
                return Task.CompletedTask;

            MatchModel match = _matchClient.Model;
            if (match != null)
            {
                _playSentAt = MetaTime.Epoch;
                _matchmaking.RecordMatchJoined();
                TickInMatch(match, MetaTime.Now);
            }
            else
            {
                if (_matchId != EntityId.None)
                {
                    _log.Debug("Out of match {MatchId}", _matchId);
                    ResetMatchState(EntityId.None);
                }

                State = BotClientState.Queueing;
                TickQueueing();
            }

            return Task.CompletedTask;
        }

        protected override Task OnNetworkMessage(MetaMessage message)
        {
            // The base class handles the session and player-action messages before they reach here.
            if (message is MatchmakingStatusUpdate update)
            {
                _log.Debug("Matchmaking status: {Status}", update.Status);
                _matchmaking.ApplyStatus(update, MetaTime.Now);
                return Task.CompletedTask;
            }
            if (message is MatchmakingSearchEnded)
            {
                _log.Debug("The server ended the search");
                _matchmaking.ApplySearchEnded();
                return Task.CompletedTask;
            }

            _log.Warning("Unknown message received: {Message}", PrettyPrint.Compact(message));

            return Task.CompletedTask;
        }

        protected override Task OnSessionStartedAsync(BotSessionStartedArgs args)
        {
            // A search ends with its session, so a new session starts out of the queue. A match carries over, and the
            // match sub-client attaches to it after this returns.
            _playSentAt = MetaTime.Epoch;
            _matchmaking.Reset();
            ResetMatchState(EntityId.None);
            State = BotClientState.Queueing;

            return Task.CompletedTask;
        }

        #region Queueing

        /// <summary>The chance, per thousand updates, that a waiting bot presses Start now.</summary>
        const int StartNowChancePerMille = 2;

        /// <summary>How long the bot waits for the answer to Play before it asks again.</summary>
        static readonly MetaDuration PlayRetryInterval = MetaDuration.FromSeconds(30);

        /// <summary>When the bot last sent Play, or <see cref="MetaTime.Epoch"/> if it has not since it was last in a match.</summary>
        MetaTime _playSentAt = MetaTime.Epoch;

        /// <summary>The chance, per thousand updates, that a waiting bot leaves the queue.</summary>
        const int LeaveQueueChancePerMille = 2;

        /// <summary>The bot's matchmaking requests and the server's answers to them, tracked as the game's clients track them.</summary>
        readonly MatchmakingRequestState _matchmaking = new MatchmakingRequestState();

        void TickQueueing()
        {
            if (_matchmaking.IsSearching(hasMatch: false))
            {
                // After Start now the bot waits for the match and sends nothing.
                if (!_matchmaking.CanActInQueue(hasMatch: false))
                    return;

                if (_rnd.NextInt(1000) < LeaveQueueChancePerMille)
                {
                    _log.Debug("Leaving the queue");
                    MessageDispatcher.SendMessage(new MatchmakingCancelRequest());
                    _matchmaking.RecordLeaveQueueSent();
                }
                else if (_rnd.NextInt(1000) < StartNowChancePerMille)
                {
                    _log.Debug("Pressing Start now");
                    MessageDispatcher.SendMessage(new MatchmakingStartNowRequest());
                    _matchmaking.RecordStartNowSent();
                }
                return;
            }

            // The bot is out of the queue and out of a match. It sends Play, unless an earlier Play is still waiting
            // for the server's answer and was sent less than PlayRetryInterval ago. The server answers every Play, so
            // a Play that waits longer is a fault, which the bot reports and then works around, so that a load test
            // goes on.
            bool isJoining = _matchmaking.IsJoiningQueue(hasMatch: false);
            if (!isJoining || MetaTime.Now - _playSentAt > PlayRetryInterval)
            {
                if (isJoining)
                    _log.Error("No answer to Play in {Interval}; the server must answer every Play. Sending Play again", PlayRetryInterval);
                _log.Debug("Queueing for a match");
                MessageDispatcher.SendMessage(new MatchmakingEnterRequest());
                _matchmaking.RecordPlaySent();
                _playSentAt = MetaTime.Now;
            }
        }

        #endregion

        #region Match

        /// <summary>The match the bot is in, or <see cref="EntityId.None"/>. The state below belongs to this match.</summary>
        EntityId _matchId = EntityId.None;

        /// <summary>The launches the bot has sent and has not yet seen the server run.</summary>
        readonly PendingLaunches _pendingLaunches = new PendingLaunches();

        /// <summary>When the bot fires next, or <see cref="MetaTime.Epoch"/> if it has not decided to.</summary>
        MetaTime _fireAt = MetaTime.Epoch;

        /// <summary>When the bot leaves the match, or <see cref="MetaTime.Epoch"/> if it is not about to.</summary>
        MetaTime _leaveAt = MetaTime.Epoch;

        /// <summary>When the bot asked to leave the match, or <see cref="MetaTime.Epoch"/> if it has not.</summary>
        MetaTime _leftAt = MetaTime.Epoch;

        bool _wasEliminated;
        bool _sawRoundEnd;

        void ResetMatchState(EntityId matchId)
        {
            _matchId       = matchId;
            _pendingLaunches.Clear();
            _fireAt        = MetaTime.Epoch;
            _leaveAt       = MetaTime.Epoch;
            _leftAt        = MetaTime.Epoch;
            _wasEliminated = false;
            _sawRoundEnd   = false;
        }

        void TickInMatch(MatchModel match, MetaTime now)
        {
            if (match.EntityId != _matchId)
            {
                ResetMatchState(match.EntityId);
                _log.Debug("In match {MatchId} with {NationCount} nations, phase {Phase}", match.EntityId, match.Nations.Count, match.Phase);
            }

            // The bot asked to leave. It waits for the server to take it out of the match.
            if (_leftAt != MetaTime.Epoch)
            {
                if (now - _leftAt > LeaveTimeout)
                {
                    // The server always acts on a leave, so this is a fault, which the bot reports and works around.
                    _log.Error("Still in match {MatchId} {Timeout} after leaving it; leaving again", _matchId, LeaveTimeout);
                    LeaveMatch(now);
                }
                return;
            }

            if (!match.Nations.TryGetValue(MyPlayerId, out MatchNationState self))
                return;

            switch (match.Phase)
            {
                case MatchPhase.Starting:
                    State = BotClientState.Briefing;
                    break;

                case MatchPhase.Active:
                    _pendingLaunches.Settle(self, now);
                    if (self.IsEliminated)
                        TickEliminated(now);
                    else
                    {
                        State = BotClientState.Playing;
                        TickFiring(match, self, now);
                    }
                    break;

                case MatchPhase.Ended:
                    TickResults(match, self, now);
                    break;
            }
        }

        /// <summary>
        /// Fires one warhead after a think delay. The delay starts when the bot gets a warhead to fire, and again
        /// after each launch.
        /// </summary>
        void TickFiring(MatchModel match, MatchNationState self, MetaTime now)
        {
            if (!BotLaunchPolicy.HasFireableWarhead(self, _pendingLaunches))
            {
                _fireAt = MetaTime.Epoch;
                return;
            }

            if (_fireAt == MetaTime.Epoch)
            {
                _fireAt = now + BotLaunchPolicy.DrawThinkDelay(_rnd);
                return;
            }

            if (now < _fireAt)
                return;

            // A missile that cannot land before the round ends does nothing, so the bot holds its fire at the end.
            // It also holds its fire when its last city is about to fall (BotLaunchPolicy.IsAboutToFall).
            _fireAt = now + BotLaunchPolicy.DrawThinkDelay(_rnd);
            if (match.RoundEndTick - match.CurrentTick < MatchModel.MissileTravelTicks)
                return;
            if (BotLaunchPolicy.IsAboutToFall(match, MyPlayerId, withinTicks: MatchModel.TicksPerSecondConst))
            {
                _log.Debug("Holding fire: the last city is about to fall");
                return;
            }

            MatchLaunchMissile launch = BotLaunchPolicy.ChooseLaunch(match, MyPlayerId, _pendingLaunches, _rnd);
            if (launch == null)
                return;

            // Check against the bot's own copy of the match first, so a launch that the rules refuse is never sent.
            MetaActionResult result = match.TryLaunch(MyPlayerId, launch.Warhead, launch.TargetNation, launch.TargetCityIndex, commit: false);
            if (!result.IsSuccess)
            {
                _log.Debug("Not launching {Warhead} at {Target} city {City}: {Result}", launch.Warhead, launch.TargetNation, launch.TargetCityIndex, result);
                return;
            }

            _log.Debug("Launching {Warhead} at {Target} city {City} (population {Population})",
                launch.Warhead, match.Nations[launch.TargetNation].Name, launch.TargetCityIndex, match.Nations[launch.TargetNation].Cities[launch.TargetCityIndex].Population);
            _matchClient.Context.EnqueueAction(launch);
            _pendingLaunches.Add(new PendingLaunch(launch.Warhead, launch.TargetNation, launch.TargetCityIndex, now));
        }

        void TickEliminated(MetaTime now)
        {
            if (!_wasEliminated)
            {
                _wasEliminated = true;
                bool spectate  = _rnd.NextInt(100) < SpectateChancePercent;
                if (!spectate)
                    _leaveAt = now + DrawLeaveDelay();
                _log.Debug("Eliminated; {Choice}", spectate ? "spectating to the end" : "leaving");
            }

            State = BotClientState.Spectating;
            if (_leaveAt != MetaTime.Epoch && now >= _leaveAt)
                LeaveMatch(now);
        }

        void TickResults(MatchModel match, MatchNationState self, MetaTime now)
        {
            State = BotClientState.Results;
            if (!_sawRoundEnd)
            {
                _sawRoundEnd = true;
                _leaveAt     = now + DrawLeaveDelay();

                // A launch that has not run by the end of the round never will.
                _pendingLaunches.Clear();

                string winner = match.Winner == EntityId.None ? "nobody" : match.Nations[match.Winner].Name;
                _log.Debug("Round over: winner {Winner}, own population {Population}", winner, self.TotalPopulation);
                return;
            }

            if (now >= _leaveAt)
                LeaveMatch(now);
        }

        void LeaveMatch(MetaTime now)
        {
            _log.Debug("Leaving match {MatchId}", _matchId);
            MessageDispatcher.SendMessage(new MatchLeaveRequest());
            _leftAt = now;
        }

        MetaDuration DrawLeaveDelay() => MinLeaveDelay + MetaDuration.FromMilliseconds(_rnd.NextLong((MaxLeaveDelay - MinLeaveDelay).Milliseconds));

        #endregion

        [MessageHandler]
        void HandleInitializeBot(BotCoordinator.InitializeBot _)
        {
            _log.Debug("Initializing bot");
        }

        static async Task<int> Main(string[] cmdLineArgs)
        {
            using (BotClientMain program = new BotClientMain())
                return await program.RunBotsAsync(cmdLineArgs);
        }
    }
}
