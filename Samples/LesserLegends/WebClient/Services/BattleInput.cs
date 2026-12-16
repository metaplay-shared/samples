using Game.Logic;
using System.Collections.Generic;

namespace WebClient.Services;

/// <summary>What this player can pick for the current step: the intent each hex sends, and the board's marks for them.</summary>
public sealed record StepChoices(Dictionary<Hex, BattleIntent> Intents, List<BoardHighlight> Highlights)
{
    public static readonly StepChoices Empty = new StepChoices(new Dictionary<Hex, BattleIntent>(), new List<BoardHighlight>());
}

/// <summary>
/// The battle screen's input: which battle the controls for this player's hero read, whether the screen takes input,
/// the current step's choices, and what a click on the board does. Every control sends through <see cref="TrySend"/>,
/// so all of them follow one rule (<see cref="BattleInputRules"/>). Hero switches by Tab and the plaques are deliberate
/// and go straight to <see cref="BattleService.SelectSeat"/>.
/// </summary>
public sealed class BattleInput
{
    readonly BattleService _battle;
    StepChoices _choices;
    (BattleModel Model, int ActionCount, int Seat) _choicesFor;

    public BattleInput(BattleService battle) => _battle = battle;

    /// <summary>Forget the choices listed, which hold the battle they were listed for. Called when the battle is detached.</summary>
    public void Reset()
    {
        _choices    = null;
        _choicesFor = default;
    }

    BattlePresenter Presenter => _battle.Presenter;
    int             Seat      => _battle.Seat;

    /// <summary>
    /// The battle the controls for this player's hero read: the hand, the cards left, the step and its choices. While an
    /// event holds input, that is the battle the board is about to show: the copy stored with a held event that waits
    /// behind the partner's play, and otherwise the battle as shown, so the controls never show an outcome before the
    /// board plays it. Once nothing holds input, it is the model itself, so the player acts on the battle the host checks
    /// intents against. The partner's play still being played back cannot change this hero's hand, but its moves and
    /// kills can change a step's choices before the board shows them.
    /// </summary>
    public BattleModel Controls => Presenter.HoldsInput ? Presenter.HeldAhead ?? _battle.Shown : _battle.LiveModel;

    /// <summary>The battle a seat's controls and status read: <see cref="Controls"/> for the hero controlled, the battle as shown for another.</summary>
    public BattleModel ModelFor(int seat) => BattleInputRules.ModelFor(seat, Seat, Controls, _battle.Shown);

    /// <summary>The hero this player controls, in <see cref="Controls"/>, or null.</summary>
    public HeroState Hero => BattleInputRules.HeroOf(Controls, Seat);

    public InputReadiness Readiness => BattleInputRules.Readiness(
        _battle.IsAttached, Seat, Controls?.IsEnded ?? true, Presenter.HoldsInput, _battle.IsAnswerPending);

    /// <summary>Whether the controls may send an intent (<see cref="BattleInputRules.TakesInput"/>).</summary>
    public bool TakesInput => BattleInputRules.TakesInput(Readiness);

    /// <summary>This player's hero is acting in the party turn and the screen takes its decision.</summary>
    public bool CanAct => TakesInput && Controls.IsHeroActing(Seat);

    /// <summary>A hero this player plays is acting, so the player's turn can still be ended, and the screen takes that.</summary>
    public bool CanEndTurn => TakesInput && BattleRules.IsPlayerActing(Controls, Seat);

    /// <summary>Whether a control may send <paramref name="intent"/>: the screen takes input and the battle would accept it.</summary>
    public bool Allows(BattleIntent intent) => TakesInput && _battle.CanSend(intent);

    /// <summary>Send <paramref name="intent"/> if <see cref="Allows"/> does. A second click before the first is answered sends nothing.</summary>
    public bool TrySend(BattleIntent intent)
    {
        if (!Allows(intent))
            return false;
        _battle.Send(intent);
        return true;
    }

    /// <summary>
    /// The current step's choices, empty when this player cannot act. They change only with the model's actions, the seat
    /// controlled and whether the screen takes input, so they are listed once for each of those: listing moves floods the map.
    /// </summary>
    public StepChoices Choices()
    {
        // Without input there are no choices. The same empty list each time tells the board nothing changed, so the
        // copies of the model the presenter shows during playback do not each push a new state to the board.
        if (!CanAct)
            return StepChoices.Empty;
        BattleModel model = Controls;
        (BattleModel, int, int) state = (model, model.ActionCount, Seat);
        if (_choices != null && _choicesFor == state)
            return _choices;
        _choices    = ChoicesOf(model, Seat);
        _choicesFor = state;
        return _choices;
    }

    /// <summary>The choices of the current step of the hero of <paramref name="seat"/>, as the battle stands, whether or not the screen takes input.</summary>
    public static StepChoices ChoicesOf(BattleModel model, int seat)
    {
        Dictionary<Hex, BattleIntent> intents    = new Dictionary<Hex, BattleIntent>();
        List<BoardHighlight>          highlights = new List<BoardHighlight>();
        if (BattleRules.CurrentStep(model, seat) is ActionStep step)
        {
            string kind = step.Op.ToString().ToLowerInvariant();
            void Add(Hex hex, BattleIntent intent)
            {
                intents[hex] = intent;
                highlights.Add(new BoardHighlight(hex.Q, hex.R, kind));
            }
            if (step.Op == StepOp.Move)
            {
                foreach (Hex hex in BattleRules.MoveDestinations(model, seat))
                    Add(hex, new MoveIntent(hex));
            }
            else
            {
                foreach (Figure figure in BattleRules.StepTargets(model, seat))
                    Add(figure.Pos, new TargetIntent(figure.Id));
            }
        }
        return new StepChoices(intents, highlights);
    }

    /// <summary>A hex on the board was clicked: send the step's intent for it, or control the hero on it (<see cref="BattleInputRules.Resolve"/>).</summary>
    public HexClick Click(Hex hex)
    {
        // The board shows the battle as shown, so the hero clicked is found there.
        int? heroSeat = _battle.Shown?.FigureAt(hex) is Figure { IsHero: true } hero ? hero.Seat : null;
        HexClick click = BattleInputRules.Resolve(Readiness, Choices().Intents, hex, heroSeat, Seat);
        if (click.Kind == HexClickKind.Send && !TrySend(click.Intent))
            return HexClick.None;
        if (click.Kind == HexClickKind.Switch)
            _battle.SelectSeat(click.Seat);
        return click;
    }
}
