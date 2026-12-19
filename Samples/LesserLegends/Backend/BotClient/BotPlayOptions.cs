using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using System;

namespace Game.BotClient
{
    [RuntimeOptions("BotPlay", isStatic: true, "How the bots play their battles.")]
    public class BotPlayOptions : RuntimeOptionsBase
    {
        [MetaDescription("The shortest time a bot takes over each battle decision, as a person would, except a step of a card it has started (CardStepThink). Zero for both times takes the thinking time away, for a load test. A bot with another player as its partner still shows each decision for half a second before it acts.")]
        public TimeSpan MinThink { get; private set; } = TimeSpan.FromSeconds(6);

        [MetaDescription("The longest time a bot takes over each battle decision. A time below MinThink counts as MinThink. Near the end of a turn's time the bot decides faster, to finish its turn. With the defaults a battle lasts roughly ten minutes.")]
        public TimeSpan MaxThink { get; private set; } = TimeSpan.FromSeconds(14);

        [MetaDescription("How long a bot takes over each step of a card it has started to play, such as picking its target, instead of MinThink to MaxThink: the card is chosen, so its steps come soon, with time for a partner to follow them. With another player as its partner, the bot also shows each step for half a second before it acts.")]
        public TimeSpan CardStepThink { get; private set; } = TimeSpan.FromSeconds(0.5);

        [MetaDescription("Keep one bot waiting in the co-op queue at all times, for a player to be paired with: one bot waits, giving up and searching again before the queue would give it the sidekick, a second stands by to take its place, and the rest play solo battles. Off, each bot picks solo or the queue at random, and bots are paired with each other.")]
        public bool KeepOneWaiting { get; private set; } = false;

        [MetaDescription("While KeepOneWaiting is off, the share of a bot's searches, in percent, that go through the co-op queue. The rest are solo battles. Zero keeps every bot out of the queue, so no bot is ever paired with a player, as when a video is captured with players of its own.")]
        public int QueueShare { get; private set; } = 70;

        [MetaDescription("A bot's solo battle asks for an island picked at random from those its hero's level opens, as a player who picks one on the Sea Chart does. Off, it asks for none, and the battle draws the island, which under Battle:FixedSeed is the same one every time.")]
        public bool PickIsland { get; private set; } = false;

        [MetaDescription("A new bot names itself as a person might, without the robot mark the SDK's bot names start with, so a video of the Sea Chart shows players rather than bots. Off, it takes the SDK's bot name.")]
        public bool PlainNames { get; private set; } = false;

        [MetaDescription("The shortest time a bot stays in port between battles, and after its session starts, before it looks for a battle. With bots in port for a while, the Sea Chart shows ships moored there as well as battles. With both times zero, a bot looks for a battle within about a second.")]
        public TimeSpan MinPortIdle { get; private set; } = TimeSpan.Zero;

        [MetaDescription("The longest time a bot stays in port between battles. A time below MinPortIdle counts as MinPortIdle.")]
        public TimeSpan MaxPortIdle { get; private set; } = TimeSpan.Zero;

        [MetaDescription("About how long a bot plays before it ends its session, for a new bot to take its place: a time between half and one and a half of this, picked at random. It ends its session only between battles and out of the co-op queue, so it never leaves a partner mid-battle. The SDK's own session end, Bot:ExpectedSessionDuration, is set far longer, since it would end the session wherever the bot is.")]
        public TimeSpan SessionLength { get; private set; } = TimeSpan.FromMinutes(30);
    }
}
