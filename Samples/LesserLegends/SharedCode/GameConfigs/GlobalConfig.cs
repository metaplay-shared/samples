using Metaplay.Core.Config;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// Game-wide rules numbers, built from <c>GameConfigSource/Global.csv</c>. Durations are not here: how long
    /// a player may think is pacing, which the battle's host supplies (<see cref="BattleTimings"/>).
    /// </summary>
    [MetaSerializable]
    public class GlobalConfig : GameConfigKeyValue<GlobalConfig>
    {
        /// <summary>Cards in a hero's deck. It is shuffled into the hero's draw pile when a battle starts.</summary>
        [MetaMember(1)]  public int DeckSize             = 7;
        /// <summary>The battle ends after this many rounds.</summary>
        [MetaMember(3)]  public int RoundCap             = 6;
        /// <summary>The party may retreat once this many rounds have been played.</summary>
        [MetaMember(4)]  public int EarliestRetreatRound = 2;
        /// <summary>Most Momentum a hero with the Momentum trait can store.</summary>
        [MetaMember(7)]  public int MaxMomentum          = 3;
        /// <summary>Share of the score kept when both heroes are down at once, in percent.</summary>
        [MetaMember(9)]  public int WipeKeepPercent      = 50;
        /// <summary>Share of the score lost each time one hero goes down, in percent.</summary>
        [MetaMember(10)] public int DownLossPercent      = 20;
        /// <summary>Share of the final score that depends on the party's remaining health, in percent.</summary>
        [MetaMember(11)] public int HealthScorePercent   = 30;
        /// <summary>Renown paid for a battle that reached no named tier.</summary>
        [MetaMember(12)] public int RenownNoTier         = 10;
        [MetaMember(13)] public int RenownFootnote       = 20;
        [MetaMember(14)] public int RenownSong           = 35;
        [MetaMember(15)] public int RenownLegend         = 55;
        /// <summary>Discount on the gold cost of an upgrade the player has test-driven in a battle, in percent.</summary>
        [MetaMember(16)] public int TestDriveDiscountPercent = 30;
        /// <summary>Battles kept in a player's history.</summary>
        [MetaMember(17)] public int HistoryLength        = 20;
        /// <summary>The most cards a hand can hold. A draw step stops there.</summary>
        [MetaMember(19)] public int MaxHandSize          = 10;
        /// <summary>A hero draws until its hand holds this many cards at the start of each party turn.</summary>
        [MetaMember(20)] public int HandSize             = 5;
        /// <summary>Cards each hero may play in one party turn.</summary>
        [MetaMember(21)] public int CardsPerTurn         = 2;
        /// <summary>Upgrade points a hero earns for each level it gains.</summary>
        [MetaMember(22)] public int PointsPerLevel       = 1;
        /// <summary>Damage a pushed enemy takes for each hex of the push it could not travel.</summary>
        [MetaMember(23)] public int CollisionDamage      = 1;
    }
}
