using Game.Logic;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using System;

namespace Game.Server.Battle
{
    [RuntimeOptions("Battle", isStatic: false, "Pacing and lifetime timings for the battle entity.")]
    public class BattleOptions : RuntimeOptionsBase
    {
        [MetaDescription("How long the muster lasts: the window a seat's player has to arrive. Zero means no deadline.")]
        public TimeSpan MusterDuration { get; private set; } = TimeSpan.FromSeconds(45);

        [MetaDescription("How long the party turn lasts: both heroes play their cards in it. Zero means no deadline.")]
        public TimeSpan TurnDuration { get; private set; } = TimeSpan.FromSeconds(90);

        [MetaDescription("Added to each turn deadline for the time the client spends animating what came before. Never holds input or delays publication.")]
        public TimeSpan PresentationAllowance { get; private set; } = TimeSpan.FromSeconds(5);

        [MetaDescription("How long a disconnected seat is held before the sidekick policy covers it.")]
        public TimeSpan DisconnectGrace { get; private set; } = TimeSpan.FromSeconds(30);

        [MetaDescription("How long a battle waits for its first subscriber, and how long it stays alive after its last one leaves.")]
        public TimeSpan ActorLinger { get; private set; } = TimeSpan.FromSeconds(150);

        [MetaDescription("How far past a deadline a timer is scheduled, so the timer never fires just before the stamp it answers.")]
        public TimeSpan TimerPadding { get; private set; } = TimeSpan.FromMilliseconds(50);

        [MetaDescription("How long the sidekick waits before each of its decisions, once the players' boards have shown what came before, so a person can follow what it does.")]
        public TimeSpan SidekickDelay { get; private set; } = TimeSpan.FromMilliseconds(1400);

        [MetaDescription("How long a player's board takes to play one event of the battle, on average: the sidekick waits for the boards to show what the last actions did before its delay starts. Zero does not wait.")]
        public TimeSpan BoardPlaybackPerEvent { get; private set; } = TimeSpan.FromMilliseconds(250);

        [MetaDescription("The longest the sidekick waits for the players' boards to catch up, however much they have to play.")]
        public TimeSpan BoardPlaybackLimit { get; private set; } = TimeSpan.FromSeconds(8);

        [MetaDescription("How long to wait before offering a result again to an account that has not recorded it.")]
        public TimeSpan ResultRetryInterval { get; private set; } = TimeSpan.FromSeconds(15);

        [MetaDescription("How many times a result is offered before the battle gives up and logs an error.")]
        public int ResultDeliveryAttempts { get; private set; } = 6;

        [MetaDescription("Development only: the seed every action uses instead of a random one, so a test plays the same battle every run. Zero draws a seed per action. Ignored unless development features are on (Environment:EnableDevelopmentFeatures).")]
        public ulong FixedSeed { get; private set; } = 0;

        public BattleTimings ToTimings()
        {
            return new BattleTimings
            {
                Muster       = MetaDuration.FromTimeSpan(MusterDuration),
                Turn         = MetaDuration.FromTimeSpan(TurnDuration),
                Presentation = MetaDuration.FromTimeSpan(PresentationAllowance),
            };
        }
    }
}
