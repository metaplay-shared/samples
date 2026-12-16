using Metaplay.Core;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    [MetaSerializable]
    public enum BattlePhase
    {
        /// <summary>Before the fight: the battle waits for every human player to arrive, then starts.</summary>
        Muster  = 0,
        /// <summary>The party turn: both heroes play cards at the same time until each has ended its turn.</summary>
        Heroes  = 1,
        /// <summary>The enemies take their turns. It resolves inside the action that ends the party turn.</summary>
        Enemies = 2,
        Ended   = 3,
    }

    [MetaSerializable]
    public enum BattleOutcome
    {
        None      = 0,
        /// <summary>The party lasted to the round cap.</summary>
        Completed = 1,
        /// <summary>The party left with its score intact.</summary>
        Retreated = 2,
        /// <summary>Both heroes were down at once. Part of the score is lost.</summary>
        Wiped     = 3,
        /// <summary>Nobody arrived, or every player left for good. It pays nothing.</summary>
        Abandoned = 4,
    }

    public static class BattleOutcomes
    {
        /// <summary>Whether the party won the battle: it lasted to the round cap or left with its score, rather than being wiped or abandoned.</summary>
        public static bool IsWin(this BattleOutcome outcome) => outcome is BattleOutcome.Completed or BattleOutcome.Retreated;
    }

    /// <summary>How the tale of a battle is remembered, by final score.</summary>
    [MetaSerializable]
    public enum LegendTier
    {
        None     = 0,
        Footnote = 1,
        Song     = 2,
        Legend   = 3,
    }

    [MetaSerializable]
    public enum SeatKind
    {
        Human    = 0,
        /// <summary>A CPU partner that fills the second seat in solo play.</summary>
        Sidekick = 1,
    }

    [MetaSerializable]
    public enum BattleDeadlineKind
    {
        None   = 0,
        Muster = 1,
        /// <summary>The party turn.</summary>
        Turn   = 3,
    }

    public static class BattleSeats
    {
        public const int Count = 2;
        public const int None  = -1;

        public static int Other(int seat) => 1 - seat;
        public static bool IsValid(int seat) => seat >= 0 && seat < Count;
    }

    /// <summary>
    /// How long each decision may take. The host writes these onto the model at setup; the rules only ever add
    /// them to the model's clock. Zero means no deadline, which is what unit tests use.
    /// </summary>
    [MetaSerializable]
    public struct BattleTimings
    {
        [MetaMember(1)] public MetaDuration Muster;
        /// <summary>How long the party turn lasts.</summary>
        [MetaMember(3)] public MetaDuration Turn;
        /// <summary>Added to every turn deadline to cover the time the client spends animating.</summary>
        [MetaMember(4)] public MetaDuration Presentation;

        public static readonly BattleTimings None = default;
    }

    /// <summary>The deadline in force and the grace clocks of disconnected seats, as stamps on the model's clock.</summary>
    [MetaSerializable]
    public class BattlePacing
    {
        [MetaMember(1)] public MetaTime?          DeadlineAt   { get; set; }
        [MetaMember(2)] public BattleDeadlineKind DeadlineKind { get; set; }
        [MetaMember(3)] public List<MetaTime?>    GraceEndsAt  { get; set; } = new List<MetaTime?> { null, null };
    }

    /// <summary>One of the two seats of a battle and who sits in it.</summary>
    [MetaSerializable]
    public class BattleSeat
    {
        [MetaMember(1)]  public EntityId     PlayerId    { get; set; }
        [MetaMember(2)]  public string       Name        { get; set; }
        [MetaMember(3)]  public SeatKind     Kind        { get; set; }
        [MetaMember(4)]  public HeroId       Hero        { get; set; }
        [MetaMember(5)]  public int          Level       { get; set; }
        /// <summary>The card versions the seat brought, in deck order. They are the hero's draw pile when the battle starts.</summary>
        [MetaMember(6)]  public List<CardId> Deck        { get; set; } = new List<CardId>();
        /// <summary>An upgrade in <see cref="Deck"/> the player does not own and is trying out for this battle.</summary>
        [MetaMember(7)]  public CardId       TestDrive   { get; set; }
        [MetaMember(8)]  public bool         IsConnected { get; set; }
        /// <summary>The player has been at the table at least once.</summary>
        [MetaMember(9)]  public bool         HasArrived  { get; set; }
        /// <summary>The sidekick policy plays a human's seat because the player left or stopped answering.</summary>
        [MetaMember(10)] public bool         IsCovered   { get; set; }
        /// <summary>The island the player asked for, or null for any island.</summary>
        [MetaMember(12)] public IslandId     IslandVote  { get; set; }
        /// <summary>The Deeds the hero has equipped. They apply for the whole battle.</summary>
        [MetaMember(14)] public List<DeedId> Deeds       { get; set; } = new List<DeedId>();

        public bool IsBotDriven => Kind == SeatKind.Sidekick || IsCovered;
        /// <summary>The muster still waits for this seat's player: a person's seat, not arrived, and not given to the sidekick.</summary>
        public bool AwaitsPlayer => Kind == SeatKind.Human && !HasArrived && !IsCovered;
    }

    /// <summary>A figure on the board: a hero or an enemy.</summary>
    [MetaSerializable]
    public class Figure
    {
        [MetaMember(1)] public int     Id     { get; set; }
        /// <summary>The seat of a hero, or <see cref="BattleSeats.None"/> for an enemy.</summary>
        [MetaMember(2)] public int     Seat   { get; set; }
        [MetaMember(3)] public EnemyId Enemy  { get; set; }
        [MetaMember(4)] public Hex     Pos    { get; set; }
        [MetaMember(5)] public int     Hp     { get; set; }
        [MetaMember(6)] public int     MaxHp  { get; set; }
        /// <summary>An enemy's attack strength.</summary>
        [MetaMember(7)] public int     Attack { get; set; }
        /// <summary>False for a felled enemy and for a hero who is down until the next round.</summary>
        [MetaMember(8)] public bool    Alive  { get; set; }

        public bool IsHero => Seat != BattleSeats.None;
    }

    /// <summary>
    /// A hero's cards and Deeds, and the card it is resolving. A hero's deck holds each card version
    /// once, so a card id names one card in its piles.
    /// </summary>
    [MetaSerializable]
    public class HeroState
    {
        [MetaMember(1)]  public List<CardId> Hand        { get; set; } = new List<CardId>();
        [MetaMember(2)]  public List<CardId> Discard     { get; set; } = new List<CardId>();
        /// <summary>Exhausted cards, gone for the rest of the battle.</summary>
        [MetaMember(3)]  public List<CardId> Exhausted   { get; set; } = new List<CardId>();
        /// <summary>The Deeds the hero brought from its seat. They apply for the whole battle.</summary>
        [MetaMember(4)]  public List<DeedId> Deeds       { get; set; } = new List<DeedId>();
        [MetaMember(5)]  public int          Momentum    { get; set; }
        [MetaMember(10)] public int          Downs       { get; set; }
        /// <summary>The cards still to draw. A draw takes one at random, so the order means nothing.</summary>
        [MetaMember(11)] public List<CardId> DrawPile    { get; set; } = new List<CardId>();
        /// <summary>The hero has ended its part of the party turn.</summary>
        [MetaMember(13)] public bool         TurnEnded   { get; set; }
        /// <summary>The card being resolved, or null. It has left the hand and goes to a pile when it finishes.</summary>
        [MetaMember(14)] public CardId       ActiveCard  { get; set; }
        /// <summary>The step of <see cref="ActiveCard"/> being resolved.</summary>
        [MetaMember(15)] public int          StepIndex   { get; set; }
        /// <summary>Figures the current attack step has already hit.</summary>
        [MetaMember(16)] public List<int>    StepTargets { get; set; } = new List<int>();
        /// <summary>Damage from enemy attacks the hero absorbs before losing health. Cleared when its next turn starts.</summary>
        [MetaMember(18)] public int          Shield      { get; set; }
        /// <summary>Cards the hero has played this party turn, the card in play included.</summary>
        [MetaMember(19)] public int          CardsPlayed { get; set; }

        public bool HasActiveCard => ActiveCard != null;
    }

    /// <summary>What a finished battle came to.</summary>
    [MetaSerializable]
    public class BattleResult
    {
        [MetaMember(1)] public BattleOutcome Outcome    { get; set; }
        [MetaMember(2)] public int           FinalScore { get; set; }
        [MetaMember(3)] public LegendTier    Tier       { get; set; }
        [MetaMember(4)] public int           Renown     { get; set; }
        [MetaMember(5)] public int           Rounds     { get; set; }
        [MetaMember(6)] public int           Kills      { get; set; }
        [MetaMember(7)] public IslandId      Island     { get; set; }
        /// <summary>Gold paid to each hero that fought: the party's loot, cut like the score on a wipe.</summary>
        [MetaMember(9)] public int           Gold       { get; set; }
    }
}
