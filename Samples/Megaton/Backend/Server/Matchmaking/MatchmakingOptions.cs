using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using System;
using System.Threading.Tasks;

namespace Game.Server
{
    /// <summary>
    /// The matchmaking queue's timings.
    /// </summary>
    [RuntimeOptions("Matchmaking", isStatic: true, "How long the matchmaking queue waits before it fills a match with CPU nations.")]
    public class MatchmakingOptions : RuntimeOptionsBase
    {
        /// <summary>How long the matchmaker waits for a new match entity to set itself up.</summary>
        public static readonly TimeSpan MatchSetupTimeout = TimeSpan.FromSeconds(10);

        [MetaDescription("How long after the longest-waiting player joined the queue a match forms anyway, with CPU nations in the empty seats. A full table forms at once and never waits for this.")]
        public TimeSpan FillWait { get; private set; } = TimeSpan.FromSeconds(10);

        public MetaDuration FillWaitDuration => MetaDuration.FromTimeSpan(FillWait);

        /// <summary>
        /// How long a player's actor lets a search run before it takes the player out of the queue and back to the menu.
        /// It covers a queue entry that no longer exists, such as after the matchmaker restarted, which nothing else would
        /// answer. It outlasts the fill wait plus a match setup, so it never ends a search the matchmaker is still seating.
        /// </summary>
        public TimeSpan SearchTimeout => FillWait + MatchSetupTimeout + TimeSpan.FromSeconds(20);

        public override Task OnLoadedAsync()
        {
            if (FillWait < TimeSpan.Zero)
                throw new InvalidOperationException("Matchmaking:FillWait must not be negative.");

            return Task.CompletedTask;
        }
    }
}
