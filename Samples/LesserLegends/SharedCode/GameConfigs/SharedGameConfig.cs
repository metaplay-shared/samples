using Metaplay.Core.Config;
using System.Collections.Generic;
using System.Linq;

namespace Game.Logic
{
    /// <summary>
    /// Registry for all game configuration data. Every entry is built from the CSV sheet of the same name in
    /// <c>GameConfigSource/</c>.
    /// </summary>
    public class SharedGameConfig : SharedGameConfigBase
    {
        [GameConfigEntry("Global")]
        public GlobalConfig Global { get; private set; } = new GlobalConfig();

        [GameConfigEntry("Heroes")]
        public GameConfigLibrary<HeroId, HeroInfo> Heroes { get; private set; }

        [GameConfigEntry("Cards")]
        [GameConfigEntryTransform(typeof(CardSourceItem))]
        public GameConfigLibrary<CardId, CardInfo> Cards { get; private set; }

        [GameConfigEntry("Deeds")]
        public GameConfigLibrary<DeedId, DeedInfo> Deeds { get; private set; }

        [GameConfigEntry("Enemies")]
        public GameConfigLibrary<EnemyId, EnemyInfo> Enemies { get; private set; }

        [GameConfigEntry("Islands")]
        public GameConfigLibrary<IslandId, IslandInfo> Islands { get; private set; }

        [GameConfigEntry("Levels")]
        public GameConfigLibrary<int, LevelInfo> Levels { get; private set; }

        #region Lookups the rules and the meta screens share

        /// <summary>The hero level a total of Renown reaches.</summary>
        public int LevelForRenown(int totalRenown)
        {
            int level = 1;
            foreach (LevelInfo info in Levels.Values)
            {
                if (totalRenown >= info.TotalRenown && info.Level > level)
                    level = info.Level;
            }
            return level;
        }

        public int MaxLevel
        {
            get
            {
                int max = 1;
                foreach (LevelInfo info in Levels.Values)
                    max = System.Math.Max(max, info.Level);
                return max;
            }
        }

        /// <summary>The base cards of a hero, in sheet order.</summary>
        public List<CardInfo> BaseCardsOf(HeroId hero)
        {
            List<CardInfo> cards = new List<CardInfo>();
            foreach (CardInfo card in Cards.Values)
            {
                if (!card.IsUpgrade && card.Hero == hero)
                    cards.Add(card);
            }
            return cards;
        }

        /// <summary>
        /// The deck a new player has with a hero: the first <see cref="GlobalConfig.DeckSize"/> base cards
        /// that unlock at level 1, in sheet order. Shorter than a full deck only if the hero lacks such cards.
        /// </summary>
        public List<CardId> StartingDeck(HeroId hero)
        {
            List<CardId> deck = new List<CardId>();
            foreach (CardInfo card in BaseCardsOf(hero))
            {
                if (card.UnlockLevel <= 1 && deck.Count < Global.DeckSize)
                    deck.Add(card.Id);
            }
            return deck;
        }

        /// <summary>The islands a hero of <paramref name="level"/> may play: those whose required level it has reached.</summary>
        public List<IslandInfo> IslandsFor(int level)
        {
            List<IslandInfo> islands = new List<IslandInfo>();
            foreach (IslandInfo island in Islands.Values)
            {
                if (island.IsOpenAt(level))
                    islands.Add(island);
            }
            return islands;
        }

        /// <summary>
        /// The hero that partners <paramref name="hero"/> when no other player does: the first other hero in the Heroes
        /// sheet. The sidekick plays it, and so does a solo player as their second hero.
        /// </summary>
        public HeroId PartnerHeroFor(HeroId hero)
        {
            foreach (HeroId candidate in Heroes.Keys)
            {
                if (candidate != hero)
                    return candidate;
            }
            return hero;
        }

        /// <summary>How many Deeds a hero of <paramref name="level"/> can have equipped.</summary>
        public int DeedSlotsAt(int level) => Levels.TryGetValue(level, out LevelInfo info) ? info.DeedSlots : 0;

