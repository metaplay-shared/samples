using System;
using Metaplay.Core;

namespace Game.ClientCore
{
    /// <summary>
    /// Decides whether a client's session loop reconnects on its own after a session fails to start or is lost, or
    /// waits for the player. The loop reconnects on its own when the SDK recommends it
    /// (<c>ConnectionLostEvent.AutoReconnectRecommended</c>), at most <see cref="MaxAutoReconnects"/> times in a row.
    /// A session that stays up for <see cref="StableSessionDuration"/>, or the player reconnecting, ends a run of
    /// reconnects. A loss that happens again in every session therefore reaches the player.
    ///
    /// The policy holds only the decisions. <see cref="SessionLoop"/> connects, waits and reports the loss.
    /// </summary>
    public sealed class ReconnectPolicy
    {
        /// <summary>How many times in a row the client reconnects on its own before it waits for the player.</summary>
        public const int MaxAutoReconnects = 3;

        /// <summary>
        /// The wait before the first reconnect in a row. Each reconnect in a row waits twice as long as the one before.
        /// </summary>
        public static readonly TimeSpan FirstAutoReconnectDelay = TimeSpan.FromSeconds(1);

        /// <summary>A session that stays up this long ends a run of reconnects in a row.</summary>
        public static readonly MetaDuration StableSessionDuration = MetaDuration.FromSeconds(30);

        int       _autoReconnects;
        MetaTime? _sessionStartedAt;

        /// <summary>Call when a session has started and the SDK has been told that the start completed.</summary>
        public void RecordSessionStart(MetaTime now) => _sessionStartedAt = now;

        /// <summary>
        /// A session failed to start or was lost. Returns true with the <paramref name="delay"/> to wait before
        /// reconnecting on its own, and false when the client waits for the player to reconnect
        /// (<see cref="RecordPlayerReconnect"/>). <paramref name="autoReconnectRecommended"/> is the loss's
        /// <c>ConnectionLostEvent.AutoReconnectRecommended</c>.
        /// </summary>
        public bool TryScheduleAutoReconnect(bool autoReconnectRecommended, MetaTime now, out TimeSpan delay)
        {
            // A session lost soon after it started, such as to an action that throws for this player, continues the run.
            if (_sessionStartedAt is MetaTime startedAt && now - startedAt >= StableSessionDuration)
                _autoReconnects = 0;
            _sessionStartedAt = null;

            if (!autoReconnectRecommended || _autoReconnects >= MaxAutoReconnects)
            {
                delay = TimeSpan.Zero;
                return false;
            }

            delay = TimeSpan.FromTicks(FirstAutoReconnectDelay.Ticks << _autoReconnects);
            _autoReconnects++;
            return true;
        }

        /// <summary>The player asked to reconnect after a loss the client waited on them for.</summary>
        public void RecordPlayerReconnect() => _autoReconnects = 0;
    }
}
