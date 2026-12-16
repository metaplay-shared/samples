using Game.Logic;
using Metaplay.Core;
using WebClient.Services;

namespace WebClient.Components;

/// <summary>
/// What the battle screen says and decides around the board, from the battle as shown and the battle the controls
/// read: who acts for a seat, the prompt over the hand, End turn's state, the plaques' status and the card in play.
/// It holds nothing between renders: the screen makes one from its state as it draws.
/// </summary>
/// <param name="Shown">The battle as the board shows it (<see cref="BattlePresenter.Shown"/>).</param>
/// <param name="Controls">The battle the controls for this player's hero read (<see cref="BattleInput.Controls"/>).</param>
/// <param name="Seat">The seat this player controls.</param>
/// <param name="MySeats">Every seat this player holds.</param>
/// <param name="Playing">The card the board shows being played, as seat and card (<see cref="BattlePresenter.Playing"/>).</param>
/// <param name="HoldsInput">Whether playback holds this player's input (<see cref="BattlePresenter.HoldsInput"/>).</param>
public readonly record struct BattleHud(BattleModel Shown, BattleModel Controls, int Seat, IReadOnlyList<int> MySeats,
                                        (int Seat, CardId Card)? Playing, bool HoldsInput)
{
    bool IsMine(int seat) => MySeats.Contains(seat);

    public string HeroName(int seat) => seat >= 0 && seat < Shown.Seats.Count ? Shown.Content.Heroes[Shown.Seats[seat].Hero].Name : "?";

    /// <summary>
    /// Who acts for a seat, where the screen says who plays or who the party waits for: this player's own hero by the
    /// hero's name, as in a solo battle, where the player holds both seats; another person by their player name; and a
    /// seat the sidekick plays, the computer partner's or one whose player is gone, as the sidekick.
    /// </summary>
    public string ActorName(int seat, bool startsSentence = false)
    {
        if (seat < 0 || seat >= Shown.Seats.Count || IsMine(seat))
            return HeroName(seat);
        BattleSeat roster = Shown.Seats[seat];
        if (roster.IsBotDriven)
            return startsSentence ? "The sidekick" : "the sidekick";
        return roster.Name;
    }

    /// <summary>The name tag over a seat's hero on the board: its player's name, or Sidekick for a seat the sidekick plays.</summary>
    public string TagName(int seat) => Shown.Seats[seat].IsBotDriven ? "Sidekick" : Shown.Seats[seat].Name;

    /// <summary>The seats this player does not hold: none in a solo battle, else the partner's or the sidekick's.</summary>
    public IEnumerable<int> OtherSeats()
    {
        if (MySeats.Count == 0)
            yield break;
        for (int seat = 0; seat < Shown.Seats.Count && seat < Shown.Heroes.Count; seat++)
        {
            if (!IsMine(seat))
                yield return seat;
        }
    }

    /// <summary>The step in progress for this player's hero, as the card states it, while the screen takes input. Otherwise empty.</summary>
    public string StepPrompt
        => !HoldsInput && Controls.Phase == BattlePhase.Heroes && Controls.IsHeroActing(Seat)
           && BattleRules.CurrentStep(Controls, Seat) is ActionStep step ? CardText.Step(step) : "";

    /// <summary>The banner over the hand: the step to choose, the other hero's play, or what the battle waits for. Empty for none.</summary>
    public string ActPrompt
    {
        get
        {
            string step = StepPrompt;
            // The other hero's card play is named unless this player's own hero has a step to describe.
            if (step == "" && Playing is (int seat, CardId card) && seat != Seat)
                return $"{ActorName(seat, startsSentence: true)} plays {Shown.Content.Cards[card].Name}.";
            if (HoldsInput)
                return "";
            if (Controls.Phase != BattlePhase.Heroes)
                return "The enemies act.";
            if (!Controls.IsHeroActing(Seat))
            {
                if (!Controls.HeroFigure(Seat).Alive)
                    return "Down";
                int other = BattleSeats.Other(Seat);
                return Controls.IsHeroActing(other) && !IsMine(other) ? $"Waiting for {ActorName(other)}." : "Turn ended.";
            }
            return step;
        }
    }

    /// <summary>Why the turn cannot be ended yet: the hero of this player with a card in play. Null when none has.</summary>
    public string EndTurnBlocker
    {
        get
        {
            foreach (int seat in MySeats)
            {
                if (Controls.IsHeroActing(seat) && !BattleRules.CanEndHeroTurn(Controls, seat))
                    return $"{HeroName(seat)} has a card in play";
            }
            return null;
        }
    }

    /// <summary>
    /// End turn's title while it is disabled, which a tap on it shows under touch (touch-hints.js): the hero with a card
    /// in play, or else what the banner over the hand says. Null while it can be pressed (<paramref name="canPress"/>).
    /// </summary>
    public string EndTurnTitle(bool canPress)
    {
        if (canPress)
            return null;
        string why = EndTurnBlocker ?? ActPrompt;
        return string.IsNullOrEmpty(why) ? "Not yet: the board is still playing" : why;
    }

    /// <summary>Whether End turn calls for the press: it can be pressed (<paramref name="canPress"/>), and no hero of this player can play a card.</summary>
    public bool EndTurnReady(bool canPress)
    {
        if (!canPress)
            return false;
        BattleModel controls = Controls;
        foreach (int seat in MySeats)
        {
            if (controls.IsHeroActing(seat) && controls.Heroes[seat].Hand.Any(card => BattleRules.CanPlayCard(controls, seat, card)))
                return false;
        }
        return true;
    }

    /// <summary>
    /// What the hero is doing, for the sticker on its plaque, with the kind of sticker: its turn ended or playing a card.
    /// The hero of a seat that is not this player's also shows that it is still choosing, and its ended turn shows as
    /// ready, so the player sees whether the party waits for the partner. Null while it has nothing of the kind to show.
    /// </summary>
    public (string Kind, string Text)? HeroStatus(int seat)
    {
        HeroState hero  = Shown.Heroes[seat];
        bool      other = !IsMine(seat);
        if (hero.TurnEnded)
            return other ? ("ready", "Ready") : ("ended", "Turn ended");
        if (hero.ActiveCard is CardId card)
            return ("playing", $"Playing {Shown.Content.Cards[card].Name}");
        if (Playing is (int playingSeat, CardId shown) && playingSeat == seat)
            return ("playing", $"Playing {Shown.Content.Cards[shown].Name}");
        if (other && Shown.IsHeroActing(seat))
            return ("choosing", "Choosing");
        return null;
    }

    /// <summary>The card in play under the plaques: the controlled hero's, else the one the board shows being played, else another hero's.</summary>
    public (int Seat, CardId Card)? CardInPlay()
    {
        (int Seat, CardId Card)? inPlay = BattleInputRules.HeroOf(Controls, Seat)?.ActiveCard is CardId mine ? (Seat, mine) : Playing;
        for (int seat = 0; inPlay == null && seat < Shown.Heroes.Count; seat++)
        {
            if (BattleInputRules.ModelFor(seat, Seat, Controls, Shown).Heroes[seat].ActiveCard is CardId other)
                inPlay = (seat, other);
        }
        return inPlay;
    }
}

