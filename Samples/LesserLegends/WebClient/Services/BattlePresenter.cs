using Game.Logic;
using WebClient.Components;
using Metaplay.Core.Serialization;
using System.Text.Json;

namespace WebClient.Services;

/// <summary>
/// Turns the battle's event stream into what the board shows, one beat at a time. The model is always ahead:
/// the host publishes a whole enemy phase in one action, and this plays it back so that every number that
/// changes is visibly caused by something. While an event that holds input is queued the screen takes no input,
/// and when the queue is empty the shown state is rebuilt from the model, so the two can never stay apart.
/// </summary>
public class BattlePresenter
{
    /// <summary>Scales every beat. Tests set it low to run a battle quickly.</summary>
    public static double Speed = 1.0;

    /// <summary>
    /// The events still to play, each with a copy of the model as it stood when the rules emitted it, and whether it
    /// holds the player's input while it waits and plays (see <see cref="HoldsInput"/>).
    /// </summary>
    readonly Queue<(BattleEvent Event, byte[] Model, bool Holds)> _queue = new Queue<(BattleEvent, byte[], bool)>();
    /// <summary>Whether the event playing holds input: false for the partner's play, null while nothing plays.</summary>
    bool?       _playingHolds;
    /// <summary>Whether the enemy phase is playing: from its start to the next round's or the battle's end.</summary>
    bool        _enemyPhase;
    /// <summary>Cancels the beat waiting now, to rush the partner's play when an event that holds input arrives.</summary>
    CancellationTokenSource _rush = new CancellationTokenSource();
    BattleModel _battle;
    Action      _onChanged;
    bool        _running;
    int         _generation;
    int         _nextFxId = 1;
    /// <summary>How many events have been queued, and how many of them the board has played, since playback last reset.</summary>
    int         _queuedCount, _playedCount;
    /// <summary>
    /// Per seat, the ping that came while the board still had events to play, with the count of events queued when it
    /// came: it shows once the board has played that many.
    /// </summary>
    readonly (int After, BattleSignalKind Kind, Hex Hex)?[] _heldPings = new (int, BattleSignalKind, Hex)?[BattleSeats.Count];
    /// <summary>Waits out a beat: the real clock, unless a test gives its own.</summary>
    readonly Func<int, CancellationToken, Task> _delay;

    /// <param name="delay">Waits a beat of the given milliseconds, ending early when the token is cancelled. Defaults to <see cref="Task.Delay(int, CancellationToken)"/>.</param>
    public BattlePresenter(Func<int, CancellationToken, Task> delay = null)
    {
        _delay = delay ?? Task.Delay;
    }

    public BoardState State { get; private set; } = new BoardState();

    /// <summary>Goes up whenever <see cref="State"/> changes, so the screen sends the board only a changed state.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// The battle as the board is showing it: from the moment an event is queued until the board has caught up, a copy
    /// of the model as it stood when the rules emitted the event playing or next to play, and after that the model
    /// itself. The model runs ahead of the board (one action can resolve a whole enemy phase and start the next round),
    /// so the screens draw everything around the board from this. The model itself decides what may be sent, and while nothing holds input
    /// (<see cref="HoldsInput"/>), the controls for this player's own hero read it too.
    /// </summary>
    public BattleModel Shown { get; private set; }
    /// <summary>Whether the board has shown the battle's end, which comes after the closing banner.</summary>
    public bool   Ended       { get; private set; }
    /// <summary>A short line shown across the board, with a number that changes each time it is set.</summary>
    public string Banner      { get; private set; }
    public int    BannerId    { get; private set; }
    /// <summary>The card the board is showing being played: seat and card.</summary>
    public (int Seat, CardId Card)? Playing { get; private set; }
    /// <summary>The island whose map the board should be showing, once known.</summary>
    public IslandId Island    => Shown?.Island;

    /// <summary>True while beats are still playing. See <see cref="HoldsInput"/> for whether the screen takes input meanwhile.</summary>
    public bool IsTrailing => _running || _queue.Count > 0;

