using Game.Logic;
using Game.Logic.Tests;
using WebClient.Services;

namespace WebClient.Tests.Battle;

/// <summary>
/// How the presenter plays the battle's events back on the board: in order, one beat at a time, holding the player's
/// input only for the events that change what the player can choose, and catching up to the model once it is done.
/// Each test runs the presenter on its own thread with <see cref="ManualPlayback"/>, which ends every beat by hand.
/// </summary>
[TestFixture]
public class BattlePresenterTests
{
    /// <summary>Seat 0 is this player's, seat 1 the partner's.</summary>
    const int Partner = 1;

    ManualPlayback  _playback  = null!;
    IDisposable     _installed = null!;
    BattlePresenter _presenter = null!;
    BattleModel     _battle    = null!;
    int             _changes;

    [SetUp]
    public void SetUp()
    {
        _playback  = new ManualPlayback();
        _installed = _playback.Install();
        _presenter = new BattlePresenter(_playback.Delay);
        _battle    = BattleTestHelper.CreateStarted(ClientGameConfig.Shared);
        _presenter.Attach(_battle, () => _changes++);
    }

    [TearDown]
    public void TearDown() => _installed.Dispose();

    /// <summary>The partner's play of a card from the partner's hand, which does not hold input.</summary>
    CardPlayedEvent PartnersPlay() => new CardPlayedEvent { Seat = Partner, Card = _battle.Heroes[Partner].Hand[0] };

    [Test]
    public void Events_PlayInOrder_OneBeatAtATime()
    {
        _presenter.Enqueue(new RoundStartedEvent { Round = 2 }, holdsInput: true);
        _presenter.Enqueue(new EnemyPhaseStartedEvent(), holdsInput: true);
        _presenter.Enqueue(new TurnStartedEvent { FigureId = 5 }, holdsInput: true);
        Assert.That(_presenter.Banner, Is.Null, "playback starts once the action that emitted the events has finished");

        _playback.Run();
        Assert.That(_presenter.Banner, Is.EqualTo("Round 2"));
        _playback.EndWait();
        Assert.That(_presenter.Banner, Is.EqualTo("The enemies act"));
        _playback.EndWait();
        Assert.That(_presenter.State.ActiveId, Is.EqualTo(5), "the enemy whose turn starts is marked");
        _playback.EndWait();

        Assert.That(_playback.Waiting, Is.Null);
        Assert.That(_presenter.IsTrailing, Is.False);
    }

    [Test]
    public void Shown_IsTheCopyStoredWithTheEventPlaying_AndCatchesUpToTheModel_WhenTheQueueEmpties()
    {
        int round = _battle.Round;
        _presenter.Enqueue(new RoundStartedEvent { Round = round }, holdsInput: true);
        _battle.Round = round + 1;
        _presenter.Enqueue(new MovedEvent { FigureId = Partner, Path = new List<Hex> { new Hex(40, 40) } }, holdsInput: true);

        _playback.Run();
        Assert.That(_presenter.Shown, Is.Not.SameAs(_battle));
        Assert.That(_presenter.Shown.Round, Is.EqualTo(round), "the first event's copy");
        _playback.EndWait();
        Assert.That(_presenter.Shown.Round, Is.EqualTo(round + 1), "the second event's copy");
        Assert.That(_presenter.State.Figs.Find(fig => fig.Id == Partner)!.Q, Is.EqualTo(40), "the board shows the event");

        int changes = _changes;
        _playback.EndAllWaits();
        Assert.That(_presenter.Shown, Is.SameAs(_battle), "caught up: the model itself");
        Assert.That(_presenter.State.Figs.Find(fig => fig.Id == Partner)!.Q, Is.EqualTo(_battle.HeroFigure(Partner).Pos.Q),
            "the board is rebuilt from the model, so the two cannot stay apart");
        Assert.That(_changes, Is.GreaterThan(changes), "the screen is told");
        Assert.That(_presenter.IsTrailing, Is.False);
    }

