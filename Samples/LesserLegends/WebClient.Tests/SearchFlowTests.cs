using WebClient.Services;

namespace WebClient.Tests;

/// <summary>
/// The search for a battle on the client (<c>Services/SearchFlow.cs</c>): each answer from the server read against the
/// stage it arrives in, the loadout held still while a search is up, and the stages that give up waiting. The browser
/// tests see only the common path; the orders of answers here are the ones a slow or busy server produces.
/// </summary>
[TestFixture]
public class SearchFlowTests
{
    static readonly DateTime  T0       = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    static readonly TimeSpan  FillWait = TimeSpan.FromSeconds(20);

    static SearchFlow Queued()
    {
        SearchFlow flow = new SearchFlow();
        Assert.That(flow.Press(solo: false, T0), Is.True);
        flow.OnSearching(FillWait, T0);
        return flow;
    }

    [Test]
    public void APressShowsTheSearchAtOnce_AndASecondPressSendsNothing()
    {
        SearchFlow coop = new SearchFlow();
        Assert.That(coop.Press(solo: false, T0), Is.True);
        Assert.That(coop.Stage, Is.EqualTo(SearchStage.Queued));
        Assert.That(coop.ShowsSearch, Is.True);
        Assert.That(coop.SidekickAt, Is.Null, "no countdown before the server has said how long the queue holds the player");
        Assert.That(coop.Press(solo: false, T0), Is.False);
        Assert.That(coop.Press(solo: true, T0), Is.False);

        SearchFlow solo = new SearchFlow();
        Assert.That(solo.Press(solo: true, T0), Is.True);
        Assert.That(solo.Stage, Is.EqualTo(SearchStage.StartingSolo));
        Assert.That(solo.IsStartingSolo, Is.True);
        Assert.That(solo.ShowsSearch, Is.False, "a solo battle needs no queue, so it shows no search panel");
    }

    [Test]
    public void TheLoadoutHoldsStill_FromThePressUntilTheSearchEnds()
    {
        SearchFlow flow = new SearchFlow();
        Assert.That(flow.CanChangeLoadout, Is.True);
        flow.Press(solo: false, T0);
        Assert.That(flow.CanChangeLoadout, Is.False, "queued");
        flow.OnSearching(FillWait, T0);
        flow.Cancel(T0);
        Assert.That(flow.CanChangeLoadout, Is.False, "cancelling");
        flow.OnFound(battleAttached: false, T0);
        Assert.That(flow.CanChangeLoadout, Is.False, "awaiting the battle");
        Assert.That(flow.OnBattleAttached(hasPartner: false, T0), Is.True, "the battle ends the search");
        Assert.That(flow.CanChangeLoadout, Is.True, "the battle has the screen");

        flow.Press(solo: true, T0);
        flow.OnFailed();
        Assert.That(flow.CanChangeLoadout, Is.False, "while the failure's message is up");
        flow.AcknowledgeFailure();
        Assert.That(flow.CanChangeLoadout, Is.True);
    }

