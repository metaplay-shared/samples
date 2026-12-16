using Metaplay.Core;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// Base of every action on a battle's timeline. Only the battle's host issues them, after it has checked
    /// that they apply, and every client replays them in the same order.
    /// </summary>
    [MetaSerializable]
    [ModelActionExecuteFlags(ModelActionExecuteFlags.LeaderSynchronized)]
    public abstract class BattleAction : ModelAction<BattleModel>
    {
        /// <summary>The result of an action that does not apply to the battle as it stands (<see cref="Check"/>).</summary>
        public static readonly MetaActionResult Refused = new MetaActionResult(nameof(Refused));

        public sealed override MetaActionResult InvokeExecute(BattleModel battle, bool commit)
        {
            // The host checks before publishing, to answer the seat with the refusal. Checking again here, on the battle
            // the action runs on, keeps every copy from applying an action that does not fit it.
            if (Check(battle) != BattleRefusal.None)
                return Refused;
            if (commit)
            {
                battle.ClientListener.OnActionStarting(this);
                Execute(battle);
                battle.ActionCount++;
                battle.ClientListener.OnActionExecuted();
            }
            return MetaActionResult.Success;
        }

        /// <summary>Whether the action applies to the battle as it stands. The host calls this before publishing, and every copy before running it.</summary>
        public abstract BattleRefusal Check(BattleModel battle);

        protected abstract void Execute(BattleModel battle);
    }

    /// <summary>
    /// A seat's accepted intent. <see cref="Seed"/> is drawn by the host for this one action, so a client can
    /// replay the cards a hero draws but cannot know them before the host has decided.
    /// </summary>
    [ModelAction(ActionCodes.BattleSeatAction)]
    public class BattleSeatAction : BattleAction
    {
        public int          Seat   { get; private set; }
        public ulong        Seed   { get; private set; }
        public BattleIntent Intent { get; private set; }
        /// <summary>
        /// The request id the seat's player sent the intent with, so their client knows which intent this answers.
        /// 0 for an intent the host made itself, such as the sidekick's.
        /// </summary>
        public int          RequestId { get; private set; }

        BattleSeatAction() { }

        public BattleSeatAction(int seat, ulong seed, BattleIntent intent, int requestId)
        {
            Seat      = seat;
            Seed      = seed;
            Intent    = intent;
            RequestId = requestId;
        }

        public override BattleRefusal Check(BattleModel battle)
        {
            if (Intent == null || !BattleSeats.IsValid(Seat) || Seat >= battle.Seats.Count)
                return BattleRefusal.NotASeat;
            if (battle.IsEnded)
                return BattleRefusal.WrongPhase;
            return Intent.Check(battle, Seat);
        }

        protected override void Execute(BattleModel battle)
            => Intent.Apply(battle, Seat, RandomPCG.CreateFromSeed(Seed));
    }

    /// <summary>
    /// The host noting that a seat's player connected or went away. The muster closes when the last human seat
    /// arrives, and <see cref="Seed"/> settles the island then.
    /// </summary>
    [ModelAction(ActionCodes.BattleSetPresence)]
    public class BattleSetPresence : BattleAction
    {
        public int   Seat        { get; private set; }
        public bool  IsConnected { get; private set; }
        public ulong Seed        { get; private set; }

        BattleSetPresence() { }

        public BattleSetPresence(int seat, bool isConnected, ulong seed)
        {
            Seat        = seat;
            IsConnected = isConnected;
            Seed        = seed;
        }

        public override BattleRefusal Check(BattleModel battle)
            => BattleSeats.IsValid(Seat) ? BattleRefusal.None : BattleRefusal.NotASeat;

        protected override void Execute(BattleModel battle)
        {
            BattleSeat seat = battle.Seats[Seat];
            seat.IsConnected = IsConnected;
            if (IsConnected)
            {
                seat.HasArrived = true;
                // A player who is back gets the seat back, and with it the clock.
                seat.IsCovered = false;
                battle.Pacing.GraceEndsAt[Seat] = null;
                if (battle.Phase == BattlePhase.Muster && BattleRules.MusterIsComplete(battle))
                    BattleRules.StartBattle(battle, RandomPCG.CreateFromSeed(Seed));
            }
        }
    }

    /// <summary>The host starting or clearing the grace clock of a seat whose player disconnected.</summary>
    [ModelAction(ActionCodes.BattleSetGrace)]
    public class BattleSetGrace : BattleAction
    {
        public int           Seat  { get; private set; }
        public MetaDuration? Grace { get; private set; }

        BattleSetGrace() { }

        public BattleSetGrace(int seat, MetaDuration? grace)
        {
            Seat  = seat;
            Grace = grace;
        }

        public override BattleRefusal Check(BattleModel battle)
            => BattleSeats.IsValid(Seat) ? BattleRefusal.None : BattleRefusal.NotASeat;

        protected override void Execute(BattleModel battle)
            => battle.Pacing.GraceEndsAt[Seat] = Grace.HasValue ? battle.CurrentTime + Grace.Value : null;
    }

    /// <summary>The host handing a human's seat to the sidekick policy: the player left or stopped answering.</summary>
    [ModelAction(ActionCodes.BattleCoverSeat)]
    public class BattleCoverSeat : BattleAction
    {
        public int Seat { get; private set; }

        BattleCoverSeat() { }

        public BattleCoverSeat(int seat)
        {
            Seat = seat;
        }

        public override BattleRefusal Check(BattleModel battle)
        {
            if (!BattleSeats.IsValid(Seat))
                return BattleRefusal.NotASeat;
            return battle.Seats[Seat].Kind == SeatKind.Human && !battle.Seats[Seat].IsCovered ? BattleRefusal.None : BattleRefusal.Illegal;
        }

        protected override void Execute(BattleModel battle)
        {
            battle.Seats[Seat].IsCovered = true;
            battle.Pacing.GraceEndsAt[Seat] = null;
            // A covered seat is bot-driven, so it cannot answer (BattleRules.RetreatWaitsForAnswer), and a call that was
            // waiting for it goes through.
            if (battle.RetreatCalledBy == BattleSeats.Other(Seat))
                BattleRules.End(battle, BattleOutcome.Retreated);
        }
    }

    /// <summary>
    /// The host closing a decision whose deadline lapsed. During muster, the sidekick covers the human seats whose
    /// players never arrived, and the battle starts. During the party turn, a retreat that got no answer goes
    /// through. Otherwise a lapsed party turn is not handled here: the host plays the unfinished heroes out through
    /// the sidekick policy.
    /// </summary>
    [ModelAction(ActionCodes.BattleDeadlineLapsed)]
    public class BattleDeadlineLapsed : BattleAction
    {
        public BattleDeadlineKind Kind { get; private set; }
        public ulong              Seed { get; private set; }

        BattleDeadlineLapsed() { }

        public BattleDeadlineLapsed(BattleDeadlineKind kind, ulong seed)
        {
            Kind = kind;
            Seed = seed;
        }

        public override BattleRefusal Check(BattleModel battle)
        {
            if (battle.Pacing.DeadlineKind != Kind)
                return BattleRefusal.WrongPhase;
            return Kind == BattleDeadlineKind.Muster || (Kind == BattleDeadlineKind.Turn && battle.RetreatCalledBy != BattleSeats.None)
                ? BattleRefusal.None
                : BattleRefusal.Illegal;
        }

        protected override void Execute(BattleModel battle)
        {
            if (Kind == BattleDeadlineKind.Turn)
            {
                BattleRules.End(battle, BattleOutcome.Retreated);
                return;
            }

            if (!battle.Seats.Exists(seat => seat.Kind == SeatKind.Human && seat.HasArrived))
            {
                BattleRules.End(battle, BattleOutcome.Abandoned);
                return;
            }

            foreach (BattleSeat seat in battle.Seats)
            {
                if (seat.Kind == SeatKind.Human && !seat.HasArrived)
                    seat.IsCovered = true;
            }
            BattleRules.StartBattle(battle, RandomPCG.CreateFromSeed(Seed));
        }
    }

    /// <summary>
    /// The host handing the sidekick a seat whose player declined the battle during muster, before arriving: the queue
    /// formed the battle after the player's search had ended and the player was seated in another battle. The battle
    /// starts once every other person has arrived, and ends as abandoned if no person is left to come. The player's account
    /// records nothing from this battle.
    /// </summary>
    [ModelAction(ActionCodes.BattleSeatDeclined)]
    public class BattleSeatDeclined : BattleAction
    {
        public int   Seat { get; private set; }
        public ulong Seed { get; private set; }

        BattleSeatDeclined() { }

        public BattleSeatDeclined(int seat, ulong seed)
        {
            Seat = seat;
            Seed = seed;
        }

        public override BattleRefusal Check(BattleModel battle)
        {
            if (!BattleSeats.IsValid(Seat))
                return BattleRefusal.NotASeat;
            if (battle.Phase != BattlePhase.Muster)
                return BattleRefusal.WrongPhase;
            return battle.Seats[Seat].AwaitsPlayer ? BattleRefusal.None : BattleRefusal.Illegal;
        }

        protected override void Execute(BattleModel battle)
        {
            battle.Seats[Seat].IsCovered = true;
            battle.ResultAcked[Seat]     = true;

            // As at the muster's deadline, a person who has arrived keeps the battle going, even when the sidekick covers
            // that seat for now.
            if (!battle.Seats.Exists(seat => seat.Kind == SeatKind.Human && (seat.HasArrived || !seat.IsCovered)))
                BattleRules.End(battle, BattleOutcome.Abandoned);
            else if (BattleRules.MusterIsComplete(battle))
                BattleRules.StartBattle(battle, RandomPCG.CreateFromSeed(Seed));
        }
    }

    /// <summary>The host noting that a seat's player account has recorded the battle's result.</summary>
    [ModelAction(ActionCodes.BattleSetResultAck)]
    public class BattleSetResultAck : BattleAction
    {
        public int Seat { get; private set; }

        BattleSetResultAck() { }

        public BattleSetResultAck(int seat)
        {
            Seat = seat;
        }

        public override BattleRefusal Check(BattleModel battle)
            => BattleSeats.IsValid(Seat) && battle.IsEnded ? BattleRefusal.None : BattleRefusal.Illegal;

        protected override void Execute(BattleModel battle)
            => battle.ResultAcked[Seat] = true;
    }

    /// <summary>The host ending a battle every human has left for good.</summary>
    [ModelAction(ActionCodes.BattleAbandon)]
    public class BattleAbandon : BattleAction
    {
        public BattleAbandon() { }

        public override BattleRefusal Check(BattleModel battle)
            => battle.IsEnded ? BattleRefusal.WrongPhase : BattleRefusal.None;

        protected override void Execute(BattleModel battle)
        {
            // A battle that got under way is scored as a retreat, so the players keep what they earned.
            BattleRules.End(battle, battle.Phase == BattlePhase.Muster ? BattleOutcome.Abandoned : BattleOutcome.Retreated);
        }
    }
}
