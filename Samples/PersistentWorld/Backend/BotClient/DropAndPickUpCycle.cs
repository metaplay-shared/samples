using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Math;
using System;

namespace Game.BotClient
{
    /// <summary>
    /// What a <see cref="DropAndPickUpCycle"/> has its bot do.
    /// The bot client sends the moves, drops and pick-ups to the server, and a test records them instead.
    /// </summary>
    public interface IDropAndPickUpBot
    {
        /// <summary>Sends the character to walk to <paramref name="destination"/> (<see cref="WorldMoveCharacter"/>).</summary>
        void Move(IntVector2 destination);

        /// <summary>
        /// Sends a drop of <paramref name="count"/> items of <paramref name="type"/> from the inventory in custody
        /// (<see cref="WorldDropItems"/>).
        /// </summary>
        void Drop(ItemTypeId type, int count);

        /// <summary>Sends a pick-up of the ground stack <paramref name="stackId"/> (<see cref="WorldPickUpItem"/>).</summary>
        void PickUp(int stackId);

        /// <summary>Counts into the bot's item tallies (<see cref="BotItemTallies.Count"/>).</summary>
        void Count(Action<BotItemTallies> change);
    }

    /// <summary>
    /// The options that <see cref="DropAndPickUpCycle"/> uses, taken from <see cref="BotBehaviourOptions"/>: how many items to drop at a
    /// time, the pause after each pick-up is received, how many of each item type to keep, and how far the first move goes.
    /// The bot passes them on every tick, so a change to the options takes effect at the cycle's next step.
    /// </summary>
    public readonly record struct DropAndPickUpSettings(int Count, TimeSpan Interval, int MinItemsKept, int WalkRadius);

    /// <summary>
    /// Makes a bot drop a stack and pick the same stack up again, over and over, in one place (<see cref="BotActivity.DropAndPickUp"/>).
    /// This gives a steady stream of drops and pick-ups, each a world action on the bot's belongings, which the world has in custody while
    /// the bot is in it (<see cref="CustodyRules"/>), without the walking and searching of <see cref="BotActivity.Wander"/>.
    /// The bot drives the cycle with its ticks (<see cref="Tick"/>), and tells it what the bot's copy of the world says about its drops
    /// and pick-ups.
    /// The cycle decides what to do, and has the bot act through <see cref="IDropAndPickUpBot"/>.
    /// <para>
    /// <b>The cycle.</b> It starts (<see cref="Start"/>) with one move to a random walkable tile within
    /// <see cref="DropAndPickUpSettings.WalkRadius"/>, so that the bots spread out rather than all stand on the spawn point.
    /// From then on, the bot stays on that tile and repeats these steps:
    /// <list type="number">
    /// <item>Drop <see cref="DropAndPickUpSettings.Count"/> items of a random type that the inventory in custody has beyond
    /// <see cref="DropAndPickUpSettings.MinItemsKept"/> (<see cref="BotChoices.TryChooseDropToPickUp"/>).</item>
    /// <item>Wait until the drop has landed (<see cref="OnDropLanded"/>).</item>
    /// <item>Pick that stack up.</item>
    /// <item>Wait until the stack is in the inventory (<see cref="OnPickUpReceived"/>).</item>
    /// <item>Wait <see cref="DropAndPickUpSettings.Interval"/>.</item>
    /// </list>
    /// Nothing happens while the character walks.
    /// </para>
    /// <para>
    /// <b>When a step doesn't go as planned:</b>
    /// <list type="bullet">
    /// <item>A drop that comes due is held back if the ground is near its limit on stacks (<see cref="BotChoices.MayDrop"/>), or if
    /// there is nothing to drop.</item>
    /// <item>A refused drop or pick-up is tried again after <see cref="RefusalBackOff"/>.</item>
    /// <item>If the stack leaves the ground before the bot's pick-up takes it, usually because another player took it, the bot drops a
    /// new stack at once.</item>
    /// </list>
    /// The world answers every drop and pick-up, by running it or refusing it, so the cycle waits for the answer however long it takes.
    /// The bot starts the cycle over as it enters a world, so an answer that its last world never sent doesn't hold it up.
    /// Before each drop, the bot looks for a stack of its own within reach, and picks that up instead.
    /// Such a stack is one that the bot dropped while wandering.
    /// This way, a bot has at most one stack of its own on the ground within its reach.
    /// </para>
    /// </summary>
    public sealed class DropAndPickUpCycle
    {
        /// <summary>The cycle's current step.</summary>
        public enum Step
        {
            /// <summary>The first move has been sent, or is about to be. The bot waits until the walk is over.</summary>
            Settling,

            /// <summary>Waiting until the next drop is due, after the interval or a pause after a refusal, and then dropping.</summary>
            Ready,

            /// <summary>A drop has been sent; waiting until it lands, or is refused.</summary>
            AwaitingLanding,

            /// <summary>
            /// The stack is on the ground, and the pick-up is sent at once, or after <see cref="RefusalBackOff"/> if the last one was
            /// refused.
            /// </summary>
            PickingUp,

