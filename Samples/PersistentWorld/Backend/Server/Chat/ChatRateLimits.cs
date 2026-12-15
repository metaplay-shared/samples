using Game.Logic;
using Metaplay.Core;
using System.Collections.Generic;

namespace Game.Server.World
{
    /// <summary>
    /// The world's actor's chat rate limiters, one for each player who has chatted lately.
    /// <para>
    /// A player's limiter is kept whether they are in the world or not, so that neither a new session nor leaving and coming back
    /// gives them a fresh allowance.
    /// A limiter is dropped only once it is full again, because a new one would then be the same.
    /// The full limiters are pruned each time a message is taken, so the collection holds only the players who chatted within the
    /// time that a limiter takes to fill up.
    /// For example, with 15 messages per minute and bursts of 5, an empty limiter is full again after 20 seconds.
    /// </para>
    /// </summary>
    public sealed class ChatRateLimits
    {
        readonly Dictionary<EntityId, TokenBucket> _limiters = new Dictionary<EntityId, TokenBucket>();

        /// <summary>How many players have a limiter. Only the tests need this.</summary>
        public int Count => _limiters.Count;

        /// <summary>
        /// Uses up one message's allowance for the player.
        /// Returns false if the player has no allowance left, meaning that the message must be refused.
        /// </summary>
        public bool TryTake(EntityId playerId, MetaTime now, SharedGameConfig config)
        {
            Prune(now);
            if (!_limiters.TryGetValue(playerId, out TokenBucket limiter))
            {
                limiter = ChatRateLimit.FromConfig(config, now);
                _limiters.Add(playerId, limiter);
            }
            return limiter.TryTake(now);
        }

        /// <summary>Drops the limiters that are full again at <paramref name="now"/>.</summary>
        public void Prune(MetaTime now)
        {
            List<EntityId> full = new List<EntityId>();
            foreach ((EntityId playerId, TokenBucket limiter) in _limiters)
            {
                if (limiter.IsFull(now))
                    full.Add(playerId);
            }
            foreach (EntityId playerId in full)
                _limiters.Remove(playerId);
        }
    }
}