/// <summary>
/// Whether the card in play shows without the play motion: the card already in play when the screen opened or the
/// controlled hero changed was not just played. Kept by the screen across renders.
/// </summary>
public sealed class StillCardInPlay
{
    int    _seat = int.MinValue;
    string _key;

    /// <summary>Whether the card in play, <paramref name="key"/> (seat/card, or null for none), shows still while <paramref name="seat"/> is controlled.</summary>
    public bool IsStill(int seat, string key)
    {
        if (seat != _seat)
        {
            _seat = seat;
            _key  = key;
        }
        else if (key != _key)
            _key = null;
        return key != null && key == _key;
    }
}

/// <summary>
/// The turn's deadline as a burning rope over the hand, shown once <see cref="Seconds"/> are left on it. The fuse burns
/// down over <see cref="Seconds"/>, started as far in as the clock already is, so the rope is the same length whenever it
/// appears. Its timing is set once each time the rope appears: setting it again on each render would move the
/// animation by however late the render runs. Kept by the screen across renders.
/// </summary>
public sealed class RopeFuse
{
    public const int Seconds = 45;

    /// <summary>The deadline the rope burns down to, while it shows.</summary>
    public MetaTime? Deadline { get; private set; }
    string _style;

    /// <summary>
    /// The rope's animation timing, or null while it does not show. <paramref name="deadline"/> is the turn's deadline
    /// while a hero of this player is acting, and null otherwise; <paramref name="millisecondsLeft"/> is the time left on it.
    /// </summary>
    public string StyleFor(MetaTime? deadline, long? millisecondsLeft)
    {
        if (deadline is not MetaTime at || millisecondsLeft is not long left || left > Seconds * 1000L)
        {
            // A rope shown again for the same deadline is a new element, whose timing is set afresh.
            Deadline = null;
            return null;
        }
        if (Deadline != at)
        {
            Deadline = at;
            _style   = $"animation-duration: {Seconds * 1000}ms; animation-delay: -{Seconds * 1000L - left}ms;";
        }
        return _style;
    }
}