            /// <summary>The pick-up has been sent; waiting until the stack is in the inventory, or the pick-up is refused.</summary>
            AwaitingReceipt,
        }

        /// <summary>
        /// How long after sending the first move a bot waits before it treats a character that stands still as settled.
        /// A move takes effect only once it reaches the world's timeline, which happens within this time.
        /// After it, a character that stands still has either finished its walk or never started it.
        /// </summary>
        public static readonly TimeSpan SettleGrace = TimeSpan.FromSeconds(2);

        /// <summary>The pause before trying again after a refused or held-back drop, or a refused pick-up.</summary>
        public static readonly TimeSpan RefusalBackOff = TimeSpan.FromSeconds(1);

        /// <summary>
        /// How many steps one tick may go through, so that, for example, a stack that has landed is picked up on the same tick.
        /// </summary>
        const int MaxStepsPerTick = 4;

        public Step Current { get; private set; } = Step.Settling;

        /// <summary>When <see cref="Current"/> began.</summary>
        DateTime _stepSince;

        /// <summary>When the next drop is due, in <see cref="Step.Ready"/>.</summary>
        DateTime _readyAt;

        bool       _moveSent;
        IntVector2 _moveTo;
        int        _movesRefusedAtMove;

        /// <summary>
        /// What the bot's copy of the world has said about the drop on its way: the id of the stack it landed as (0 for none yet), or
        /// that it was refused.
        /// </summary>
        int  _landedStackId;
        bool _dropRefused;

        /// <summary>The stack being picked up; 0 for none (stack ids start at 1).</summary>
        int       _stackId;
        DateTime? _pickUpRefusedAt;
        DateTime? _pickUpReceivedAt;

        /// <summary>When a refused pick-up may be tried again (<see cref="RefusalBackOff"/>).</summary>
        DateTime _retryPickUpAt;

        /// <summary>Starts the cycle over from the first move, as the bot enters a world in this activity, or switches to it.</summary>
        public void Start(DateTime now)
        {
            Enter(Step.Settling, now);
            _moveSent         = false;
            _readyAt          = now;
            _landedStackId    = 0;
            _dropRefused      = false;
            _stackId          = 0;
            _pickUpRefusedAt  = null;
            _pickUpReceivedAt = null;
            _retryPickUpAt    = now;
        }

        /// <summary>
        /// Takes the cycle's next step, if one is due.
        /// <paramref name="world"/> is the bot's copy of the world, <paramref name="playerId"/> is the bot's player, and the bot's
        /// character stands as <paramref name="pose"/>.
        /// <paramref name="movesRefused"/> counts the bot's moves that the world has refused (<see cref="BotWorldClient.MovesRefused"/>).
        /// Nothing is done while the character walks.
        /// The character is in the world, so the bot's copy has the bot's belongings in custody.
        /// </summary>
        public void Tick(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, int movesRefused, DropAndPickUpSettings settings, RandomPCG rnd, IDropAndPickUpBot bot)
        {
            if (pose.IsMoving)
                return;

            for (int ndx = 0; ndx < MaxStepsPerTick; ndx++)
            {
                Step before = Current;
                TickStep(now, world, playerId, pose, movesRefused, settings, rnd, bot);
                if (Current == before)
                    return;
            }
        }

        /// <summary>
        /// Called when the bot's drop has landed, as the stack <paramref name="stackId"/>
        /// (<see cref="IWorldModelClientListener.OnDropped"/>).
        /// </summary>
        public void OnDropLanded(int stackId)
        {
            if (Current == Step.AwaitingLanding && _landedStackId == 0)
                _landedStackId = stackId;
        }

        /// <summary>
        /// Called when the world has refused the bot's drop (<see cref="IWorldModelClientListener.OnDropRefused"/>).
        /// Its items stay in the inventory.
        /// </summary>
        public void OnDropRefused()
        {
            if (Current == Step.AwaitingLanding)
                _dropRefused = true;
        }

        /// <summary>Called when the world has refused the bot's pick-up of <paramref name="stackId"/>.</summary>
        public void OnPickUpRefused(int stackId, DateTime now)
        {
            if (stackId == _stackId)
                _pickUpRefusedAt = now;
        }

        /// <summary>
        /// Called when a stack that the bot picked up, <paramref name="stackId"/>, is in its inventory
        /// (<see cref="IWorldModelClientListener.OnPickedUp"/>).
        /// </summary>
        public void OnPickUpReceived(int stackId, DateTime now)
        {
            if (stackId == _stackId)
                _pickUpReceivedAt = now;
        }

