using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using System;
using System.Threading.Tasks;

namespace Game.Server.World
{
    /// <summary>
    /// The world's chat: each message that a player sends (<see cref="WorldSendChat"/>) and that passes the world's checks
    /// (<see cref="HandleWorldSendChat"/>) goes through the game's chat filter (<see cref="IChatFilter"/>) before it is posted.
    /// The LiveOps Dashboard reads the recent chat with the rest of the world's page (<see cref="InternalWorldDashboardRequest"/>).
    /// </summary>
    public sealed partial class WorldActor
    {
        /// <summary>The game's chat filter, which allows every message until a game replaces it with its own.</summary>
        readonly IChatFilter _chatFilter = new PassThroughChatFilter();

        /// <summary>The messages that are waiting for the chat filter.</summary>
        readonly ChatFilterQueue _chatFilterQueue = new ChatFilterQueue();

        /// <summary>
        /// Handles a chat message that a player's client sends to the world.
        /// <list type="bullet">
        /// <item>If the message is accepted (after the checks, some of which are asynchronous), it is sent to all players in this world.</item>
        /// <item>If the message is rejected, then depending on the reason, it is either discarded silently or the sender (but no other player) is told about it.</item>
        /// </list>
        /// </summary>
        [PubSubMessageHandler]
        void HandleWorldSendChat(EntitySubscriber session, WorldSendChat message)
        {
            if (TryGetClientPeer(session) is not WorldClientPeer peer)
                return;

            EntityId sender = peer.PlayerId;
            // A message with no text, or with a text that breaks the rules (ChatText), is dropped silently.
            // The game's client checks the text before sending it, so only a modified client sends such a message.
            if (ChatText.Check(message.Text, Model.SharedConfig.Global.ChatMaxMessageLength) != ChatRefusal.None)
                return;
            // A player whose character isn't here can't chat, so the message is dropped silently.
            if (!Model.Characters.ContainsKey(sender))
                return;

            // A message over the sender's chat rate limit is refused, and only the sender is told why.
            if (!_chatLimits.TryTake(sender, MetaTime.Now, Model.SharedConfig))
            {
                ExecuteActionPerMember(sender, new WorldChatRefused(sender, message.Text, ChatRefusal.TooFast));
                return;
            }

            // The text was checked with the whitespace at either end trimmed (ChatText.Check), so it is posted trimmed too.
            string       text      = message.Text.Trim();
            Task<string> filtering = _chatFilter.FilterAsync(sender, text);
            _chatFilterQueue.Add(sender, text, filtering);
            ContinueTaskOnActorContext(filtering, (string _) => PostFilteredChat(sender), (Exception _) => PostFilteredChat(sender));
        }

        /// <summary>
        /// Posts the sender's messages that the chat filter has answered, in the order they were sent (<see cref="ChatFilterQueue.TakeReady"/>).
        /// </summary>
        void PostFilteredChat(EntityId sender)
        {
            foreach (FilteredChat message in _chatFilterQueue.TakeReady(sender))
            {
                if (message.Error != null)
                    _log.Warning("The chat filter failed on a message from {PlayerId}, so it isn't posted: {Error}", sender, message.Error.Message);

                if (message.Filtered != null)
                    ExecuteAction(new WorldPostChatMessage(sender, message.Filtered));
                else
                    ExecuteActionPerMember(sender, new WorldChatRefused(sender, message.Text, ChatRefusal.NotAllowed));
            }
        }
    }
}
