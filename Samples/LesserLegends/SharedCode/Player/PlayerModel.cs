using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace Game.Logic
{
    /// <summary>What a player has built up with one hero: Renown, upgrade points, gold, card upgrades, the deck and the equipped Deeds.</summary>
    [MetaSerializable]
    public class HeroProgress
    {
        /// <summary>The most Deed slots any level may open, and so the most Deeds <see cref="Deeds"/> holds.</summary>
        public const int MaxDeedSlots = 4;

        /// <summary>All Renown ever earned with the hero. The hero's level follows from it.</summary>
        [MetaMember(2)] public int TotalRenown { get; set; }
        /// <summary>The owned version of each upgraded base card. A base card not listed is still the base version.</summary>
        [MetaMember(3)] public MetaDictionary<CardId, CardId> Versions { get; private set; } = new MetaDictionary<CardId, CardId>();
        /// <summary>The base cards in the deck, in order.</summary>
        [MetaMember(4)] public List<CardId> Deck { get; set; } = new List<CardId>();
        /// <summary>Upgrades the player has tried in a battle, which makes them cheaper to buy.</summary>
        [MetaMember(5)] public OrderedSet<CardId> TestDriven { get; private set; } = new OrderedSet<CardId>();
        [MetaMember(6)] public int Battles   { get; set; }
        [MetaMember(7)] public int BestScore { get; set; }
        /// <summary>Upgrade points to spend. The hero earns <see cref="GlobalConfig.PointsPerLevel"/> for each level it gains.</summary>
        [MetaMember(8)] public int UpgradePoints { get; set; }
        /// <summary>Gold to spend on the hero's upgrades, looted from the bandits felled in its battles.</summary>
        [MetaMember(9)] public int Gold { get; set; }
        /// <summary>The equipped Deeds, at most the hero's Deed slots. Every battle the hero fights starts with them.</summary>
        [MaxCollectionSize(MaxDeedSlots)]
        [MetaMember(10)] public List<DeedId> Deeds { get; set; } = new List<DeedId>();

        /// <summary>The version of a base card the player owns.</summary>
        public CardId VersionOf(CardId baseCard) => Versions.TryGetValue(baseCard, out CardId version) ? version : baseCard;
    }

    /// <summary>Another of the player's heroes in a recorded battle, with its level before and after the battle's Renown.</summary>
    [MetaSerializable]
    public class RecordedHero
    {
        [MetaMember(1)] public HeroId Hero        { get; private set; }
        [MetaMember(2)] public int    LevelBefore { get; set; }
        [MetaMember(3)] public int    LevelAfter  { get; set; }

        RecordedHero() { }

        public RecordedHero(HeroId hero, int levelBefore)
        {
            Hero        = hero;
            LevelBefore = levelBefore;
        }
    }

    /// <summary>One finished battle in a player's history.</summary>
    [MetaSerializable]
    public class BattleRecord
    {
        [MetaMember(1)] public EntityId     BattleId     { get; private set; }
        [MetaMember(2)] public HeroId       Hero         { get; private set; }
        [MetaMember(3)] public BattleResult Result       { get; private set; }
        [MetaMember(4)] public string       PartnerName  { get; private set; }
        [MetaMember(5)] public bool         WithSidekick { get; private set; }
        [MetaMember(6)] public MetaTime     At           { get; private set; }
        /// <summary>The hero's level before and after the battle's Renown.</summary>
        [MetaMember(7)] public int          LevelBefore  { get; set; }
        [MetaMember(8)] public int          LevelAfter   { get; set; }
        /// <summary>The player's other heroes in the same battle, as in a solo battle, each paid like the first. Empty in co-op.</summary>
        [MetaMember(9)] public List<RecordedHero> OtherHeroes { get; private set; } = new List<RecordedHero>();

        BattleRecord() { }

        public BattleRecord(EntityId battleId, HeroId hero, BattleResult result, string partnerName, bool withSidekick, MetaTime at)
        {
            BattleId     = battleId;
            Hero         = hero;
            Result       = result;
            PartnerName  = partnerName;
            WithSidekick = withSidekick;
            At           = at;
        }
    }

    /// <summary>
    /// A player's account: progress with each hero, what they have chosen to play next, and the battle they are
    /// in. The battle itself lives in a <see cref="BattleModel"/>; this model only points at it and receives
    /// its result.
    /// </summary>
    [MetaSerializableDerived(1)]
    [SupportedSchemaVersions(1, 1)]
    public class PlayerModel : PlayerModelBase<PlayerModel, PlayerStatisticsCore>
    {
        public const int TicksPerSecond = 10;
        /// <summary>The most battles <see cref="History"/> can hold, and so the highest <see cref="GlobalConfig.HistoryLength"/>.</summary>
        public const int MaxHistoryLength = 64;
        protected override int GetTicksPerSecond() => TicksPerSecond;

        // External services, not serialized or PrettyPrinted.
        [IgnoreDataMember] public new SharedGameConfig       GameConfig => GetGameConfig<SharedGameConfig>();
        [IgnoreDataMember] public IPlayerModelServerListener ServerListener { get; set; } = EmptyPlayerModelServerListener.Instance;
        [IgnoreDataMember] public IPlayerModelClientListener ClientListener { get; set; } = EmptyPlayerModelClientListener.Instance;

        // Player profile.
        [MetaMember(100)] public sealed override EntityId           PlayerId    { get; set; }
        [MetaMember(101), NoChecksum] public sealed override string PlayerName  { get; set; }
        /// <summary>The highest level among the player's heroes.</summary>
        [MetaMember(102)] public sealed override int                PlayerLevel { get; set; }

        // Never retype or reuse a member id: stored players break. Retire old ids in [MetaBlockedMembers].

        [MetaMember(120)] public MetaDictionary<HeroId, HeroProgress> Heroes { get; private set; } = new MetaDictionary<HeroId, HeroProgress>();
        [MetaMember(121)] public HeroId   SelectedHero       { get; set; }
        /// <summary>An upgrade of the selected hero to try out in the next battle, or null.</summary>
        [MetaMember(123)] public CardId   TestDrive          { get; set; }
        /// <summary>
        /// The battle the player has a seat in, or <see cref="EntityId.None"/>. Only the server keeps it: the
        /// client learns of a battle by being associated with it.
        /// </summary>
        [MetaMember(124), ServerOnly] public EntityId CurrentBattle { get; set; }
        /// <summary>Finished battles, newest first, at most <see cref="GlobalConfig.HistoryLength"/>.</summary>
        [MaxCollectionSize(MaxHistoryLength)]
        [MetaMember(125)] public List<BattleRecord> History  { get; private set; } = new List<BattleRecord>();

        /// <summary>The upgrade points a hero has earned on reaching a level.</summary>
        public int PointsForLevel(int level) => (level - 1) * GameConfig.Global.PointsPerLevel;

        protected override void GameInitializeNewPlayerModel(MetaTime now, ISharedGameConfig gameConfig, EntityId playerId, string name)
        {
            PlayerId           = playerId;
            PlayerName         = name;
            PlayerLevel        = 1;
            foreach (HeroInfo hero in GameConfig.Heroes.Values)
            {
                SelectedHero ??= hero.Id;
                EnsureHero(hero.Id);
            }
        }

        protected override void GameTick(IChecksumContext checksumCtx)
        {
        }

        protected override void GameFastForwardTime(MetaDuration elapsedTime)
        {
        }

        public bool IsInBattle => CurrentBattle.IsValid;

        /// <summary>
        /// The player's progress with a hero, created with the starting deck the first time it is asked for.
        /// Only call this from an action or from initialization: it may change the model.
        /// </summary>
        public HeroProgress EnsureHero(HeroId hero)
        {
            if (Heroes.TryGetValue(hero, out HeroProgress progress))
                return progress;

            progress = new HeroProgress { Deck = GameConfig.StartingDeck(hero) };
            Heroes[hero] = progress;
            FillDeedSlots(hero, 0);
            return progress;
        }

        public int LevelOf(HeroId hero)
            => Heroes.TryGetValue(hero, out HeroProgress progress) ? GameConfig.LevelForRenown(progress.TotalRenown) : 1;

        /// <summary>
        /// The island a battle of a hero asks for: <paramref name="asked"/>, the island the request names, if the hero's
        /// level opens it, or else null for any island.
        /// </summary>
        public IslandId IslandToAskFor(HeroId hero, IslandId asked)
            => asked != null && GameConfig.Islands.TryGetValue(asked, out IslandInfo info) && info.IsOpenAt(LevelOf(hero)) ? asked : null;

        /// <summary>
        /// Add Renown to a hero, and the upgrade points of every level it gains with it. Only call this from an action:
        /// it changes the model.
        /// </summary>
        public void AddRenown(HeroId hero, int amount)
        {
            HeroProgress progress = EnsureHero(hero);
            int before = LevelOf(hero);
            progress.TotalRenown += amount;
            int after = LevelOf(hero);
            progress.UpgradePoints += PointsForLevel(after) - PointsForLevel(before);
            PlayerLevel = System.Math.Max(PlayerLevel, after);
            FillDeedSlots(hero, before);
        }

        /// <summary>
        /// Equip unlocked Deeds in a hero's free slots for each level it has gained above <paramref name="levelBefore"/>
        /// (<see cref="SharedGameConfig.FillDeeds"/>), so a Deed or slot that a level opens is in use at once. Equipped
        /// Deeds the current config no longer lets the hero hold are dropped first, so their slots count as free. Only
        /// call this from an action, a migration or initialization: it changes the model.
        /// </summary>
        void FillDeedSlots(HeroId hero, int levelBefore)
        {
            HeroProgress progress = Heroes[hero];
            int level = LevelOf(hero);
            progress.Deeds = GameConfig.HoldableDeeds(hero, level, progress.Deeds);
            GameConfig.FillDeeds(hero, progress.Deeds, levelBefore, level);
        }

        /// <summary>
        /// Whether a hero may have exactly these Deeds equipped: no more than its slots, each one a Deed it has
        /// unlocked, and none twice.
        /// </summary>
        public bool CanEquip(HeroId hero, List<DeedId> deeds)
            => deeds != null && GameConfig.HoldableDeeds(hero, LevelOf(hero), deeds).SequenceEqual(deeds);

        /// <summary>
        /// The Deeds a hero takes into a battle: its equipped Deeds that it may still hold under the current config,
        /// up to its slots. A config change can retire a Deed or move its unlock level, so the list is checked again
        /// here.
        /// </summary>
        public List<DeedId> ResolveDeeds(HeroId hero)
            => Heroes.TryGetValue(hero, out HeroProgress progress) ? GameConfig.HoldableDeeds(hero, LevelOf(hero), progress.Deeds) : new List<DeedId>();

        /// <summary>The gold an upgrade costs this player: less if they have tried it in a battle.</summary>
        public int GoldCost(CardInfo upgrade)
            => GoldCost(upgrade, Heroes.TryGetValue(upgrade.Hero, out HeroProgress progress) && progress.TestDriven.Contains(upgrade.Id));

        /// <summary>The gold an upgrade costs, less if it has been tried in a battle.</summary>
        public int GoldCost(CardInfo upgrade, bool tried)
            => tried ? upgrade.GoldCost * (100 - GameConfig.Global.TestDriveDiscountPercent) / 100 : upgrade.GoldCost;

        /// <summary>Whether the hero has the upgrade points and the gold to buy an upgrade.</summary>
        public bool CanAfford(CardInfo upgrade)
            => Heroes.TryGetValue(upgrade.Hero, out HeroProgress progress) && progress.UpgradePoints >= upgrade.PointCost && progress.Gold >= GoldCost(upgrade);

        /// <summary>Whether an upgrade is the next step for a card the player owns and the hero's level allows it.</summary>
        public bool IsUpgradeAvailable(CardInfo upgrade)
            => upgrade != null && IsUpgradeAvailable(upgrade, LevelOf(upgrade.Hero));

        /// <summary>Whether an upgrade is the next step for a card the player owns at the given level of its hero.</summary>
        public bool IsUpgradeAvailable(CardInfo upgrade, int heroLevel)
        {
            if (upgrade == null || !upgrade.IsUpgrade || !Heroes.TryGetValue(upgrade.Hero, out HeroProgress progress))
                return false;
            return progress.VersionOf(upgrade.Base) == upgrade.Requires && heroLevel >= upgrade.RequiredLevel;
        }

        /// <summary>
        /// The card versions a hero takes into a battle: the owned version of every deck card, with the
        /// test-driven upgrade swapped in when it applies to a card in the deck.
        /// </summary>
        public List<CardId> ResolveDeck(HeroId hero, CardId testDrive)
        {
            List<CardId> cards = new List<CardId>();
            if (!Heroes.TryGetValue(hero, out HeroProgress progress))
                return cards;
            CardInfo trial = testDrive != null && GameConfig.Cards.TryGetValue(testDrive, out CardInfo info) && info.Hero == hero && IsUpgradeAvailable(info) ? info : null;
            foreach (CardId baseCard in progress.Deck)
                cards.Add(trial != null && trial.Base == baseCard ? trial.Id : progress.VersionOf(baseCard));
            return cards;
        }
    }
}