    /// <summary>
    /// True while an event that holds the player's input waits or plays: one that changes what this player can choose,
    /// such as their own play, the enemy phase or a new round. The partner's play does not hold it, so the player
    /// keeps acting while it plays back.
    /// </summary>
    public bool HoldsInput => _playingHolds == true || HeldQueued;

    bool HeldQueued => _heldQueued > 0;
    /// <summary>How many queued events hold input.</summary>
    int _heldQueued;

    /// <summary>The partner's play is playing with an event that holds input queued behind it, so it plays at once.</summary>
    bool Rushing => _playingHolds == false && HeldQueued;

    /// <summary>An event that holds input is playing, rather than waiting behind the partner's play.</summary>
    public bool PlayingHeld => _playingHolds == true;

    /// <summary>
    /// While the partner's play is playing with an event that holds input queued behind it: the copy stored with that
    /// event, for this player's controls until it plays. Otherwise null. <see cref="Shown"/> is a copy from the
    /// partner's play, older than this player's own actions that emitted no event, and the model itself can already be
    /// in the next round, which the board has not shown.
    /// </summary>
    public BattleModel HeldAhead { get; private set; }

    /// <summary>Set <see cref="HeldAhead"/> if the partner's play is playing and it is not set yet.</summary>
    void KeepHeldAhead()
    {
        if (_playingHolds == false && HeldQueued && HeldAhead == null)
            HeldAhead = Restore(_queue.First(queued => queued.Holds).Model);
    }

    /// <summary>
    /// End the beat of the partner's play waiting now. Cancelling resumes playback on the spot, and this is called
    /// inside the rules, so the cancel waits until the action has finished, as playback's own start does. By then the
    /// beat waiting can be one that holds input, which plays out in full.
    /// </summary>
    async Task RushAsync(int generation)
    {
        await Task.Yield();
        if (generation == _generation && _playingHolds == false)
            _rush.Cancel();
    }

    /// <summary>Drop what is queued and stop the playback running, which <see cref="Beat"/> notices by the generation.</summary>
    void ResetPlayback()
    {
        _generation++;
        _queue.Clear();
        _queuedCount   = 0;
        _playedCount   = 0;
        Array.Clear(_heldPings);
        _heldQueued    = 0;
        HeldAhead      = null;
        _playingHolds  = null;
        _enemyPhase    = false;
        _running       = false;
    }

    public void Attach(BattleModel battle, Action onChanged)
    {
        ResetPlayback();
        _battle    = battle;
        _onChanged = onChanged;
        Banner     = null;
        Playing    = null;
        Snap();
    }

    public void Detach()
    {
        ResetPlayback();
        _battle  = null;
        Shown    = null;
        State    = new BoardState();
        Ended    = false;
        Version++;
    }

    public void Enqueue(BattleEvent ev, bool holdsInput)
    {
        if (_battle == null)
            return;
        byte[] model = Capture();
        _queue.Enqueue((ev, model, holdsInput));
        _queuedCount++;
        // While nothing plays, the battle shown is the live one, which this action is changing. Show the copy taken
        // with the first event from now on, so a render before playback starts does not show the action's outcome
        // before the board plays it.
        if (!_running)
            Shown = Restore(model) ?? Shown;
        if (holdsInput)
        {
            _heldQueued++;
            KeepHeldAhead();
        }
        // This player's own play, or the enemies, must not wait behind the partner's play: rush what is left of it.
        if (holdsInput && _playingHolds == false)
            _ = RushAsync(_generation);
        if (!_running)
        {
            _running = true;
            _ = RunAsync(_generation);
        }
    }

    /// <summary>
    /// Set what the board marks as choices. Called by the screen, which knows what the player may pick. The screen
    /// passes the same list until the choices change, and only a new list counts as a change.
    /// </summary>
    public void SetHighlights(List<BoardHighlight> highlights)
    {
        if (ReferenceEquals(State.Highlights, highlights))
            return;
        State.Highlights = highlights;
        Version++;
    }

