using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Message;

namespace Game.ClientCore.Tests;

/// <summary>
/// What the menu and the match-finding dialog show while the player's requests are with the server. The match arrives
/// as an entity association, which needs a session, so these cover the steps before the match. The request tracking
/// itself is tested in Backend/SharedCode.Tests (MatchmakingRequestStateTests).
/// </summary>
[TestFixture]
public class MatchmakingFlowTests
{
    static readonly EntityId Self = TestMatches.Nation(1);
    static readonly MetaTime Now  = MetaTime.FromMillisecondsSinceEpoch(1_000_000);

    readonly List<MetaMessage> _sent = new List<MetaMessage>();
    MatchmakingFlow _flow = null!;

    [SetUp]
    public void SetUp()
    {
        _sent.Clear();
        _flow = new MatchmakingFlow(new MatchClient(), _sent.Add, new EmptyMatchModelClientListener());
        _flow.OnSessionStarted(Self);
    }

    static MatchmakingStatusUpdate Answer(MatchmakingStatus status, int startsWithinSeconds = 0) =>
        new MatchmakingStatusUpdate(status, MetaDuration.FromSeconds(startsWithinSeconds));

    void Queue(int startsWithinSeconds = 10)
    {
        _flow.FindMatch();
        _flow.OnStatusUpdate(Answer(MatchmakingStatus.Queued, startsWithinSeconds), Now);
    }

    [Test]
    public void PlayWaitsForTheServerAndThenShowsTheQueue()
    {
        Assert.That(_flow.IsJoiningQueue, Is.False);

        _flow.FindMatch();
        Assert.That(_sent.Single(), Is.InstanceOf<MatchmakingEnterRequest>());
        Assert.That((_flow.IsJoiningQueue, _flow.UnansweredRequests), Is.EqualTo((true, 1)));
        Assert.That(_flow.ComputeScreen(), Is.EqualTo(ClientScreen.Menu), "no dialog before the server's answer");

        _flow.OnStatusUpdate(Answer(MatchmakingStatus.Queued, startsWithinSeconds: 10), Now);
        Assert.That((_flow.IsJoiningQueue, _flow.UnansweredRequests, _flow.Status), Is.EqualTo((false, 0, MatchmakingStatus.Queued)));
        Assert.That(_flow.ComputeScreen(), Is.EqualTo(ClientScreen.FindingMatch));
        Assert.That((_flow.IsInQueue, _flow.CanActInQueue, _flow.CanPressPlay), Is.EqualTo((true, true, false)));
    }

    [Test]
    public void TheDialogCountsDownTheLongestWaitAndThenSaysTheMatchIsStarting()
    {
        Queue(startsWithinSeconds: 10);

        Assert.That(_flow.FormatQueueCountdown(Now), Is.EqualTo("Starting in 10…"));
        Assert.That(_flow.FormatQueueCountdown(Now + MetaDuration.FromMilliseconds(3500)), Is.EqualTo("Starting in 7…"));
        Assert.That(_flow.FormatQueueCountdown(Now + MetaDuration.FromSeconds(12)), Is.EqualTo("Starting…"));
    }

    [Test]
    public void StartNowAsksTheServerOnceAndDisablesTheDialog()
    {
        _flow.StartMatchNow();
        Assert.That(_sent, Is.Empty, "not queued");

        Queue();
        _flow.StartMatchNow();
        _flow.StartMatchNow();

        Assert.That(_sent.OfType<MatchmakingStartNowRequest>().Count(), Is.EqualTo(1));
        Assert.That((_flow.IsInQueue, _flow.CanActInQueue), Is.EqualTo((true, false)));
        Assert.That(_flow.FormatQueueCountdown(Now), Is.EqualTo("Starting…"));
    }

    [Test]
    public void TheServerEndingTheSearchReturnsToTheMenu()
    {
        Queue();

        _flow.OnSearchEnded(new MatchmakingSearchEnded());

        Assert.That((_flow.ComputeScreen(), _flow.CanPressPlay), Is.EqualTo((ClientScreen.Menu, true)));
    }

    [Test]
    public void ARefusedPlayStopsWaiting()
    {
        _flow.FindMatch();
        _flow.OnStatusUpdate(Answer(MatchmakingStatus.Unavailable), Now);

        Assert.That((_flow.IsJoiningQueue, _flow.Status), Is.EqualTo((false, MatchmakingStatus.Unavailable)));
    }

