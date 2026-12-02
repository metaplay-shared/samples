using Metaplay.Core;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// A client's view of its matchmaking requests: the status the server last reported, and the Play and Leave queue
    /// requests the server has not answered yet. The server answers each of those requests with exactly one
    /// <see cref="MatchmakingStatusUpdate"/>, in the order the requests were sent, so each status settles the oldest
    /// unanswered request.
    /// </summary>
    public class MatchmakingRequestState
    {
        enum Request
        {
            Play,
            LeaveQueue,
        }

        readonly Queue<Request> _unanswered = new Queue<Request>();

        /// <summary>The client's time at which the wait the server last reported runs out.</summary>
        MetaTime _waitEndsAt;

        /// <summary>
        /// The matchmaking status the server last reported, or <see cref="MatchmakingStatus.NotQueued"/> once the
        /// player is in a match or the server has ended the search.
        /// </summary>
        public MatchmakingStatus Status { get; private set; } = MatchmakingStatus.NotQueued;

        /// <summary>
        /// Whether the player sent Leave queue since they last sent Play. The client stops showing the search at once.
        /// The player is out of the queue only after the server has handled the request.
        /// </summary>
        public bool HasLeftQueue { get; private set; }

        /// <summary>
        /// Whether the player sent Start now since they last sent Play. The client then stops offering Start now and
        /// Leave queue (<see cref="CanActInQueue"/>).
        /// </summary>
        public bool HasAskedToStartNow { get; private set; }

        public int UnansweredRequests => _unanswered.Count;

        public bool IsAwaitingPlayAnswer => _unanswered.Contains(Request.Play);

        public void RecordPlaySent()
        {
            _unanswered.Enqueue(Request.Play);
            HasLeftQueue       = false;
            HasAskedToStartNow = false;
        }

        public void RecordLeaveQueueSent()
        {
            _unanswered.Enqueue(Request.LeaveQueue);
            HasLeftQueue = true;
        }

        /// <summary>The server sends no answer to Start now, so the request does not count as unanswered.</summary>
        public void RecordStartNowSent()
        {
            HasAskedToStartNow = true;
        }

        /// <summary>
        /// Applies the server's answer, which settles the oldest unanswered request. <paramref name="now"/> is the
        /// client's time: the wait the answer reports is counted down from it.
        /// </summary>
        public void ApplyStatus(MatchmakingStatusUpdate update, MetaTime now)
        {
            Status      = update.Status;
            _waitEndsAt = now + update.StartsWithin;
            if (_unanswered.Count > 0)
                _unanswered.Dequeue();
        }

        /// <summary>
        /// Applies a <see cref="MatchmakingSearchEnded"/>. The message answers no request, so the unanswered requests
        /// stay as they are.
        /// </summary>
        public void ApplySearchEnded()
        {
            Status = MatchmakingStatus.NotQueued;
        }

        /// <summary>The player is in a match, so out of the queue. The server sends no status for this.</summary>
        public void RecordMatchJoined()
        {
            Status = MatchmakingStatus.NotQueued;
        }

        /// <summary>
        /// Starts over for a new session. The server takes the player out of the queue when a session ends, and a
        /// request sent in the old session gets no answer in the new one.
        /// </summary>
        public void Reset()
        {
            _unanswered.Clear();
            Status             = MatchmakingStatus.NotQueued;
            HasLeftQueue       = false;
            HasAskedToStartNow = false;
        }

        /// <summary>Whether the player pressed Play and the client does not yet know if they are queued.</summary>
        public bool IsJoiningQueue(bool hasMatch) =>
            !hasMatch && !HasLeftQueue && IsAwaitingPlayAnswer;

        /// <summary>Whether the player is waiting in the queue for a match.</summary>
        public bool IsSearching(bool hasMatch) =>
            !hasMatch && !HasLeftQueue && Status == MatchmakingStatus.Queued;

        /// <summary>Whether the player can press Start now or Leave queue.</summary>
        public bool CanActInQueue(bool hasMatch) =>
            IsSearching(hasMatch) && !HasAskedToStartNow;

        /// <summary>
        /// The longest the player still waits before a match forms, at the client's time <paramref name="now"/>. Zero
        /// once the reported wait has run out.
        /// </summary>
        public MetaDuration ComputeRemainingWait(MetaTime now) =>
            now >= _waitEndsAt ? MetaDuration.Zero : _waitEndsAt - now;
    }
}