    /// <summary>Set the hero the board marks as the one the player controls, or null for none. Called by the screen.</summary>
    public void SetControlled(int? figureId)
    {
        if (State.ControlledId == figureId)
            return;
        State.ControlledId = figureId;
        Version++;
    }

    /// <summary>
    /// Show this player's own ping from <paramref name="seat"/> on <paramref name="hex"/> at once: it was made on the
    /// board as it shows now. A ping never holds input (docs/design/pings-and-signals.md).
    /// </summary>
    public void ShowPing(int seat, BattleSignalKind kind, Hex hex)
    {
        if (_battle != null)
            AddPing(seat, kind, hex);
    }

    /// <summary>
    /// Show the partner's or the sidekick's ping from <paramref name="seat"/> on <paramref name="hex"/> as soon as the
    /// board has played every event that came before it, at once when it has. The ping was made on the battle as it
    /// stood then, so until the board shows that battle, the figure it points at may not stand on its hex yet. A later
    /// ping from the same seat replaces one still held.
    /// </summary>
    public void ShowPartnerPing(int seat, BattleSignalKind kind, Hex hex)
    {
        if (_battle == null)
            return;
        if (_playedCount < _queuedCount)
        {
            _heldPings[seat] = (_queuedCount, kind, hex);
            return;
        }
        AddPing(seat, kind, hex);
    }

    /// <summary>Show the held pings the board has now played up to.</summary>
    void ShowDuePings()
    {
        for (int seat = 0; seat < _heldPings.Length; seat++)
        {
            if (_heldPings[seat] is not (int after, BattleSignalKind kind, Hex hex) || after > _playedCount)
                continue;
            _heldPings[seat] = null;
            AddPing(seat, kind, hex);
        }
    }

    void AddPing(int seat, BattleSignalKind kind, Hex hex)
    {
        // A hero's figure id is its seat.
        AddFx(BoardFx.Ping(BoardPoint.Of(hex), PingWord(kind), HeroArt(seat), seat));
    }

    /// <summary>Mark the hex the partner of <paramref name="seat"/> points at, or nothing for null.</summary>
    public void SetPointer(int seat, Hex? hex)
    {
        BoardPointer pointer = _battle != null && hex is Hex at ? new BoardPointer(at.Q, at.R, HeroArt(seat)) : null;
        if (pointer == State.Pointer)
            return;
        State.Pointer = pointer;
        Version++;
    }

    static string PingWord(BattleSignalKind kind) => kind switch
    {
        BattleSignalKind.Attack => "Attack!",
        BattleSignalKind.Help   => "Help!",
        _                       => "Here!",
    };

    /// <summary>The art key of a seat's hero, which the board colors that hero's signals by.</summary>
    string HeroArt(int seat) => _battle.Content.Heroes[_battle.Seats[seat].Hero].Id.ToString();

    public string ToJson()
    {
        DateTime now = DateTime.UtcNow;
        State.Fx.RemoveAll(fx => fx.ExpiresAt < now);
        return JsonSerializer.Serialize(State, BoardStateJson.Default.BoardState);
    }

    /// <summary>Rebuild everything shown from the model as it stands.</summary>
    void Snap()
    {
        BattleModel battle = _battle;
        List<BoardFx> fx = State.Fx;
        State = new BoardState { Fx = fx, ShakeTick = State.ShakeTick, Highlights = State.Highlights, ControlledId = State.ControlledId, Pointer = State.Pointer };
        Version++;
        Shown  = battle;
        Ended  = battle.IsEnded;
        foreach (Figure figure in battle.Figures)
        {
            // A felled enemy is not drawn again after a resync; a downed hero stays, lying flat, until revived.
            if (!figure.Alive && !figure.IsHero)
                continue;
            State.Figs.Add(BuildFigure(figure.Id, figure.Seat, figure.Enemy, figure.Pos, figure.Hp, figure.MaxHp, figure.Alive));
        }
        State.ActiveId = null;
    }

