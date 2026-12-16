using Game.Logic;
using System.Collections.Generic;

namespace WebClient.Services;

/// <summary>Whether the battle screen takes this player's input, and if not, why.</summary>
public enum InputReadiness
{
    /// <summary>No battle, no seat, or the battle has ended.</summary>
    None,
    /// <summary>An event that changes what this player can choose is still waiting or playing back.</summary>
    Playback,
    /// <summary>An intent was sent and its answer has not come yet (<see cref="BattleService.IsAnswerPending"/>).</summary>
    Awaiting,
    /// <summary>Nothing is pending: what the screen offers is what the battle allows.</summary>
    Ready,
}

/// <summary>What a click on a hex of the board does.</summary>
public enum HexClickKind
{
    /// <summary>Nothing: the hex is not a choice, or the screen does not take input.</summary>
    None,
    /// <summary>Send the intent that picks the hex for the current step.</summary>
    Send,
    /// <summary>Control the hero standing on the hex.</summary>
    Switch,
}

/// <summary>What a click on a hex does: its kind, with the intent to send or the seat to control.</summary>
public readonly record struct HexClick(HexClickKind Kind, BattleIntent Intent = null, int Seat = BattleSeats.None)
{
    public static readonly HexClick None = new HexClick(HexClickKind.None);
}

/// <summary>
/// The battle screen's input decisions, from plain facts so they need no browser (BattleInputRulesTests). Every
/// control takes input by the same rule, <see cref="TakesInput"/>, and a click on the board means one thing,
/// <see cref="Resolve"/>.
/// </summary>
public static class BattleInputRules
{
    /// <summary>
    /// The battle a seat's controls and status read: <paramref name="controls"/>, the battle the controls read, for the
    /// seat controlled (<paramref name="seat"/>), and the battle as shown for another.
    /// </summary>
    public static BattleModel ModelFor(int forSeat, int seat, BattleModel controls, BattleModel shown) => forSeat == seat ? controls : shown;

    /// <summary>The hero of <paramref name="seat"/> in <paramref name="controls"/>, or null.</summary>
    public static HeroState HeroOf(BattleModel controls, int seat)
        => controls is BattleModel model && seat >= 0 && seat < model.Heroes.Count ? model.Heroes[seat] : null;

    /// <summary>Whether the screen takes input, from what the battle service and the presenter know.</summary>
    public static InputReadiness Readiness(bool attached, int seat, bool ended, bool holdsInput, bool answerPending)
    {
        if (!attached || seat < 0 || ended)
            return InputReadiness.None;
        if (holdsInput)
            return InputReadiness.Playback;
        return answerPending ? InputReadiness.Awaiting : InputReadiness.Ready;
    }

    /// <summary>Whether the controls may send an intent: nothing is waiting or playing back.</summary>
    public static bool TakesInput(InputReadiness readiness) => readiness == InputReadiness.Ready;

    /// <summary>
    /// What a click on <paramref name="hex"/> does. A hex the current step offers sends its intent. A hero on any
    /// other hex is controlled instead. Nothing happens while the screen does not take input: until an answer and its
    /// events are in, the next step's choices are not listed yet, and a click meant for one of them, such as a heal on
    /// the partner after an attack, must not switch heroes.
    /// </summary>
    /// <param name="choices">The current step's choices, by hex: empty while the screen does not take input.</param>
    /// <param name="heroSeatAt">The seat of the hero standing on the hex, if one does.</param>
    /// <param name="seat">The seat this player controls.</param>
    public static HexClick Resolve(InputReadiness readiness, IReadOnlyDictionary<Hex, BattleIntent> choices, Hex hex, int? heroSeatAt, int seat)
    {
        if (!TakesInput(readiness))
            return HexClick.None;
        if (choices.TryGetValue(hex, out BattleIntent intent))
            return new HexClick(HexClickKind.Send, intent);
        if (heroSeatAt is int other && other != seat)
            return new HexClick(HexClickKind.Switch, Seat: other);
        return HexClick.None;
    }
}