    [Test]
    public void TheServersAnswerStartsTheCountdown()
    {
        SearchFlow flow = Queued();
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Queued));
        Assert.That(flow.SidekickAt, Is.EqualTo(T0 + FillWait));

        // The answer to a press while the search already runs has no bound, and keeps the countdown.
        flow.OnSearching(TimeSpan.Zero, T0 + TimeSpan.FromSeconds(5));
        Assert.That(flow.SidekickAt, Is.EqualTo(T0 + FillWait));
    }

    [Test]
    public void AFoundBattleKeepsTheSearchUp_UntilTheBattleAttaches()
    {
        SearchFlow solo = new SearchFlow();
        solo.Press(solo: true, T0);
        solo.OnFound(battleAttached: false, T0);
        Assert.That(solo.Stage, Is.EqualTo(SearchStage.AwaitingBattle));
        Assert.That(solo.IsStartingSolo, Is.True, "Play still reads Starting");
        Assert.That(solo.Press(solo: true, T0), Is.False, "Play is not taken again before the battle shows");
        solo.OnBattleAttached(hasPartner: false, T0);
        Assert.That(solo.Stage, Is.EqualTo(SearchStage.Idle));

        SearchFlow coop = Queued();
        coop.OnFound(battleAttached: false, T0);
        Assert.That(coop.ShowsSearch, Is.True);
        Assert.That(coop.Cancel(T0), Is.False, "a formed battle cannot be cancelled");
        coop.OnBattleAttached(hasPartner: false, T0);
        Assert.That(coop.ShowsSearch, Is.False);
    }

    [Test]
    public void ABattleThatAttachedBeforeItsFoundEndsTheSearchAtOnce()
    {
        SearchFlow flow = new SearchFlow();
        flow.Press(solo: true, T0);
        flow.OnBattleAttached(hasPartner: true, T0);
        flow.OnFound(battleAttached: true, T0);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Idle));
    }

    [Test]
    public void ACancelPressedBeforeTheFirstAnswer_IsNotUndoneByIt()
    {
        SearchFlow flow = new SearchFlow();
        flow.Press(solo: false, T0);
        Assert.That(flow.Cancel(T0), Is.True);
        flow.OnSearching(FillWait, T0);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Cancelling), "the answer to the press, not to the cancel");
        Assert.That(flow.Cancel(T0), Is.False, "the cancel is not sent twice");
        flow.OnIdle();
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Idle));
    }

    [Test]
    public void StartNow_WaitsForTheBattle_AndTheLateAnswerToThePressChangesNothing()
    {
        SearchFlow flow = new SearchFlow();
        flow.Press(solo: false, T0);
        Assert.That(flow.StartNow(T0), Is.True);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.AwaitingBattle));
        Assert.That(flow.StartNow(T0), Is.False, "start now is not sent twice");
        Assert.That(flow.Cancel(T0), Is.False, "a search starting now can no longer be cancelled");
        flow.OnSearching(FillWait, T0);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.AwaitingBattle), "the answer to the press, not to start now");
        flow.OnFound(battleAttached: false, T0);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.AwaitingBattle));
        Assert.That(flow.Tick(T0 + SearchFlow.AnswerWait), Is.True, "a battle that never attaches fails the search");
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Failed));
    }

    [Test]
    public void StartNow_WhenTheServerHasNoSearch_EndsIt()
    {
        SearchFlow flow = Queued();
        flow.StartNow(T0);
        flow.OnIdle();
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Idle));
        Assert.That(new SearchFlow().StartNow(T0), Is.False, "nothing to start without a search");
    }

    [Test]
    public void ACancelTooLateForTheQueue_EndsInTheBattle()
    {
        SearchFlow flow = Queued();
        flow.Cancel(T0);
        flow.OnFound(battleAttached: false, T0);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.AwaitingBattle));
    }

    [Test]
    public void ASoloPressWhileACoopSearchRuns_ShowsThatSearch()
    {
        SearchFlow flow = new SearchFlow();
        flow.Press(solo: true, T0);
        flow.OnSearching(TimeSpan.Zero, T0);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Queued));
        Assert.That(flow.ShowsSearch, Is.True, "the running search can be cancelled");
        Assert.That(flow.IsStartingSolo, Is.False);
    }

    [Test]
    public void AFailureStaysUntilRead()
    {
        SearchFlow flow = new SearchFlow();
        flow.Press(solo: false, T0);
        flow.OnFailed();
        flow.OnIdle();
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Failed));
        Assert.That(flow.Press(solo: false, T0), Is.False);
        flow.AcknowledgeFailure();
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Idle));
    }

    [TestCase(true,  TestName = "Starting a solo battle")]
    [TestCase(false, TestName = "Asking for a co-op search")]
    public void AnUnansweredPressGivesUp(bool solo)
    {
        SearchFlow flow = new SearchFlow();
        flow.Press(solo, T0);
        Assert.That(flow.Tick(T0 + SearchFlow.AnswerWait - TimeSpan.FromMilliseconds(1)), Is.False);
        Assert.That(flow.Tick(T0 + SearchFlow.AnswerWait), Is.True);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Failed));
        Assert.That(flow.Tick(T0 + SearchFlow.AnswerWait * 2), Is.False, "a failure waits for the player, not the clock");
    }

    [Test]
    public void AQueuedSearchWaitsForTheSidekick_ThenGivesUp()
    {
        SearchFlow flow = Queued();
        Assert.That(flow.Tick(T0 + FillWait), Is.False, "the queue forms the battle with the sidekick at the end of its wait");
        Assert.That(flow.Tick(T0 + FillWait + SearchFlow.AnswerWait), Is.True);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Failed));
    }

    [Test]
    public void ASearchAlreadyRunningOnTheServer_WaitsWithNoLimit()
    {
        SearchFlow flow = new SearchFlow();
        flow.OnSearching(TimeSpan.Zero, T0);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Queued));
        Assert.That(flow.Tick(T0 + TimeSpan.FromHours(1)), Is.False);
    }

    [Test]
    public void AnUnansweredCancelCountsAsDone()
    {
        SearchFlow flow = Queued();
        flow.Cancel(T0 + TimeSpan.FromSeconds(1));
        Assert.That(flow.Tick(T0 + TimeSpan.FromSeconds(1) + SearchFlow.AnswerWait), Is.True);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Idle));
    }

    [Test]
    public void ABattleThatNeverAttachesGivesUp()
    {
        SearchFlow flow = new SearchFlow();
        flow.Press(solo: true, T0);
        flow.OnFound(battleAttached: false, T0 + TimeSpan.FromSeconds(1));
        Assert.That(flow.Tick(T0 + SearchFlow.AnswerWait), Is.False, "the wait starts again at the answer");
        Assert.That(flow.Tick(T0 + TimeSpan.FromSeconds(1) + SearchFlow.AnswerWait), Is.True);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Failed));
    }

    [Test]
    public void ANewSessionEndsTheSearch()
    {
        SearchFlow flow = Queued();
        flow.OnSessionStarted();
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Idle));
        Assert.That(flow.SidekickAt, Is.Null);
        Assert.That(flow.Tick(T0 + TimeSpan.FromHours(1)), Is.False);
    }

    [Test]
    public void ACoopBattleShowsItsPartner_ThenTakesTheScreen()
    {
        SearchFlow flow = Queued();
        flow.OnFound(battleAttached: false, T0);
        Assert.That(flow.OnBattleAttached(hasPartner: true, T0), Is.True);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.PartnerFound));
        Assert.That((flow.RevealsPartner, flow.ShowsSearch, flow.CanChangeLoadout), Is.EqualTo((true, true, false)));
        Assert.That(flow.OnBattleAttached(hasPartner: true, T0), Is.False, "a battle that changes while its partner shows does not start the reveal again");
        flow.OnFound(battleAttached: true, T0);
        flow.OnSearching(FillWait, T0);
        flow.OnIdle();
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.PartnerFound), "late answers to the search leave the reveal alone");
        Assert.That(flow.Tick(T0 + SearchFlow.RevealHold - TimeSpan.FromMilliseconds(1)), Is.False);
        Assert.That(flow.Tick(T0 + SearchFlow.RevealHold), Is.True);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Idle), "the reveal ends in the battle, not in a failure");
    }

    [Test]
    public void ABattleThatAttachedBeforeItsFound_StillShowsThePartner()
    {
        SearchFlow flow = Queued();
        flow.OnBattleAttached(hasPartner: true, T0);
        flow.OnFound(battleAttached: true, T0);
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.PartnerFound));
    }

    [Test]
    public void NoPartnerIsShown_ForASoloBattle_OrABattleWithout()
    {
        SearchFlow solo = new SearchFlow();
        solo.Press(solo: true, T0);
        Assert.That(solo.OnBattleAttached(hasPartner: true, T0), Is.True);
        Assert.That(solo.Stage, Is.EqualTo(SearchStage.Idle), "a solo battle goes straight in");

        // A co-op press that puts the player back in a solo battle they had left: both seats are theirs.
        SearchFlow back = Queued();
        back.OnBattleAttached(hasPartner: false, T0);
        Assert.That(back.Stage, Is.EqualTo(SearchStage.Idle));

        // A battle attached by a new session, with no search on show, ends nothing.
        Assert.That(new SearchFlow().OnBattleAttached(hasPartner: true, T0), Is.False);
    }

    [Test]
    public void APartnerOnShowGoes_WhenTheBattleLeaves()
    {
        SearchFlow flow = Queued();
        flow.OnBattleAttached(hasPartner: true, T0);
        flow.OnBattleDetached();
        Assert.That(flow.Stage, Is.EqualTo(SearchStage.Idle));
    }
}
