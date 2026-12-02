using Game.ClientCore;
using UnityEngine.UIElements;

namespace Game.UnityClient.UI
{
    /// <summary>
    /// The connection state while the session loop is not connected (UI/ConnectionOverlay.uxml): a spinner while it
    /// connects or reconnects on its own, or a dialog while it waits for the player, with a button to reconnect when
    /// that can help. The texts are the loop's (<see cref="SessionLoop.OverlayTitle"/>, <see cref="SessionLoop.OverlayText"/>,
    /// <see cref="SessionLoop.ReconnectButtonText"/>). A drop the SDK resumes on its own shows nothing.
    /// </summary>
    public sealed class ConnectionOverlay
    {
        readonly ApplicationStateManager _app;
        readonly VisualElement _connecting;
        readonly Label         _connectingTitle;
        readonly Label         _connectingText;
        readonly VisualElement _lost;
        readonly Label         _lostTitle;
        readonly Label         _lostText;
        readonly Button        _reconnect;

        public VisualElement Root { get; }

        public ConnectionOverlay(VisualElement root, ApplicationStateManager app)
        {
            Root             = root;
            _app             = app;
            _connecting      = root.Q("connecting");
            _connectingTitle = root.Q<Label>("connecting-title");
            _connectingText  = root.Q<Label>("connecting-text");
            _lost            = root.Q("lost");
            _lostTitle       = root.Q<Label>("lost-title");
            _lostText        = root.Q<Label>("lost-text");
            _reconnect       = root.Q<Button>("reconnect");
            _reconnect.clicked += () => _app.SessionLoop.Reconnect();
        }

        public void Update()
        {
            SessionLoop connection = _app.SessionLoop;
            bool lost = connection.State == SessionLoopState.Lost;
            GameUi.Show(_connecting, !lost);
            GameUi.Show(_lost, lost);
            if (!lost)
            {
                GameUi.SetText(_connectingTitle, connection.OverlayTitle);
                GameUi.SetText(_connectingText, connection.OverlayText);
                return;
            }

            GameUi.SetText(_lostTitle, connection.OverlayTitle);
            GameUi.SetText(_lostText, connection.OverlayText);
            string buttonText = connection.ReconnectButtonText;
            GameUi.Show(_reconnect, buttonText != null);
            if (buttonText != null)
                GameUi.SetText(_reconnect, buttonText);
        }
    }
}
