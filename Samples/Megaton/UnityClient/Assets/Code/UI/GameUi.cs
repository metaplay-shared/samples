using Game.ClientCore;
using Game.UnityClient.Globe;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UnityClient.UI
{
    /// <summary>
    /// The client's screens, on one UI Toolkit panel (UI/Main.uxml): it shows the screen the presenter picks
    /// (<see cref="MatchPresenter.Screen"/>), and the connection overlay while the session loop is not connected, every
    /// frame, and lets each one update what it shows. The menu and the match HUD are laid out inside the screen's safe
    /// area; the dialogs and their scrims cover the whole screen. A recorded match shows no connection overlay, and its
    /// buttons change at once instead of by their USS transitions, which run on real time.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class GameUi : MonoBehaviour
    {
        [SerializeField] ApplicationStateManager _app;
        [SerializeField] GlobeRenderer           _renderer;
        [SerializeField] GlobeControls           _controls;
        [SerializeField] GlobeCamera             _camera;
        [SerializeField] VisualTreeAsset         _arsenalTileTemplate;

        VisualElement      _root;
        VisualElement      _safeArea;
        CityLabels         _cityLabels;
        MenuScreen         _menu;
        FindingMatchScreen _findingMatch;
        BriefingScreen     _briefing;
        MatchScreen     _matchHud;
        RoundOverScreen    _roundOver;
        ConnectionOverlay  _connection;
        readonly PopAnimations _pops = new PopAnimations();

        // Start, not OnEnable: the city labels need the cities the renderer makes in its Awake.
        void Start()
        {
            _root         = GetComponent<UIDocument>().rootVisualElement;
            _safeArea     = _root.Q("safe-area");
            _cityLabels   = new CityLabels(_root.Q("city-labels"), _renderer, _camera.Camera);
            _menu         = new MenuScreen(_root.Q("menu"), _app);
            _findingMatch = new FindingMatchScreen(_root.Q("finding-match"), _app);
            _briefing     = new BriefingScreen(_root.Q("briefing"), _app, _pops);
            _matchHud     = new MatchScreen(_root.Q("match-hud"), _arsenalTileTemplate, _app);
            _roundOver    = new RoundOverScreen(_root.Q("round-over"), _app);
            _connection   = new ConnectionOverlay(_root.Q("connection"), _app);
            _controls.IsOverControl = IsOverControl;
            _root.EnableInClassList("mt-replay", _app.Replay != null);
        }

        void OnDestroy()
        {
            if (_controls != null)
                _controls.IsOverControl = null;
            _menu?.Dispose();
        }

        void Update()
        {
            ApplySafeArea();

            ClientScreen screen = _app.Presenter.Screen;
            bool menu = !_app.Presenter.ShowsMatch;

            if (ShowScreen(_connection.Root, _app.Replay == null && _app.SessionLoop.State != SessionLoopState.Connected))
                _connection.Update();
            if (ShowScreen(_menu.Root, menu))
                _menu.Update();
            if (ShowScreen(_findingMatch.Root, screen == ClientScreen.FindingMatch))
                _findingMatch.Update();
            if (ShowScreen(_briefing.Root, screen == ClientScreen.Briefing))
                _briefing.Update();
            // The HUD stays laid out for the whole match, hidden outside the round, so its globe area has a layout on the
            // round's first frame. The HUD itself shows the arsenal while the player plays and the eliminated notice when
            // they watch.
            Show(_matchHud.Root, !menu);
            bool roundActive = screen.ShowsRound();
            _matchHud.Root.style.visibility = roundActive ? Visibility.Visible : Visibility.Hidden;
            if (roundActive)
                _matchHud.Update();
            if (ShowScreen(_roundOver.Root, screen == ClientScreen.RoundOver))
                _roundOver.Update();
            // The globe is framed above the HUD's controls in the round, and in the whole view on the other screens.
            FrameGlobe(roundActive ? _matchHud.GlobeArea : _root);
            _pops.Update();
        }

        // LateUpdate, after the camera has moved in its own (GlobeCamera runs first), so the labels sit on the cities of
        // the frame that renders.
        void LateUpdate() => _cityLabels.Update();

        /// <summary>
        /// Frame the globe in <paramref name="area"/>, the space the screen leaves free for it, across the screen's whole
        /// width. Before the panel's first layout the camera keeps its frame.
        /// </summary>
        void FrameGlobe(VisualElement area)
        {
            Rect bounds = area.worldBound;
            Rect full   = _root.worldBound;
            if (!(bounds.height > 0) || !(full.height > 0))
                return;
            // Panel coordinates run down from the top; viewport coordinates run up from the bottom.
            _camera.Frame = Rect.MinMaxRect(0f, 1f - bounds.yMax / full.height, 1f, 1f - bounds.yMin / full.height);
        }

        /// <summary>
        /// Show or hide a screen, and return whether it shows, for the caller to update it. A dialog in a screen that
        /// appears pops in.
        /// </summary>
        bool ShowScreen(VisualElement screen, bool shown)
        {
            bool wasShown = screen.style.display != DisplayStyle.None;
            Show(screen, shown);
            if (shown && !wasShown)
                screen.Query(className: "mt-dialog").ForEach(dialog => _pops.Start(dialog, fromScale: 0.85f, fromOpacity: 0f, duration: 0.3f));
            return shown;
        }

        /// <summary>Show or hide an element, without changing anything when it already is.</summary>
        public static void Show(VisualElement element, bool shown)
        {
            DisplayStyle display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            if (element.style.display != display)
                element.style.display = display;
        }

        /// <summary>Set a label's or a button's text, without changing anything when it already says that.</summary>
        public static void SetText(TextElement element, string text)
        {
            if (element.text != text)
                element.text = text;
        }

        /// <summary>Set the colour of all four sides of an element's border.</summary>
        public static void SetBorderColor(VisualElement element, Color color)
        {
            element.style.borderTopColor    = color;
            element.style.borderBottomColor = color;
            element.style.borderLeftColor   = color;
            element.style.borderRightColor  = color;
        }

        /// <summary>
        /// Whether <paramref name="element"/> and every element above it are displayed, for an animation that runs on its
        /// own schedule to skip its work while a screen above it is hidden.
        /// </summary>
        public static bool IsDisplayedInHierarchy(VisualElement element)
        {
            for (VisualElement ancestor = element; ancestor != null; ancestor = ancestor.parent)
            {
                if (ancestor.resolvedStyle.display == DisplayStyle.None)
                    return false;
            }
            return true;
        }

        /// <summary>Pad the safe area container so the menu and the HUD stay clear of notches and rounded corners.</summary>
        void ApplySafeArea()
        {
            IPanel panel = _root.panel;
            if (panel == null)
                return;
            Rect    safe        = Screen.safeArea;
            Vector2 topLeft     = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(safe.xMin, Screen.height - safe.yMax));
            Vector2 bottomRight = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(safe.xMax, Screen.height - safe.yMin));
            Rect    full        = _root.layout;
            _safeArea.style.left   = topLeft.x;
            _safeArea.style.top    = topLeft.y;
            _safeArea.style.right  = Mathf.Max(0, full.width - bottomRight.x);
            _safeArea.style.bottom = Mathf.Max(0, full.height - bottomRight.y);
        }

        /// <summary>
        /// Whether a screen position, in pixels from the bottom left, is over something on the screens that takes the
        /// pointer, such as a button or a dialog's scrim. The layout containers and the labels let it through.
        /// </summary>
        public bool IsOverControl(Vector2 screenPosition)
        {
            IPanel panel = _root.panel;
            if (panel == null)
                return false;
            Vector2 panelPosition = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screenPosition.x, Screen.height - screenPosition.y));
            return panel.Pick(panelPosition) != null;
        }
    }
}
