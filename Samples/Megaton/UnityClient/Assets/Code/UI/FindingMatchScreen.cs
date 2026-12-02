using Game.ClientCore;
using Metaplay.Core;
using UnityEngine.UIElements;

namespace Game.UnityClient.UI
{
    /// <summary>
    /// The match-finding dialog (UI/FindingMatch.uxml), while the player is queued: who takes the empty seats, the
    /// countdown to the match's start, Start now and Leave queue. After Start now its buttons are disabled until the
    /// match arrives.
    /// </summary>
    public sealed class FindingMatchScreen
    {
        readonly ApplicationStateManager _app;
        readonly Label  _status;
        readonly Button _startNow;
        readonly Button _leaveQueue;

        public VisualElement Root { get; }

        public FindingMatchScreen(VisualElement root, ApplicationStateManager app)
        {
            Root        = root;
            _app        = app;
            _status     = root.Q<Label>("status");
            _startNow   = root.Q<Button>("start-now");
            _leaveQueue = root.Q<Button>("leave-queue");
            _startNow.clicked   += () => _app.Matchmaking.StartMatchNow();
            _leaveQueue.clicked += () => _app.Matchmaking.LeaveQueue();
        }

        public void Update()
        {
            MatchmakingFlow matchmaking = _app.Matchmaking;
            GameUi.SetText(_status, matchmaking.FormatQueueCountdown(MetaTime.Now));

            bool canAct = matchmaking.CanActInQueue;
            _startNow.SetEnabled(canAct);
            _leaveQueue.SetEnabled(canAct);
        }
    }
}
