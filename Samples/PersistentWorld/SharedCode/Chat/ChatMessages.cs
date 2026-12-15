using Metaplay.Core;

namespace Game.Logic
{
    /// <summary>
    /// A player sends a message to the chat of the world they are in.
    /// The client sends it to the world as a message rather than an action, so that nothing of it reaches the other clients before the
    /// world has checked it.
    /// <para>
    /// The world's actor checks the message (<c>WorldActor.HandleWorldSendChat</c>), passes it through the server's chat filter, and then posts it
    /// (<see cref="WorldPostChatMessage"/>).
    /// If it refuses the message for the sender's chat rate limit or for the chat filter, it tells only the sender why
    /// (<see cref="WorldChatRefused"/>).
    /// It drops a message whose text breaks the rules (<see cref="ChatText"/>) without telling the sender, because the game's client
    /// checks the text before sending it.
    /// </para>
    /// </summary>
    [MetaMessage(MessageCodes.WorldSendChat, MessageDirection.ClientToServer), MessageRoutingRuleEntityChannel]
    public class WorldSendChat : MetaMessage
    {
        /// <summary>The message's text, which the game's client trims before it sends it (<see cref="ChatText"/>).</summary>
        public string Text { get; private set; }

        WorldSendChat() { }

        public WorldSendChat(string text)
        {
            Text = text;
        }
    }
}
