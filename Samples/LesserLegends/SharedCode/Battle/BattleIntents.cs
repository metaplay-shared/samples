using Metaplay.Core;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>Why the host turned an intent down. <see cref="None"/> means it was accepted.</summary>
    [MetaSerializable]
    public enum BattleRefusal
    {
        None        = 0,
        /// <summary>The battle is in a different phase than the intent needs.</summary>
        WrongPhase  = 1,
        NotYourTurn = 2,
        /// <summary>The rules do not allow it. A client that checks before sending should never see this.</summary>
        Illegal     = 3,
        /// <summary>The sender has no seat in this battle.</summary>
        NotASeat    = 4,
    }

    /// <summary>
    /// Something a seat wants to do. A client sends it, the host checks it against the battle as it stands when
    /// it arrives, and an accepted intent is published inside a <see cref="BattleSeatAction"/> that every
    /// client replays. <see cref="Apply"/> is only ever called after <see cref="Check"/> passed on the same
    /// state.
    /// </summary>
    [MetaSerializable]
    public abstract class BattleIntent
    {
        public abstract BattleRefusal Check(BattleModel battle, int seat);
        public abstract void Apply(BattleModel battle, int seat, RandomPCG rng);

        /// <summary>
        /// The refusal of an intent that needs the seat's hero to be acting: <see cref="BattleRefusal.None"/> when it
        /// is, <see cref="BattleRefusal.NotYourTurn"/> during the party turn after the hero ended its part, and
        /// <see cref="BattleRefusal.WrongPhase"/> outside the party turn.
        /// </summary>
        protected static BattleRefusal ActingRefusal(BattleModel battle, int seat)
        {
            if (battle.IsHeroActing(seat))
                return BattleRefusal.None;
            return battle.Phase == BattlePhase.Heroes ? BattleRefusal.NotYourTurn : BattleRefusal.WrongPhase;
        }
    }

    /// <summary>Party turn: play a card from the hand. Its steps then resolve one at a time.</summary>
    [MetaSerializableDerived(12)]
    public class PlayCardIntent : BattleIntent
    {
        [MetaMember(1)] public CardId Card { get; private set; }

        PlayCardIntent() { }

        public PlayCardIntent(CardId card)
        {
            Card = card;
        }

        public override BattleRefusal Check(BattleModel battle, int seat)
        {
            BattleRefusal refusal = ActingRefusal(battle, seat);
            if (refusal != BattleRefusal.None)
                return refusal;
            return BattleRules.CanPlayCard(battle, seat, Card) ? BattleRefusal.None : BattleRefusal.Illegal;
        }

        public override void Apply(BattleModel battle, int seat, RandomPCG rng)
            => BattleRules.PlayCard(battle, seat, Card, rng);
    }

    /// <summary>Party turn: resolve the current move step by moving to a hex.</summary>
    [MetaSerializableDerived(4)]
    public class MoveIntent : BattleIntent
    {
        [MetaMember(1)] public Hex Destination { get; private set; }

        MoveIntent() { }

        public MoveIntent(Hex destination)
        {
            Destination = destination;
        }

        public override BattleRefusal Check(BattleModel battle, int seat)
        {
            BattleRefusal refusal = ActingRefusal(battle, seat);
            if (refusal != BattleRefusal.None)
                return refusal;
            return BattleRules.MoveDestinations(battle, seat).Contains(Destination) ? BattleRefusal.None : BattleRefusal.Illegal;
        }

        public override void Apply(BattleModel battle, int seat, RandomPCG rng)
            => BattleRules.Move(battle, seat, Destination, rng);
    }

    /// <summary>Party turn: resolve the current attack or heal step against a figure.</summary>
    [MetaSerializableDerived(5)]
    public class TargetIntent : BattleIntent
    {
        [MetaMember(1)] public int FigureId { get; private set; }

        TargetIntent() { }

        public TargetIntent(int figureId)
        {
            FigureId = figureId;
        }

        public override BattleRefusal Check(BattleModel battle, int seat)
        {
            BattleRefusal refusal = ActingRefusal(battle, seat);
            if (refusal != BattleRefusal.None)
                return refusal;
            foreach (Figure figure in BattleRules.StepTargets(battle, seat))
            {
                if (figure.Id == FigureId)
                    return BattleRefusal.None;
            }
            return BattleRefusal.Illegal;
        }

        public override void Apply(BattleModel battle, int seat, RandomPCG rng)
            => BattleRules.Target(battle, seat, battle.FigureById(FigureId), rng);
    }

    /// <summary>Party turn: give up the rest of the current step.</summary>
    [MetaSerializableDerived(6)]
    public class SkipStepIntent : BattleIntent
    {
        public SkipStepIntent() { }

        public override BattleRefusal Check(BattleModel battle, int seat)
        {
            BattleRefusal refusal = ActingRefusal(battle, seat);
            if (refusal != BattleRefusal.None)
                return refusal;
            return battle.Heroes[seat].HasActiveCard ? BattleRefusal.None : BattleRefusal.Illegal;
        }

        public override void Apply(BattleModel battle, int seat, RandomPCG rng)
            => BattleRules.NextStep(battle, seat, rng);
    }

    /// <summary>
    /// Party turn: end the player's turn, which ends the part of every hero the seat's player plays: both heroes
    /// when one player holds both seats. When both heroes have ended theirs and no retreat call is waiting, the
    /// enemies act and the next round begins.
    /// </summary>
    [MetaSerializableDerived(8)]
    public class EndTurnIntent : BattleIntent
    {
        public EndTurnIntent() { }

        public override BattleRefusal Check(BattleModel battle, int seat)
        {
            if (battle.Phase != BattlePhase.Heroes)
                return BattleRefusal.WrongPhase;
            if (!BattleRules.IsPlayerActing(battle, seat))
                return BattleRefusal.NotYourTurn;
            return BattleRules.CanEndPlayerTurn(battle, seat) ? BattleRefusal.None : BattleRefusal.Illegal;
        }

        public override void Apply(BattleModel battle, int seat, RandomPCG rng)
            => BattleRules.EndPlayerTurn(battle, seat, rng);
    }

    /// <summary>
    /// Party turn: end one hero's part of it and leave the player's other hero acting. The sidekick policy sends
    /// it, because it plays one hero at a time.
    /// </summary>
    [MetaSerializableDerived(13)]
    public class EndHeroTurnIntent : BattleIntent
    {
        public EndHeroTurnIntent() { }

        public override BattleRefusal Check(BattleModel battle, int seat)
        {
            BattleRefusal refusal = ActingRefusal(battle, seat);
            if (refusal != BattleRefusal.None)
                return refusal;
            return BattleRules.CanEndHeroTurn(battle, seat) ? BattleRefusal.None : BattleRefusal.Illegal;
        }

        public override void Apply(BattleModel battle, int seat, RandomPCG rng)
            => BattleRules.EndHeroTurn(battle, seat, rng);
    }

    /// <summary>
    /// Party turn: call a retreat, or take one's own call back. A call waits for the partner's agreement when
    /// <see cref="BattleRules.RetreatWaitsForAnswer"/> says so, and otherwise ends the battle at once. A seat whose
    /// call was vetoed cannot call again in the same round.
    /// </summary>
    [MetaSerializableDerived(9)]
    public class RetreatIntent : BattleIntent
    {
        [MetaMember(1)] public bool Call { get; private set; }

        RetreatIntent() { }

        public RetreatIntent(bool call)
        {
            Call = call;
        }

        public override BattleRefusal Check(BattleModel battle, int seat)
        {
            if (!BattleRules.CanRetreat(battle))
                return BattleRefusal.WrongPhase;
            if (Call)
                return battle.RetreatCalledBy == BattleSeats.None && battle.RetreatVetoedSeat != seat ? BattleRefusal.None : BattleRefusal.Illegal;
            return battle.RetreatCalledBy == seat ? BattleRefusal.None : BattleRefusal.Illegal;
        }

        public override void Apply(BattleModel battle, int seat, RandomPCG rng)
        {
            if (!Call)
            {
                battle.RetreatCalledBy = BattleSeats.None;
                BattleRules.TryFinishPartyTurn(battle, rng);
                return;
            }
            bool waits = BattleRules.RetreatWaitsForAnswer(battle, seat);
            if (waits)
                battle.RetreatCalledBy = seat;
            battle.Emit(new RetreatEvent { Seat = seat, Called = true });
            if (!waits)
                BattleRules.End(battle, BattleOutcome.Retreated);
        }
    }

    /// <summary>Party turn: agree to the partner's retreat, or spend the party's one veto against it.</summary>
    [MetaSerializableDerived(10)]
    public class RetreatAnswerIntent : BattleIntent
    {
        [MetaMember(1)] public bool Agree { get; private set; }

        RetreatAnswerIntent() { }

        public RetreatAnswerIntent(bool agree)
        {
            Agree = agree;
        }

        public override BattleRefusal Check(BattleModel battle, int seat)
        {
            if (battle.Phase != BattlePhase.Heroes)
                return BattleRefusal.WrongPhase;
            return battle.RetreatCalledBy == BattleSeats.Other(seat) ? BattleRefusal.None : BattleRefusal.Illegal;
        }

        public override void Apply(BattleModel battle, int seat, RandomPCG rng)
        {
            if (Agree)
            {
                BattleRules.End(battle, BattleOutcome.Retreated);
                return;
            }
            battle.RetreatVetoUsed   = true;
            battle.RetreatVetoedSeat = battle.RetreatCalledBy;
            battle.RetreatCalledBy   = BattleSeats.None;
            battle.Emit(new RetreatEvent { Seat = seat, Called = false });
            BattleRules.TryFinishPartyTurn(battle, rng);
        }
    }
}
