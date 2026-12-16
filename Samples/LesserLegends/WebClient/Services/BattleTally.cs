using Game.Logic;
using Metaplay.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace WebClient.Services;

/// <summary>One line of the tally's score ledger, above the final score.</summary>
public sealed record TallyLine(string Label, string Value);

/// <summary>Something a hero's new level opened, shown as a chip under its level bar.</summary>
/// <param name="Kind">The chip's short label, such as "New card".</param>
/// <param name="Text">What was opened.</param>
/// <param name="Style">The chip's modifier class: card, island, points, deed or afford.</param>
public sealed record TallyUnlock(string Kind, string Text, string Style);

/// <summary>One of the player's heroes in the tally, and the Renown and gold it was paid.</summary>
public sealed record TallyHero(HeroId Hero, string Name, int TotalBefore, int Renown, int LevelBefore, int GoldBefore, List<TallyUnlock> Unlocks);

/// <summary>
/// What the post-battle tally shows: how the score was made, the tier it reached, and the Renown and gold each of the
/// player's heroes was paid. It is computed once, when the battle has ended, from the battle and the player's
/// account. The account may already hold the battle's record, or may not yet, so the values before the battle are
/// worked back from the result when it does.
/// </summary>
public sealed class BattleTally
{
    public BattleOutcome   Outcome      { get; init; }
    public LegendTier      Tier         { get; init; }
    public string          IslandName   { get; init; }
    public int             FinalScore   { get; init; }
    public int             FootnoteScore { get; init; }
    public int             SongScore    { get; init; }
    public int             LegendScore  { get; init; }
    public List<TallyLine> Lines        { get; init; } = new List<TallyLine>();
    /// <summary>The gold the party looted, which each of the player's heroes is paid.</summary>
    public int             Gold         { get; init; }
    public List<TallyHero> Heroes       { get; init; } = new List<TallyHero>();
    /// <summary>The total Renown each level needs, from level 1.</summary>
    public int[]           LevelTotals  { get; init; } = Array.Empty<int>();

    /// <summary>The total Renown each level needs, in order from level 1, as <see cref="TallyMath.LevelBar"/> takes it.</summary>
    public static int[] LevelTotalsOf(SharedGameConfig config)
        => config.Levels.Values.OrderBy(level => level.Level).Select(level => level.TotalRenown).ToArray();

    public static BattleTally Build(BattleModel battle, EntityId battleId, PlayerModel player, IReadOnlyList<int> mySeats)
    {
        SharedGameConfig config = player.GameConfig;
        BattleResult     result = battle.Result;
        bool recorded = player.History.Any(record => record.BattleId == battleId);
        // An abandoned battle pays nothing and scores nothing, so its tally has no ledger.
        int  renown   = result.Renown;
        int  gold     = result.Gold;

        List<TallyLine> lines = new List<TallyLine>();
        if (result.Outcome != BattleOutcome.Abandoned)
        {
            // The battle's score is what the kills earned less what downed heroes lost of it.
            lines.Add(new TallyLine($"Battle score: {Plural(result.Kills, "bandit")} felled in {Plural(result.Rounds, "round")}", battle.Score.ToString()));
            int change = result.FinalScore - battle.Score;
            if (result.Outcome == BattleOutcome.Wiped)
                lines.Add(new TallyLine("The party fell: part of the score is kept", Signed(change)));
            else
            {
                (int hp, int maxHp) = BattleRules.PartyHealth(battle);
                // The score falls with the health the party lost.
                lines.Add(new TallyLine($"Health lost: {maxHp - hp} of {maxHp}", Signed(change)));
            }
        }

        List<TallyHero> heroes = new List<TallyHero>();
        foreach (int seat in mySeats)
        {
            if (seat < 0 || seat >= battle.Seats.Count || battle.Seats[seat].Hero is not HeroId heroId || !config.Heroes.TryGetValue(heroId, out HeroInfo info))
                continue;
            HeroProgress progress    = player.Heroes.TryGetValue(heroId, out HeroProgress known) ? known : null;
            int          total       = progress?.TotalRenown ?? 0;
            int          totalBefore = recorded ? total - renown : total;
            int          levelBefore = config.LevelForRenown(totalBefore);
            int          levelAfter  = config.LevelForRenown(totalBefore + renown);
            int          gained      = player.PointsForLevel(levelAfter) - player.PointsForLevel(levelBefore);
            int          points      = (progress?.UpgradePoints ?? 0) + (recorded ? 0 : gained);
            int          goldBefore  = (progress?.Gold ?? 0) - (recorded ? gold : 0);
            // A battle that pays records its test drive as tried, which discounts it, when the account takes the result.
            CardId justTried = !recorded && result.Outcome != BattleOutcome.Abandoned ? battle.Seats[seat].TestDrive : null;
            List<TallyUnlock> unlocks = Unlocks(config, heroId, levelBefore, levelAfter, gained);
            if (progress != null && AffordableUpgrade(config, player, progress, heroId, levelAfter, points, goldBefore + gold, justTried) is TallyUnlock afford)
                unlocks.Add(afford);
            heroes.Add(new TallyHero(heroId, info.Name, totalBefore, renown, levelBefore, goldBefore, unlocks));
        }

        IslandInfo island = battle.IslandInfo;
        return new BattleTally
        {
            Outcome       = result.Outcome,
            Tier          = result.Tier,
            IslandName    = island?.Name ?? "",
            FinalScore    = result.FinalScore,
            FootnoteScore = island?.FootnoteScore ?? 0,
            SongScore     = island?.SongScore ?? 0,
            LegendScore   = island?.LegendScore ?? 0,
            Lines         = lines,
            Gold          = gold,
            Heroes        = heroes,
            LevelTotals   = LevelTotalsOf(config),
        };
    }

