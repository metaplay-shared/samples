using Game.Logic;
using Metaplay.BotClient;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.BotClient
{
    public enum BotClientState
    {
        Connecting,
        Main,
    }

    // BotClient

    [EntityConfig]
    internal class BotClientConfig : BotClientConfigBase
    {
        public override Type EntityActorType => typeof(BotClient);
    }

    /// <summary>
    /// A load-testing bot: a headless player that joins a world and plays in it, so that a world can be filled with players for a load
    /// test, or made lively to look at.
    /// In a world, the bot walks around, drops and picks up items, and now and then trades, farms, visits the merchant, chats and digs
    /// for treasure.
    /// <para>
    /// <b>Getting into a world.</b> The bot does what the web client does to get into a world, without the browser:
    /// <list type="bullet">
    /// <item>It waits until its "belongings" are home, i.e. no world has them in custody any more
    /// (<see cref="WorldPhase.WaitingForHome"/>).</item>
    /// <item>It asks its player's actor for the world list, and joins the listed world with the most players online that isn't full,
    /// so that the bots pile into one world (with the default <c>BotBehaviour:WorldChoice</c>).</item>
    /// <item>If the list has no world to join, it creates one.
    /// Creating a world is a development-only action, so a bot does this only where the server allows those.</item>
    /// </list>
    /// With <c>BotBehaviour:TargetWorldId</c> set, every bot joins that world and no other, and never creates one.
    /// Once in a world, the bot sends a move to a random nearby tile every few seconds (<see cref="BotBehaviourOptions"/>).
    /// The session ends when the base class ends it (<c>Bot:ExpectedSessionDuration</c>), which takes the player out of the world.
    /// </para>
    /// <para>
    /// <b>Options.</b> The bot reads <see cref="BotBehaviourOptions"/> each time it uses them, so a change takes effect while it runs:
    /// a new <c>BotBehaviour:Activity</c> at its next tick in a world, an interval at its next wait, and the world options at its next
    /// choice of a world.
    /// With <c>BotBehaviour:Activity=DropAndPickUp</c>, the bot walks once, then stands and drops a stack and picks it up again, over and
    /// over (<see cref="DropAndPickUpCycle"/>), instead of the walking and item traffic described below.
    /// The numbers below are the defaults of <see cref="BotBehaviourOptions"/>.
    /// </para>
    /// <para>
    /// <b>Item traffic.</b> With <c>BotBehaviour:ItemTraffic</c> on (the default), items move between the bots through the world.
    /// Each drop and pick-up is a world action on the bot's belongings, which the world has in custody while the bot is in it
    /// (<see cref="CustodyRules"/>), just like the web client's drops and pick-ups.
    /// <list type="bullet">
    /// <item>Every 20 to 60 seconds, while it stands still, the bot drops a few items of a random type from its inventory in custody,
    /// keeping one of each type (<see cref="WorldDropItems"/>).
    /// It doesn't drop while the ground is near the world's limit on stacks, or while the world hasn't accepted its check-in yet.</item>
    /// <item>When it stands within reach of a stack that it may pick up and didn't drop itself, it picks the stack up with a 50%
    /// chance, once per stack per place that it stands (<see cref="WorldPickUpItem"/>).</item>
    /// <item>A quarter of its moves go to the nearest such stack within 12 tiles, instead of to a random tile.
    /// It picks the stack up on arrival, if the stack is still there.
    /// When several bots go for one stack, each of them but the first gets a refusal.</item>
    /// </list>
    /// A bot keeps some of everything and picks up what others drop, so the items keep moving between the bots rather than draining
    /// to the ground.
    /// The counts are kept in <see cref="BotItemTallies"/>: each bot logs its own as its session ends, and the process logs the counts
    /// of all its bots together every <c>BotBehaviour:ItemTallyInterval</c>.
    /// </para>
    /// <para>
    /// <b>Errands.</b> With item traffic on and <c>BotBehaviour:ErrandPace</c> above 0, a wandering bot also runs errands now and then,
    /// between its walks (<see cref="BotErrandRunner"/>):
    /// <list type="bullet">
    /// <item>It walks up to another bot and proposes a trade.</item>
    /// <item>It farms an allotment of its own, buying one first.</item>
    /// <item>It visits the merchant, and buys a shovel there once it has the coins to spare.</item>
    /// <item>It says something in the chat.</item>
    /// <item>While a treasure that it hunts waits in the world, it digs where the hint points, with its shovel.
    /// Each bot decides for each treasure whether it hunts it (<c>BotBehaviour:TreasureHuntChance</c>).</item>
    /// </list>
    /// It also accepts every trade proposed to it.
    /// <c>BotBehaviour:Errands</c> selects which of the errands it runs, all of them by default.
    /// While an errand or a trade controls the character, the bot doesn't walk on its own, and while one is under way, it doesn't drop.
    /// Its drops then leave alone what farming and digging need, as its sales and its goods in trades do (<see cref="BotErrands.Spare"/>).
    /// </para>
    /// </summary>
    public class BotClient : BotClientBase, IDropAndPickUpBot, IErrandBot
    {
        /// <summary>The bot's progress towards being in a world, while its session is up.</summary>
        enum WorldPhase
        {
            /// <summary>
            /// Out of a world, waiting for the bot's belongings to come home from the world that had them in custody, before choosing a
            /// world.
            /// The web client likewise shows the world list only once the belongings are home (<see cref="PlayerCustody.IsHome"/>).
            /// Normally this takes a moment.
            /// The bot doesn't ask for the belongings: the player's actor asks the custodian world for them while the bot waits.
            /// </summary>
            WaitingForHome,

            /// <summary>Asking for the world list, or waiting for it.</summary>
            FetchingList,

            /// <summary>
            /// Waiting out a delay before trying again, after a refused join, a failed create, an unavailable world list, or a list with
            /// no world to join.
            /// </summary>
            WaitingToRetry,

            /// <summary>A join or a create has been sent, and the bot is waiting to enter the world, or to hear that it failed.</summary>
            Joining,

            /// <summary>In a world, doing what <c>BotBehaviour:Activity</c> says.</summary>
            InWorld,
        }

        BotClientState State { get; set; } = BotClientState.Connecting;

        PlayerModel      _playerModel => (PlayerModel)PlayerContext.Model;
        SharedGameConfig _gameConfig;

        readonly RandomPCG _rnd = RandomPCG.CreateNew();

        /// <summary>
        /// The bots' current options.
        /// They are read at each use rather than kept, because the options file may change while the bots run.
        /// A step that needs several options reads them once, and passes them on.
        /// </summary>
        static BotBehaviourOptions Behaviour => RuntimeOptionsRegistry.Instance.GetCurrent<BotBehaviourOptions>();

        /// <summary>
        /// The bot's client of the world it is in, on the game's world slot, as in the web client.
        /// It is created by the field's initializer, because the base class reads <see cref="AdditionalSubClients"/> only in its
        /// constructor, and field initializers run before it.
        /// </summary>
        readonly BotWorldClient _worldClient = new BotWorldClient();

        WorldPhase _phase;

        /// <summary>Whether the bot has asked for the world list (<see cref="PlayerRequestWorldList"/>), and is waiting for it.</summary>
        bool _isWaitingForList;

        /// <summary>
        /// The world list that arrived while the bot was waiting for it (<see cref="WorldListAnswer"/>), until the bot acts on it at its
        /// next tick; otherwise null.
        /// </summary>
        WorldListAnswer _arrivedList;

        /// <summary>How long a bot waits for a join to be answered before it asks again.</summary>
        static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);

        /// <summary>
        /// How long, on average, a bot waits before it tries again after a refused join, a failed create, an unavailable world list, or a
        /// list with no world to join.
        /// <see cref="RetryLater"/> varies it by up to half either way.
        /// </summary>
        static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

        /// <summary>
        /// When the pending join or create was sent, so that the bot can give up on it after <see cref="RequestTimeout"/>.
        /// </summary>
        DateTime _waitingSince;

        /// <summary>When the retry delay ends.</summary>
        DateTime _retryAt;

        /// <summary>The world that the pending join is for, for the log, or <see cref="EntityId.None"/> for a create.</summary>
        EntityId _joiningWorld;

        /// <summary>
        /// Whether the pending join is for the world that <c>BotBehaviour:TargetWorldId</c> names, rather than one chosen from the
        /// list.
        /// </summary>
        bool _joiningTarget;

        /// <summary>
        /// The world client's activation count when the pending join was sent.
        /// If the bot has entered a world since then, the join has been answered, and a join failure that arrives now is a late one.
        /// </summary>
        int _activationCountAtJoin;

        /// <summary>The activation count that the bot last saw, so that it notices each entry into a world exactly once.</summary>
        int _activationCountSeen;

        /// <summary>
        /// The worlds that refused a join in this session because they were full or gone.
        /// The bot leaves them out of its next choices.
        /// </summary>
        readonly HashSet<EntityId> _refusedWorlds = new HashSet<EntityId>();

        /// <summary>
        /// How many world lists in a row offered no world to join.
        /// A bot creates a world only on the second such list, so that a world that another bot is creating meanwhile has time to show
        /// up in the list.
        /// </summary>
        int _listsWithoutAWorld;

        /// <summary>
        /// Whether this session has created a world.
        /// A session creates at most one, so that a burst of bots on an empty server makes a few worlds, not one each.
        /// </summary>
        bool _hasCreatedWorld;

        /// <summary>When the next move is due.</summary>
        DateTime _nextMoveAt;

        int _movesSent;

        /// <summary>
        /// How long a bot that has set off to a stack waits for its move to take effect.
        /// A move takes effect only once it reaches the world's timeline, and until then, the character still stands where its last walk
        /// ended, out of the stack's reach.
        /// After this time, a character standing out of reach has got as far as it will.
        /// </summary>
        static readonly TimeSpan SeekStartGrace = TimeSpan.FromSeconds(2);

        /// <summary>
        /// The longest that a walk to a stack may last before the bot gives up on it, and goes back to its usual walking.
        /// </summary>
        static readonly TimeSpan SeekTimeout = TimeSpan.FromSeconds(30);

        /// <summary>
        /// This session's counts of item traffic and errands, which are also added to the whole process's counts
        /// (<see cref="BotItemTallies.AllBots"/>).
        /// </summary>
        BotItemTallies _items = new BotItemTallies();

        /// <summary>When the next drop is due.</summary>
        DateTime _nextDropAt;

        /// <summary>
        /// The stacks of the bot's pending pick-ups in its current world.
        /// A pick-up is pending while its stack is still on the ground and the pick-up hasn't been refused.
        /// The bot doesn't consider these stacks for another pick-up.
        /// </summary>
        readonly HashSet<int> _pickUpsPending = new HashSet<int>();

        /// <summary>The tile the character stands still on, or null while it walks.</summary>
        IntVector2? _standingOn;

        /// <summary>
        /// The stacks that have had their chance to be picked up from <see cref="_standingOn"/> (<see cref="BotChoices.TryChoosePickUp"/>).
        /// The bot forgets them when it moves.
        /// </summary>
        readonly HashSet<int> _considered = new HashSet<int>();

        /// <summary>The stack that the bot is walking to, or null, and the tile that the stack lay on.</summary>
        int?       _seekTarget;
        IntVector2 _seekTile;

        /// <summary>When the bot set out to <see cref="_seekTarget"/>, and how many of its moves had been refused by then.</summary>
        DateTime _seekSentAt;
        int      _seekMovesRefused;

        /// <summary>
        /// The stacks that this bot has walked to in this world.
        /// They are left out of its next walks, whether it got them or not.
        /// </summary>
        readonly HashSet<int> _seekLeaveOut = new HashSet<int>();

        /// <summary>What the bot is doing in its current world. It changes when <c>BotBehaviour:Activity</c> does.</summary>
        BotActivity _activity;

        /// <summary>The cycle of drops and pick-ups that the bot runs in <see cref="BotActivity.DropAndPickUp"/>.</summary>
        readonly DropAndPickUpCycle _dropAndPickUp = new DropAndPickUpCycle();

        /// <summary>
        /// The bot's drops in its current world that are "on their way": sent, but not yet landed or refused, oldest first.
        /// Their items are still in the inventory, so a new drop must not count on them.
        /// </summary>
        readonly List<(ItemTypeId Type, int Count)> _dropsOnTheirWay = new List<(ItemTypeId, int)>();

        /// <summary>Runs the bot's errands in its current world, while <see cref="BotBehaviourOptions.RunsErrands"/> is true.</summary>
        readonly BotErrandRunner _errands;

        /// <summary>
        /// Whether an errand or a trade controlled the character at the last tick, so that the bot can tell when it lets go.
        /// </summary>
        bool _errandHadTheCharacter;

        public BotClient()
        {
            _errands = new BotErrandRunner(this);
            _worldClient.Errands       = _errands;
            _worldClient.PickUpRefused += OnPickUpRefused;
            _worldClient.PickedUp      += OnPickedUp;
            _worldClient.DropLanded    += OnDropLanded;
            _worldClient.DropRefused   += OnDropRefused;
        }

        protected override void PreStart()
        {
            base.PreStart();
        }

        protected override void RegisterHandlers()
        {
            base.RegisterHandlers();
        }

        protected override string GetCurrentStateLabel() => State == BotClientState.Main ? $"{State}/{_phase}" : State.ToString();

        protected override IMetaplaySubClient[] AdditionalSubClients => new IMetaplaySubClient[] { _worldClient };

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
            if (message is WorldListAnswer list)
            {
                // A list that comes when the bot isn't waiting for one, such as after it has been aimed at a world, is ignored.
                if (_isWaitingForList)
                    _arrivedList = list;
                return Task.CompletedTask;
            }
            if (message is WorldJoinFailed joinFailed)
            {
                OnWorldJoinFailed(joinFailed);
                return Task.CompletedTask;
            }
            // The base class handles the session and player-action messages before they reach here.
            // The world's messages arrive through the world client's own channel.
            _log.Warning("Unknown message received: {Message}", PrettyPrint.Compact(message));

            return Task.CompletedTask;
        }

        protected override Task OnSessionStartedAsync(BotSessionStartedArgs args)
        {
            _gameConfig = (SharedGameConfig)args.GameConfig;
            State       = BotClientState.Main;

            // A new session always starts outside any world.
            // The bot chooses a world from the list once its belongings are home.
            _phase               = WorldPhase.FetchingList;
            _isWaitingForList    = false;
            _arrivedList         = null;
            _activationCountSeen = _worldClient.ActivationCount;
            _refusedWorlds.Clear();
            _listsWithoutAWorld  = 0;
            _hasCreatedWorld     = false;
            _movesSent           = 0;
            _items               = new BotItemTallies();

            return Task.CompletedTask;
        }

        void TickMainState()
        {
            DateTime            now       = DateTime.UtcNow;
            BotBehaviourOptions behaviour = Behaviour;

            if (behaviour.MovesItems() && BotItemTallies.TryTakeAllBotsForLog(now, behaviour.ItemTallyInterval) is string allBots)
            {
                _log.Info("Item traffic of all bots so far: {Tallies}", allBots);
                if (BotItemTallies.AllBotsErrandsForLog() is string errands)
                    _log.Info("Errands of all bots so far: {Errands}", errands);
            }

            if (_worldClient.Phase == MultiplayerEntityClientPhase.EntityActive)
            {
                if (_activationCountSeen != _worldClient.ActivationCount)
                {
                    _activationCountSeen = _worldClient.ActivationCount;
                    _phase               = WorldPhase.InWorld;
                    // The answers to the drops that the bot sent in its last world, if it had one, won't come.
                    _dropsOnTheirWay.Clear();
                    StartActivity(behaviour.Activity, now);
                    _log.Info("In world {WorldId} ({WorldName}) with {NumCharacters} characters", _worldClient.Model.EntityId, _worldClient.Model.Name, _worldClient.Model.Characters.Count);
                }
                TickInWorld(now, behaviour);
                return;
            }

            switch (_phase)
            {
                case WorldPhase.InWorld:
                    // The world went away under the bot, because it stopped or the session was taken out of it. Start over, after the
                    // wait if the world refused the bot's belongings (OnWorldJoinFailed).
                    _log.Info("No longer in a world; looking for one again");
                    _phase = now < _retryAt ? WorldPhase.WaitingToRetry : WorldPhase.FetchingList;
                    break;

                case WorldPhase.WaitingForHome:
                    if (_playerModel.Custody.IsHome)
                        _phase = WorldPhase.FetchingList;
                    break;

                case WorldPhase.FetchingList:
                    // The bot chooses a world only when its belongings are home, as the web client shows the world list only then.
                    if (!_isWaitingForList && !_playerModel.Custody.IsHome)
                    {
                        _phase = WorldPhase.WaitingForHome;
                        break;
                    }

                    // The target is read at each choice, so that a change to it applies from the bot's next world on.
                    EntityId target = BotChoices.ParseTargetWorld(behaviour.TargetWorldId);
                    if (target != EntityId.None)
                    {
                        _isWaitingForList = false;
                        _arrivedList      = null;
                        SendJoin(target, isTarget: true, now);
                    }
                    else
                        TickFetchingList(now, behaviour);
                    break;

                case WorldPhase.WaitingToRetry:
                    if (now >= _retryAt)
                        _phase = WorldPhase.FetchingList;
                    break;

                case WorldPhase.Joining:
                    if (now - _waitingSince > RequestTimeout)
                    {
                        _log.Warning("No answer to the join of {WorldId} in {Timeout}; asking again", _joiningWorld, RequestTimeout);
                        _phase = WorldPhase.FetchingList;
                    }
                    break;
            }
        }

        /// <summary>
        /// Asks for the world list, then acts on the answer: joins the chosen world, waits and tries again, or creates a world.
        /// </summary>
        void TickFetchingList(DateTime now, BotBehaviourOptions behaviour)
        {
            if (!_isWaitingForList)
            {
                // The action is refused unless all of the bot's belongings are home, which the bot has waited for.
                MetaActionResult result = PlayerContext.ExecuteAction(new PlayerRequestWorldList());
                if (result != MetaActionResult.Success)
                {
                    _log.Warning("Asking for the world list was refused: {Result}; trying again later", result);
                    RetryLater(now);
                    return;
                }
                _isWaitingForList = true;
                _arrivedList      = null;
                return;
            }

            // The list arrives as a message (OnNetworkMessage), which the bot acts on at its next tick.
            // Within a session, the list always comes, and a new session asks afresh.
            if (_arrivedList == null)
                return;

            WorldListAnswer list = _arrivedList;
            _isWaitingForList = false;
            _arrivedList      = null;
            if (!list.IsAvailable)
            {
                _log.Warning("The world list could not be fetched; trying again later");
                RetryLater(now);
                return;
            }

            WorldListEntry choice = BotChoices.ChooseWorld(list.Worlds, _refusedWorlds, behaviour.WorldChoice, _rnd);
            if (choice != null)
            {
                _listsWithoutAWorld = 0;
                SendJoin(choice.WorldId, isTarget: false, now);
                return;
            }

            _listsWithoutAWorld++;
            if (_listsWithoutAWorld >= 2 && !_hasCreatedWorld && _playerModel.CanRunDevelopmentActions)
            {
                _log.Info("No world to join in {NumLists} lists; creating one", _listsWithoutAWorld);
                _hasCreatedWorld = true;
                _joiningWorld    = EntityId.None;
                _joiningTarget   = false;
                _waitingSince    = now;
                _phase           = WorldPhase.Joining;
                PlayerContext.ExecuteAction(new PlayerCreateWorld(playerLimitOverride: 0));
                return;
            }

            _log.Debug("No world to join among {NumWorlds} listed; trying again later", list.Worlds.Count);
            RetryLater(now);
        }

        void SendJoin(EntityId worldId, bool isTarget, DateTime now)
        {
            _joiningWorld          = worldId;
            _joiningTarget         = isTarget;
            _waitingSince          = now;
            _activationCountAtJoin = _worldClient.ActivationCount;
            _phase                 = WorldPhase.Joining;
            _log.Debug("Joining world {WorldId}", worldId);
            PlayerContext.ExecuteAction(new PlayerJoinWorld(worldId));
        }

        /// <summary>
        /// Waits about <see cref="RetryDelay"/> before trying again.
        /// The wait is varied at random by up to half either way (jitter), so that bots that failed together don't retry together.
        /// </summary>
        void RetryLater(DateTime now)
        {
            _phase   = WorldPhase.WaitingToRetry;
            _retryAt = now + RetryDelay * (0.5 + _rnd.NextDouble());
        }

        /// <summary>Handles the player's actor saying that the create or join didn't happen.</summary>
        void OnWorldJoinFailed(WorldJoinFailed failed)
        {
            // A world that refused the bot's belongings, because its config doesn't have an item type that they hold, ends a join that
            // the bot has usually entered already: the session is in the world, waiting for the bot's character, until the player's actor
            // takes it out.
            // The bot waits and tries again, as after an unavailable world: a world that is updating restarts onto the new config.
            if (failed.Reason == WorldJoinFailure.WorldUpdating
                && failed.WorldId == _joiningWorld && (_phase == WorldPhase.Joining || _phase == WorldPhase.InWorld))
            {
                _log.Info("Joining world {WorldId} ({WorldName}) failed: {Reason}; trying again later", failed.WorldId, failed.WorldName, failed.Reason);
                RetryLater(DateTime.UtcNow);
                return;
            }

            if (_phase != WorldPhase.Joining || _worldClient.ActivationCount != _activationCountAtJoin)
            {
                _log.Debug("Ignoring a late join failure for {WorldId}: {Reason}", failed.WorldId, failed.Reason);
                return;
            }

            DateTime now = DateTime.UtcNow;
            if (failed.WorldId == EntityId.None)
            {
                _log.Warning("Creating a world failed: {Reason}; trying the list again later", failed.Reason);
                RetryLater(now);
                return;
            }

            _log.Info("Joining world {WorldId} ({WorldName}) failed: {Reason}", failed.WorldId, failed.WorldName, failed.Reason);
            // A bot aimed at one world (BotBehaviour:TargetWorldId) has nowhere else to go, so it waits and tries the same world again.
            // It waits and tries again too if the world was unavailable, or if its belongings weren't home yet.
            if (_joiningTarget || failed.Reason == WorldJoinFailure.Unavailable || failed.Reason == WorldJoinFailure.BelongingsAway)
            {
                RetryLater(now);
                return;
            }

            // Full or NotFound: what the list said about the world is out of date, so choose again from a fresh list.
            _refusedWorlds.Add(failed.WorldId);
            _phase = WorldPhase.FetchingList;
        }

        /// <summary>
        /// Does what <c>BotBehaviour:Activity</c> says, switching activity first if the option has changed.
        /// <list type="bullet">
        /// <item>When wandering, the bot takes the errands' next step if they are on (<see cref="BotErrandRunner"/>), and drops and
        /// picks up items as they come due (<see cref="TickItems"/>).
        /// While no errand or trade controls the character, it also walks every few seconds to a random walkable tile nearby, or now and
        /// then to a stack to pick up (<see cref="TrySeek"/>).
        /// A refused move just means a tile not walked to.</item>
        /// <item>When dropping and picking up, the bot takes the next step of its <see cref="DropAndPickUpCycle"/>.</item>
        /// </list>
        /// </summary>
        void TickInWorld(DateTime now, BotBehaviourOptions behaviour)
        {
            WorldModel     model     = _worldClient.Model;
            WorldCharacter character = model.Characters.GetValueOrDefault(_playerModel.PlayerId);
            // The character arrives once the world accepts the bot's check-in.
            // By then, the bot's copy of the world has the bot's belongings in custody.
            if (character == null)
                return;

            if (behaviour.Activity != _activity)
            {
                _log.Debug("Switching from {From} to {To}", _activity, behaviour.Activity);
                StartActivity(behaviour.Activity, now);
            }

            CharacterPose pose = model.GetPose(character, model.CurrentTime);
            if (_activity == BotActivity.DropAndPickUp)
            {
                _dropAndPickUp.Tick(now, model, _playerModel.PlayerId, pose, _worldClient.MovesRefused, behaviour.DropAndPickUp(), _rnd, this);
                return;
            }

            bool runsErrands = behaviour.RunsErrands();
            if (runsErrands)
            {
                _errands.Tick(now, model, _playerModel.PlayerId, pose, _worldClient.MovesRefused, mayStart: !_seekTarget.HasValue && _dropsOnTheirWay.Count == 0,
                    _dropsOnTheirWay.Count, behaviour.ErrandPace, behaviour.Errands, behaviour.TreasureHuntChance, _rnd);
            }
            else
                _errands.Stop();

            // When an errand or a trade lets go of the character, the character stands where it was left for one walking interval.
            bool errandHasTheCharacter = runsErrands && _errands.HasTheCharacter;
            if (_errandHadTheCharacter && !errandHasTheCharacter)
                _nextMoveAt = now + Between(behaviour.WalkIntervalMin, behaviour.WalkIntervalMax);
            _errandHadTheCharacter = errandHasTheCharacter;

            if (behaviour.ItemTraffic)
                TickItems(now, model, pose, behaviour, mayDrop: !(runsErrands && _errands.IsBusy));
            else
                _seekTarget = null; // Item traffic was turned off during a walk to a stack, so it is now an ordinary walk.

            // TickSeek ends a walk to a stack, and then sets the next move. An errand or a trade moves the character itself.
            if (now < _nextMoveAt || _seekTarget.HasValue || errandHasTheCharacter)
                return;

            _nextMoveAt = now + Between(behaviour.WalkIntervalMin, behaviour.WalkIntervalMax);

            if (behaviour.ItemTraffic && _rnd.NextDouble() < behaviour.SeekChance && TrySeek(now, model, pose, behaviour))
                return;

            if (!BotChoices.TryPickDestination(model.Layout, pose.Tile, behaviour.WalkRadius, _rnd, out IntVector2 destination))
            {
                _log.Debug("No walkable tile within {Radius} of {Tile}", behaviour.WalkRadius, pose.Tile);
                return;
            }

            ((IDropAndPickUpBot)this).Move(destination);
        }

        /// <summary>
        /// Starts <paramref name="activity"/> afresh, as the bot enters a world or switches activity.
        /// Whatever the other activity had under way is abandoned:
        /// <list type="bullet">
        /// <item>A walk carries on until it ends.</item>
        /// <item>A pick-up that was sent is still counted when it is answered.</item>
        /// <item>A stack left on the ground is like any other stack in the world, though a bot in
        /// <see cref="BotActivity.DropAndPickUp"/> picks up its own stacks within reach first.</item>
        /// </list>
        /// </summary>
        void StartActivity(BotActivity activity, DateTime now)
        {
            _activity = activity;
            _errands.Stop(); // The errands start afresh at the next tick that runs them.
            _errandHadTheCharacter = false;
            if (activity == BotActivity.DropAndPickUp)
                _dropAndPickUp.Start(now);
            else
            {
                _nextMoveAt = now;
                StartItemTraffic(now);
            }
        }

        /// <summary>Returns a random time from <paramref name="min"/> to <paramref name="max"/>.</summary>
        TimeSpan Between(TimeSpan min, TimeSpan max) => min + (max - min) * _rnd.NextDouble();

        /// <summary>
        /// Starts the item traffic afresh, as the bot enters a world or switches to wandering.
        /// The bot forgets what it knew of the stacks, and its first drop is one drop interval away.
        /// </summary>
        void StartItemTraffic(DateTime now)
        {
            BotBehaviourOptions behaviour = Behaviour;
            _nextDropAt   = now + Between(behaviour.DropIntervalMin, behaviour.DropIntervalMax);
            _pickUpsPending.Clear();
            _standingOn   = null;
            _considered.Clear();
            _seekTarget   = null;
            _seekLeaveOut.Clear();
        }

        /// <summary>
        /// Runs the bot's item traffic, on each tick in a world while the bot wanders.
        /// It forgets the pick-ups that are settled, and then, while the character stands still:
        /// <list type="bullet">
        /// <item>finishes a walk to a stack;</item>
        /// <item>gives each stack newly within reach its chance to be picked up;</item>
        /// <item>drops, if a drop is due and <paramref name="mayDrop"/> is true.
        /// It is false while an errand is under way, and a drop that comes due meanwhile goes once the errand is over.</item>
        /// </list>
        /// Nothing is dropped or picked up while the character walks.
        /// </summary>
        void TickItems(DateTime now, WorldModel model, CharacterPose pose, BotBehaviourOptions behaviour, bool mayDrop)
        {
            // A pick-up is settled once its stack has left the ground, to this bot or to another one first.
            _pickUpsPending.RemoveWhere(id => !model.GroundItems.ContainsKey(id));
            if (pose.IsMoving)
            {
                _standingOn = null;
                _considered.Clear();
                return;
            }

            if (_standingOn != pose.Tile)
            {
                _standingOn = pose.Tile;
                _considered.Clear();
            }

            if (_seekTarget.HasValue)
            {
                TickSeek(now, model, pose, behaviour);
                if (_seekTarget.HasValue)
                    return;
            }

            List<GroundItem> inReach = BotChoices.PickableInReach(model, _playerModel.PlayerId, pose.Tile, model.CurrentTime, _pickUpsPending);
            GroundItem       choice  = BotChoices.TryChoosePickUp(inReach, _considered, behaviour.PickUpChance, _rnd);
            if (choice != null)
                SendPickUp(choice);

            if (now >= _nextDropAt && mayDrop)
                Drop(now, model, behaviour);
        }

        /// <summary>
        /// Drops what <see cref="BotChoices.TryChooseDrop"/> picks from the inventory in custody, on the tile that the character stands on.
        /// The drop is held back if the ground is near its limit (<see cref="BotChoices.MayDrop"/>),
        /// or if there is nothing to drop.
        /// Either way, the next drop is one drop interval away.
        /// With the errands on, only the spare part of the inventory is dropped (<see cref="BotErrands.Spare"/>), so that the bot keeps
        /// what farming and digging need.
        /// The world's answer comes back through the world client (<see cref="OnDropLanded"/>, <see cref="OnDropRefused"/>).
        /// </summary>
        void Drop(DateTime now, WorldModel model, BotBehaviourOptions behaviour)
        {
            _nextDropAt = now + Between(behaviour.DropIntervalMin, behaviour.DropIntervalMax);

            BelongingsInCustody inCustody = model.Custody.ByPlayer.GetValueOrDefault(_playerModel.PlayerId);
            Inventory           from      = InventoryLessWhatIsOnItsWay(inCustody.Belongings.Inventory);
            if (behaviour.RunsErrands())
                from = BotErrands.Spare(from, model.SharedConfig, model.OwnsAllotment(_playerModel.PlayerId));
            if (!BotChoices.MayDrop(model.GroundItems.Count, model.SharedConfig.Global.MaxGroundItemsPerWorld)
                || !BotChoices.TryChooseDrop(from, behaviour.MinItemsKept, behaviour.DropCountMax, _rnd, out ItemTypeId type, out int count))
            {
                BotItemTallies.Count(_items, tallies => tallies.DropsHeldBack++);
                return;
            }

            BotItemTallies.Count(_items, tallies => { tallies.DropsSent++; tallies.ItemsDropped += count; });
            ((IDropAndPickUpBot)this).Drop(type, count);
        }

        /// <summary>
        /// Returns the inventory as it will be once the drops on their way have landed, which is what a new drop can take from.
        /// </summary>
        Inventory InventoryLessWhatIsOnItsWay(Inventory inventory)
        {
            if (_dropsOnTheirWay.Count == 0)
                return inventory;
            Inventory spare = new Inventory();
            foreach ((ItemTypeId type, int count) in inventory.Items)
            {
                int left = count;
                foreach ((ItemTypeId droppedType, int dropped) in _dropsOnTheirWay)
                {
                    if (droppedType == type)
                        left -= dropped;
                }
                if (left > 0)
                    spare.Add(type, left);
            }
            return spare;
        }

        void SendPickUp(GroundItem stack)
        {
            _pickUpsPending.Add(stack.Id);
            BotItemTallies.Count(_items, tallies => tallies.PickUpsSent++);
            _worldClient.Context.EnqueueAction(new WorldPickUpItem(stack.Id));
        }

        /// <summary>
        /// Starts a walk to the stack that <see cref="BotChoices.ChooseStackToSeek"/> picks, if there is one.
        /// No other move is sent until the bot gets there or gives up (<see cref="TickSeek"/>).
        /// Returns false if there is no stack to walk to.
        /// </summary>
        bool TrySeek(DateTime now, WorldModel model, CharacterPose pose, BotBehaviourOptions behaviour)
        {
            GroundItem stack = BotChoices.ChooseStackToSeek(model, _playerModel.PlayerId, pose.Tile, behaviour.SeekRadius, model.CurrentTime, _seekLeaveOut);
            if (stack == null)
                return false;

            _seekTarget       = stack.Id;
            _seekTile         = stack.Tile;
            _seekSentAt       = now;
            _seekMovesRefused = _worldClient.MovesRefused;
            _seekLeaveOut.Add(stack.Id);
            _movesSent++;
            BotItemTallies.Count(_items, tallies => tallies.Seeks++);
            _worldClient.Context.EnqueueAction(new WorldMoveCharacter(stack.Tile));
            return true;
        }

        /// <summary>
        /// Ends a walk to a stack, while the character stands still, once the character is within reach of the stack, has got as far as
        /// it will, or the walk has failed.
        /// It picks the stack up if it is still there; every other end of the walk counts as a miss.
        /// </summary>
        void TickSeek(DateTime now, WorldModel model, CharacterPose pose, BotBehaviourOptions behaviour)
        {
            // A refused move, or SeekTimeout, ends the walk at once.
            bool refusedOrLate = _worldClient.MovesRefused != _seekMovesRefused || now - _seekSentAt > SeekTimeout;
            bool arrived       = PositionRules.AreTilesAdjacent(pose.Tile, _seekTile);
            if (!refusedOrLate && !arrived && now - _seekSentAt < SeekStartGrace)
                return; // Out of reach, but the move may not have taken effect yet (SeekStartGrace), so the bot keeps waiting.

            GroundItem stack = model.GroundItems.GetValueOrDefault(_seekTarget.Value);
            if (!refusedOrLate && arrived && stack != null && !_pickUpsPending.Contains(stack.Id) && BotChoices.WouldPickUp(model, _playerModel.PlayerId, stack, model.CurrentTime))
            {
                _considered.Add(stack.Id);
                SendPickUp(stack);
            }
            else
                BotItemTallies.Count(_items, tallies => tallies.SeeksMissed++);

            _seekTarget = null;
            _nextMoveAt = now + Between(behaviour.WalkIntervalMin, behaviour.WalkIntervalMax);
        }

        void OnPickUpRefused(int groundItemId, MetaActionResult result)
        {
            _pickUpsPending.Remove(groundItemId);
            _dropAndPickUp.OnPickUpRefused(groundItemId, DateTime.UtcNow);
            BotItemTallies.Count(_items, tallies => { tallies.PickUpsRefused++; BotItemTallies.AddReason(tallies.PickUpRefusals, result.ToString()); });
        }

        /// <summary>Called when a stack that the bot picked up has reached its inventory in custody.</summary>
        void OnPickedUp(GroundItem stack)
        {
            _dropAndPickUp.OnPickUpReceived(stack.Id, DateTime.UtcNow);
            BotItemTallies.Count(_items, tallies => { tallies.PickUpsReceived++; tallies.ItemsReceived += stack.Count; });
        }

        /// <summary>Called when one of the bot's drops has landed on the ground.</summary>
        void OnDropLanded(GroundItem stack)
        {
            ForgetDropOnItsWay(stack.Type, stack.Count);
            _dropAndPickUp.OnDropLanded(stack.Id);
            BotItemTallies.Count(_items, tallies => tallies.DropsLanded++);
        }

        /// <summary>Called when the world has refused one of the bot's drops. Its items stay in the inventory.</summary>
        void OnDropRefused(ItemTypeId type, int count, MetaActionResult result)
        {
            ForgetDropOnItsWay(type, count);
            _dropAndPickUp.OnDropRefused();
            BotItemTallies.Count(_items, tallies => { tallies.DropsRefused++; BotItemTallies.AddReason(tallies.DropRefusals, result.ToString()); });
        }

        void IDropAndPickUpBot.Move(IntVector2 destination) => SendMove(destination);

        void IErrandBot.Move(IntVector2 destination) => SendMove(destination);

        void SendMove(IntVector2 destination)
        {
            _movesSent++;
            _worldClient.Context.EnqueueAction(new WorldMoveCharacter(destination));
        }

        void IErrandBot.Send(WorldClientAction action) => _worldClient.Context.EnqueueAction(action);

        void IErrandBot.SendChat(string text) => _worldClient.SendChat(text);

        void IErrandBot.Count(Action<BotItemTallies> change) => BotItemTallies.Count(_items, change);

        void IDropAndPickUpBot.Drop(ItemTypeId type, int count)
        {
            _dropsOnTheirWay.Add((type, count));
            _worldClient.Context.EnqueueAction(new WorldDropItems(type, count));
        }

        /// <summary>
        /// Removes an answered drop of <paramref name="count"/> items of <paramref name="type"/> from the drops on their way.
        /// It removes the oldest drop on its way with that type and count, or if there is none, the oldest with that type.
        /// The world runs a client's actions in the order they were sent, so the oldest matching drop is the one that was answered.
        /// </summary>
        void ForgetDropOnItsWay(ItemTypeId type, int count)
        {
            int index = _dropsOnTheirWay.FindIndex(drop => drop.Type == type && drop.Count == count);
            if (index < 0)
                index = _dropsOnTheirWay.FindIndex(drop => drop.Type == type);
            if (index >= 0)
                _dropsOnTheirWay.RemoveAt(index);
        }

        void IDropAndPickUpBot.PickUp(int stackId) => _worldClient.Context.EnqueueAction(new WorldPickUpItem(stackId));

        void IDropAndPickUpBot.Count(Action<BotItemTallies> change) => BotItemTallies.Count(_items, change);

        protected override Task OnShutdown()
        {
            if (State == BotClientState.Main)
            {
                _log.Info("Session ending: {NumMoves} moves sent, {NumRefused} refused", _movesSent, _worldClient.MovesRefused);
                if (_items.HasAny)
                    _log.Info("Session's item traffic: {Tallies}", _items.ToString());
                if (_items.HasErrands)
                    _log.Info("Session's errands: {Errands}", _items.ErrandsText());
            }
            return base.OnShutdown();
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
