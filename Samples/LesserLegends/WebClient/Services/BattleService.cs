using Game.Logic;
using Metaplay.Core;
using Metaplay.Unity;

namespace WebClient.Services;

/// <summary>
/// The battle this client is attached to, if any: the replicated model, the seat this player holds, and the
/// way to send intents. It never changes the battle itself. Everything the board shows moving comes from the
/// <see cref="Presenter"/>, which is fed the battle's event stream.
/// </summary>
public class BattleService : IBattleModelClientListener
{
    BattleClientContext _context;
    int _nextRequestId = 1;

    /// <summary>
    /// The intent sent last, until the battle runs the action made from it or refuses it, or <see cref="AnswerWait"/>
    /// passes. 0 when none is waiting.
    /// </summary>
    int _awaitedRequestId;

    /// <summary>How long the screen waits for an answer before it takes input again, in case the answer was lost.</summary>
    static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(3);

    public BattlePresenter Presenter { get; } = new BattlePresenter();

    /// <summary>The battle changed, was attached or was detached: repaint.</summary>
    public event Action OnChanged;

    /// <summary>
    /// The other seat's signal, the partner's or the sidekick's, arrived, of the kind given. A raised card shows beside
    /// that seat's plaque (<see cref="CardRaisedBy"/>). The other kinds change only what the board shows.
    /// </summary>
    public event Action<BattleSignalKind> OnSignal;

    public bool        IsAttached => _context != null;
    /// <summary>
    /// The replicated model, which runs ahead of the board while events play back. It decides what may be sent and
    /// runs the deadline clock. Screens draw from <see cref="Shown"/> instead. The exception is the controls for this
    /// player's own hero, which read the model while nothing holds input (<see cref="BattlePresenter.HoldsInput"/>).
    /// </summary>
    public BattleModel LiveModel  => _context?.CommittedModel;
    /// <summary>The battle as the board shows it (<see cref="BattlePresenter.Shown"/>). Screens draw from this.</summary>
    public BattleModel Shown      => Presenter.Shown;
    /// <summary>
    /// The seat this player is controlling, or -1. In a solo battle the player holds both seats and switches between
    /// them, and the screens show and send for this one.
    /// </summary>
    public int         Seat       { get; private set; } = BattleSeats.None;
    /// <summary>Every seat this player holds: one, or both in a solo battle.</summary>
    public IReadOnlyList<int> MySeats => _mySeats;
    List<int> _mySeats = new List<int>();

    /// <summary>Whether this player plays both heroes, and so can switch between them.</summary>
    public bool CanSwitchSeat => _mySeats.Count > 1;

    /// <summary>The last intent the host refused, for the screen to say so.</summary>
    public BattleRefusal LastRefusal { get; private set; }

    /// <summary>
    /// An intent was sent and the host has not answered it yet: the battle has not run the action made from it, and no
    /// refusal for it arrived. The screen takes no turn input meanwhile, so one click sends one intent
    /// (<see cref="BattleInputRules"/>). After <see cref="AnswerWait"/> the answer is taken as lost and the wait ends,
    /// so a lost answer cannot lock the turn.
    /// </summary>
    public bool IsAnswerPending => _awaitedRequestId != 0;

    /// <summary>The battle screen's input: the controls' battle, whether they take input, the step's choices and the board's clicks.</summary>
    public BattleInput Input { get; }

    public BattleService()
    {
        Input       = new BattleInput(this);
        _pointer    = new SignalPacer<Hex?>(TrySendPointer);
        _raisedCard = new SignalPacer<CardId>(TrySendCard);
    }

    /// <summary>The request id of the last intent answered, by its action or a refusal. Request ids count up from 1.</summary>
    public int LastAnswered { get; private set; }

    /// <summary>The number of intents sent in this session.</summary>
    public int IntentsSent => _nextRequestId - 1;

    public MetaTime Now => _context?.ModelNow ?? MetaTime.Now;

    #region Signals

    /// <summary>
    /// Whether this player can signal a partner: another person plays in the battle, which is on the board and not over.
    /// Nobody reads signals in a solo battle or from the sidekick's partner.
    /// </summary>
    public bool CanSignal
        => LiveModel is BattleModel model && Seat >= 0 && model.HasHumanPartner(Seat) && BattleSignals.TakesSignals(model);