    /// <summary>
    /// What a hero's new levels opened: the upgrade points they granted, and the Deeds, Deed slots, cards, islands and
    /// upgrade tiers they reached.
    /// </summary>
    static List<TallyUnlock> Unlocks(SharedGameConfig config, HeroId hero, int levelBefore, int levelAfter, int pointsGained)
    {
        List<TallyUnlock> unlocks = new List<TallyUnlock>();
        bool Opened(int level) => level > levelBefore && level <= levelAfter;

        if (pointsGained > 0)
            unlocks.Add(new TallyUnlock($"+{pointsGained}", pointsGained == 1 ? "upgrade point" : "upgrade points", "points"));
        int slotsGained = config.DeedSlotsAt(levelAfter) - config.DeedSlotsAt(levelBefore);
        if (slotsGained > 0)
            unlocks.Add(new TallyUnlock($"+{slotsGained}", slotsGained == 1 ? "Deed slot" : "Deed slots", "deed"));
        foreach (DeedInfo deed in config.DeedsUnlockedBetween(hero, levelBefore, levelAfter))
            unlocks.Add(new TallyUnlock("New Deed", deed.Name, "deed"));
        foreach (CardInfo card in config.BaseCardsOf(hero).Where(card => Opened(card.UnlockLevel)))
            unlocks.Add(new TallyUnlock("New card", card.Name, "card"));
        foreach (IslandInfo island in config.Islands.Values.Where(island => island.IsOpenAt(levelAfter) && !island.IsOpenAt(levelBefore)))
            unlocks.Add(new TallyUnlock("New island", island.Name, "island"));
        foreach (int tier in config.Cards.Values.Where(card => card.IsUpgrade && card.Hero == hero && card.Tier > 1 && Opened(card.RequiredLevel))
                                                 .Select(card => card.Tier).Distinct().Order())
            unlocks.Add(new TallyUnlock("Opened", $"tier {tier} upgrades", "points"));
        return unlocks;
    }

    /// <summary>
    /// The first upgrade the hero can buy with the points and gold it has after the battle, at its price then, or null.
    /// <paramref name="justTried"/> is an upgrade the battle test-drove that the account does not hold as tried yet.
    /// </summary>
    static TallyUnlock AffordableUpgrade(SharedGameConfig config, PlayerModel player, HeroProgress progress, HeroId hero, int level,
                                         int points, int gold, CardId justTried)
    {
        foreach (CardInfo card in config.Cards.Values)
        {
            if (card.Hero != hero || !player.IsUpgradeAvailable(card, level) || card.PointCost > points)
                continue;
            int cost = player.GoldCost(card, progress.TestDriven.Contains(card.Id) || card.Id == justTried);
            if (cost <= gold)
                return new TallyUnlock("Can afford", $"{card.Name} · {cost} gold", "afford");
        }
        return null;
    }

    static string Plural(int count, string word) => count == 1 ? $"1 {word}" : $"{count} {word}s";

    // A minus sign, not a hyphen, for a loss.
    static string Signed(int value) => value < 0 ? $"−{-value}" : $"+{value}";
}
