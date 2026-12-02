using Game.Logic;
using Metaplay.Core;

namespace Game.ClientCore
{
    /// <summary>
    /// The scenes of the globe in a match. It holds the match's <see cref="MatchGlobeLayout"/> and decides when the
    /// renderer gets a new <see cref="SceneState"/>. The renderer moves the missiles between scenes, so a new scene is
    /// due only when the match changed in a way the globe shows (<see cref="MarkChanged"/>), when the armed warhead
    /// changed, when the match model is another object, and at the resync interval while missiles fly.
    /// </summary>
    public sealed class MatchSceneSource
    {
        readonly WorldTopology _topology;
        readonly MetaDuration? _resyncInterval;

        MatchModel       _layoutMatch;
        MatchGlobeLayout _layout;

        MatchModel   _sceneMatch;
        WarheadType? _sceneArmed;
        MetaTime     _sceneCreatedAt;
        bool         _changed = true;

        /// <summary>The scene <see cref="Update"/> last created, or null before the first one.</summary>
        public SceneState Scene { get; private set; }

        /// <param name="resyncInterval">
        /// How often a scene is due without a change while missiles are in flight, or null for never. Only a renderer
        /// that estimates the tick between scenes needs it, to stay in step on long flights (<see cref="SceneState"/>).
        /// </param>
        public MatchSceneSource(WorldTopology topology, MetaDuration? resyncInterval = null)
        {
            _topology       = topology;
            _resyncInterval = resyncInterval;
        }

        /// <summary>
        /// The layout of <paramref name="match"/> on the globe, built once for each match model object. The scenes, the
        /// screens' nation colours and resolving a tapped city all use it.
        /// </summary>
        public MatchGlobeLayout GetLayout(MatchModel match)
        {
            if (_layout == null || !ReferenceEquals(_layoutMatch, match))
            {
                _layout      = MatchGlobeLayout.Build(match, _topology);
                _layoutMatch = match;
            }
            return _layout;
        }

        /// <summary>
        /// The match changed in a way the globe shows: a launch, an impact or the round's end. The next
        /// <see cref="Update"/> creates a scene.
        /// </summary>
        public void MarkChanged() => _changed = true;

        /// <summary>
        /// Creates a new <see cref="Scene"/> when one is due, and returns whether it did.
        /// <paramref name="currentTickFractional"/> is the match's tick with its sub-tick part, and
        /// <paramref name="armedWarhead"/> is the warhead the player has armed, or null.
        /// </summary>
        public bool Update(MatchModel match, EntityId selfId, double currentTickFractional, WarheadType? armedWarhead, MetaTime now)
        {
            bool missilesInFlight = match.Phase != MatchPhase.Ended && match.Missiles.Count > 0;
            bool isDue = _changed
                || !ReferenceEquals(match, _sceneMatch)
                || armedWarhead != _sceneArmed
                || (missilesInFlight && _resyncInterval is MetaDuration resync && now - _sceneCreatedAt >= resync);
            if (!isDue)
                return false;

            _changed        = false;
            _sceneMatch     = match;
            _sceneArmed     = armedWarhead;
            _sceneCreatedAt = now;
            Scene           = MatchSceneMapper.Build(match, GetLayout(match), selfId, currentTickFractional, armedWarhead);
            return true;
        }
    }
}
