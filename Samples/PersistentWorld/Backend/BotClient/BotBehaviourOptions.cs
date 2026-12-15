using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Game.BotClient
{
    /// <summary>
    /// The runtime options that control what the bots do once their session is up: which world they join, what they do there
    /// (<see cref="Activity"/>), how often and how far they walk, how they drop and pick up items, and which errands they run, and how
    /// often.
    /// They are set like any runtime option: on the command line (<c>--BotBehaviour:WalkRadius=20</c>), or in an options file.
    /// The options files are <c>Config/Options.base.yaml</c> and <c>Config/Options.local.yaml</c> by default, or the files that the
    /// <c>METAPLAY_OPTIONS</c> environment variable names instead.
    /// With the defaults, a bot walks about every few seconds, and drops or picks up something about once or twice a minute.
    /// <para>
    /// <b>Changing the options while the bots run.</b> The options are not static: the bot client reloads an options file when it
    /// changes, and the bots read the options each time they use them.
    /// So an edit takes effect while the bots run:
    /// <list type="bullet">
    /// <item>A new <see cref="Activity"/> takes effect at a bot's next tick in a world, and the bot abandons what it was doing.</item>
    /// <item>A new interval takes effect at the bot's next wait.</item>
    /// <item><see cref="TargetWorldId"/> and <see cref="WorldChoice"/> take effect at the bot's next choice of a world;
    /// a bot that is in a world stays in it.</item>
    /// <item><see cref="TreasureHuntChance"/> takes effect for the treasures that a bot hasn't decided on yet.</item>
    /// <item><see cref="Errands"/> takes effect as each errand comes due: an errand that is left out doesn't start again, but one that
    /// is under way goes on to its end.</item>
    /// </list>
    /// A key that is also given on the command line or in the environment keeps that value, because those win over the files.
    /// If a changed file doesn't parse, or <see cref="OnLoadedAsync"/> refuses its values, the bot client logs an error, and the bots
    /// keep the values they had.
    /// The bot client logs the options at Information level when it starts, and again on each change that takes effect.
    /// </para>
    /// <para>
    /// <b>Item traffic.</b> Item traffic (<see cref="ItemTraffic"/>) is on by default.
    /// It makes a world full of bots exercise the world actions on each player's belongings, which the world has in custody while the
    /// player is in it, as players do when they drop, pick up, farm and trade.
    /// With item traffic off, the bots only walk.
    /// <see cref="BotActivity.DropAndPickUp"/> gives a steadier stream of item actions without the walking: each bot drops a stack
    /// where it stands and picks it up again, over and over (<see cref="DropAndPickUpCycle"/>).
    /// </para>
    /// <para>
    /// <b>Errands.</b> A wandering bot with item traffic on also runs "errands" now and then (<see cref="BotErrandRunner"/>):
    /// it trades with another bot, farms an allotment, visits the merchant, says something in the chat, and searches for a treasure
    /// waiting in the world if it hunts that treasure (<see cref="TreasureHuntChance"/>).
    /// It also accepts every trade proposed to it.
    /// <see cref="ErrandPace"/> sets how often the errands run.
    /// Setting it to 0 turns the errands off; the walking and the item traffic then work as if there were no errands.
    /// <see cref="Errands"/> selects which of the errands the bots run, for example only trading.
    /// </para>
    /// </summary>
    [RuntimeOptions("BotBehaviour", isStatic: false, "Which world the bots join, what they do there, how often and how far they walk, how they drop and pick up items, and which errands they run, and how often.")]
    public class BotBehaviourOptions : RuntimeOptionsBase
    {
        /// <summary>
        /// How many times the options have been loaded in this process.
        /// The first load is at the start, and each later one is a change.
        /// </summary>
        static int s_numLoaded;

        [MetaDescription("What a bot does in a world: Wander, walking around and, with ItemTraffic, dropping items and picking up what other bots dropped; or DropAndPickUp, standing in one place (after one move within WalkRadius) and dropping a stack and picking the same stack up again, over and over, for a steady stream of item actions.")]
        public BotActivity Activity { get; private set; } = BotActivity.Wander;

        [MetaDescription("The shortest wait between one bot's moves. Each wait is drawn at random between this and WalkIntervalMax.")]
        public TimeSpan WalkIntervalMin { get; private set; } = TimeSpan.FromSeconds(2);

        [MetaDescription("The longest wait between one bot's moves.")]
        public TimeSpan WalkIntervalMax { get; private set; } = TimeSpan.FromSeconds(6);

        [MetaDescription("How far from where its character stands, in tiles each way, a bot picks its next destination.")]
        public int WalkRadius { get; private set; } = 12;

        [MetaDescription("The world every bot joins, as an entity id such as World:0000000123. Empty means a listed world that isn't full, picked as WorldChoice says, or a new one when none is listed.")]
        public string TargetWorldId { get; private set; } = null;

        [MetaDescription("How a bot picks a world from the list when TargetWorldId is empty: Fullest, the one with the most players online, so that bots pile into one world; or Random, any that isn't full, so that they spread over the worlds.")]
        public BotWorldChoice WorldChoice { get; private set; } = BotWorldChoice.Fullest;

        [MetaDescription("Whether the bots drop items and pick them up, and run their errands (ErrandPace). Off, they only walk.")]
        public bool ItemTraffic { get; private set; } = true;

        [MetaDescription("The shortest wait between one bot's drops. Each wait is drawn at random between this and DropIntervalMax; a drop that comes due while the bot walks waits until it stands.")]
        public TimeSpan DropIntervalMin { get; private set; } = TimeSpan.FromSeconds(20);

        [MetaDescription("The longest wait between one bot's drops.")]
        public TimeSpan DropIntervalMax { get; private set; } = TimeSpan.FromSeconds(60);

        [MetaDescription("The most items of one type a bot drops at once. Each drop takes a random number from one up to this, of a random item type it holds more of than MinItemsKept.")]
        public int DropCountMax { get; private set; } = 5;

        [MetaDescription("How many of each item type a bot keeps: it drops only what it holds beyond this.")]
        public int MinItemsKept { get; private set; } = 1;

        [MetaDescription("The chance, from 0 to 1, that a bot picks up a stack it may pick up when it first stands within reach of it. A bot never picks up its own drops.")]
        public double PickUpChance { get; private set; } = 0.5;

        [MetaDescription("The chance, from 0 to 1, that a bot's move goes to the nearest stack it may pick up within SeekRadius, rather than to a random tile. It picks the stack up when it gets there, if it is still there.")]
        public double SeekChance { get; private set; } = 0.25;

        [MetaDescription("How far from where its character stands, in tiles each way, a bot looks for a stack to walk to.")]
        public int SeekRadius { get; private set; } = 12;

        [MetaDescription("How often a wandering bot with ItemTraffic runs its errands, as a multiple of their usual rates: proposing a trade to a bot nearby about every 3 to 5 minutes, farming its allotment (buying one first) every 1 to 3, visiting the merchant every 2 to 5 (and whenever its handout is there for the bot), a line in the chat every 4 to 8, and, while a treasure it hunts (TreasureHuntChance) waits in the world, digging for it from 10 to 20 seconds after it is buried (each bot its own, at random) and every 1 to 3 minutes after each search. 2 runs them twice as often, and halves the treasure's 10 to 20 seconds too. 0 turns them off, and with them the bot's answers to trades proposed to it and its keeping of the seeds, coins and shovel farming and digging need out of its drops.")]
        public double ErrandPace { get; private set; } = 1;

        /// <summary>
        /// The largest allowed <see cref="ErrandPace"/>.
        /// At a hundred times the usual rates, each bot would already say something in the chat every few seconds.
        /// </summary>
        public const double MaxErrandPace = 100;

        [MetaDescription("Which errands a bot runs, from Trade, Farm, Merchant, Chat and Treasure: all of them by default. On the command line, one errand is --BotBehaviour:Errands=Trade, and several are --BotBehaviour:Errands:0=Farm --BotBehaviour:Errands:1=Chat; in an options file, several are a list, such as [Farm, Chat]. A bot accepts the trades proposed to it whichever errands it runs. A change takes effect as each errand comes due: an errand that is left out doesn't start again, but one that is under way goes on to its end.")]
        public BotErrand[] Errands { get; private set; } = Enum.GetValues<BotErrand>();

        [MetaDescription("The chance, from 0 to 1, that a bot hunts a treasure at all. Each bot decides once for each treasure, as it first sees it in the world, and keeps to that even if it leaves the world and comes back; one that doesn't hunt it never digs for it, but still buys and keeps a shovel. One in five of the bots that hunt a treasure say so in the chat as they first set out. A change takes effect only for the treasures a bot hasn't decided on yet.")]
        public double TreasureHuntChance { get; private set; } = 0.3;

        [MetaDescription("In DropAndPickUp, how many items of one type a bot drops each time: of a random item type it holds more of than MinItemsKept, and all it holds beyond that when that is fewer.")]
        public int DropAndPickUpCount { get; private set; } = 1;

        [MetaDescription("In DropAndPickUp, how long a bot waits after a picked-up stack reaches its inventory before it drops again. Zero drops again at once.")]
        public TimeSpan DropAndPickUpInterval { get; private set; } = TimeSpan.FromSeconds(1);

        [MetaDescription("How often the bot client logs the item traffic of all its bots together, at Information level, with the drops landed and pick-ups received a second since the last time, and their errands on a line of their own. Each bot logs its own as its session ends.")]
        public TimeSpan ItemTallyInterval { get; private set; } = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Returns whether the bots move items with the current options: either they wander with <see cref="ItemTraffic"/> on, or
        /// their activity is <see cref="BotActivity.DropAndPickUp"/>.
        /// </summary>
        public bool MovesItems() => Activity == BotActivity.DropAndPickUp || ItemTraffic;

        /// <summary>
        /// Returns whether the bots run errands with the current options: they wander, <see cref="ItemTraffic"/> is on, and
        /// <see cref="ErrandPace"/> is above 0.
        /// </summary>
        public bool RunsErrands() => Activity == BotActivity.Wander && ItemTraffic && ErrandPace > 0;

        /// <summary>Returns the part of these options that <see cref="DropAndPickUpCycle"/> uses.</summary>
        public DropAndPickUpSettings DropAndPickUp() => new DropAndPickUpSettings(DropAndPickUpCount, DropAndPickUpInterval, MinItemsKept, WalkRadius);

        /// <summary>
        /// Returns every option and its value on one line, for the log.
        /// A list, such as <see cref="Errands"/>, is written in brackets: <c>Errands=[Trade, Chat]</c>.
        /// </summary>
        public string Describe()
            => string.Join(", ", typeof(BotBehaviourOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(property => property.SetMethod != null)
                .Select(property => property.GetValue(this) is Array list
                    ? $"{property.Name}=[{string.Join(", ", list.Cast<object>())}]"
                    : $"{property.Name}={Convert.ToString(property.GetValue(this), CultureInfo.InvariantCulture)}"));

        public override Task OnLoadedAsync()
        {
            if (!Enum.IsDefined(Activity))
                throw new InvalidOperationException($"BotBehaviour:Activity must be one of {string.Join(", ", Enum.GetNames<BotActivity>())} (got {Activity})");
            if (WalkIntervalMin <= TimeSpan.Zero || WalkIntervalMax < WalkIntervalMin)
                throw new InvalidOperationException($"BotBehaviour:WalkIntervalMin must be positive and at most BotBehaviour:WalkIntervalMax (got {WalkIntervalMin} and {WalkIntervalMax})");
            if (WalkRadius < 1)
                throw new InvalidOperationException($"BotBehaviour:WalkRadius must be at least 1 (got {WalkRadius})");
            BotChoices.ParseTargetWorld(TargetWorldId); // Throws on a malformed id, so it is refused here, not in every bot.

            if (DropIntervalMin <= TimeSpan.Zero || DropIntervalMax < DropIntervalMin)
                throw new InvalidOperationException($"BotBehaviour:DropIntervalMin must be positive and at most BotBehaviour:DropIntervalMax (got {DropIntervalMin} and {DropIntervalMax})");
            if (DropCountMax < 1)
                throw new InvalidOperationException($"BotBehaviour:DropCountMax must be at least 1 (got {DropCountMax})");
            if (MinItemsKept < 0)
                throw new InvalidOperationException($"BotBehaviour:MinItemsKept must not be negative (got {MinItemsKept})");
            if (!(PickUpChance >= 0 && PickUpChance <= 1) || !(SeekChance >= 0 && SeekChance <= 1))
                throw new InvalidOperationException($"BotBehaviour:PickUpChance and BotBehaviour:SeekChance must be from 0 to 1 (got {PickUpChance} and {SeekChance})");
            if (SeekRadius < 1)
                throw new InvalidOperationException($"BotBehaviour:SeekRadius must be at least 1 (got {SeekRadius})");
            if (!(ErrandPace >= 0 && ErrandPace <= MaxErrandPace))
                throw new InvalidOperationException($"BotBehaviour:ErrandPace must be from 0 to {MaxErrandPace} (got {ErrandPace})");
            if (Errands == null || !Errands.All(errand => Enum.IsDefined(errand)))
                throw new InvalidOperationException($"BotBehaviour:Errands must be a list of errands from {string.Join(", ", Enum.GetNames<BotErrand>())} (got {(Errands == null ? "none" : string.Join(", ", Errands))})");
            if (!(TreasureHuntChance >= 0 && TreasureHuntChance <= 1))
                throw new InvalidOperationException($"BotBehaviour:TreasureHuntChance must be from 0 to 1 (got {TreasureHuntChance})");
            if (ItemTallyInterval <= TimeSpan.Zero)
                throw new InvalidOperationException($"BotBehaviour:ItemTallyInterval must be positive (got {ItemTallyInterval})");
            if (DropAndPickUpCount < 1)
                throw new InvalidOperationException($"BotBehaviour:DropAndPickUpCount must be at least 1 (got {DropAndPickUpCount})");
            if (DropAndPickUpInterval < TimeSpan.Zero)
                throw new InvalidOperationException($"BotBehaviour:DropAndPickUpInterval must not be negative (got {DropAndPickUpInterval})");

            // The values are valid, and the registry makes these the current options when this returns.
            // The registry loads the options once for the whole process, not once per bot, so each load is logged once.
            bool isChange = Interlocked.Increment(ref s_numLoaded) > 1;
            Log.Information(isChange ? "Bot behaviour changed: {Options}" : "Bot behaviour: {Options}", Describe());
            return Task.CompletedTask;
        }
    }
}