    [Test]
    public void HoldsInput_WhileAHeldEventWaitsOrPlays_NotForThePartnersPlay()
    {
        _presenter.Enqueue(PartnersPlay(), holdsInput: false);
        _playback.Run();
        Assert.That(_presenter.Playing, Is.EqualTo(((int, CardId)?)(Partner, _battle.Heroes[Partner].Hand[0])));
        Assert.That((_presenter.IsTrailing, _presenter.HoldsInput, _presenter.PlayingHeld), Is.EqualTo((true, false, false)),
            "the player keeps acting while the partner's play plays back");
        Assert.That(_playback.Waiting!.Milliseconds, Is.GreaterThan(0), "the partner's play pauses, so the player sees it coming");
        _playback.EndAllWaits();

        _presenter.Enqueue(new EnemyPhaseStartedEvent(), holdsInput: true);
        Assert.That((_presenter.HoldsInput, _presenter.PlayingHeld), Is.EqualTo((true, false)), "held while it waits");
        _playback.Run();
        Assert.That((_presenter.HoldsInput, _presenter.PlayingHeld), Is.EqualTo((true, true)), "held while it plays");
        _playback.EndAllWaits();
        Assert.That((_presenter.HoldsInput, _presenter.PlayingHeld), Is.EqualTo((false, false)));
    }

    [Test]
    public void ThisPlayersOwnPlay_WaitsNoBeat()
    {
        _presenter.Enqueue(new CardPlayedEvent { Seat = 0, Card = _battle.Heroes[0].Hand[0] }, holdsInput: true);
        _playback.Run();
        Assert.That(_playback.Waiting, Is.Null, "its card has already flown into play from the hand");
        Assert.That(_presenter.IsTrailing, Is.False);
    }

    [Test]
    public void AHeldEvent_RushesThePartnersPlay_AheadOfIt()
    {
        List<Hex> path = new List<Hex> { new Hex(40, 40), new Hex(41, 40), new Hex(42, 40) };
        _presenter.Enqueue(new MovedEvent { FigureId = Partner, Path = path }, holdsInput: false);
        _playback.Run();
        ManualPlayback.Delayed firstStep = _playback.Waiting!;

        _presenter.Enqueue(new EnemyPhaseStartedEvent(), holdsInput: true);
        Assert.That(firstStep.Done.Task.IsCompleted, Is.False, "the rush waits until the action emitting the event has finished");
        _playback.Run();
        Assert.That(firstStep.Done.Task.IsCanceled, Is.True, "the beat waiting is cut short");
        Assert.That(_presenter.PlayingHeld, Is.True, "the rest of the move played at once, and the held event plays");
        Assert.That(_presenter.State.Figs.Find(fig => fig.Id == Partner)!.Q, Is.EqualTo(42), "the move played out to its end first");
        Assert.That(_playback.EndAllWaits(), Is.EqualTo(1), "only the held event waits its beat");
    }

    [Test]
    public void AHeldEvent_BehindAnother_RushesNothing()
    {
        _presenter.Enqueue(new EnemyPhaseStartedEvent(), holdsInput: true);
        _playback.Run();
        ManualPlayback.Delayed enemyPhase = _playback.Waiting!;

        _presenter.Enqueue(new RoundStartedEvent { Round = 2 }, holdsInput: true);
        _playback.Run();
        Assert.That(enemyPhase.Done.Task.IsCompleted, Is.False);
        Assert.That(_playback.EndAllWaits(), Is.EqualTo(2));
    }

    [Test]
    public void HeldAhead_IsTheCopyOfTheHeldEvent_WhileThePartnersPlayIsAheadOfIt()
    {
        int round = _battle.Round;
        _presenter.Enqueue(PartnersPlay(), holdsInput: false);
        _playback.Run();
        Assert.That(_presenter.HeldAhead, Is.Null, "nothing is held behind the partner's play");

        // This player's own action, which changed the model and emitted an event that holds input.
        _battle.Round = round + 1;
        _presenter.Enqueue(new EnemyPhaseStartedEvent(), holdsInput: true);
        Assert.That(_presenter.HeldAhead?.Round, Is.EqualTo(round + 1), "the controls read the copy stored with the held event");
        Assert.That(_presenter.Shown.Round, Is.EqualTo(round), "the screen still shows the partner's play");

        _playback.Run();
        Assert.That(_presenter.HeldAhead, Is.Null, "the held event plays, so the controls read what is shown");
        Assert.That(_presenter.Shown.Round, Is.EqualTo(round + 1));
    }

