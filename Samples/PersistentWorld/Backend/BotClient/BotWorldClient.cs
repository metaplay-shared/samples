using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using System;

namespace Game.BotClient
{
    /// <summary>
    /// The bot's client of the world it is in: the web client's <c>WorldClient</c> without the browser.
    /// The server associates the world with the <see cref="ClientSlotGame.World"/> slot, and the SDK attaches this client to it.
    /// This client then holds a copy of the <see cref="WorldModel"/>, which the world's actions keep up to date.
    /// It plays the world's ticks out as soon as they arrive, which is the SDK's default playback.
    /// A bot draws nothing, so it has no use for the web client's paced playback.
    /// <para>
    /// This client is also the world model's client listener (<see cref="IWorldModelClientListener"/>), because the bot hears some
    /// outcomes only through it:
    /// <list type="bullet">
    /// <item>The bot's own refused moves, drops and pick-ups.
    /// The server sends a refused action back to its sender alone, and nothing in the model shows that the action didn't happen.</item>
    /// <item>The bot's own drops landing and pick-ups being taken.
    /// Besides the ground, these change only the bot's belongings, which the world has in custody while the bot is in it.</item>
    /// <item>What the world made of the bot's errand actions: purchases, plantings, harvests, orders to the merchant, the handout,
    /// refused chat lines, refused trade actions, refused digs, and the bot's trades ending.
    /// This client passes those on to <see cref="Errands"/>, but only the bot's own.</item>
    /// <item>Every dig in the world, by anyone, which it also passes on to <see cref="Errands"/>.
    /// What each dig turned up tells the bot's treasure search which tiles are ruled out.</item>
    /// </list>
    /// </para>
    /// </summary>
    public class BotWorldClient : MultiplayerEntityClientBase<WorldModel>, IWorldModelClientListener
    {
        public override ClientSlot ClientSlot => ClientSlotGame.World;

        public BotWorldClient()
        {
            // Each entry into a world brings a new model, with no listeners. The SDK keeps this setter and runs it at each entry.
            SetClientListeners(model => ((WorldModel)model).ClientListener = this);
        }

        /// <summary>
        /// How many times this client has entered a world, counting every entry, including entries into the same world again.
        /// It is a counter rather than an event, so that the bot can compare it with the count when it asked to join, and tell whether
        /// an entry has happened since.
        /// </summary>
        public int ActivationCount { get; private set; }

        /// <summary>How many of the bot's own moves the world has refused, in all the worlds of this session.</summary>
        public int MovesRefused { get; private set; }

        /// <summary>
        /// Raised when the world has refused one of the bot's own pick-ups, with the stack's id and the reason.
        /// It is raised on the bot's actor, while the action runs.
        /// </summary>
        public event Action<int, MetaActionResult> PickUpRefused;

        /// <summary>
        /// Raised when one of the bot's own pick-ups has taken the stack into its inventory in custody.
        /// It is raised on the bot's actor, while the action runs.
        /// </summary>
        public event Action<GroundItem> PickedUp;

        /// <summary>
        /// Raised when one of the bot's own drops has landed, with the stack that it landed as.
        /// It is raised on the bot's actor, while the action runs.
        /// </summary>
        public event Action<GroundItem> DropLanded;

        /// <summary>
        /// Raised when the world has refused one of the bot's own drops, with the item type, the count and the reason.
        /// It is raised on the bot's actor, while the action runs.
        /// </summary>
        public event Action<ItemTypeId, int, MetaActionResult> DropRefused;

        protected override void OnActivatingModel()
        {
            base.OnActivatingModel();
            ActivationCount++;
        }

        public override void OnTimelineUpdateFailed()
        {
            // A bot has nobody to tell about a desync, so it throws, as the SDK's guidance for bots says.
            throw new InvalidOperationException($"The world timeline diverged from the server's for {Model?.EntityId}");
        }

        void IWorldModelClientListener.OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result)
        {
            if (playerId != _playerId)
                return;
            MovesRefused++;
            _log.Debug("Move to {Destination} refused: {Result}", destination, result);
        }

        void IWorldModelClientListener.OnPickUpRefused(EntityId playerId, int groundItemId, MetaActionResult result)
        {
            if (playerId != _playerId)
                return;
            _log.Debug("Pick-up of stack {GroundItemId} refused: {Result}", groundItemId, result);
            PickUpRefused?.Invoke(groundItemId, result);
        }

        void IWorldModelClientListener.OnPickedUp(EntityId playerId, GroundItem stack)
        {
            if (playerId == _playerId)
                PickedUp?.Invoke(stack);
        }

        void IWorldModelClientListener.OnDropped(EntityId playerId, GroundItem stack)
        {
            if (playerId == _playerId)
                DropLanded?.Invoke(stack);
        }

        void IWorldModelClientListener.OnDropRefused(EntityId playerId, ItemTypeId type, int count, MetaActionResult result)
        {
            if (playerId != _playerId)
                return;
            _log.Debug("Drop of {Count} {Type} refused: {Result}", count, type, result);
            DropRefused?.Invoke(type, count, result);
        }

