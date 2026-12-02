using Game.ClientCore;
using Game.Logic;
using Game.UnityClient.Globe;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UnityClient.UI
{
    /// <summary>
    /// The match over the globe while the round runs (UI/MatchHud.uxml): the round clock, the target prompt while a
    /// warhead is armed, and the player's arsenal of one tile per warhead size (UI/ArsenalTile.uxml), or the eliminated
    /// notice. What each tile shows comes from the shared rules in <see cref="MatchHud"/>.
    /// </summary>
    public sealed class MatchScreen
    {
        readonly ApplicationStateManager _app;
        readonly Label         _timer;
        readonly Label         _prompt;
        readonly VisualElement _arsenal;
        readonly Label         _hint;
        readonly Button        _leave;
        readonly VisualElement _eliminated;
        readonly Dictionary<WarheadType, TileElements> _tiles = new Dictionary<WarheadType, TileElements>();
        MatchGlobeLayout _coloredLayout;

        sealed class TileElements
        {
            public Button     Button;
            public ChargeRing Ring;
            public Label      Label;
        }

        public VisualElement Root { get; }

        /// <summary>The space above the arsenal, which the globe is framed in.</summary>
        public VisualElement GlobeArea { get; }

        public MatchScreen(VisualElement root, VisualTreeAsset tileTemplate, ApplicationStateManager app)
        {
            Root        = root;
            _app        = app;
            _timer      = root.Q<Label>("round-timer");
            _prompt     = root.Q<Label>("prompt");
            _arsenal    = root.Q("arsenal");
            _hint       = root.Q<Label>("hint");
            _leave      = root.Q<Button>("leave");
            _eliminated = root.Q("eliminated");
            GlobeArea   = root.Q("globe-area");
            // The arsenal shows until the first update, so the globe's frame during the briefing is the round's.
            GameUi.Show(_eliminated, false);
            _leave.clicked += () => _app.Matchmaking.LeaveMatch();
            root.Q<Button>("eliminated-leave").clicked += () => _app.Matchmaking.LeaveMatch();

            VisualElement grid = root.Q("tiles");
            foreach (WarheadType type in MatchModel.WarheadTypes)
            {
                TemplateContainer container = tileTemplate.Instantiate();
                Button button = container.Q<Button>("tile");
                // The tile itself goes in the grid, so the grid lays out the buttons.
                grid.Add(button);
                button.name = $"tile-{type}";
                button.clicked += () => _app.Presenter.ToggleArmed(type);
                button.Q<Label>("megatons").text = MatchModel.GetWarheadSpec(type).Megatons.ToString();
                _tiles[type] = new TileElements
                {
                    Button = button,
                    Ring   = button.Q<ChargeRing>("ring"),
                    Label  = button.Q<Label>("label"),
                };
            }
        }

        public void Update()
        {
            MatchHud hud     = _app.Presenter.Hud;
            bool     canActInRound = hud.CanActInRound;

            GameUi.SetText(_timer, hud.RoundClockText);
            GameUi.Show(_prompt, hud.ArmedWarhead != null);
            if (hud.ArmedWarhead != null)
                _prompt.style.opacity = 0.775f + 0.225f * Mathf.Cos(Time.time * Mathf.PI);

            GameUi.Show(_arsenal, canActInRound);
            GameUi.Show(_leave, canActInRound);
            GameUi.Show(_eliminated, !canActInRound);
            if (!canActInRound)
                return;

            // The arsenal is framed in the player's bloc colour, set once per match.
            MatchGlobeLayout layout = _app.Presenter.Layout;
            if (layout != _coloredLayout)
            {
                _coloredLayout = layout;
                GameUi.SetBorderColor(_arsenal, GlobeAsset.ParseColor(layout.GetBlocColor(hud.SelfId)));
            }

            foreach ((WarheadType type, TileElements elements) in _tiles)
            {
                ArsenalTile tile = hud.GetTile(type);
                GameUi.SetText(elements.Label, tile.Label);
                elements.Ring.Progress = (float)tile.ChargeProgress;
                GameUi.Show(elements.Ring, tile.State == ArsenalTileState.Charging);
                elements.Button.SetEnabled(tile.CanPress);
                elements.Button.EnableInClassList("arsenal-tile--ready", tile.State == ArsenalTileState.Ready);
                elements.Button.EnableInClassList("arsenal-tile--armed", tile.State == ArsenalTileState.Armed);
                elements.Button.EnableInClassList("arsenal-tile--charging", tile.State == ArsenalTileState.Charging);
            }
            GameUi.SetText(_hint, hud.Hint);
        }
    }
}
