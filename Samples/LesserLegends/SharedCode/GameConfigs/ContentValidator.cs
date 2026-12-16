using Metaplay.Core.Config;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// The content rules a config build must prove, beyond what each row's own parsing checks. Every message
    /// names the sheet, the row and what is wrong with it.
    /// </summary>
    public static class ContentValidator
    {
        public static void Validate(SharedGameConfig config, GameConfigValidationResult result)
        {
            GlobalConfig global = config.Global;
            if (global.HandSize < 1 || global.HandSize > global.DeckSize)
                Error(result, "Global", "HandSize", $"HandSize {global.HandSize} must be between 1 and DeckSize {global.DeckSize}.");
            if (global.MaxHandSize < global.HandSize)
                Error(result, "Global", "MaxHandSize", $"MaxHandSize {global.MaxHandSize} must be at least HandSize {global.HandSize}.");
            if (global.CardsPerTurn < 1)
                Error(result, "Global", "CardsPerTurn", "CardsPerTurn must be at least 1.");
            if (global.RoundCap < 1)
                Error(result, "Global", "RoundCap", "RoundCap must be at least 1.");
            if (global.HistoryLength < 1 || global.HistoryLength > PlayerModel.MaxHistoryLength)
                Error(result, "Global", "HistoryLength", $"HistoryLength {global.HistoryLength} must be between 1 and {PlayerModel.MaxHistoryLength}.");

            ValidateCards(config, result);
            ValidateHeroes(config, result);
            ValidateIslands(config, result);

            if (global.PointsPerLevel < 0)
                Error(result, "Global", "PointsPerLevel", "PointsPerLevel must not be negative.");
            if (global.CollisionDamage < 0)
                Error(result, "Global", "CollisionDamage", "CollisionDamage must not be negative.");
            foreach (EnemyInfo enemy in config.Enemies.Values)
            {
                if (enemy.Gold < 0)
                    Error(result, "Enemies", enemy.Id.ToString(), "Gold must not be negative.");
                if (enemy.Rally < 0)
                    Error(result, "Enemies", enemy.Id.ToString(), "Rally must not be negative.");
                // The text is what tells the player the amount, so it cannot fall behind the number.
                if (enemy.Rally > 0 && !(enemy.Text ?? "").Contains(enemy.Rally.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                    Error(result, "Enemies", enemy.Id.ToString(), $"Text must state the Rally amount {enemy.Rally}.");
            }

            if (!config.Levels.TryGetValue(1, out LevelInfo first) || first.TotalRenown != 0)
                Error(result, "Levels", "1", "Level 1 must exist and need 0 Renown.");
            // The level bars read the levels as a list, so they must run 1, 2, 3... with each needing more Renown.
            for (int level = 2; level <= config.Levels.Count; level++)
            {
                if (!config.Levels.TryGetValue(level, out LevelInfo info) || !config.Levels.TryGetValue(level - 1, out LevelInfo previous))
                    Error(result, "Levels", level.ToString(), $"The levels must run from 1 with none missing, but level {level} is not there.");
                else if (info.TotalRenown <= previous.TotalRenown)
                    Error(result, "Levels", level.ToString(), $"Level {level} must need more Renown than level {level - 1}.");
                else if (info.DeedSlots < previous.DeedSlots)
                    Error(result, "Levels", level.ToString(), $"Level {level} must have at least the Deed slots of level {level - 1}.");
            }
            foreach (LevelInfo info in config.Levels.Values)
            {
                if (info.DeedSlots < 0 || info.DeedSlots > HeroProgress.MaxDeedSlots)
                    Error(result, "Levels", info.Level.ToString(), $"DeedSlots {info.DeedSlots} must be between 0 and {HeroProgress.MaxDeedSlots}.");
            }

            ValidateDeeds(config, result);
        }

        static void ValidateDeeds(SharedGameConfig config, GameConfigValidationResult result)
        {
            foreach (DeedInfo deed in config.Deeds.Values)
            {
                string row = deed.Id.ToString();
                if (deed.Hero != null && !config.Heroes.ContainsKey(deed.Hero))
                    Error(result, "Deeds", row, $"Hero '{deed.Hero}' is not in the Heroes sheet. Leave it empty for a Deed every hero can equip.");
                if (deed.UnlockLevel < 1 || deed.UnlockLevel > config.MaxLevel)
                    Error(result, "Deeds", row, $"UnlockLevel {deed.UnlockLevel} must be between 1 and the highest level, {config.MaxLevel}.");
                if (string.IsNullOrWhiteSpace(deed.Name) || string.IsNullOrWhiteSpace(deed.Text))
                    Error(result, "Deeds", row, "A Deed needs a Name and a Text.");
            }
        }

        static void Error(GameConfigValidationResult result, string sheet, string row, string message)
            => result.Error(sheet, row, message);

        static void ValidateCards(SharedGameConfig config, GameConfigValidationResult result)
        {
            foreach (CardInfo card in config.Cards.Values)
            {
                string row = card.Id.ToString();
                if (card.Hero == null || !config.Heroes.ContainsKey(card.Hero))
                    Error(result, "Cards", row, $"Hero '{card.Hero}' is not in the Heroes sheet.");
                if (card.Steps == null || card.Steps.Count == 0)
                    Error(result, "Cards", row, "Steps must have at least one step.");

                if (!card.IsUpgrade)
                {
                    if (card.Requires != null || card.Tier != 0 || card.GoldCost != 0 || card.PointCost != 0)
                        Error(result, "Cards", row, "A base card has no Requires, Tier, Gold or Points.");
                    continue;
                }

                if (!config.Cards.TryGetValue(card.Base, out CardInfo baseCard) || baseCard.IsUpgrade)
                {
                    Error(result, "Cards", row, $"Base '{card.Base}' is not a base card.");
                    continue;
                }
                if (card.Requires == null || !config.Cards.TryGetValue(card.Requires, out CardInfo required))
                {
                    Error(result, "Cards", row, $"Requires '{card.Requires}' is not a card.");
                    continue;
                }
                if (required.BaseId != card.Base)
                    Error(result, "Cards", row, $"Requires '{card.Requires}' is not a version of base card '{card.Base}'.");
                if (card.Tier != required.Tier + 1)
                    Error(result, "Cards", row, $"Tier {card.Tier} must be one above the tier of '{card.Requires}' ({required.Tier}).");
                if (card.Hero != baseCard.Hero || card.Wind != baseCard.Wind || card.Exhaust != baseCard.Exhaust)
                    Error(result, "Cards", row, "An upgrade keeps its base card's Hero, Wind and Exhaust.");
                if (card.GoldCost <= 0 || card.PointCost <= 0 || card.RequiredLevel < 1)
                    Error(result, "Cards", row, "An upgrade needs Gold and Points above 0 and a RequiredLevel of at least 1.");
            }
        }

        static void ValidateHeroes(SharedGameConfig config, GameConfigValidationResult result)
        {
            foreach (HeroInfo hero in config.Heroes.Values)
            {
                int starting = config.StartingDeck(hero.Id).Count;
                if (starting < config.Global.DeckSize)
                    Error(result, "Heroes", hero.Id.ToString(), $"The hero has {starting} cards at level 1 but a deck needs {config.Global.DeckSize}.");
                if (hero.Hp < 1)
                    Error(result, "Heroes", hero.Id.ToString(), "Hp must be at least 1.");
            }
        }

        static void ValidateIslands(SharedGameConfig config, GameConfigValidationResult result)
        {
            // Felled enemies keep their place in the battle's figure list, so every spawn of a battle counts.
            int  maxEnemies       = BattleModel.MaxFigures - BattleSeats.Count;
            bool anyForNewPlayers = false;
            foreach (IslandInfo island in config.Islands.Values)
            {
                string row    = island.Id.ToString();
                int    spawns = 0;
                anyForNewPlayers |= island.RequiredLevel <= 1;

                int heroStarts = 0;
                foreach (string mapRow in island.Rows)
                {
                    foreach (char ch in mapRow)
                    {
                        if (ch == '1' || ch == '2')
                            heroStarts++;
                        else if ("_.#T~".IndexOf(ch) < 0 && (ch < 'a' || ch > 'z'))
                            Error(result, "Islands", row, $"Rows has the unknown map character '{ch}'.");
                    }
                }
                if (heroStarts != 2)
                    Error(result, "Islands", row, "Rows must mark exactly one start hex '1' and one start hex '2'.");

                if (island.Waves.Count < config.Global.RoundCap)
                    Error(result, "Islands", row, $"Waves has {island.Waves.Count} entries but the battle runs for {config.Global.RoundCap} rounds.");
                BattleMap map = island.Map;
                for (int round = 1; round <= config.Global.RoundCap; round++)
                    spawns += island.WaveFor(round).Count;
                if (spawns > maxEnemies)
                    Error(result, "Islands", row, $"Waves spawn {spawns} enemies in {config.Global.RoundCap} rounds but a battle holds at most {maxEnemies}.");
                foreach (string wave in island.Waves)
                {
                    foreach (string word in (wave ?? string.Empty).Split(' ', System.StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] parts = word.Split('@');
                        if (parts.Length != 2 || parts[1].Length != 1)
                            Error(result, "Islands", row, $"Wave entry '{word}' must be written enemy@spawnpoint.");
                        else if (!config.Enemies.ContainsKey(EnemyId.FromString(parts[0])))
                            Error(result, "Islands", row, $"Wave entry '{word}' names an enemy that is not in the Enemies sheet.");
                        else if (!map.HasSpawnPoint(parts[1][0]))
                            Error(result, "Islands", row, $"Wave entry '{word}' names a spawn point the map does not have.");
                    }
                }

                if (!(island.FootnoteScore > 0 && island.SongScore > island.FootnoteScore && island.LegendScore > island.SongScore))
                    Error(result, "Islands", row, "Scores must rise: 0 < FootnoteScore < SongScore < LegendScore.");
            }
            if (!anyForNewPlayers)
                Error(result, "Islands", "*", "At least one island must have RequiredLevel 1.");
        }
    }
}