    [Test]
    public void HeldAhead_IsNotSet_BehindAnEventThatHoldsInput()
    {
        _presenter.Enqueue(new EnemyPhaseStartedEvent(), holdsInput: true);
        _playback.Run();
        _presenter.Enqueue(new RoundStartedEvent { Round = 2 }, holdsInput: true);
        Assert.That(_presenter.HeldAhead, Is.Null);
    }

    int Pings => _presenter.State.Fx.Count(fx => fx.Type == FxType.Ping);

    [Test]
    public void APing_ShowsAtOnce_WhenTheBoardHasCaughtUp()
    {
        _presenter.ShowPartnerPing(Partner, BattleSignalKind.Here, new Hex(40, 40));
        Assert.That(Pings, Is.EqualTo(1));
    }

    [Test]
    public void ThisPlayersOwnPing_ShowsAtOnce_WhileTheBoardPlaysBack()
    {
        _presenter.Enqueue(PartnersPlay(), holdsInput: false);
        _playback.Run();
        _presenter.ShowPing(0, BattleSignalKind.Here, new Hex(40, 40));
        Assert.That(Pings, Is.EqualTo(1), "made on the board as it shows now");
    }

    [Test]
    public void APing_WaitsForTheEventsBeforeIt_NotForTheOnesAfter()
    {
        List<Hex> path = new List<Hex> { new Hex(40, 40), new Hex(41, 40) };
        _presenter.Enqueue(new MovedEvent { FigureId = Partner, Path = path }, holdsInput: false);
        _playback.Run();
        // The partner pings the hex the move ends on, as the battle stands after it, while the board still plays it.
        _presenter.ShowPartnerPing(Partner, BattleSignalKind.Here, new Hex(41, 40));
        _presenter.Enqueue(new RoundStartedEvent { Round = 2 }, holdsInput: true);
        Assert.That(Pings, Is.EqualTo(0), "held while the move plays");

        while (_presenter.Banner != "Round 2")
            _playback.EndWait();
        Assert.That(Pings, Is.EqualTo(1), "shown once the move has played, ahead of the round after it");
    }

    [Test]
    public void Reattaching_DropsThePlaybackOfTheBattleBefore()
    {
        _presenter.Enqueue(new RoundStartedEvent { Round = 2 }, holdsInput: true);
        _presenter.Enqueue(new EnemyPhaseStartedEvent(), holdsInput: true);
        _playback.Run();
        Assert.That(_presenter.Banner, Is.EqualTo("Round 2"));

        BattleModel next = BattleTestHelper.CreateStarted(ClientGameConfig.Shared, seed: 2);
        _presenter.Attach(next, () => _changes++);
        Assert.That(_presenter.Shown, Is.SameAs(next));
        Assert.That((_presenter.Banner, _presenter.IsTrailing, _presenter.HoldsInput), Is.EqualTo(((string?)null, false, false)));

        int version = _presenter.Version;
        int changes = _changes;
        _playback.EndAllWaits();
        Assert.That((_presenter.Version, _changes, _presenter.Banner), Is.EqualTo((version, changes, (string?)null)),
            "the old battle's beat, ending, changes nothing on the new board");

        _presenter.Enqueue(new RoundStartedEvent { Round = 3 }, holdsInput: true);
        _playback.Run();
        Assert.That(_presenter.Banner, Is.EqualTo("Round 3"), "the new battle plays back");
    }

    [Test]
    public void Detaching_StopsPlayback_AndTakesNoMoreEvents()
    {
        _presenter.Enqueue(new RoundStartedEvent { Round = 2 }, holdsInput: true);
        _playback.Run();
        _presenter.Detach();
        Assert.That((_presenter.Shown, _presenter.IsTrailing), Is.EqualTo(((BattleModel?)null, false)));

        _presenter.Enqueue(new EnemyPhaseStartedEvent(), holdsInput: true);
        Assert.That(_presenter.IsTrailing, Is.False);
        _playback.EndAllWaits();
        Assert.That(_presenter.Shown, Is.Null);
    }
}