        void TickStep(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, int movesRefused, DropAndPickUpSettings settings, RandomPCG rnd, IDropAndPickUpBot bot)
        {
            switch (Current)
            {
                case Step.Settling:
                    Settle(now, world, pose, movesRefused, settings, rnd, bot);
                    break;

                case Step.Ready:
                    if (now >= _readyAt)
                        DropOrPickUpOwn(now, world, playerId, pose, settings, rnd, bot);
                    break;

                case Step.AwaitingLanding:
                    if (_landedStackId != 0)
                        StartPickUp(_landedStackId, now);
                    else if (_dropRefused)
                        BeReadyAt(now + RefusalBackOff, now);
                    break;

                case Step.PickingUp:
                    PickUp(now, world, pose, bot);
                    break;

                case Step.AwaitingReceipt:
                    if (_pickUpReceivedAt.HasValue)
                        BeReadyAt(_pickUpReceivedAt.Value + settings.Interval, now);
                    else if (_pickUpRefusedAt.HasValue)
                    {
                        // Try again after a pause, if the stack is still there. The PickingUp step checks whether it is.
                        _retryPickUpAt   = _pickUpRefusedAt.Value + RefusalBackOff;
                        _pickUpRefusedAt = null;
                        Enter(Step.PickingUp, now);
                    }
                    break;
            }
        }

        /// <summary>
        /// Sends the first move, to a random walkable tile within the walk radius.
        /// Then waits until the character stands on that tile, the world refuses the move, or <see cref="SettleGrace"/> has passed with
        /// the character standing still, meaning that the walk is over or never started.
        /// If there is no tile to walk to, the bot stays where it is.
        /// </summary>
        void Settle(DateTime now, WorldModel world, CharacterPose pose, int movesRefused, DropAndPickUpSettings settings, RandomPCG rnd, IDropAndPickUpBot bot)
        {
            if (!_moveSent)
            {
                _moveSent           = true;
                _movesRefusedAtMove = movesRefused;
                _stepSince          = now;
                if (!BotChoices.TryPickDestination(world.Layout, pose.Tile, settings.WalkRadius, rnd, out _moveTo))
                {
                    BeReadyAt(now, now);
                    return;
                }
                bot.Move(_moveTo);
                return;
            }

            if (pose.Tile == _moveTo || movesRefused != _movesRefusedAtMove || now - _stepSince >= SettleGrace)
                BeReadyAt(now, now);
        }

        /// <summary>
        /// Picks up a stack of the bot's own within reach, if there is one, and otherwise drops.
        /// The drop is held back if the ground is near its limit, or there is nothing spare to drop.
        /// The next try is then <see cref="RefusalBackOff"/> away, or the interval if that is longer.
        /// </summary>
        void DropOrPickUpOwn(DateTime now, WorldModel world, EntityId playerId, CharacterPose pose, DropAndPickUpSettings settings, RandomPCG rnd, IDropAndPickUpBot bot)
        {
            GroundItem own = BotChoices.OwnStackInReach(world, playerId, pose.Tile, world.CurrentTime);
            if (own != null)
            {
                StartPickUp(own.Id, now);
                return;
            }

            BelongingsInCustody inCustody = world.Custody.ByPlayer.GetValueOrDefault(playerId);
            if (!BotChoices.MayDrop(world.GroundItems.Count, world.SharedConfig.Global.MaxGroundItemsPerWorld)
                || !BotChoices.TryChooseDropToPickUp(inCustody.Belongings.Inventory, settings.MinItemsKept, settings.Count, rnd, out ItemTypeId type, out int count))
            {
                bot.Count(tallies => tallies.DropsHeldBack++);
                _readyAt = now + (settings.Interval > RefusalBackOff ? settings.Interval : RefusalBackOff);
                return;
            }

            bot.Count(tallies => { tallies.DropsSent++; tallies.ItemsDropped += count; });
            _landedStackId = 0;
            _dropRefused   = false;
            Enter(Step.AwaitingLanding, now);
            bot.Drop(type, count);
        }

        /// <summary>
        /// Sends the pick-up, if the stack is still on the ground within reach, unless a refused pick-up waits out its
        /// <see cref="RefusalBackOff"/>.
        /// If the stack is gone (usually because another player took it first), out of reach or expired, the bot counts it as taken, and
        /// drops another stack at once.
        /// </summary>
        void PickUp(DateTime now, WorldModel world, CharacterPose pose, IDropAndPickUpBot bot)
        {
            GroundItem stack = world.GroundItems.GetValueOrDefault(_stackId);
            if (stack == null || !PositionRules.AreTilesAdjacent(pose.Tile, stack.Tile) || GroundItemRules.HasExpired(world, stack, world.CurrentTime))
            {
                bot.Count(tallies => tallies.StacksTaken++);
                BeReadyAt(now, now);
                return;
            }
            if (now < _retryPickUpAt)
                return;

            _pickUpRefusedAt  = null;
            _pickUpReceivedAt = null;
            bot.Count(tallies => tallies.PickUpsSent++);
            Enter(Step.AwaitingReceipt, now);
            bot.PickUp(stack.Id);
        }

        void StartPickUp(int stackId, DateTime now)
        {
            _stackId          = stackId;
            _pickUpRefusedAt  = null;
            _pickUpReceivedAt = null;
            Enter(Step.PickingUp, now);
        }

        void BeReadyAt(DateTime readyAt, DateTime now)
        {
            _readyAt       = readyAt;
            _landedStackId = 0;
            _dropRefused   = false;
            _stackId       = 0;
            Enter(Step.Ready, now);
        }

        void Enter(Step step, DateTime now)
        {
            Current    = step;
            _stepSince = now;
        }
    }
}
