using Game.Logic;
using Metaplay.Core.Client;
using Metaplay.Core.Config;
using Metaplay.Core;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.MultiplayerEntity.Messages;
using System;

namespace Game.BotClient
{
    /// <summary>
    /// The bot's view of the battle it is seated in: the replicated model and the entity channel. It sends the bot's
    /// intents and tracks whether the last one has been answered.
    /// </summary>
    public class BotBattleClientContext : MultiplayerEntityClientContext<BattleModel>, IBattleModelClientListener
    {
        /// <summary>
        /// How long the bot waits for an answer before it chooses again. Well above any answer delay under load: an intent
        /// chosen again from a model that lacks the bot's own late answer repeats it. Only a lost answer runs it out.
        /// </summary>
        static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(30);

        /// <summary>The intent sent last, until the battle runs the action made from it or refuses it. 0 when none is waiting.</summary>
        int      _awaitedRequestId;
        /// <summary>The seat the awaited intent was sent for.</summary>
        int      _awaitedSeat;
        DateTime _awaitedSince;
        /// <summary>
        /// The battle's action count when the host refused the bot's intent, or -1. The host sends a refusal at once but
        /// the actions it executed in batches, so the action that made the intent fail can arrive after the refusal.
        /// </summary>
        int      _refusedAtActionCount = -1;

        public BotBattleClientContext(ClientMultiplayerEntityContextInitArgs args) : base(args)
        {
            // The model the context runs actions on, as the web client's battle service does.
            CommittedModel.ClientListener = this;
            _messageDispatcher.AddListener<BattleIntentRefused>(refusal =>
            {
                if (refusal.RequestId != _awaitedRequestId)
                    return;
                // A refusal is normal when the partner's action reached the host first, and a sign of a bug when it repeats:
                // the bot chooses the same intent again from the same battle.
                _log.Warning("Intent {RequestId} for seat {Seat} was refused: {Reason}, at action {ActionCount}", refusal.RequestId, _awaitedSeat, refusal.Reason, CommittedModel.ActionCount);
                _awaitedRequestId     = 0;
                _refusedAtActionCount = CommittedModel.ActionCount;
            });
        }

        protected override bool EnableDirectConnection => false;

        /// <summary>
        /// Whether the bot may choose its next intent: its last intent has been answered, and after a refusal the battle
        /// has moved on, so the bot does not choose from the model it was refused on. Gives up a wait that has run past
        /// <see cref="AnswerWait"/>, with a warning, so a lost answer cannot stall the bot.
        /// </summary>
        public bool ReadyToChoose()
        {
            if (_awaitedRequestId == 0)
                return _refusedAtActionCount != CommittedModel.ActionCount || DateTime.UtcNow - _awaitedSince >= AnswerWait;
            if (DateTime.UtcNow - _awaitedSince < AnswerWait)
                return false;
            _log.Warning("Intent {RequestId} for seat {Seat} has had no answer for {Wait}; choosing again", _awaitedRequestId, _awaitedSeat, AnswerWait);
            _awaitedRequestId = 0;
            return true;
        }

        /// <summary>What the bot waits on before it may choose again, for a warning: an answer, the battle to move on after a refusal, or nothing.</summary>
        public string WaitState
            => _awaitedRequestId != 0 ? $"an answer to intent {_awaitedRequestId} for {(DateTime.UtcNow - _awaitedSince).TotalSeconds:0}s"
             : _refusedAtActionCount == CommittedModel.ActionCount ? "the battle to move on after a refusal"
             : "nothing";

        /// <summary>
        /// Send an intent for one of the bot's seats. The answer is the action it becomes, or a refusal. Request ids count up
        /// for the bot's whole session, so a late answer from an earlier context of the same battle cannot match.
        /// </summary>
        public void SendIntent(BattleIntent intent, int seat, int requestId)
        {
            _awaitedRequestId     = requestId;
            _awaitedSeat          = seat;
            _awaitedSince         = DateTime.UtcNow;
            _refusedAtActionCount = -1;
            _messageDispatcher.SendMessage(new BattleIntentMessage(intent, requestId, seat));
        }

        /// <summary>Send a signal from one of the bot's seats. The host relays it to the other player; nothing comes back.</summary>
        public void SendSignal(int seat, BattleSignalKind kind, Hex? hex)
            => _messageDispatcher.SendMessage(new BattleSignalMessage(seat, kind, hex));

        /// <summary>Raise a card of one of the bot's seats for the other player to see, or lower it with null.</summary>
        public void SendRaisedCard(int seat, CardId card)
            => _messageDispatcher.SendMessage(new BattleSignalMessage(seat, card));

        /// <summary>
        /// Only the action made from the bot's intent answers it: it carries the intent's request id. Each client numbers
        /// its own intents, so the partner's actions can carry the same ids, and the seat leaves them out.
        /// </summary>
        void IBattleModelClientListener.OnActionStarting(BattleAction action)
        {
            if (action is BattleSeatAction seatAction && seatAction.Seat == _awaitedSeat && seatAction.RequestId == _awaitedRequestId)
                _awaitedRequestId = 0;
        }

        void IBattleModelClientListener.OnBattleEvent(BattleEvent ev) { }
        void IBattleModelClientListener.OnActionExecuted() { }
    }

    public class BotBattleClient : MultiplayerEntityClientBase<BattleModel, BotBattleClientContext>
    {
        public override ClientSlot ClientSlot => ClientSlotGame.Battle;

        protected override string LogChannelName => "battle";

        protected override BotBattleClientContext CreateActiveModelContext(EntityInitialState state, ISharedGameConfig gameConfig)
        {
            BattleModel model = DefaultDeserializeModel(state.State, gameConfig);
            return new BotBattleClientContext(DefaultInitArgs(model, state));
        }

        public override void OnTimelineUpdateFailed()
        {
            throw new InvalidOperationException($"The battle timeline diverged from the server's for {Model?.EntityId}");
        }
    }
}