    /// <summary>The pings this player has sent in this session.</summary>
    public int PingsSent { get; private set; }
    /// <summary>The last ping received, as <c>Kind q,r</c>, or null.</summary>
    public string LastPingReceived { get; private set; }
    /// <summary>The last card the other seat raised, or null before any.</summary>
    public CardId LastCardRaised { get; private set; }

    /// <summary>
    /// Ping a hex for the partner. Its kind follows from what stands there as the board shows it. The ping shows here at
    /// once and is sent to the host, which relays it; nothing comes back.
    /// </summary>
    public void Ping(Hex hex)
    {
        BattleModel shown = Shown;
        if (!CanSignal || shown == null)
            return;
        BattleSignalKind kind = BattleSignals.PingKindAt(shown, hex);
        if (!BattleSignals.Check(LiveModel, kind, hex))
            return;
        Presenter.ShowPing(Seat, kind, hex);
        PingsSent++;
        SendSignal(new BattleSignalMessage(Seat, kind, hex));
    }

    /// <summary>The hex this player's mouse rests on, or null off the board, sent to the partner as it changes.</summary>
    readonly SignalPacer<Hex?> _pointer;
    /// <summary>The card this player has raised in the hand, or null, sent to the partner as it changes.</summary>
    readonly SignalPacer<CardId> _raisedCard;

    /// <summary>Per seat: the card the partner or the sidekick has raised in that seat's hand, or null.</summary>
    readonly CardId[] _raisedBy = new CardId[BattleSeats.Count];

    /// <summary>The player's mouse came to rest on a hex, or left the board (null). The partner sees where.</summary>
    public void PointAt(Hex? hex) => _pointer.Set(hex);

    bool TrySendPointer(Hex? hex)
    {
        if (!CanSignal || (hex is Hex at && !BattleSignals.Check(LiveModel, BattleSignalKind.Pointer, at)))
            return false;
        SendSignal(new BattleSignalMessage(Seat, BattleSignalKind.Pointer, hex));
        return true;
    }

    /// <summary>
    /// The player raised a card in the controlled hero's hand, with the mouse resting on it or a tap, or lowered it
    /// (null). The partner sees it beside this player's plaque until it is lowered or played.
    /// </summary>
    public void RaiseCard(CardId card) => _raisedCard.Set(InHand(card) ? card : null);

    /// <summary>Whether the card may be shown raised: it is in the controlled hero's hand, in a battle that takes signals.</summary>
    bool InHand(CardId card) => card != null && CanSignal && BattleSignals.CheckCard(LiveModel, Seat, card);

    bool TrySendCard(CardId card)
    {
        // A raised card was checked as it was set (RaiseCard), and null always may be sent.
        if (!CanSignal)
            return false;
        SendSignal(new BattleSignalMessage(Seat, card));
        return true;
    }

    /// <summary>The card <paramref name="seat"/>'s player or the sidekick has raised in that hero's hand, or null.</summary>
    public CardId CardRaisedBy(int seat) => seat >= 0 && seat < _raisedBy.Length ? _raisedBy[seat] : null;

    void SendSignal(BattleSignalMessage signal)
    {
        BattleClientContext context = _context;
        MetaplaySDK.RunOnMainThreadAsync(() => context.Send(signal));
    }

    internal void OnSignalNotice(BattleSignalNotice notice)
    {
        if (LiveModel == null || notice.Seat < 0 || notice.Seat >= BattleSeats.Count || _mySeats.Contains(notice.Seat))
            return;
        if (notice.Kind == BattleSignalKind.Pointer)
            Presenter.SetPointer(notice.Seat, notice.Hex);
        else if (notice.Kind == BattleSignalKind.Card)
        {
            _raisedBy[notice.Seat] = notice.Card;
            LastCardRaised = notice.Card ?? LastCardRaised;
        }
        else if (notice.Hex is Hex hex)
        {
            Presenter.ShowPartnerPing(notice.Seat, notice.Kind, hex);
            LastPingReceived = $"{notice.Kind} {hex.Q},{hex.R}";
        }
        OnSignal?.Invoke(notice.Kind);
    }

    /// <summary>Forget the signals sent and drop the partner's, as a battle is attached or detached.</summary>
    void ResetSignals()
    {
        _pointer.Reset();
        _raisedCard.Reset();
        Array.Clear(_raisedBy);
        Presenter.SetPointer(BattleSeats.None, null);
    }

    #endregion