    /// <summary>
    /// The model as it stands, stored with an event. This runs inside the rules, between two steps of an action, so it
    /// must not throw: a failure only costs the screens this event's copy, and they keep showing the previous one.
    /// </summary>
    byte[] Capture()
    {
        try
        {
            return MetaSerialization.SerializeTagged(_battle, MetaSerializationFlags.IncludeAll, logicVersion: null);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not copy the battle for the screens: {ex.Message}");
            return null;
        }
    }

    /// <summary>A copy from <see cref="Capture"/>, read with the battle's own game config, or null if there is none.</summary>
    BattleModel Restore(byte[] model)
    {
        if (model == null)
            return null;
        try
        {
            BattleModel copy = MetaSerialization.DeserializeTagged<BattleModel>(model, MetaSerializationFlags.IncludeAll, _battle.Content, logicVersion: null);
            copy.GameConfig = _battle.GameConfig;
            return copy;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not read the battle's copy for the screens: {ex.Message}");
            return null;
        }
    }

    BoardFigure BuildFigure(int id, int seat, EnemyId enemyId, Hex pos, int hp, int maxHp, bool alive)
    {
        SharedGameConfig content = _battle.Content;
        BoardFigure figure = new BoardFigure
        {
            Id = id, Q = pos.Q, R = pos.R, Hp = hp, MaxHp = maxHp, Alive = alive,
        };
        if (seat != BattleSeats.None)
        {
            BattleSeat roster = _battle.Seats[seat];
            HeroInfo   hero   = content.Heroes[roster.Hero];
            figure.Side    = FigureSide.Hero;
            figure.Art     = hero.Id.ToString();
            figure.Aura    = hero.Trait == HeroTrait.Winds;
        }
        else
        {
            EnemyInfo enemy = content.Enemies[enemyId];
            figure.Side    = FigureSide.Enemy;
            figure.Art     = BoardFigure.ArtOf(enemy.ArtKey, enemy.Id.ToString());
            figure.Scale   = enemy.Scale / 100.0;
            figure.Rim     = enemy.Scale > 130 ? "#ffc83d" : enemy.Scale > 100 ? "#a8142e" : null;
        }
        return figure;
    }

    BoardFigure Find(int figureId) => State.Figs.Find(figure => figure.Id == figureId);

    void AddFx(BoardFx fx)
    {
        fx.Id        = _nextFxId++;
        fx.ExpiresAt = DateTime.UtcNow + TimeSpan.FromSeconds(3);
        State.Fx.Add(fx);
        Version++;
    }

    /// <summary>Float a word over a figure, <paramref name="height"/> above its hex.</summary>
    void Float(BoardFigure at, string text, FloatStyle style, double height = 0.9)
    {
        if (at != null)
            AddFx(BoardFx.Float(BoardPoint.Above(new Hex(at.Q, at.R), height), text, style));
    }

    void SetBanner(string text)
    {
        Banner = text;
        BannerId++;
    }

    async Task RunAsync(int generation)
    {
        // Enqueue runs inside the rules. Playback starts once the action has finished, so nothing here sees, or
        // makes the screens react to, a model halfway through an action.
        await Task.Yield();
        while (generation == _generation && _queue.Count > 0)
        {
            (BattleEvent ev, byte[] model, bool holds) = _queue.Dequeue();
            if (holds)
            {
                _heldQueued--;
                HeldAhead = null;
            }
            _playingHolds = holds;
            KeepHeldAhead();
            Shown = Restore(model) ?? Shown;
            try
            {
                await PlayAsync(ev, generation);
            }
            catch (StalePlayback)
            {
                return;
            }
            catch (Exception ex)
            {
                // A beat that cannot be drawn must not stop the board: the resync below puts the state right.
                Console.Error.WriteLine($"Could not present {ev.GetType().Name}: {ex.Message}");
            }
            if (generation != _generation)
                return;
            _playedCount++;
            ShowDuePings();
        }
        if (generation != _generation)
            return;
        _running     = false;
        _playingHolds = null;
        Playing      = null;
        Snap();
        _onChanged?.Invoke();
    }

