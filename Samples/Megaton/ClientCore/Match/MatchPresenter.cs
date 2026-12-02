using Game.Logic;
using Metaplay.Core;

namespace Game.ClientCore
{
    /// <summary>
    /// What a client's screens and globe show, from the <see cref="MatchmakingFlow"/>: which screen shows, the match
    /// screen's controls (<see cref="Hud"/>), and the globe's scene. The scene comes from <see cref="DemoSceneSource"/>
    /// on the menu and from <see cref="MatchSceneSource"/> in a match. It turns the player's taps on the arsenal and
    /// the globe into launches.
    ///
    /// The client calls <see cref="Update(MetaTime)"/> once a frame before it draws. It gives its renderer
    /// <see cref="Scene"/> when <see cref="SceneChanged"/> is set, and starts the renderer over when
    /// <see cref="SceneStartsOver"/> is set. It calls <see cref="OnMatchChanged"/> from its match model listener.
    /// </summary>
    public sealed class MatchPresenter
    {
        readonly MatchmakingFlow  _flow;
        readonly WorldTopology    _topology;
        readonly MatchSceneSource _matchSceneSource;
        DemoSceneSource           _demoScenes;
        bool                      _hasUpdated;
        EntityId                  _shownMatchId = EntityId.None;
        double                    _matchTickFractional;
        bool                      _showsReplay;

        /// <param name="sceneResyncInterval">The resync interval of the <see cref="MatchSceneSource"/>.</param>
        public MatchPresenter(MatchmakingFlow flow, WorldTopology topology, MetaDuration? sceneResyncInterval = null)
        {
            _flow        = flow;
            _topology    = topology;
            _matchSceneSource = new MatchSceneSource(topology, sceneResyncInterval);
        }

        /// <summary>The rules of the match screen's controls, brought up to date by <see cref="Update"/>.</summary>
        public MatchHud Hud { get; } = new MatchHud();

        /// <summary>Which screen shows (<see cref="MatchmakingFlow.ComputeScreen"/>), as of the last <see cref="Update"/>.</summary>
        public ClientScreen Screen { get; private set; } = ClientScreen.Menu;

        /// <summary>Whether the screens and the globe show a match rather than the menu.</summary>
        public bool ShowsMatch => Screen.ShowsMatch();

        /// <summary>Where the match's nations are on the globe, or null outside a match.</summary>
        public MatchGlobeLayout Layout { get; private set; }

        /// <summary>The scene the globe shows, or null before the first <see cref="Update"/>.</summary>
        public SceneState Scene { get; private set; }

        /// <summary>Whether the last <see cref="Update"/> created a new <see cref="Scene"/>.</summary>
        public bool SceneChanged { get; private set; }

        /// <summary>
        /// Whether the renderer must clear what it shows before it takes <see cref="Scene"/>: on the first update,
        /// between the menu and a match, and from one match to another.
        /// </summary>
        public bool SceneStartsOver { get; private set; }

        /// <summary>
        /// The current tick of the source of <see cref="Scene"/>: the match's as of the last
        /// <see cref="Update(MetaTime)"/>, or the menu demo's. A renderer moves the missiles by it each frame
        /// (<see cref="MissileTracker.Update"/>).
        /// </summary>
        public double CurrentTickFractional =>
            ShowsMatch ? _matchTickFractional : _demoScenes != null ? _demoScenes.CurrentTickFractional : 0;

        /// <summary>Brings the screen, the controls and the globe's scene up to date.</summary>
        public void Update(MetaTime now) =>
            Update(_flow.Match, _flow.PlayerId ?? EntityId.None, _flow.ComputeScreen(), _flow.MatchCurrentTickFractional, now);

        /// <summary>
        /// <see cref="Update(MetaTime)"/> for a playback of a recorded match, seen from the side of
        /// <paramref name="playerId"/>'s nation, at the playback's clock. The controls show the warheads the recording
        /// arms, and the player's taps do nothing.
        /// </summary>
        public void Update(MatchReplay replay, EntityId playerId)
        {
            MatchModel match = replay.Model;
            ClientScreen screen = MatchmakingFlow.ComputeScreen(match, playerId, showsFindingMatch: false);
            Update(match, playerId, screen, replay.CurrentTickFractional, replay.Now, replay);
        }

        /// <summary><see cref="Update(MetaTime)"/> for a given state of the flow, which the tests set up without a session.</summary>
        /// <param name="replay">The playback shown, whose recorded arming the controls show, or null for a live match.</param>
        internal void Update(MatchModel match, EntityId playerId, ClientScreen screen, double matchTickFractional, MetaTime now, MatchReplay replay = null)
        {
            bool showsMatch = screen.ShowsMatch();
            Hud.Update(showsMatch ? match : null, playerId, matchTickFractional, now);
            if (replay != null)
                Hud.SetArmed(replay.ComputeArmedWarhead(playerId));
            Screen               = screen;
            _matchTickFractional = matchTickFractional;
            _showsReplay         = replay != null;

            EntityId shownMatchId = showsMatch ? match.EntityId : EntityId.None;
            SceneStartsOver = !_hasUpdated || shownMatchId != _shownMatchId;
            _hasUpdated     = true;
            _shownMatchId   = shownMatchId;
            if (SceneStartsOver)
            {
                // The renderer clears what it shows, so it needs a scene even when the scene source has nothing new. A
                // new demo starts with no missiles in flight.
                _demoScenes = showsMatch ? null : new DemoSceneSource(_topology);
                _matchSceneSource.MarkChanged();
            }

            if (showsMatch)
            {
                Layout       = _matchSceneSource.GetLayout(match);
                SceneChanged = _matchSceneSource.Update(match, playerId, matchTickFractional, Hud.ArmedWarhead, now);
                Scene        = _matchSceneSource.Scene;
            }
            else
            {
                Layout       = null;
                SceneChanged = _demoScenes.Update();
                Scene        = _demoScenes.Scene;
            }
        }

        /// <summary>
        /// The client calls it from <see cref="IMatchModelClientListener.MatchChanged"/>. The next <see cref="Update"/>
        /// then creates a scene.
        /// </summary>
        public void OnMatchChanged() => _matchSceneSource.MarkChanged();

        /// <summary>
        /// The player tapped an arsenal tile (<see cref="MatchHud.ToggleArmed"/>). Does nothing while a playback of a
        /// recorded match shows.
        /// </summary>
        public bool ToggleArmed(WarheadType type) => !_showsReplay && Hud.ToggleArmed(type);

        /// <summary>
        /// The player tapped a city. When <see cref="MatchHud.TryLaunch"/> accepts the tap, sends the launch to the
        /// server and returns true with <paramref name="launch"/>, for the client to show the launch before the server
        /// confirms it. Does nothing while a playback of a recorded match shows.
        /// </summary>
        public bool TryLaunchAt(int worldCityId, MetaTime now, out MatchHudLaunch launch)
        {
            launch = default;
            if (_showsReplay || !Hud.TryLaunch(Layout, worldCityId, now, out launch))
                return false;

            // The missile shows once the server has run the action and sent it back.
            _flow.MatchClient.Context?.EnqueueAction(new MatchLaunchMissile(launch.Warhead, launch.TargetNation, launch.TargetCityIndex));
            return true;
        }
    }
}