        void IWorldModelClientListener.OnCustodyDrift(EntityId playerId, uint own, uint expected)
        {
            _log.Error("The bot's private copy of its belongings in custody drifted from the world's: checksum {Own:x8} where the world has {Expected:x8}; ending the session", own, expected);
            _custodyDrifted = true;
        }

        /// <summary>
        /// Whether the debug check (<see cref="WorldCheckOwnBelongingsInCustody"/>) has found that the bot's private copy of its belongings
        /// in custody has drifted from the world's.
        /// A drift is a bug, so the bot then ends its session with an error, at its next update (<see cref="UpdateLogic"/>).
        /// It doesn't end it at once, because the drift is found while an action is being played out.
        /// </summary>
        bool _custodyDrifted;

        public override void UpdateLogic(MetaTime timeNow)
        {
            // The bot ends its session the same way as when the world's timeline is out of sync: OnTimelineUpdateFailed throws, which
            // stops the bot.
            if (_custodyDrifted)
            {
                _custodyDrifted = false;
                OnTimelineUpdateFailed();
            }
            base.UpdateLogic(timeNow);
        }

        /// <summary>
        /// The listener that hears what the world made of the bot's own errand actions, the ending of the bot's own trades, and every dig
        /// in the world (<see cref="BotErrandRunner"/>).
        /// </summary>
        public IWorldModelClientListener Errands { get; set; }

        void IWorldModelClientListener.OnAllotmentBought(EntityId playerId, AllotmentId allotment)
        {
            if (playerId == _playerId)
                Errands?.OnAllotmentBought(playerId, allotment);
        }

        void IWorldModelClientListener.OnBuyRefused(EntityId playerId, AllotmentId allotment, MetaActionResult result)
        {
            if (playerId == _playerId)
                Errands?.OnBuyRefused(playerId, allotment, result);
        }

        void IWorldModelClientListener.OnPlanted(EntityId playerId, Crop crop)
        {
            if (playerId == _playerId)
                Errands?.OnPlanted(playerId, crop);
        }

        void IWorldModelClientListener.OnPlantRefused(EntityId playerId, ItemTypeId seed, IntVector2 tile, MetaActionResult result)
        {
            if (playerId == _playerId)
                Errands?.OnPlantRefused(playerId, seed, tile, result);
        }

        void IWorldModelClientListener.OnHarvested(EntityId playerId, Crop crop)
        {
            if (playerId == _playerId)
                Errands?.OnHarvested(playerId, crop);
        }

        void IWorldModelClientListener.OnHarvestRefused(EntityId playerId, IntVector2 tile, MetaActionResult result)
        {
            if (playerId == _playerId)
                Errands?.OnHarvestRefused(playerId, tile, result);
        }

        void IWorldModelClientListener.OnSellToMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result)
        {
            if (playerId == _playerId)
                Errands?.OnSellToMerchant(playerId, item, count, coins, result);
        }

        void IWorldModelClientListener.OnBuyFromMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result)
        {
            if (playerId == _playerId)
                Errands?.OnBuyFromMerchant(playerId, item, count, coins, result);
        }

        void IWorldModelClientListener.OnHandoutClaim(EntityId playerId, int coins, MetaActionResult result)
        {
            if (playerId == _playerId)
                Errands?.OnHandoutClaim(playerId, coins, result);
        }

        void IWorldModelClientListener.OnChatRefused(EntityId playerId, string text, ChatRefusal refusal)
        {
            if (playerId == _playerId)
                Errands?.OnChatRefused(playerId, text, refusal);
        }

        /// <summary>Sends a chat message to the world (<see cref="WorldSendChat"/>).</summary>
        public void SendChat(string text) => _entityMessageDispatcher.SendMessage(new WorldSendChat(text));

        void IWorldModelClientListener.OnTradeActionRefused(EntityId playerId, WorldTradeAction action, MetaActionResult result)
        {
            if (playerId == _playerId)
                Errands?.OnTradeActionRefused(playerId, action, result);
        }

        void IWorldModelClientListener.OnTradeEnded(Trade trade, TradeEndReason reason, EntityId causedBy)
        {
            if (trade.Involves(_playerId))
                Errands?.OnTradeEnded(trade, reason, causedBy);
        }

        /// <summary>
        /// Passes on every dig, by anyone, not only the bot's own.
        /// Every client hears what each dig turned up, and the bot's treasure search learns from all of them.
        /// </summary>
        void IWorldModelClientListener.OnDug(EntityId playerId, IntVector2 tile, DigResult result, ItemBundle contents)
            => Errands?.OnDug(playerId, tile, result, contents);

        void IWorldModelClientListener.OnDigRefused(EntityId playerId, MetaActionResult result)
        {
            if (playerId == _playerId)
                Errands?.OnDigRefused(playerId, result);
        }
    }
}