    /// <summary>Milliseconds left on the deadline in force, never below zero, or null when there is none.</summary>
    public long? MillisecondsLeft
    {
        get
        {
            MetaTime? deadline = LiveModel?.Pacing.DeadlineAt;
            if (!deadline.HasValue)
                return null;
            return Math.Max(0, (deadline.Value - Now).Milliseconds);
        }
    }

    /// <summary>Whole seconds left on the deadline in force, rounded up, or null when there is none.</summary>
    public int? SecondsLeft => MillisecondsLeft is long ms ? (int)((ms + 999) / 1000) : null;

    internal void OnAttached(BattleClientContext context, EntityId playerId)
    {
        _context = context;
        BattleModel model = context.CommittedModel;
        model.ClientListener = this;
        _mySeats = model.SeatsOfPlayer(playerId);
        Seat = _mySeats.Count > 0 ? _mySeats[0] : BattleSeats.None;
        FollowTheBattle();
        LastRefusal = BattleRefusal.None;
        _awaitedRequestId = 0;
        Presenter.Attach(model, OnPresenterChanged);
        ResetSignals();
        OnChanged?.Invoke();
    }

    internal void OnDetached()
    {
        _context = null;
        _leaving = null;
        Seat     = BattleSeats.None;
        _mySeats = new List<int>();
        _awaitedRequestId = 0;
        Input.Reset();
        ResetSignals();
        Presenter.Detach();
        OnChanged?.Invoke();
    }

    internal void OnIntentRefused(BattleIntentRefused refusal)
    {
        LastRefusal = refusal.Reason;
        MarkAnswered(refusal.RequestId);
        OnChanged?.Invoke();
    }

    /// <summary>Control one of this player's seats. Does nothing for a seat the player does not hold.</summary>
    public void SelectSeat(int seat)
    {
        if (seat == Seat || !_mySeats.Contains(seat))
            return;
        Seat = seat;
        OnChanged?.Invoke();
    }

    /// <summary>Control the next of this player's seats, in seat order.</summary>
    public void SelectNextSeat()
    {
        if (_mySeats.Count > 1)
            SelectSeat(_mySeats[(_mySeats.IndexOf(Seat) + 1) % _mySeats.Count]);
    }

    /// <summary>The presenter played a beat or caught up. Once it has caught up, follow the battle to the hero it waits for.</summary>
    void OnPresenterChanged()
    {
        if (!Presenter.IsTrailing)
            FollowTheBattle();
        OnChanged?.Invoke();
    }

    /// <summary>
    /// Switch to the other hero when the player holds both seats and the controlled hero has ended its part of the
    /// party turn while the other is still acting. A player can switch back by hand.
    /// </summary>
    void FollowTheBattle()
    {
        BattleModel model = LiveModel;
        if (model == null || _mySeats.Count < 2 || Seat < 0 || model.IsHeroActing(Seat))
            return;
        int other = BattleSeats.Other(Seat);
        if (_mySeats.Contains(other) && model.IsHeroActing(other))
            Seat = other;
    }

    /// <summary>Send an intent for the controlled seat. The answer is the action it becomes, or a refusal.</summary>
    public void Send(BattleIntent intent)
    {
        BattleClientContext context = _context;
        if (context == null)
            return;
        LastRefusal = BattleRefusal.None;
        int requestId = _nextRequestId++;
        int seat      = Seat;
        _awaitedRequestId = requestId;
        MetaplaySDK.RunOnMainThreadAsync(() => context.Send(new BattleIntentMessage(intent, requestId, seat)));
        StopWaitingLater(requestId);
    }

    /// <summary>
    /// After <see cref="AnswerWait"/>, stop waiting for the answer to <paramref name="requestId"/> if it has not come,
    /// and repaint, so the controls take input again. An answer that comes later still counts in <see cref="LastAnswered"/>.
    /// </summary>
    async void StopWaitingLater(int requestId)
    {
        await Task.Delay(AnswerWait);
        if (_awaitedRequestId != requestId)
            return;
        _awaitedRequestId = 0;
        OnChanged?.Invoke();
    }

    /// <summary>Whether an intent would be accepted as the battle stands. Used to enable controls.</summary>
    public bool CanSend(BattleIntent intent) => BattleSeatRules.CanSend(LiveModel, Seat, intent);

