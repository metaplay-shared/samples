using Metaplay.Core;
using NUnit.Framework;

namespace Game.Logic.Tests
{
    [TestFixture]
    public class MatchmakingRequestStateTests
    {
        static readonly MetaTime Now = MetaTime.FromMillisecondsSinceEpoch(1_000_000);

        static MatchmakingStatusUpdate Answer(MatchmakingStatus status, int startsWithinSeconds = 0) =>
            new MatchmakingStatusUpdate(status, MetaDuration.FromSeconds(startsWithinSeconds));

        static MatchmakingRequestState Queued(int startsWithinSeconds = 10)
        {
            MatchmakingRequestState state = new MatchmakingRequestState();
            state.RecordPlaySent();
            state.ApplyStatus(Answer(MatchmakingStatus.Queued, startsWithinSeconds), Now);
            return state;
        }

        [Test]
        public void EachAnswerSettlesOneRequest()
        {
            MatchmakingRequestState state = new MatchmakingRequestState();
            state.RecordPlaySent();
            state.RecordPlaySent();
            Assert.That(state.UnansweredRequests, Is.EqualTo(2));

            state.ApplyStatus(Answer(MatchmakingStatus.Queued), Now);
            state.ApplyStatus(Answer(MatchmakingStatus.Queued), Now);

            Assert.That(state.UnansweredRequests, Is.EqualTo(0));
            Assert.That(state.IsAwaitingPlayAnswer, Is.False);
        }

        [Test]
        public void AnswersSettleTheRequestsInOrder()
        {
            MatchmakingRequestState state = new MatchmakingRequestState();
            state.RecordPlaySent();
            state.RecordLeaveQueueSent();

            state.ApplyStatus(Answer(MatchmakingStatus.Queued), Now);

            Assert.That(state.UnansweredRequests, Is.EqualTo(1));
            Assert.That(state.IsAwaitingPlayAnswer, Is.False);
            Assert.That(state.IsJoiningQueue(hasMatch: false), Is.False);
            Assert.That(state.IsSearching(hasMatch: false), Is.False, "the player has left");
        }

        [Test]
        public void PlayIsJoiningTheQueueUntilTheServerAnswers()
        {
            MatchmakingRequestState state = new MatchmakingRequestState();
            state.RecordPlaySent();
            Assert.That((state.IsJoiningQueue(hasMatch: false), state.IsSearching(hasMatch: false)), Is.EqualTo((true, false)));

            state.ApplyStatus(Answer(MatchmakingStatus.Queued), Now);
            Assert.That((state.IsJoiningQueue(hasMatch: false), state.IsSearching(hasMatch: false)), Is.EqualTo((false, true)));

            state.RecordPlaySent();
            state.ApplyStatus(Answer(MatchmakingStatus.Unavailable), Now);
            Assert.That(state.UnansweredRequests, Is.EqualTo(0));
            Assert.That((state.IsJoiningQueue(hasMatch: false), state.IsSearching(hasMatch: false)), Is.EqualTo((false, false)));
        }

        [Test]
        public void LeaveQueueEndsTheSearchAtOnceUntilPlay()
        {
            MatchmakingRequestState state = Queued();
            Assert.That(state.CanActInQueue(hasMatch: false), Is.True);

            state.RecordLeaveQueueSent();
            Assert.That(state.IsSearching(hasMatch: false), Is.False);
            Assert.That(state.CanActInQueue(hasMatch: false), Is.False);
            Assert.That(state.IsJoiningQueue(hasMatch: false), Is.False);

            state.ApplyStatus(Answer(MatchmakingStatus.NotQueued), Now);
            state.RecordPlaySent();
            state.ApplyStatus(Answer(MatchmakingStatus.Queued), Now);
            Assert.That(state.CanActInQueue(hasMatch: false), Is.True);
        }

        [Test]
        public void StartNowKeepsTheSearchButTakesTheButtonsAwayUntilTheNextPlay()
        {
            MatchmakingRequestState state = Queued();

            state.RecordStartNowSent();
            Assert.That((state.IsSearching(hasMatch: false), state.CanActInQueue(hasMatch: false)), Is.EqualTo((true, false)));
            Assert.That(state.UnansweredRequests, Is.EqualTo(0), "the server sends no answer to Start now");

            state.RecordPlaySent();
            state.ApplyStatus(Answer(MatchmakingStatus.Queued), Now);
            Assert.That(state.CanActInQueue(hasMatch: false), Is.True);
        }

        [Test]
        public void TheReportedWaitCountsDownFromWhenTheAnswerArrived()
        {
            MatchmakingRequestState state = Queued(startsWithinSeconds: 10);

            Assert.That(state.ComputeRemainingWait(Now), Is.EqualTo(MetaDuration.FromSeconds(10)));
            Assert.That(state.ComputeRemainingWait(Now + MetaDuration.FromSeconds(4)), Is.EqualTo(MetaDuration.FromSeconds(6)));
            Assert.That(state.ComputeRemainingWait(Now + MetaDuration.FromSeconds(25)), Is.EqualTo(MetaDuration.Zero));
        }

        [Test]
        public void TheServerEndingTheSearchAnswersNoRequest()
        {
            MatchmakingRequestState state = Queued();
            state.RecordPlaySent();

            state.ApplySearchEnded();

            Assert.That(state.Status, Is.EqualTo(MatchmakingStatus.NotQueued));
            Assert.That(state.UnansweredRequests, Is.EqualTo(1));
        }

        [Test]
        public void JoiningAMatchClearsQueued()
        {
            MatchmakingRequestState state = Queued();
            Assert.That(state.IsSearching(hasMatch: true), Is.False, "a match that has arrived ends the search");

            state.RecordMatchJoined();

            Assert.That(state.Status, Is.EqualTo(MatchmakingStatus.NotQueued));
            Assert.That(state.IsSearching(hasMatch: false), Is.False);
        }

        [Test]
        public void ResetStartsOver()
        {
            MatchmakingRequestState state = Queued();
            state.RecordStartNowSent();
            state.RecordLeaveQueueSent();

            state.Reset();

            Assert.That(state.Status, Is.EqualTo(MatchmakingStatus.NotQueued));
            Assert.That(state.UnansweredRequests, Is.EqualTo(0));
            Assert.That((state.HasLeftQueue, state.HasAskedToStartNow), Is.EqualTo((false, false)));
            Assert.That(state.IsJoiningQueue(hasMatch: false), Is.False);
        }
    }
}
