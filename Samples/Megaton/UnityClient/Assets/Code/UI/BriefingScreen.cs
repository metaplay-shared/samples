using Game.ClientCore;
using Game.Logic;
using Game.UnityClient.Globe;
using UnityEngine;
using UnityEngine.UIElements;
using EntityId = Metaplay.Core.EntityId;

namespace Game.UnityClient.UI
{
    /// <summary>
    /// The briefing before the round (UI/Briefing.uxml): a big countdown to the start, and a row per nation in its bloc's
    /// colour, with the player's own marked.
    /// </summary>
    public sealed class BriefingScreen
    {
        readonly ApplicationStateManager _app;
        readonly PopAnimations _pops;
        readonly Label         _countdown;
        readonly VisualElement _nations;
        MatchModel _shownMatch;
        string     _shownCountdown;

        public VisualElement Root { get; }

        public BriefingScreen(VisualElement root, ApplicationStateManager app, PopAnimations pops)
        {
            Root       = root;
            _app       = app;
            _pops      = pops;
            _countdown = root.Q<Label>("countdown");
            _nations   = root.Q("nations");
        }

        public void Update()
        {
            MatchHud   hud   = _app.Presenter.Hud;
            MatchModel match = hud.Match;

            // The HUD keeps the same string within a second, so a new one is a new second, and the count pops.
            string countdown = hud.StartCountdownText;
            if (!ReferenceEquals(countdown, _shownCountdown))
            {
                _shownCountdown = countdown;
                _countdown.text = countdown;
                _pops.Start(_countdown, fromScale: 1.18f, fromOpacity: 1f, duration: 0.22f);
            }

            // A new copy of the match may change the nations. The presenter builds the layout once for each copy.
            if (!ReferenceEquals(match, _shownMatch))
            {
                _shownMatch = match;
                ShowNations(match, _app.Presenter.Layout, hud.SelfId);
            }
        }

        void ShowNations(MatchModel match, MatchGlobeLayout layout, EntityId selfId)
        {
            _nations.Clear();
            foreach ((EntityId nationId, MatchNationState nation) in match.Nations)
            {
                bool  isSelf = nationId == selfId;
                Color color  = GlobeAsset.ParseColor(layout.GetBlocColor(nationId));

                VisualElement row = new VisualElement();
                row.AddToClassList("briefing__row");
                row.EnableInClassList("briefing__row--self", isSelf);
                if (isSelf)
                    GameUi.SetBorderColor(row, color);

                VisualElement dot = new VisualElement();
                dot.AddToClassList("briefing__dot");
                dot.style.backgroundColor = color;
                row.Add(dot);

                Label name = new Label(nation.Name);
                name.AddToClassList("briefing__name");
                row.Add(name);

                Label bloc = new Label(layout.GetBlocName(nationId));
                bloc.AddToClassList("briefing__bloc");
                row.Add(bloc);

                if (isSelf)
                {
                    Label you = new Label("YOU");
                    you.AddToClassList("briefing__you");
                    you.AddToClassList("font-bold");
                    you.style.backgroundColor = color;
                    row.Add(you);
                }
                _nations.Add(row);
            }
        }
    }
}