    /// <summary>How long <see cref="Leave"/> waits for the host to hand the seat to the sidekick before going home anyway.</summary>
    static readonly TimeSpan LeaveAnswerWait = TimeSpan.FromSeconds(5);

    /// <summary>The context this player is leaving, until the host has covered the seat and the battle is dismissed.</summary>
    BattleClientContext _leaving;

    /// <summary>Whether the seat was already covered when the player pressed Leave, so covering is no answer.</summary>
    bool _coveredAtLeave;

    /// <summary>
    /// Tell the host this player is leaving the battle for good, then go back to the home screen. The battle is
    /// dismissed only once the model shows the seat covered (or the battle ended): a dismiss sent at once closes the
    /// battle's channel before the leave request reaches the host, which then drops it. If no answer comes within
    /// <see cref="LeaveAnswerWait"/>, the battle is dismissed anyway.
    /// </summary>
    public void Leave()
    {
        BattleClientContext context = _context;
        if (context == null || _leaving == context)
            return;
        _leaving        = context;
        _coveredAtLeave = BattleSeatRules.SeatCovered(LiveModel, Seat);
        MetaplaySDK.RunOnMainThreadAsync(() => context.Send(new BattleLeaveRequest()));
        if (LeaveAnswered())
            FinishLeaving();
        else
            _ = DismissIfStillLeavingAsync(context);
    }

    bool LeaveAnswered() => BattleSeatRules.LeaveAnswered(LiveModel, Seat, _coveredAtLeave);

    void FinishLeaving()
    {
        _leaving = null;
        Dismiss();
    }

    async Task DismissIfStillLeavingAsync(BattleClientContext context)
    {
        await Task.Delay(LeaveAnswerWait);
        if (_leaving == context && _context == context)
            FinishLeaving();
    }

    /// <summary>Take the battle off this session and go back to the home screen.</summary>
    public void Dismiss()
        => MetaplaySDK.RunOnMainThreadAsync(() => MetaplaySDK.MessageDispatcher.SendMessage(new BattleDismissRequest()));

    /// <summary>Whether the action executing is the partner's play: an intent from a seat this player does not hold.</summary>
    bool _partnersPlay;

    void IBattleModelClientListener.OnActionStarting(BattleAction action)
    {
        BattleSeatAction seatAction = action as BattleSeatAction;
        bool mine = seatAction != null && _mySeats.Contains(seatAction.Seat);
        _partnersPlay = seatAction != null && !mine;
        // Only the action made from this player's intent answers it: it carries the intent's request id. Each client
        // numbers its intents from 1, so the partner's actions can carry the same ids: the seat check leaves them out,
        // and the sidekick's actions carry none (0).
        if (mine)
            MarkAnswered(seatAction.RequestId);
    }

    /// <summary>The server answered this player's intent <paramref name="requestId"/>, with an action or a refusal.</summary>
    void MarkAnswered(int requestId)
    {
        LastAnswered = Math.Max(LastAnswered, requestId);
        if (requestId == _awaitedRequestId)
            _awaitedRequestId = 0;
    }

    void IBattleModelClientListener.OnBattleEvent(BattleEvent ev)
    {
        // The heroes act at the same time, so the partner's play plays back while this player keeps acting.
        // Once the action leaves the party turn (the enemies act, a round starts, the battle ends), the rest of it does.
        // A retreat call asks this player to answer, so it is shown before this player acts again.
        if (LiveModel?.Phase != BattlePhase.Heroes || ev is RetreatEvent)
            _partnersPlay = false;
        Presenter.Enqueue(ev, holdsInput: !_partnersPlay);
    }

    void IBattleModelClientListener.OnActionExecuted()
    {
        // With nobody to signal, as once the partner's seat has gone to the sidekick, the host has taken this player's
        // signals away: forget what was sent, so they are sent afresh when there is a partner again.
        if (!CanSignal)
        {
            _pointer.Reset();
            _raisedCard.Reset();
        }
        // A card raised and then played, or otherwise gone from the hand, is lowered.
        if (_raisedCard.Wanted != null && !InHand(_raisedCard.Wanted))
            _raisedCard.Set(null);
        // An action with events is followed once the board has played them (OnPresenterChanged).
        if (!Presenter.IsTrailing)
            FollowTheBattle();
        if (_leaving != null && _leaving == _context && LeaveAnswered())
            FinishLeaving();
        OnChanged?.Invoke();
    }
}
