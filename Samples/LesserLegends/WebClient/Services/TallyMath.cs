using System;
using System.Collections.Generic;

namespace WebClient.Services;

/// <summary>Where a hero's level bar stands while Renown pours into it.</summary>
/// <param name="Level">The level shown in the badge.</param>
/// <param name="Total">The total Renown poured so far.</param>
/// <param name="Earned">Renown earned toward the next level.</param>
/// <param name="Needed">Renown the next level needs from the start of this one, or 0 at the highest level.</param>
public readonly record struct LevelBarState(int Level, int Total, int Earned, int Needed)
{
    /// <summary>How full the bar is, from 0 to 1. A hero at the highest level has a full bar.</summary>
    public double Fill => Needed <= 0 ? 1 : Math.Clamp(Earned / (double)Needed, 0, 1);

    public bool IsHighest => Needed <= 0;

    /// <summary>What the bar shows beside it: the Renown toward the next level, or that this is the highest.</summary>
    public string Text => IsHighest ? "Highest level" : $"{Earned} / {Needed} Renown to level {Level + 1}";
}

/// <summary>
/// The numbers the post-battle tally animates, as plain arithmetic with no models, so they can be tested without a
/// browser. Progress runs from 0 at the start of a count to 1 at its end.
/// </summary>
public static class TallyMath
{
    /// <summary>A soft stop: quick at the start, slowing into the end.</summary>
    public static double EaseOut(double progress)
    {
        double p = Math.Clamp(progress, 0, 1);
        return 1 - (1 - p) * (1 - p) * (1 - p);
    }

    /// <summary>How far a step that runs from <paramref name="startMs"/> to <paramref name="endMs"/> has come at <paramref name="nowMs"/>.</summary>
    public static double Progress(double nowMs, double startMs, double endMs)
        => endMs <= startMs ? (nowMs >= endMs ? 1 : 0) : Math.Clamp((nowMs - startMs) / (endMs - startMs), 0, 1);

    /// <summary>A number counting from <paramref name="from"/> to <paramref name="to"/>, eased. It reaches <paramref name="to"/> exactly at the end.</summary>
    public static int CountUp(int from, int to, double progress)
        => progress >= 1 ? to : from + (int)Math.Round((to - from) * EaseOut(progress));

    /// <summary>
    /// The level bar after part of a battle's Renown has poured in. <paramref name="levelTotals"/> holds the total
    /// Renown each level needs, in order from level 1 (which needs 0).
    /// </summary>
    public static LevelBarState LevelBar(IReadOnlyList<int> levelTotals, int totalBefore, int gained, double progress)
    {
        int total = totalBefore + CountUp(0, gained, progress);
        int level = 1;
        while (level < levelTotals.Count && total >= levelTotals[level])
            level++;
        if (level >= levelTotals.Count)
            return new LevelBarState(level, total, 0, 0);
        int start = levelTotals[level - 1];
        return new LevelBarState(level, total, total - start, levelTotals[level] - start);
    }
}
