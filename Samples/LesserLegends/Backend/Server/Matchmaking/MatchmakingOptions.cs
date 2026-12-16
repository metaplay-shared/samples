using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using System;

namespace Game.Server.Matchmaking
{
    [RuntimeOptions("Matchmaking", isStatic: false, "How the co-op queue pairs players.")]
    public class MatchmakingOptions : RuntimeOptionsBase
    {
        [MetaDescription("How long a player waits for a partner before the battle is formed with the CPU sidekick instead.")]
        public TimeSpan FillWait { get; private set; } = TimeSpan.FromSeconds(20);

        [MetaDescription("How long past a co-op search's fill wait the player waits for the queue's answer before the search is given up as failed. It covers the longest that forming the battle can take, with its retries and ask timeouts, and 5 seconds more.")]
        public TimeSpan AnswerMargin { get; private set; } = BattleMinting.LongestMint + TimeSpan.FromSeconds(5);

        [MetaDescription("Whether a co-op search may name a lane of the queue to wait in (MatchmakingEnterRequest.Lane). Only the browser tests turn it on, so that their searches are paired apart. Off, every search waits in the one lane all players share, whatever it names. Ignored unless development features are on (Environment:EnableDevelopmentFeatures).")]
        public bool AllowLanes { get; private set; } = false;

        [MetaDescription("How far past a wait's end the queue timer is scheduled.")]
        public TimeSpan TimerPadding { get; private set; } = TimeSpan.FromMilliseconds(50);
    }
}