    [Test]
    public void PlayIsDisabledWhileJoiningAndSaysWhenJoiningFailed()
    {
        Assert.That((_flow.CanPressPlay, _flow.PlayButtonText, _flow.ShowsJoinFailed), Is.EqualTo((true, "PLAY", false)));

        _flow.FindMatch();
        Assert.That((_flow.CanPressPlay, _flow.PlayButtonText, _flow.ShowsJoinFailed), Is.EqualTo((false, "JOINING…", false)));

        _flow.OnStatusUpdate(Answer(MatchmakingStatus.Unavailable), Now);
        Assert.That((_flow.CanPressPlay, _flow.PlayButtonText, _flow.MenuNote), Is.EqualTo((true, "PLAY", "Couldn't join matchmaking. Try again.")));

        // Trying again hides the note until the server answers.
        _flow.FindMatch();
        Assert.That(_flow.MenuNote, Is.Null);
    }

    [Test]
    public void PlayNeedsASessionWithTheGameServer()
    {
        _flow.OnSessionEnded();
        Assert.That((_flow.CanPressPlay, _flow.MenuNote, _flow.ComputeScreen()), Is.EqualTo((false, (string?)null, ClientScreen.Menu)));

        _flow.IsOfflineMode = true;
        _flow.OnSessionStarted(Self);
        Assert.That((_flow.CanPressPlay, _flow.MenuNote), Is.EqualTo((false, "Matches need the game server. Offline mode reaches the menu only.")));
    }

    [Test]
    public void TheScreenFollowsTheQueueAndTheMatchPhase()
    {
        EntityId rival = TestMatches.Nation(2);
        Assert.That(_flow.ComputeScreen(), Is.EqualTo(ClientScreen.Menu), "not queued and no match");
        Assert.That(MatchmakingFlow.ComputeScreen(match: null, Self, showsFindingMatch: true), Is.EqualTo(ClientScreen.FindingMatch));

        MatchModel match = TestMatches.Active(Self, rival);
        match.Phase = MatchPhase.Starting;
        Assert.That(MatchmakingFlow.ComputeScreen(match, Self, showsFindingMatch: false), Is.EqualTo(ClientScreen.Briefing));

        match.Phase = MatchPhase.Active;
        Assert.That(MatchmakingFlow.ComputeScreen(match, Self, showsFindingMatch: false), Is.EqualTo(ClientScreen.Match));
        Assert.That(MatchmakingFlow.ComputeScreen(match, TestMatches.Nation(9), showsFindingMatch: false), Is.EqualTo(ClientScreen.Eliminated), "not one of the nations");
        Assert.That(MatchmakingFlow.ComputeScreen(match, playerId: null, showsFindingMatch: false), Is.EqualTo(ClientScreen.Eliminated), "no player yet");
        foreach (CityState city in match.Nations[Self].Cities)
            city.Population = 0;
        Assert.That(MatchmakingFlow.ComputeScreen(match, Self, showsFindingMatch: false), Is.EqualTo(ClientScreen.Eliminated), "wiped out");

        match.Phase = MatchPhase.Ended;
        Assert.That(MatchmakingFlow.ComputeScreen(match, Self, showsFindingMatch: true), Is.EqualTo(ClientScreen.RoundOver));
    }

    [Test]
    public void LeaveQueueStopsWaitingAtOnce()
    {
        Queue();

        _flow.LeaveQueue();

        Assert.That(_sent.Last(), Is.InstanceOf<MatchmakingCancelRequest>());
        Assert.That((_flow.IsInQueue, _flow.ComputeScreen()), Is.EqualTo((false, ClientScreen.Menu)));
    }

    [Test]
    public void ANewSessionEndsBeingQueued()
    {
        Queue();
        _flow.FindMatch();
        _flow.OnSessionEnded();
        _flow.OnSessionStarted(Self);
        Assert.That((_flow.UnansweredRequests, _flow.IsJoiningQueue, _flow.IsInQueue), Is.EqualTo((0, false, false)));
    }

    [Test]
    public void LeaveMatchAsksTheServer()
    {
        _flow.LeaveMatch();
        Assert.That(_sent.Single(), Is.InstanceOf<MatchLeaveRequest>());
        Assert.That(_flow.MatchCurrentTickFractional, Is.EqualTo(0), "no match, no tick");
    }
}