        /// <summary>The Deeds a hero can ever equip, its own and those for every hero, in sheet order.</summary>
        public List<DeedInfo> DeedsOf(HeroId hero)
        {
            List<DeedInfo> deeds = new List<DeedInfo>();
            foreach (DeedInfo deed in Deeds.Values)
            {
                if (deed.IsFor(hero))
                    deeds.Add(deed);
            }
            return deeds;
        }

        /// <summary>
        /// Equip Deeds in a hero's free slots for each level from <paramref name="fromLevel"/> (exclusive) up to
        /// <paramref name="toLevel"/>, one level at a time, as a hero gaining those levels does. At each level a free
        /// slot takes the most recently unlocked Deed the hero does not hold, in sheet order on a tie.
        /// </summary>
        public void FillDeeds(HeroId hero, List<DeedId> held, int fromLevel, int toLevel)
        {
            // Newest unlock first. The sort is stable, so sheet order breaks ties.
            List<DeedInfo> pool = DeedsOf(hero).OrderByDescending(deed => deed.UnlockLevel).ToList();
            for (int level = fromLevel + 1; level <= toLevel; level++)
            {
                int slots = DeedSlotsAt(level);
                foreach (DeedInfo deed in pool)
                {
                    if (held.Count >= slots)
                        break;
                    if (deed.UnlockLevel <= level && !held.Contains(deed.Id))
                        held.Add(deed.Id);
                }
            }
        }

        /// <summary>
        /// The Deeds of <paramref name="deeds"/> a hero of <paramref name="level"/> may hold, in order: each one that
        /// exists and that it has unlocked, once, up to its slots.
        /// </summary>
        public List<DeedId> HoldableDeeds(HeroId hero, int level, List<DeedId> deeds)
        {
            List<DeedId> holdable = new List<DeedId>();
            int slots = DeedSlotsAt(level);
            foreach (DeedId id in deeds)
            {
                if (holdable.Count < slots && id != null && !holdable.Contains(id) && Deeds.TryGetValue(id, out DeedInfo deed) && deed.IsUnlockedFor(hero, level))
                    holdable.Add(id);
            }
            return holdable;
        }

        /// <summary>The Deeds a hero unlocks by going from <paramref name="fromLevel"/> to <paramref name="toLevel"/>, in sheet order.</summary>
        public List<DeedInfo> DeedsUnlockedBetween(HeroId hero, int fromLevel, int toLevel)
            => DeedsOf(hero).FindAll(deed => deed.UnlockLevel > fromLevel && deed.UnlockLevel <= toLevel);

        /// <summary>The next level above <paramref name="level"/> that opens another Deed slot, or null.</summary>
        public int? NextDeedSlotLevel(int level)
        {
            for (int next = level + 1; next <= MaxLevel; next++)
            {
                if (DeedSlotsAt(next) > DeedSlotsAt(level))
                    return next;
            }
            return null;
        }

        /// <summary>The Deeds a hero of <paramref name="level"/> holds when nobody has chosen them: those it would hold by leveling there.</summary>
        public List<DeedId> DefaultDeeds(HeroId hero, int level)
        {
            List<DeedId> deeds = new List<DeedId>();
            FillDeeds(hero, deeds, 0, level);
            return deeds;
        }

        /// <summary>The upgrades that replace one card version, in sheet order.</summary>
        public List<CardInfo> UpgradesOf(CardId version)
        {
            List<CardInfo> cards = new List<CardInfo>();
            foreach (CardInfo card in Cards.Values)
            {
                if (card.IsUpgrade && card.Requires == version)
                    cards.Add(card);
            }
            return cards;
        }

        #endregion

        /// <summary>
        /// The content rules the build must prove. An error here stops the archive from being written.
        /// </summary>
        public override void BuildTimeValidate(GameConfigValidationResult validationResult)
        {
            base.BuildTimeValidate(validationResult);
            ContentValidator.Validate(this, validationResult);
        }
    }
}
