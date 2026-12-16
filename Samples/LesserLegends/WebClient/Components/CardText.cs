using Game.Logic;

namespace WebClient.Components;

/// <summary>How the screens put card steps and other battle numbers into words.</summary>
public static class CardText
{
    /// <summary>What a step does beyond its number, as <see cref="Modifiers"/> lists it.</summary>
    public enum Modifier { Jump, Area, Range, Targets, Push, Self }

    /// <summary>One step in words, for example "Attack 3 · Range 3 · 2 targets · Push 1" or "Move 4 · Jump".</summary>
    public static string Step(ActionStep step)
    {
        List<string> parts = new List<string> { Head(step) };
        foreach (Modifier modifier in Modifiers(step))
            parts.Add(Words(step, modifier));
        return string.Join(" · ", parts);
    }

    /// <summary>A step's kind and number in words, for example "Attack 3" or "Draw a card".</summary>
    public static string Head(ActionStep step) => step.Op switch
    {
        StepOp.Move   => $"Move {step.Amount}",
        StepOp.Attack => $"Attack {step.Amount}",
        StepOp.Heal   => $"Heal {step.Amount}",
        StepOp.Draw   => step.Amount == 1 ? "Draw a card" : $"Draw {step.Amount} cards",
        StepOp.Shield => $"Shield {step.Amount}",
        _             => "",
    };

    /// <summary>
    /// A step's modifiers, in the order they are named: a move that jumps; an attack on every adjacent enemy, or its
    /// range past adjacent, its number of targets and its push; a heal's range, or the hero itself.
    /// </summary>
    public static List<Modifier> Modifiers(ActionStep step)
    {
        List<Modifier> modifiers = new List<Modifier>();
        switch (step.Op)
        {
            case StepOp.Move:
                if (step.Jump)
                    modifiers.Add(Modifier.Jump);
                break;
            case StepOp.Attack:
                if (step.Area)
                    modifiers.Add(Modifier.Area);
                else if (step.Range > 1)
                    modifiers.Add(Modifier.Range);
                if (step.Targets > 1)
                    modifiers.Add(Modifier.Targets);
                if (step.Push > 0)
                    modifiers.Add(Modifier.Push);
                break;
            case StepOp.Heal:
                modifiers.Add(step.Range > 0 ? Modifier.Range : Modifier.Self);
                break;
        }
        return modifiers;
    }

    /// <summary>The number of a modifier on a step, or 0 for a modifier without one.</summary>
    public static int Value(ActionStep step, Modifier modifier) => modifier switch
    {
        Modifier.Range   => step.Range,
        Modifier.Targets => step.Targets,
        Modifier.Push    => step.Push,
        _                => 0,
    };

    /// <summary>A modifier of a step in words, for example "Range 3" or "all adjacent".</summary>
    public static string Words(ActionStep step, Modifier modifier) => modifier switch
    {
        Modifier.Jump    => "Jump",
        Modifier.Area    => "all adjacent",
        Modifier.Range   => $"Range {step.Range}",
        Modifier.Targets => $"{step.Targets} targets",
        Modifier.Push    => $"Push {step.Push}",
        _                => "self",
    };

    public static string Wind(WindName wind) => wind == WindName.None ? null : wind.ToString();

    public static string Tier(LegendTier tier) => tier switch
    {
        LegendTier.Legend   => "Legend",
        LegendTier.Song     => "Song",
        LegendTier.Footnote => "Footnote",
        _                   => "Untold",
    };

    public static string Outcome(BattleOutcome outcome) => outcome switch
    {
        BattleOutcome.Completed => "The tale is told",
        BattleOutcome.Retreated => "The party retreated",
        BattleOutcome.Wiped     => "The party has fallen",
        BattleOutcome.Abandoned => "Abandoned",
        _                       => "",
    };

    public static string Refusal(BattleRefusal refusal) => refusal switch
    {
        BattleRefusal.WrongPhase  => "That is not possible in this phase.",
        BattleRefusal.NotYourTurn => "It is not your turn.",
        BattleRefusal.Illegal     => "The rules do not allow that.",
        BattleRefusal.NotASeat    => "You have no seat in this battle.",
        _                         => null,
    };

    /// <summary>A number of seconds as m:ss.</summary>
    public static string Clock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";
}
