using Metaplay.Core.Config;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>The rule unique to a hero. The rules read the trait, never the hero's identity.</summary>
    [MetaSerializable]
    public enum HeroTrait
    {
        /// <summary>Moving stores up to three Momentum, which is added to the next attack.</summary>
        Momentum = 0,
        /// <summary>Each card invokes a wind, which adds a bonus to that card's steps.</summary>
        Winds    = 1,
    }

    /// <summary>A playable hero: an Epithet and the mortal carrying it.</summary>
    [MetaSerializable]
    public class HeroInfo : IGameConfigData<HeroId>
    {
        [MetaMember(1)] public HeroId    Id        { get; private set; }
        [MetaMember(2)] public string    Name      { get; private set; }
        [MetaMember(3)] public string    Title     { get; private set; }
        [MetaMember(4)] public int       Hp        { get; private set; }
        [MetaMember(5)] public HeroTrait Trait     { get; private set; }
        [MetaMember(7)] public string    TraitText { get; private set; }
        /// <summary>Who the hero is and how they play, in a sentence or two for the home screen.</summary>
        [MetaMember(8)] public string    Blurb     { get; private set; }
        /// <summary>The trait in plain words, shorter and less exact than <see cref="TraitText"/>.</summary>
        [MetaMember(9)] public string    TraitSummary { get; private set; }

        public HeroId ConfigKey => Id;
    }

    /// <summary>
    /// A Deed: a hero's passive, unlocked at a hero level and equipped in one of the hero's Deed slots. An equipped
    /// Deed applies for the whole of every battle. Every bonus member is added by the rules wherever that number is
    /// used, so a new Deed is a config row.
    /// </summary>
    [MetaSerializable]
    public class DeedInfo : IGameConfigData<DeedId>
    {
        [MetaMember(1)] public DeedId Id          { get; private set; }
        /// <summary>The hero that can equip the Deed, or null for every hero.</summary>
        [MetaMember(11)] public HeroId Hero       { get; private set; }
        /// <summary>The hero level that unlocks the Deed.</summary>
        [MetaMember(12)] public int   UnlockLevel { get; private set; }
        [MetaMember(2)] public string Name        { get; private set; }
        [MetaMember(3)] public string Text        { get; private set; }
        [MetaMember(4)] public int    AttackBonus { get; private set; }
        [MetaMember(5)] public int    RangeBonus  { get; private set; }
        [MetaMember(6)] public int    MoveBonus   { get; private set; }
        [MetaMember(7)] public int    HealBonus   { get; private set; }
        [MetaMember(8)] public int    PushBonus   { get; private set; }
        /// <summary>Damage taken off every hit on the hero that holds the Deed.</summary>
        [MetaMember(9)] public int    Armor       { get; private set; }
        /// <summary>Damage dealt to every enemy adjacent to an enemy this hero fells.</summary>
        [MetaMember(10)] public int   KillSplash  { get; private set; }

        public DeedId ConfigKey => Id;

        /// <summary>Whether <paramref name="hero"/> can equip the Deed once it reaches <see cref="UnlockLevel"/>.</summary>
        public bool IsFor(HeroId hero) => Hero == null || Hero == hero;

        /// <summary>Whether <paramref name="hero"/> at <paramref name="level"/> has unlocked the Deed and so may equip it.</summary>
        public bool IsUnlockedFor(HeroId hero, int level) => IsFor(hero) && UnlockLevel <= level;
    }

    /// <summary>An enemy type, with the stats every enemy of the type spawns with.</summary>
    [MetaSerializable]
    public class EnemyInfo : IGameConfigData<EnemyId>
    {
        [MetaMember(1)] public EnemyId Id     { get; private set; }
        [MetaMember(2)] public string  Name   { get; private set; }
        [MetaMember(3)] public int     Hp     { get; private set; }
        [MetaMember(4)] public int     Move   { get; private set; }
        [MetaMember(5)] public int     Attack { get; private set; }
        [MetaMember(6)] public int     Range  { get; private set; }
        /// <summary>Initiative. Lower acts earlier, and a hero acts before an enemy on a tie.</summary>
        [MetaMember(7)] public int     Init   { get; private set; }
        /// <summary>Score for felling one.</summary>
        [MetaMember(8)] public int     Score  { get; private set; }
        /// <summary>
        /// The enemy's standee art in the web client, for an enemy drawn with another's picture. Empty means the
        /// enemy's own id.
        /// </summary>
        [MetaMember(9)] public string  ArtKey { get; private set; }
        /// <summary>Size of the standee in percent of a hero's.</summary>
        [MetaMember(10)] public int    Scale  { get; private set; }
        /// <summary>Gold the party loots for felling one.</summary>
        [MetaMember(11)] public int    Gold   { get; private set; }
        /// <summary>
        /// Keeps its distance: it attacks from the hex within its move that is farthest from the heroes, and
        /// closes in only when it can attack from nowhere within its move.
        /// </summary>
        [MetaMember(12)] public bool   Skirmish { get; private set; }
        /// <summary>Damage added to every attack of another enemy that stands next to this one.</summary>
        [MetaMember(13)] public int    Rally  { get; private set; }
        /// <summary>Attacks every hero in its reach, not only one.</summary>
        [MetaMember(14)] public bool   Cleave { get; private set; }
        /// <summary>What sets the enemy apart, in a sentence for the player. Empty for an enemy with nothing special.</summary>
        [MetaMember(15)] public string Text   { get; private set; }

        public EnemyId ConfigKey => Id;
    }

    /// <summary>
    /// An island: the map of one Labor, the waves that arrive on it and what its score is worth.
    /// <para>
    /// <see cref="Rows"/> is the map, one string per hex row: <c>_</c> no hex, <c>.</c> paving, <c>#</c> ruin,
    /// <c>T</c> olive trees, <c>~</c> shallow water, <c>1</c> and <c>2</c> the hero start hexes, and a lowercase
    /// letter a spawn point. <see cref="Waves"/> has one entry per round: the enemies that arrive for it, written
    /// as <c>enemy@spawnpoint</c> separated by spaces.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class IslandInfo : IGameConfigData<IslandId>
    {
        [MetaMember(1)]  public IslandId     Id             { get; private set; }
        [MetaMember(2)]  public string       Name           { get; private set; }
        [MetaMember(3)]  public string       Blurb          { get; private set; }
        [MetaMember(4)]  public List<string> Rows           { get; private set; } = new List<string>();
        [MetaMember(5)]  public List<string> Waves          { get; private set; } = new List<string>();
        [MetaMember(6)]  public int          FootnoteScore  { get; private set; }
        [MetaMember(7)]  public int          SongScore      { get; private set; }
        [MetaMember(8)]  public int          LegendScore    { get; private set; }
        /// <summary>Hero level a player needs before this island is offered to them.</summary>
        [MetaMember(9)]  public int          RequiredLevel  { get; private set; }

        public IslandId ConfigKey => Id;

        /// <summary>Whether a hero of <paramref name="level"/> may play this island.</summary>
        public bool IsOpenAt(int level) => RequiredLevel <= level;

        /// <summary>The tier a score reaches on this island.</summary>
        public LegendTier TierFor(int score)
            => score >= LegendScore ? LegendTier.Legend
             : score >= SongScore ? LegendTier.Song
             : score >= FootnoteScore ? LegendTier.Footnote
             : LegendTier.None;

        // Parsed maps are kept beside the config items, not on them: a config item must not change after
        // it is loaded, because items are shared between config instances.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IslandInfo, BattleMap> s_maps
            = new System.Runtime.CompilerServices.ConditionalWeakTable<IslandInfo, BattleMap>();

        /// <summary>The parsed map. Parsed once per config item; the same rows always give the same map.</summary>
        public BattleMap Map => s_maps.GetValue(this, island => BattleMap.Parse(island.Rows));

        /// <summary>The enemies of one round's wave, in sheet order. Empty for a round with no wave.</summary>
        public List<WaveSpawn> WaveFor(int round)
        {
            List<WaveSpawn> spawns = new List<WaveSpawn>();
            if (round < 1 || round > Waves.Count || string.IsNullOrWhiteSpace(Waves[round - 1]))
                return spawns;
            foreach (string word in Waves[round - 1].Split(' ', System.StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = word.Split('@');
                spawns.Add(new WaveSpawn(EnemyId.FromString(parts[0]), parts.Length > 1 && parts[1].Length == 1 ? parts[1][0] : 'a'));
            }
            return spawns;
        }
    }

    public readonly struct WaveSpawn
    {
        public readonly EnemyId Enemy;
        public readonly char    SpawnPoint;

        public WaveSpawn(EnemyId enemy, char spawnPoint)
        {
            Enemy      = enemy;
            SpawnPoint = spawnPoint;
        }
    }

    /// <summary>One hero level: the total Renown ever earned with the hero that reaches it, and the Deed slots it opens.</summary>
    [MetaSerializable]
    public class LevelInfo : IGameConfigData<int>
    {
        [MetaMember(1)] public int Level       { get; private set; }
        [MetaMember(2)] public int TotalRenown { get; private set; }
        /// <summary>How many Deeds a hero of this level can have equipped.</summary>
        [MetaMember(3)] public int DeedSlots   { get; private set; }

        public int ConfigKey => Level;
    }
}
