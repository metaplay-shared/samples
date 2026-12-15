using Metaplay.Core;

namespace Game.Logic
{
    /// <summary>
    /// The limit on how fast one player can send chat messages.
    /// In the long run, the player can send <see cref="GlobalConfig.ChatMessagesPerMinute"/> messages per minute, in bursts of up to
    /// <see cref="GlobalConfig.ChatBurst"/> messages.
    /// For example, with 15 messages per minute and bursts of 5, a player can send 5 messages at once, and after that one message
    /// every 4 seconds.
    /// <para>
    /// The world's actor keeps a <see cref="TokenBucket"/> with this limit for each player (<c>ChatRateLimits</c>).
    /// The web client keeps one of its own, so that it can tell the player at once that a message is too soon, and so does each bot,
    /// so that it doesn't send messages that the world would drop.
    /// </para>
    /// </summary>
    public static class ChatRateLimit
    {
        /// <summary>Creates a full bucket with the config's chat limit.</summary>
        public static TokenBucket FromConfig(SharedGameConfig config, MetaTime now)
            => new TokenBucket(now, config.Global.ChatMessagesPerMinute, MetaDuration.FromMinutes(1), config.Global.ChatBurst);
    }
}
