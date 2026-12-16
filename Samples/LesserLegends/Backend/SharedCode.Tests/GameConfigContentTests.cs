using Metaplay.Core.Config;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// The committed config holds together: every reference points at a row that exists, and the content
    /// rules of <see cref="ContentValidator"/> find nothing wrong with it. The negative controls, which feed the
    /// validator broken sheets, are in <c>tools/GameConfigGen.Tests</c>, where sheets can be built.
    /// </summary>
    [TestFixture]
    public class GameConfigContentTests
    {
        SharedGameConfig _config;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            _config = await TestGameConfig.LoadSharedAsync();
        }

        [Test]
        public void ContentValidator_FindsNoErrorsInTheShippedConfig()
        {
            GameConfigValidationResult result = new GameConfigValidationResult(variantScope: null);
            ContentValidator.Validate(_config, result);

            List<string> errors = result.ValidationMessages
                .Where(message => message.MessageLevel >= GameConfigLogLevel.Warning)
                .Select(message => $"{message.SheetName} '{message.ConfigKey}': {message.Message}")
                .ToList();
            Assert.That(errors, Is.Empty);
        }

        [Test]
        public void EveryHero_HasAFullStartingDeck()
        {
            Assert.That(_config.Heroes.Count, Is.EqualTo(2));
            foreach (HeroInfo hero in _config.Heroes.Values)
            {
                List<CardId> deck = _config.StartingDeck(hero.Id);
                Assert.That(deck, Has.Count.EqualTo(_config.Global.DeckSize), $"{hero.Id}");
                Assert.That(_config.Global.HandSize, Is.LessThanOrEqualTo(deck.Count));
            }
        }

        [Test]
        public void EveryUpgradeChain_LeadsBackToItsBaseCard()
        {
            foreach (CardInfo card in _config.Cards.Values)
            {
                if (!card.IsUpgrade)
                {
                    Assert.That(card.Tier, Is.EqualTo(0), $"{card.Id}");
                    continue;
                }

                CardInfo baseCard = _config.Cards[card.Base];
                Assert.That(baseCard.IsUpgrade, Is.False, $"{card.Id}: its base is a base card");
                Assert.That(card.Hero, Is.EqualTo(baseCard.Hero), $"{card.Id}");
                Assert.That(card.Wind, Is.EqualTo(baseCard.Wind), $"{card.Id}");
                Assert.That(card.Exhaust, Is.EqualTo(baseCard.Exhaust), $"{card.Id}");

                // Walk the chain down to the base card: every step one tier lower.
                CardInfo at    = card;
                int      steps = 0;
                while (at.IsUpgrade)
                {
                    CardInfo required = _config.Cards[at.Requires];
                    Assert.That(required.BaseId, Is.EqualTo(card.Base), $"{card.Id}: {at.Requires} is a version of the same card");
                    Assert.That(at.Tier, Is.EqualTo(required.Tier + 1), $"{card.Id}");
                    Assert.That(at.RequiredLevel, Is.GreaterThanOrEqualTo(required.IsUpgrade ? required.RequiredLevel : 1), $"{at.Id}: a later tier never needs a lower level");
                    at = required;
                    Assert.That(++steps, Is.LessThanOrEqualTo(3), $"{card.Id}: the chain is too long or loops");
                }
                Assert.That(at.Id, Is.EqualTo(card.Base));
                Assert.That(_config.UpgradesOf(card.Requires), Does.Contain(card), $"{card.Id}");
            }
        }

        [Test]
        public void EveryUpgrade_NeedsALevelThatExistsAndCostsGoldAndPoints()
        {
            foreach (CardInfo card in _config.Cards.Values)
            {
                if (!card.IsUpgrade)
                    continue;
                Assert.That(_config.Levels.ContainsKey(card.RequiredLevel), Is.True, $"{card.Id}: level {card.RequiredLevel} exists");
                Assert.That(card.GoldCost, Is.GreaterThan(0), $"{card.Id}");
                Assert.That(card.PointCost, Is.GreaterThan(0), $"{card.Id}");
            }
        }

        [Test]
        public void EveryHero_FillsEveryDeedSlotAtEveryLevel()
        {
            foreach (HeroInfo hero in _config.Heroes.Values)
            {
                for (int level = 1; level <= _config.MaxLevel; level++)
                    Assert.That(_config.DefaultDeeds(hero.Id, level), Has.Count.EqualTo(_config.DeedSlotsAt(level)), $"{hero.Id} at level {level} has a Deed for every slot");
            }
        }

        [Test]
        public void EveryWave_NamesEnemiesAndSpawnPointsThatExist()
        {
            foreach (IslandInfo island in _config.Islands.Values)
            {
                Assert.That(island.Waves, Has.Count.GreaterThanOrEqualTo(_config.Global.RoundCap), $"{island.Id}");
                for (int round = 1; round <= island.Waves.Count; round++)
                {
                    foreach (WaveSpawn spawn in island.WaveFor(round))
                    {
                        Assert.That(_config.Enemies.ContainsKey(spawn.Enemy), Is.True, $"{island.Id} round {round}: {spawn.Enemy}");
                        Assert.That(island.Map.TryGetSpawnPoint(spawn.SpawnPoint, out Hex at), Is.True, $"{island.Id} round {round}: '{spawn.SpawnPoint}'");
                        Assert.That(island.Map.IsStandable(at), Is.True);
                    }
                }
            }
        }

        [Test]
        public void EveryIsland_HasTwoStartsAndRisingScores()
        {
            foreach (IslandInfo island in _config.Islands.Values)
            {
                BattleMap map = island.Map;
                Assert.That(map.HeroStarts[0], Is.Not.EqualTo(map.HeroStarts[1]), $"{island.Id}");
                Assert.That(map.IsStandable(map.HeroStarts[0]), Is.True, $"{island.Id}");
                Assert.That(map.IsStandable(map.HeroStarts[1]), Is.True, $"{island.Id}");
                Assert.That(island.FootnoteScore, Is.LessThan(island.SongScore), $"{island.Id}");
                Assert.That(island.SongScore, Is.LessThan(island.LegendScore), $"{island.Id}");
            }
            Assert.That(_config.Islands.Values.Any(island => island.RequiredLevel <= 1), Is.True, "a new player has an island");
        }

        [Test]
        public void EveryIsland_EveryStandableHexIsReachableFromTheStarts()
        {
            // A hex no figure can walk to would hold a spawned enemy forever and keep the party from a kill.
            foreach (IslandInfo island in _config.Islands.Values)
            {
                BattleMap map = island.Map;
                HashSet<Hex> reached = new HashSet<Hex> { map.HeroStarts[0] };
                Queue<Hex> open = new Queue<Hex>(reached);
                while (open.Count > 0)
                {
                    Hex at = open.Dequeue();
                    for (int direction = 0; direction < 6; direction++)
                    {
                        Hex next = at.Neighbor(direction);
                        if (map.IsStandable(next) && reached.Add(next))
                            open.Enqueue(next);
                    }
                }
                foreach ((Hex hex, Terrain _) in map.Cells)
                {
                    if (map.IsStandable(hex))
                        Assert.That(reached, Does.Contain(hex), $"{island.Id}: {hex} cannot be reached");
                }
            }
        }

        [Test]
        public void Levels_RiseAndStartAtZero()
        {
            int previous = -1;
            for (int level = 1; level <= _config.MaxLevel; level++)
            {
                Assert.That(_config.Levels.ContainsKey(level), Is.True, $"level {level}");
                Assert.That(_config.Levels[level].TotalRenown, Is.GreaterThan(previous), $"level {level}");
                previous = _config.Levels[level].TotalRenown;
            }
            Assert.That(_config.Levels[1].TotalRenown, Is.EqualTo(0));
        }

        [Test]
        public void LevelForRenown_RisesExactlyAtEachLevelsTotal_AndStopsAtTheMaxLevel()
        {
            for (int level = 2; level <= _config.MaxLevel; level++)
            {
                int total = _config.Levels[level].TotalRenown;
                Assert.That(_config.LevelForRenown(total - 1), Is.EqualTo(level - 1), $"one Renown short of level {level}");
                Assert.That(_config.LevelForRenown(total), Is.EqualTo(level), $"level {level}'s total");
            }
            Assert.That(_config.LevelForRenown(0), Is.EqualTo(1));
            Assert.That(_config.LevelForRenown(int.MaxValue), Is.EqualTo(_config.MaxLevel));
        }
    }
}
