using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.BotClient
{
    /// <summary>
    /// Counts of the item traffic and the errands (<see cref="BotErrandRunner"/>) of one bot's session, or of every bot in the bot client
    /// process so far (<see cref="AllBots"/>).
    /// <list type="bullet">
    /// <item>A bot counts each event into its own counts and into <see cref="AllBots"/> (<see cref="Count"/>).</item>
    /// <item>Each bot logs its own counts as its session ends.</item>
    /// <item>The process logs <see cref="AllBots"/> every <c>BotBehaviour:ItemTallyInterval</c> (<see cref="TryTakeAllBotsForLog"/>),
    /// with the errands on a line of their own (<see cref="AllBotsErrandsForLog"/>).</item>
    /// </list>
    /// <see cref="ToString"/> and <see cref="ErrandsText"/> are the forms that the counts are logged in.
    /// The bot tests parse those lines back (<c>WebClient.Tests/BotClientProcess.cs</c>), so their wording must stay stable.
    /// </summary>
    public sealed class BotItemTallies
    {
        /// <summary>Every bot's counts in this process since it started. It is guarded by locking on itself.</summary>
        public static readonly BotItemTallies AllBots = new BotItemTallies();

        /// <summary>When <see cref="AllBots"/> is next logged. Guarded by the lock on <see cref="AllBots"/>.</summary>
        static DateTime _allBotsLogDueAt;

        /// <summary>
        /// When <see cref="AllBots"/> was last logged, and its counts of landed drops and received pick-ups at that time, for working out
        /// the rates since then.
        /// Guarded by the lock on <see cref="AllBots"/>.
        /// </summary>
        static DateTime _allBotsLoggedAt;
        static long     _dropsLandedLogged;
        static long     _pickUpsReceivedLogged;

        /// <summary>Drops sent to the world, and the items in them.</summary>
        public long DropsSent;
        public long ItemsDropped;

        /// <summary>Drops that the world put on the ground.</summary>
        public long DropsLanded;

        /// <summary>
        /// Drops that the world refused; their items stay in the bot's inventory.
        /// Counted by reason in <see cref="DropRefusals"/>.
        /// </summary>
        public long DropsRefused;

        /// <summary>
        /// Drops that came due but weren't sent, because the ground was near its limit, or there was nothing spare to drop.
        /// </summary>
        public long DropsHeldBack;

        /// <summary>Pick-ups sent to the world.</summary>
        public long PickUpsSent;

        /// <summary>
        /// Pick-ups that the world refused, mostly because another bot got to the stack first.
        /// Counted by reason in <see cref="PickUpRefusals"/>.
        /// </summary>
        public long PickUpsRefused;

        /// <summary>Picked-up stacks that reached the bot's inventory, and the items in them.</summary>
        public long PickUpsReceived;
        public long ItemsReceived;

        /// <summary>
        /// Walks to a stack, and how many of those ended without a pick-up, for example because the stack was gone on arrival, or the
        /// bot didn't get within reach of it.
        /// </summary>
        public long Seeks;
        public long SeeksMissed;

        /// <summary>
        /// For a bot in <see cref="BotActivity.DropAndPickUp"/>: its stacks that left the ground before its pick-up took them, usually
        /// because another player took them.
        /// </summary>
        public long StacksTaken;

        public readonly SortedDictionary<string, long> DropRefusals   = new SortedDictionary<string, long>(StringComparer.Ordinal);
        public readonly SortedDictionary<string, long> PickUpRefusals = new SortedDictionary<string, long>(StringComparer.Ordinal);

        /// <summary>
        /// Trades that the bot proposed, proposals to it that it accepted, its trades that completed, and those that it cancelled because
        /// they went nowhere.
        /// </summary>
        public long TradesProposed;
        public long TradesAccepted;
        public long TradesCompleted;
        public long TradesGivenUp;

        /// <summary>The bot's trades that ended without completing, counted by reason (<see cref="Game.Logic.TradeEndReason"/>).</summary>
        public readonly SortedDictionary<string, long> TradeEndings = new SortedDictionary<string, long>(StringComparer.Ordinal);

        /// <summary>Allotments bought, seeds planted, crops harvested.</summary>
        public long AllotmentsBought;
        public long Plantings;
        public long Harvests;

        /// <summary>
        /// Sales to the merchant and the items sold, purchases from the merchant and the items bought, and handouts claimed.
        /// </summary>
        public long Sales;
        public long ItemsSold;
        public long Purchases;
        public long ItemsBought;
        public long Handouts;

        /// <summary>The bot's own lines seen in the world's chat, and other players' lines seen there.</summary>
        public long ChatSaid;
        public long ChatHeard;

        /// <summary>
        /// Tiles that the bot dug for treasure; its digs that the world refused (counted by reason in <see cref="DigRefusals"/>); the
        /// treasures it found; and the shovels it bought from the merchant.
        /// </summary>
        public long Digs;
        public long DigsRefused;
        public long TreasuresFound;
        public long ShovelsBought;
        public readonly SortedDictionary<string, long> DigRefusals = new SortedDictionary<string, long>(StringComparer.Ordinal);

        /// <summary>
        /// Errand actions that the world refused, counted by reason in <see cref="ErrandRefusals"/>, and errand walks that didn't get
        /// there.
        /// </summary>
        public long ErrandActionsRefused;
        public long ErrandWalksFailed;
        public readonly SortedDictionary<string, long> ErrandRefusals = new SortedDictionary<string, long>(StringComparer.Ordinal);

        /// <summary>
        /// Whether any item traffic has been counted: a drop sent, refused or held back, a pick-up sent or received, or a walk to a stack.
        /// </summary>
        public bool HasAny => DropsSent + DropsRefused + DropsHeldBack + PickUpsSent + PickUpsReceived + Seeks > 0;

        /// <summary>Whether any errand has been counted.</summary>
        public bool HasErrands
            => TradesProposed + TradesAccepted + TradesCompleted + TradesGivenUp + TradeEndings.Count + AllotmentsBought + Plantings + Harvests
             + Sales + Purchases + Handouts + ChatSaid + ChatHeard + Digs + DigsRefused + ErrandActionsRefused + ErrandWalksFailed > 0;

        /// <summary>Applies <paramref name="change"/> to <paramref name="own"/>, one bot's counts, and to <see cref="AllBots"/>.</summary>
        public static void Count(BotItemTallies own, Action<BotItemTallies> change)
        {
            change(own);
            lock (AllBots)
                change(AllBots);
        }

        /// <summary>Counts one more of <paramref name="reason"/> into <paramref name="byReason"/>.</summary>
        public static void AddReason(SortedDictionary<string, long> byReason, string reason)
            => byReason[reason] = byReason.TryGetValue(reason, out long count) ? count + 1 : 1;

        /// <summary>
        /// Returns <see cref="AllBots"/> as text for the log if <paramref name="interval"/> has passed since it was last taken, and null
        /// otherwise.
        /// The text ends with the rates since then: drops landed and pick-ups received per second.
        /// Every bot calls this on its ticks, and whichever bot finds the interval passed logs the counts for the whole process.
        /// The first call only starts the interval.
        /// </summary>
        public static string TryTakeAllBotsForLog(DateTime now, TimeSpan interval)
        {
            lock (AllBots)
            {
                if (_allBotsLogDueAt != default && now < _allBotsLogDueAt)
                    return null;

                string text = null;
                if (_allBotsLogDueAt != default)
                {
                    double seconds = Math.Max((now - _allBotsLoggedAt).TotalSeconds, 0.001);
                    text = FormattableString.Invariant($"{AllBots}; in the last {seconds:0} s: drops landed {(AllBots.DropsLanded - _dropsLandedLogged) / seconds:0.00} a second, pick-ups received {(AllBots.PickUpsReceived - _pickUpsReceivedLogged) / seconds:0.00} a second");
                }
                _allBotsLogDueAt       = now + interval;
                _allBotsLoggedAt       = now;
                _dropsLandedLogged     = AllBots.DropsLanded;
                _pickUpsReceivedLogged = AllBots.PickUpsReceived;
                return text;
            }
        }

        /// <summary>Returns the errand counts of <see cref="AllBots"/> as text, or null if none has been counted.</summary>
        public static string AllBotsErrandsForLog()
        {
            lock (AllBots)
                return AllBots.HasErrands ? AllBots.ErrandsText() : null;
        }

        /// <summary>Returns the errand counts, in the form they are logged in.</summary>
        public string ErrandsText()
            => $"trades proposed {TradesProposed}, accepted {TradesAccepted}, completed {TradesCompleted}, ended otherwise {TradeEndings.Values.Sum()}{Reasons(TradeEndings)}, given up {TradesGivenUp}; " +
               $"allotments bought {AllotmentsBought}, plantings {Plantings}, harvests {Harvests}; " +
               $"merchant sales {Sales} ({ItemsSold} items), purchases {Purchases} ({ItemsBought} items), handouts {Handouts}; " +
               $"chat said {ChatSaid}, heard {ChatHeard}; " +
               $"treasure digs {Digs}, not dug {DigsRefused}{Reasons(DigRefusals)}, found {TreasuresFound}, shovels bought {ShovelsBought}; " +
               $"refused {ErrandActionsRefused}{Reasons(ErrandRefusals)}, walks failed {ErrandWalksFailed}";

        public override string ToString()
            => $"drops sent {DropsSent} ({ItemsDropped} items), landed {DropsLanded}, refused {DropsRefused}{Reasons(DropRefusals)}, held back {DropsHeldBack}; " +
               $"pick-ups sent {PickUpsSent}, refused {PickUpsRefused}{Reasons(PickUpRefusals)}, received {PickUpsReceived} ({ItemsReceived} items); " +
               $"walks to a stack {Seeks}, gone on arrival {SeeksMissed}; " +
               $"drop and pick up: stacks taken by others {StacksTaken}";

        static string Reasons(SortedDictionary<string, long> byReason)
            => byReason.Count == 0 ? "" : " [" + string.Join(", ", byReason.Select(entry => $"{entry.Key} {entry.Value}")) + "]";
    }
}
