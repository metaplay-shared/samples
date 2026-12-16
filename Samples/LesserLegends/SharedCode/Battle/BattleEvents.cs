using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// Something that happened on the board, in the order the rules resolved it. The model carries only the
    /// resulting state; a client animates from this stream and never from diffing two states.
    /// </summary>
    public abstract class BattleEvent
    {
    }

    public class BattleStartedEvent : BattleEvent
    {
        public IslandId Island;
    }

    public class RoundStartedEvent : BattleEvent
    {
        public int Round;
    }

    /// <summary>A figure was put on the board: an enemy of a wave, or a hero (no <see cref="Enemy"/>) at the start.</summary>
    public class FigureSpawnedEvent : BattleEvent
    {
        public int     FigureId;
        public EnemyId Enemy;
        public Hex     Pos;
        public int     Hp;
    }

    public class HeroRevivedEvent : BattleEvent
    {
        public int FigureId;
        public Hex Pos;
        public int Hp;
    }

    /// <summary>A hero drew cards: at the start of the party turn, or from a draw step.</summary>
    public class CardsDrawnEvent : BattleEvent
    {
        public int Seat;
        public int Count;
    }

    /// <summary>A hero's discard pile was shuffled back into its draw pile.</summary>
    public class ReshuffledEvent : BattleEvent
    {
        public int Seat;
    }

    /// <summary>A hero ended its part of the party turn.</summary>
    public class HeroTurnEndedEvent : BattleEvent
    {
        public int Seat;
    }

    /// <summary>The party turn is over and the enemies act.</summary>
    public class EnemyPhaseStartedEvent : BattleEvent
    {
    }

    /// <summary>An enemy starts its turn.</summary>
    public class TurnStartedEvent : BattleEvent
    {
        public int FigureId;
    }

    public class TurnEndedEvent : BattleEvent
    {
        public int FigureId;
    }

    /// <summary>A hero played a card from its hand.</summary>
    public class CardPlayedEvent : BattleEvent
    {
        public int    Seat;
        public CardId Card;
    }

    /// <summary>
    /// A step of a hero's card resolves by itself, with no pick: a draw, a shield or an area attack. Emitted before the
    /// step's own events, so a client can name the step before its effects play.
    /// </summary>
    public class AutoStepEvent : BattleEvent
    {
        public int        Seat;
        /// <summary>The step as it resolves, with the hero's bonuses (<see cref="BattleRules.EffectiveSteps"/>).</summary>
        public ActionStep Step;
    }

    public class MovedEvent : BattleEvent
    {
        public int       FigureId;
        /// <summary>Every hex entered, ending with the destination.</summary>
        public List<Hex> Path;
        public bool      Jump;
    }

    public class AttackEvent : BattleEvent
    {
        public int     AttackerId;
        public int     TargetId;
        public Hex     From;
        public Hex     To;
        public int     Damage;
        /// <summary>Damage the target's shield absorbed. Only enemy attacks meet a shield.</summary>
        public int     Blocked;
        public int     HpAfter;
        public bool    Felled;
    }

    public class ShieldGainedEvent : BattleEvent
    {
        public int FigureId;
        public int Amount;
        public int ShieldAfter;
    }

    /// <summary>Damage with no attacker's swing behind it, from a Deed with <see cref="DeedInfo.KillSplash"/>, or from a push that was blocked.</summary>
    public class SplashEvent : BattleEvent
    {
        public int  TargetId;
        public int  Damage;
        public int  HpAfter;
        public bool Felled;
    }

    public class PushedEvent : BattleEvent
    {
        public int       FigureId;
        public List<Hex> Path;
    }

    public class HealedEvent : BattleEvent
    {
        public int HealerId;
        public int TargetId;
        public int Amount;
        public int HpAfter;
    }

    public class ScoreChangedEvent : BattleEvent
    {
        public int Score;
        public int Delta;
        /// <summary>The figure the change is shown at, or -1.</summary>
        public int FigureId;
        /// <summary>Gold the party looted with the change: a felled enemy's gold, or 0.</summary>
        public int Gold;
    }

    public class RetreatEvent : BattleEvent
    {
        public int  Seat;
        /// <summary>True when the seat called a retreat, false when it vetoed one.</summary>
        public bool Called;
    }

    public class BattleEndedEvent : BattleEvent
    {
        public BattleOutcome Outcome;
    }
}
