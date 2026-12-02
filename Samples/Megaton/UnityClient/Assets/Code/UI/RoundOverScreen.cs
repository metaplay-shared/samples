using Game.ClientCore;
using Game.Logic;
using UnityEngine.UIElements;

namespace Game.UnityClient.UI
{
    /// <summary>The round's result over the globe (UI/RoundOver.uxml), and the way back to the menu.</summary>
    public sealed class RoundOverScreen
    {
        readonly ApplicationStateManager _app;
        readonly Label _title;
        readonly Label _text;
        MatchModel _shownMatch;

        public VisualElement Root { get; }

        public RoundOverScreen(VisualElement root, ApplicationStateManager app)
        {
            Root   = root;
            _app   = app;
            _title = root.Q<Label>("title");
            _text  = root.Q<Label>("text");
            root.Q<Button>("return").clicked += () => _app.Matchmaking.LeaveMatch();
        }

        public void Update()
        {
            // An ended match's result does not change, so it is shown once per match.
            MatchHud hud = _app.Presenter.Hud;
            if (ReferenceEquals(hud.Match, _shownMatch))
                return;
            _shownMatch = hud.Match;
            _title.text = hud.ResultTitle;
            _title.EnableInClassList("result__title--big", hud.Result != MatchResult.Draw);
            _title.EnableInClassList("result__title--won", hud.Result == MatchResult.Won);
            _title.EnableInClassList("result__title--draw", hud.Result == MatchResult.Draw);
            _text.text = hud.ResultText;
        }
    }
}
