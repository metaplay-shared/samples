using Metaplay.Core;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>One message in a world's chat, with the sender and the time that the server filled in.</summary>
    [MetaSerializable]
    public class WorldChatMessage
    {
        /// <summary>
        /// The message's number in the world's chat.
        /// Each message's id is one more than the previous one's, so a client can tell which messages it has seen.
        /// </summary>
        [MetaMember(1)] public int      Id         { get; private set; }

        /// <summary>
        /// The player who sent the message, or <see cref="EntityId.None"/> for a "system line" that the world adds itself
        /// (<see cref="IsSystemLine"/>).
        /// </summary>
        [MetaMember(2)] public EntityId Sender     { get; private set; }

        /// <summary>
        /// The sender's name when they sent the message: the name of their character, which is the name they arrived in the world
        /// with.
        /// It doesn't change afterwards, so a message reads the same after its sender has left or changed their name.
        /// </summary>
        [MetaMember(3)] public string   SenderName { get; private set; }

        /// <summary>The message's text, with the whitespace at either end trimmed (<see cref="ChatText"/>).</summary>
        [MetaMember(4)] public string   Text       { get; private set; }

        /// <summary>When the world took the message, in the world's model time.</summary>
        [MetaMember(5)] public MetaTime SentAt     { get; private set; }

        /// <summary>
        /// Whether this is a system line, which the world added itself (e.g. who found a treasure) rather than a player sending it.
        /// A system line has no sender and no sender name.
        /// </summary>
        public bool IsSystemLine => Sender == EntityId.None;

        WorldChatMessage() { }

        public WorldChatMessage(int id, EntityId sender, string senderName, string text, MetaTime sentAt)
        {
            Id         = id;
            Sender     = sender;
            SenderName = senderName;
            Text       = text;
            SentAt     = sentAt;
        }
    }

    /// <summary>
    /// A world's recent chat: the last <see cref="GlobalConfig.ChatRecentMessages"/> messages, oldest first.
    /// When a new message comes and the chat is full, the oldest message is dropped.
    /// <para>
    /// The world holds the chat as <c>[Transient]</c> state (<see cref="WorldModel.Chat"/>).
    /// It is sent to clients with the rest of the model, so a player who arrives sees the recent messages.
    /// It is never saved, so a world that stops and starts again has an empty chat.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class WorldChat
    {
        [MetaMember(1)] public List<WorldChatMessage> Messages      { get; private set; } = new List<WorldChatMessage>();

        /// <summary>The id the next message gets. Ids start from 1 each time the world starts.</summary>
        [MetaMember(2)] public int                    NextMessageId { get; private set; } = 1;

        /// <summary>The id of the newest message, or 0 if there has been none since the world started.</summary>
        public int LatestMessageId => NextMessageId - 1;

        /// <summary>
        /// Adds a message, and drops the oldest messages so that at most <paramref name="keep"/> remain.
        /// Returns the message added.
        /// </summary>
        public WorldChatMessage Add(EntityId sender, string senderName, string text, MetaTime sentAt, int keep)
        {
            WorldChatMessage message = new WorldChatMessage(NextMessageId++, sender, senderName, text, sentAt);
            Messages.Add(message);
            int excess = Messages.Count - System.Math.Max(1, keep);
            if (excess > 0)
                Messages.RemoveRange(0, excess);
            return message;
        }

        /// <summary>
        /// Adds a system line (<see cref="WorldChatMessage.IsSystemLine"/>), such as who found a treasure.
        /// </summary>
        public WorldChatMessage AddSystemLine(string text, MetaTime at, int keep) => Add(EntityId.None, "", text, at, keep);
    }
}