    /// <summary>Wait out a beat, at the pace <see cref="PlaybackPace"/> gives.</summary>
    async Task Beat(int milliseconds, int generation)
    {
        Version++;
        _onChanged?.Invoke();
        int wait = (int)(milliseconds * PlaybackPace.Factor(_queue.Count, _enemyPhase) * Speed);
        // The partner's play, with an event that holds input waiting behind it, plays at once.
        if (Rushing)
            wait = 0;
        if (wait > 0 && generation == _generation)
        {
            if (_rush.IsCancellationRequested)
                _rush = new CancellationTokenSource();
            try
            {
                await _delay(wait, _rush.Token);
            }
            catch (TaskCanceledException)
            {
            }
        }
        // The battle was reattached or detached meanwhile: stop, so this event changes nothing on the new board.
        if (generation != _generation)
            throw new StalePlayback();
    }

    /// <summary>Thrown by <see cref="Beat"/> to stop an event whose battle was reattached or detached meanwhile.</summary>
    sealed class StalePlayback : Exception
    {
    }

    async Task PlayAsync(BattleEvent ev, int generation)
    {
        switch (ev)
        {
            case BattleStartedEvent started:
                State.Figs.Clear();
                SetBanner(_battle.Content.Islands[started.Island].Name);
                await Beat(900, generation);
                break;

            case RoundStartedEvent round:
                _enemyPhase    = false;
                State.ActiveId = null;
                SetBanner($"Round {round.Round}");
                await Beat(800, generation);
                break;

            case FigureSpawnedEvent spawned:
            {
                bool enemy = spawned.Enemy != null;
                if (Find(spawned.FigureId) == null)
                {
                    int seat = enemy ? BattleSeats.None : spawned.FigureId;
                    BoardFigure figure = BuildFigure(spawned.FigureId, seat, spawned.Enemy, spawned.Pos, spawned.Hp, spawned.Hp, alive: true);
                    figure.Drop = enemy;
                    State.Figs.Add(figure);
                }
                // The board drops a spawned enemy for longer than this (board/board-pieces.ts, DROP_S), so a wave's falls overlap.
                await Beat(enemy ? 320 : 60, generation);
                break;
            }

            case HeroRevivedEvent revived:
            {
                BoardFigure hero = Find(revived.FigureId);
                if (hero != null)
                {
                    hero.Q = revived.Pos.Q;
                    hero.R = revived.Pos.R;
                    hero.Hp = revived.Hp;
                    hero.Alive = true;
                    Float(hero, "Back up!", FloatStyle.Heal);
                }
                await Beat(600, generation);
                break;
            }

            case EnemyPhaseStartedEvent:
                Playing = null;
                SetBanner("The enemies act");
                await Beat(500, generation);
                _enemyPhase = true;
                break;

            case HeroTurnEndedEvent:
                await Beat(60, generation);
                break;

            case TurnStartedEvent turn:
                State.ActiveId = turn.FigureId;
                await Beat(260, generation);
                break;

            case TurnEndedEvent:
                await Beat(140, generation);
                State.ActiveId = null;
                break;

            case CardPlayedEvent played:
                Playing = (played.Seat, played.Card);
                // This player's own play waits no beat: its card has flown into play from the hand (hand-motion.js),
                // and the step it starts is chosen at once. The partner's play pauses, so the player sees it coming.
                await Beat(_playingHolds == true ? 0 : 320, generation);
                break;

            case AutoStepEvent auto:
            {
                // A step that needs no pick, such as an area attack after a move, would otherwise follow the step
                // before it at once. Name it over the hero, and give the player a moment to see it coming.
                // Above the hero's other floats, which can come while this one, which stays up longer, is still shown.
                Float(Find(_battle.HeroFigure(auto.Seat).Id), CardText.Step(auto.Step), FloatStyle.Step, height: 1.5);
                await Beat(450, generation);
                break;
            }

            case ShieldGainedEvent:
                // The shield step was named over the hero (AutoStepEvent), and its plaque shows the shield.
                await Beat(200, generation);
                break;

            case MovedEvent moved:
            {
                BoardFigure figure = Find(moved.FigureId);
                foreach (Hex hex in moved.Path)
                {
                    if (figure != null)
                    {
                        figure.Q = hex.Q;
                        figure.R = hex.R;
                    }
                    await Beat(moved.Jump ? 130 : 170, generation);
                }
                await Beat(80, generation);
                break;
            }

            case PushedEvent pushed:
            {
                BoardFigure figure = Find(pushed.FigureId);
                foreach (Hex hex in pushed.Path)
                {
                    if (figure != null)
                    {
                        figure.Q = hex.Q;
                        figure.R = hex.R;
                    }
                    await Beat(120, generation);
                }
                break;
            }

            case AttackEvent attack:
            {
                BoardFigure attacker = Find(attack.AttackerId);
                BoardFigure target   = Find(attack.TargetId);
                bool ranged = Hex.Distance(attack.From, attack.To) > 1;
                // The attacker leans toward the target: a little for a shot, more for a blow.
                if (attacker != null)
                    attacker.Lunge = BoardPoint.Toward(attack.From, attack.To, ranged ? 0.14 : 0.37);
                if (ranged)
                    AddFx(BoardFx.Proj(BoardPoint.Of(attack.From), BoardPoint.Of(attack.To)));
                await Beat(ranged ? 240 : 150, generation);

                if (target != null)
                {
                    target.HitFlash = true;
                    target.Hp = attack.HpAfter;
                    string hit = attack.Blocked > 0 ? $"-{attack.Damage} ({attack.Blocked} blocked)" : $"-{attack.Damage}";
                    Float(target, hit, FloatStyle.Dmg);
                    AddFx(BoardFx.Slash(BoardPoint.Of(attack.To)));
                    if (attack.Felled)
                    {
                        target.Alive = false;
                        State.ShakeTick++;
                    }
                }
                await Beat(130, generation);
                if (attacker != null)
                    attacker.Lunge = null;
                if (target != null)
                    target.HitFlash = false;
                await Beat(attack.Felled ? 520 : 380, generation);
                break;
            }

            case SplashEvent splash:
            {
                BoardFigure target = Find(splash.TargetId);
                if (target != null)
                {
                    target.Hp = splash.HpAfter;
                    Float(target, $"-{splash.Damage}", FloatStyle.Dmg);
                    if (splash.Felled)
                        target.Alive = false;
                }
                await Beat(320, generation);
                break;
            }

            case HealedEvent healed:
            {
                BoardFigure target = Find(healed.TargetId);
                if (target != null)
                {
                    target.Hp = healed.HpAfter;
                    Float(target, $"+{healed.Amount}", FloatStyle.Heal);
                }
                await Beat(480, generation);
                break;
            }

            case ScoreChangedEvent score:
                string scoreText = score.Delta > 0 ? $"+{score.Delta} score" : $"{score.Delta} score";
                Float(Find(score.FigureId), score.Gold > 0 ? $"{scoreText} · +{score.Gold} gold" : scoreText, score.Delta > 0 ? FloatStyle.Info : FloatStyle.Miss);
                await Beat(0, generation);
                break;

            case RetreatEvent retreat:
                SetBanner(retreat.Called ? $"{_battle.Seats[retreat.Seat].Name} calls a retreat" : $"{_battle.Seats[retreat.Seat].Name} says: hold the line");
                await Beat(700, generation);
                break;

            case BattleEndedEvent ended:
                _enemyPhase    = false;
                State.ActiveId = null;
                SetBanner(ended.Outcome == BattleOutcome.Wiped ? "The party has fallen" : ended.Outcome == BattleOutcome.Retreated ? "The party retreats" : "The tale is told");
                await Beat(1500, generation);
                // The tally covers the board from here, and its tag says what the banner says.
                Banner = null;
                Ended  = true;
                break;
        }
    }
}
