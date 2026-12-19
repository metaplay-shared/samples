using Game.Logic;
using Metaplay.BotClient;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Message;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Game.BotClient
{
    public enum BotClientState
    {
        Connecting,
        Main,
    }

    /// <summary>What a bot does for the players while <see cref="BotPlayOptions.KeepOneWaiting"/> is on.</summary>
    enum WaitingRole
    {
        /// <summary>Plays solo battles.</summary>
        None,
        /// <summary>Waits in the co-op queue for a player.</summary>
        Waiting,
        /// <summary>Idle, to start waiting as soon as the waiting bot gets a battle.</summary>
        StandingBy,
    }

    /// <summary>
    /// Which of this process's bots waits for a player, and which stands by. A bot asks on every update while it has no
    /// battle, which also keeps its place: a place not asked about for a few seconds, as when its bot's session ended,
    /// is free again.
    /// </summary>
    static class WaitingDesk
    {
        static readonly TimeSpan Stale = TimeSpan.FromSeconds(5);
        static readonly object   Lock  = new object();

        static object   s_waiting, s_standingBy;
        static DateTime s_waitingSeen, s_standingBySeen;

        public static WaitingRole RoleOf(object bot, DateTime now)
        {
            lock (Lock)
            {
                if (s_waiting != null && now - s_waitingSeen > Stale)
                    s_waiting = null;
                if (s_standingBy != null && now - s_standingBySeen > Stale)
                    s_standingBy = null;

                if (s_waiting == null || s_waiting == bot)
                {
                    if (s_standingBy == bot)
                        s_standingBy = null;
                    s_waiting     = bot;
                    s_waitingSeen = now;
                    return WaitingRole.Waiting;
                }
                if (s_standingBy == null || s_standingBy == bot)
                {
                    s_standingBy     = bot;
                    s_standingBySeen = now;
                    return WaitingRole.StandingBy;
                }
                return WaitingRole.None;
            }
        }

        /// <summary>The bot has a battle: its place, if it had one, is free.</summary>
        public static void Leave(object bot)
        {
            lock (Lock)
            {
                if (s_waiting == bot)
                    s_waiting = null;
                if (s_standingBy == bot)
                    s_standingBy = null;
            }
        }
    }

    // BotClient

    [EntityConfig]
    internal class BotClientConfig : BotClientConfigBase
    {
        public override Type EntityActorType => typeof(BotClient);
    }

    /// <summary>
    /// A bot player. It asks for battles, some solo and some through the co-op queue, and plays its seat with
    /// the same sidekick policy the server uses for an empty seat, sending intents exactly as the web client
    /// does, and taking a person's time over each (<see cref="BotPlayOptions"/>), so its battles last about as long as a
    /// person's and the Sea Chart shows them as it would show people's. Between battles it spends upgrade points and gold
    /// on upgrades. Running a handful of these against a server exercises matchmaking, the battle host and result
    /// recording end to end.
    /// </summary>
    public class BotClient : BotClientBase
    {
        BotClientState State { get; set; } = BotClientState.Connecting;

        PlayerModel      _playerModel => (PlayerModel)PlayerContext.Model;
        SharedGameConfig _gameConfig;

        readonly BotBattleClient   _battleClient = new BotBattleClient();
        readonly BotSeaChartClient _chartClient  = new BotSeaChartClient();
        readonly RandomPCG         _rnd          = RandomPCG.CreateNew();

        bool _searching;
        /// <summary>While this bot is the one waiting for a player: the island it waits at, and when it gives the search up to start it again.</summary>
        IslandId  _waitIsland;
        DateTime  _giveUpAt;
        /// <summary>The running search is one in the co-op queue, which can be given up. A solo battle is made at once.</summary>
        bool      _inQueue;
        /// <summary>When a search given up counts as ended although the server did not say so, as after the queue's service restarted.</summary>
        DateTime  _unansweredAt = DateTime.MaxValue;
        /// <summary>The earliest time of the next search, after one failed.</summary>
        DateTime  _searchAgainAt;
        /// <summary>Until when the bot stays in port, after its session started or its last battle ended (<see cref="BotPlayOptions.MinPortIdle"/>).</summary>
        DateTime  _inPortUntil;
        /// <summary>When the bot ends its session, at its next chance between battles (<see cref="BotPlayOptions.SessionLength"/>).</summary>
        DateTime  _sessionEndsAt = DateTime.MaxValue;
        bool      _ending;
        /// <summary>The request id of the next intent. It counts up for the bot's whole session.</summary>
        int  _nextRequestId = 1;
        int  _battlesFinished;

        static BotPlayOptions Options => RuntimeOptionsRegistry.Instance.GetCurrent<BotPlayOptions>();

        protected override IMetaplaySubClient[] AdditionalSubClients => new IMetaplaySubClient[] { _battleClient, _chartClient };

        protected override string GetCurrentStateLabel() => State.ToString();

        protected override Task OnUpdate()
        {
            // Tick current state (when connected)
            switch (State)
            {
                case BotClientState.Main:
                    TickMainState();
                    break;
            }

            return Task.CompletedTask;
        }

        protected override Task OnNetworkMessage(MetaMessage message)
        {
            switch (message)
            {
                case MatchmakingStatusUpdate status:
                    _searching = status.State == MatchmakingState.Searching;
                    // The waiting bot gives the search up with a quarter of the queue's wait left, before the sidekick comes.
                    if (_searching)
                        _giveUpAt = DateTime.UtcNow + status.WaitBound.ToTimeSpan() * 0.75;
                    if (!_searching)
                        _unansweredAt = DateTime.MaxValue;
                    if (status.State == MatchmakingState.Failed)
                    {
                        _log.Warning("The search for a battle failed");
                        _searchAgainAt = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                    }
                    break;

                default:
                    // The base class handles the session and player-action messages before they reach here.
                    _log.Warning("Unknown message received: {Message}", PrettyPrint.Compact(message));
                    break;
            }

            return Task.CompletedTask;
        }

        protected override Task OnSessionStartedAsync(BotSessionStartedArgs args)
        {
            _gameConfig = (SharedGameConfig)args.GameConfig;
            State       = BotClientState.Main;
            _searching  = false;
            StayInPort();
            _sessionEndsAt = DateTime.UtcNow + Options.SessionLength * (0.5 + _rnd.NextDouble());

            return Task.CompletedTask;
        }

        void TickMainState()
        {
            BotBattleClientContext battle = _battleClient.Context;
            if (battle != null)
            {
                _searching    = false;
                _inQueue      = false;
                _unansweredAt = DateTime.MaxValue;
                _waitIsland   = null;
                WaitingDesk.Leave(this);
                PlayBattle(battle);
                return;
            }

            DateTime    now            = DateTime.UtcNow;
            bool        keepOneWaiting = Options.KeepOneWaiting;
            // A bot whose solo battle is being made takes no place: it is about to play.
            WaitingRole role           = keepOneWaiting && (!_searching || _inQueue) ? WaitingDesk.RoleOf(this, now) : WaitingRole.None;

            if (_searching)
            {
                // A bot in the queue gives its search up when the wait is nearly over, and at once if it is no longer the
                // one waiting, as after a stall in which another bot took its place: two bots in the queue would be paired.
                // The queue decides whether giving up was in time: its answer is a battle, or the end of the search.
                if (_inQueue && (role != WaitingRole.Waiting || now >= _giveUpAt) && _unansweredAt == DateTime.MaxValue)
                {
                    SendToServer(new MatchmakingCancelRequest());
                    _unansweredAt = now + TimeSpan.FromSeconds(10);
                }
                else if (now >= _unansweredAt)
                {
                    _searching    = false;
                    _unansweredAt = DateTime.MaxValue;
                }
                return;
            }
            _inQueue = false;
            // Between battles and out of the queue: the one time the bot may end its session without leaving a partner. A
            // bot holding a place gives it up first, for another to take it at once.
            if (now >= _sessionEndsAt)
            {
                if (!_ending)
                {
                    _ending = true;
                    WaitingDesk.Leave(this);
                    _log.Info("Ending the session between battles, after {Battles} battles", _battlesFinished);
                    RequestShutdown();
                }
                return;
            }
            if (now < _searchAgainAt)
                return;

            if (role == WaitingRole.Waiting)
            {
                // Wait at one island for as long as this bot is the one waiting, where players see it on the Sea Chart.
                _waitIsland ??= RandomOpenIsland();
                SendToServer(new MatchmakingEnterRequest(solo: false, _waitIsland));
                _searching = true;
                _inQueue   = true;
                // Until the server's answer says how long the queue waits.
                _giveUpAt  = now + TimeSpan.FromSeconds(10);
                return;
            }
            if (role == WaitingRole.StandingBy)
                return;
            if (now < _inPortUntil)
                return;

            // Between battles: sometimes switch hero, buy an upgrade if one is affordable, then look for a battle.
            if (_rnd.NextInt(100) < 2)
            {
                List<HeroId> heroes = new List<HeroId>(_gameConfig.Heroes.Keys);
                PlayerContext.ExecuteAction(new PlayerSelectHero(heroes[_rnd.NextInt(heroes.Count)]));
                return;
            }
            if (TryBuyUpgrade())
                return;
            if (_rnd.NextInt(100) < 10)
            {
                // With one bot kept waiting for players, the others stay out of the queue, where they would take its place.
                BotPlayOptions options = Options;
                bool           solo    = keepOneWaiting || _rnd.NextInt(100) >= options.QueueShare;
                SendToServer(new MatchmakingEnterRequest(solo, solo && options.PickIsland ? RandomOpenIsland() : null));
                _searching = true;
                _inQueue   = !solo;
            }
        }

        /// <summary>The names a bot takes with <see cref="BotPlayOptions.PlainNames"/>: 5 to 20 characters, as the server requires.</summary>
        static readonly string[] PlainNames =
        {
            "Kassandra", "Theo_92", "Nikolas", "IrisK", "Leander", "Phoebe", "Dimitra", "Stavros", "Zoe77", "Orestes",
            "Thalia", "Yannis", "Eleni.P", "Petros", "Callisto", "Lykos", "Sofia_G", "Andreas", "Melpomene", "Kostas",
            "Daphne", "Hektor88", "Ioanna", "Ariston", "Spyros", "Ourania", "Alexis", "Nefeli", "Tasos", "Chrysa",
        };

        /// <summary>The bots of this process take <see cref="PlainNames"/> in turn from a random start, so no two share a name.</summary>
        static readonly int s_firstPlainName = Random.Shared.Next(PlainNames.Length);
        static int          s_plainNamesGiven;

        public override string GenerateRandomPlayerName()
        {
            if (!Options.PlainNames)
                return base.GenerateRandomPlayerName();
            int    given = Interlocked.Increment(ref s_plainNamesGiven) - 1;
            string name  = PlainNames[(s_firstPlainName + given) % PlainNames.Length];
            // Past the list, a number keeps the names apart, as it would for people who found theirs taken.
            return given < PlainNames.Length ? name : $"{name}{given / PlainNames.Length + 1}";
        }

        /// <summary>An island the selected hero's level opens, picked at random, or null when none is open.</summary>
        IslandId RandomOpenIsland()
        {
            List<IslandInfo> open = _gameConfig.IslandsFor(_playerModel.LevelOf(_playerModel.SelectedHero));
            return open.Count > 0 ? open[_rnd.NextInt(open.Count)].Id : null;
        }

        /// <summary>Keep the bot in port for a time between the options' two, picked evenly, before it looks for a battle.</summary>
        void StayInPort()
        {
            BotPlayOptions options = Options;
            _inPortUntil = DateTime.UtcNow + Between(options.MinPortIdle, options.MaxPortIdle);
        }

        /// <summary>A time between the two, picked evenly. A max below min counts as min.</summary>
        TimeSpan Between(TimeSpan min, TimeSpan max)
        {
            double low  = min.TotalSeconds;
            double high = Math.Max(low, max.TotalSeconds);
            return TimeSpan.FromSeconds(low + (high - low) * _rnd.NextDouble());
        }

        bool TryBuyUpgrade()
        {
            foreach (CardInfo card in _gameConfig.Cards.Values)
            {
                // Buy the first upgrade of the selected hero, in sheet order, that the action would accept.
                if (!card.IsUpgrade || card.Hero != _playerModel.SelectedHero)
                    continue;
                PlayerUpgradeCard upgrade = new PlayerUpgradeCard(card.Id);
                if (!PlayerContext.DryExecuteAction(upgrade).IsSuccess)
                    continue;
                PlayerContext.ExecuteAction(upgrade);
                return true;
            }
            return false;
        }

        /// <summary>The finished battle the bot has already sent a dismiss for.</summary>
        EntityId  _dismissedBattle = EntityId.None;
        /// <summary>When the bot sends the decision it is thinking over, or null while it has none to make.</summary>
        DateTime? _decideAt;

        /// <summary>
        /// How long the bot takes over its next decision for the seat: a time between the options' two, picked evenly, or
        /// <see cref="BotPlayOptions.CardStepThink"/> for a step of a card the seat has started, and at most a quarter of
        /// the time left before the battle's deadline. However many decisions a turn takes, the bot makes them all before
        /// the deadline, at which the host would play its hero out.
        /// </summary>
        TimeSpan ThinkTime(BattleModel battle, int seat)
        {
            BotPlayOptions options = Options;
            double         think   = battle.Heroes[seat].HasActiveCard
                ? options.CardStepThink.TotalSeconds
                : Between(options.MinThink, options.MaxThink).TotalSeconds;
            if (battle.Pacing.DeadlineAt is MetaTime deadline)
                think = Math.Min(think, Math.Max(0, (deadline - battle.CurrentTime).ToSecondsDouble()) / 4);
            return TimeSpan.FromSeconds(think);
        }

        void PlayBattle(BotBattleClientContext context)
        {
            BattleModel battle = context.CommittedModel;
            List<int>   seats  = battle.SeatsOfPlayer(_playerModel.PlayerId);
            if (seats.Count == 0)
                return;
            int seat = seats[0];

            if (battle.IsEnded)
            {
                _decideAt = null;
                // Leave the finished battle once the account has its result, so the next search can start.
                // The battle stays attached until the server handles the dismiss, so it is sent once per battle.
                if ((battle.ResultAcked[seat] || battle.Result.Outcome == BattleOutcome.Abandoned) && _dismissedBattle != battle.EntityId)
                {
                    _dismissedBattle = battle.EntityId;
                    _battlesFinished++;
                    _log.Info("Battle {Number} finished: {Outcome} after {Rounds} rounds, score {Score} ({Tier})",
                        _battlesFinished, battle.Result.Outcome, battle.Result.Rounds, battle.Result.FinalScore, battle.Result.Tier);
                    SendToServer(new BattleDismissRequest());
                    StayInPort();
                }
                return;
            }

            // One intent at a time: wait for the action it becomes, or for its refusal, before choosing again. In a
            // co-op battle the partner's actions run meanwhile, and they are no answer.
            if (!context.ReadyToChoose())
                return;

            // In a solo battle the bot holds both seats, and plays whichever one the battle is waiting for.
            foreach (int mine in seats)
            {
                if (!Sidekick.IsWaitingFor(battle, mine))
                    continue;
                WatchWait(context, battle, mine);
                // The battle waits for the bot: it thinks first, then chooses from the battle as it is by then, and shows a
                // partner what it chose before it sends it.
                DateTime now = DateTime.UtcNow;
                _decideAt ??= now + ThinkTime(battle, mine);
                if (now < _decideAt.Value)
                    return;
                BattleIntent intent = Sidekick.Choose(battle, mine);
                if (!AnnouncedLongEnough(context, battle, mine, intent))
                    return;
                _decideAt = null;
                _announcedFor = null;
                _waitWatch = null;
                context.SendIntent(intent, mine, _nextRequestId++);
                return;
            }
            _decideAt = null;
        }

        /// <summary>
        /// Since when the battle has waited for the bot's seat without the bot sending an intent, and whether that was
        /// warned about: the battle, the seat and its action count, so a new decision starts a new watch.
        /// </summary>
        (EntityId Battle, int Seat, int ActionCount, DateTime Since, bool Warned)? _waitWatch;

        /// <summary>
        /// Warn when the battle has waited for the bot longer than its longest think time and a margin, with what the bot
        /// is waiting on: no decision should take that long, so the warning marks a stall to look into.
        /// </summary>
        void WatchWait(BotBattleClientContext context, BattleModel battle, int seat)
        {
            DateTime now = DateTime.UtcNow;
            if (_waitWatch is not { } watch || watch.Battle != battle.EntityId || watch.Seat != seat || watch.ActionCount != battle.ActionCount)
            {
                _waitWatch = (battle.EntityId, seat, battle.ActionCount, now, false);
                return;
            }
            TimeSpan limit = Options.MaxThink + AnnounceLead + TimeSpan.FromSeconds(15);
            if (watch.Warned || now - watch.Since < limit)
                return;
            _waitWatch = watch with { Warned = true };
            _log.Warning("Battle {Battle} has waited {Seconds:0}s for seat {Seat} at action {ActionCount}: waiting on {WaitState}, deciding at {DecideAt}, announced {Announced}",
                battle.EntityId, (now - watch.Since).TotalSeconds, seat, battle.ActionCount, context.WaitState, _decideAt, _announcedFor.HasValue);
        }

        /// <summary>How long the bot shows its partner what it is about to do before it does it.</summary>
        static readonly TimeSpan AnnounceLead = TimeSpan.FromMilliseconds(500);
        /// <summary>
        /// What the bot announced for the decision it is about to send, and when: the attachment to the battle, the seat,
        /// the ping and the card raised. The partner's actions meanwhile do not announce it again. Each is keyed by the
        /// attachment, so after a reconnect, when the host has taken the bot's signals away, the bot announces afresh.
        /// </summary>
        (BotBattleClientContext Context, int Seat, Hex? Hex, BattleSignalKind? Ping, CardId Card)? _announcedFor;
        DateTime _announcedAt;
        /// <summary>The attachment and the hex the bot last pointed at for its partner there, or null.</summary>
        (BotBattleClientContext Context, Hex? Hex) _pointedAt;
        /// <summary>The attachment and the card the bot last raised for its partner there, or null.</summary>
        (BotBattleClientContext Context, CardId Card) _raised;

        /// <summary>
        /// In a battle with another player, show them what the bot is about to do, as a person would: raise the card its
        /// decision plays, or point at the hex its decision picks and ping it, then wait <see cref="AnnounceLead"/> before
        /// acting. Returns whether the bot may act now. A decision that neither plays a card nor picks a hex takes the
        /// pointer and the card away and goes at once.
        /// </summary>
        bool AnnouncedLongEnough(BotBattleClientContext context, BattleModel battle, int seat, BattleIntent intent)
        {
            if (!battle.HasHumanPartner(seat))
                return true;
            (Hex Hex, BattleSignalKind Ping)? announced = BattleSignals.Announce(battle, intent);
            CardId card = BattleSignals.AnnounceCard(intent);
            (BotBattleClientContext, Hex?) pointer = (context, announced?.Hex);
            if (_pointedAt != pointer)
            {
                _pointedAt = pointer;
                context.SendSignal(seat, BattleSignalKind.Pointer, announced?.Hex);
            }
            (BotBattleClientContext, CardId) raised = (context, card);
            if (_raised != raised)
            {
                _raised = raised;
                context.SendRaisedCard(seat, card);
            }
            if (announced == null && card == null)
                return true;
            (BotBattleClientContext, int, Hex?, BattleSignalKind?, CardId) decision = (context, seat, announced?.Hex, announced?.Ping, card);
            if (_announcedFor != decision)
            {
                _announcedFor = decision;
                _announcedAt  = DateTime.UtcNow;
                if (announced is (Hex hex, BattleSignalKind ping))
                    context.SendSignal(seat, ping, hex);
                return false;
            }
            return DateTime.UtcNow - _announcedAt >= AnnounceLead;
        }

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
