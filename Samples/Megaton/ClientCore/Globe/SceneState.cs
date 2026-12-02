using System;
using System.Collections.Generic;

namespace Game.ClientCore
{
    /// <summary>
    /// What the globe shows at one moment, which a client gives its globe renderer. The renderer reconciles each scene
    /// against what it draws, and moves the missiles along their flights between scenes. An engine renderer reconciles
    /// with a <see cref="MissileTracker"/>. <see cref="DemoSceneSource"/> creates the scenes of the menu globe, and
    /// <see cref="MatchSceneSource"/> the scenes of a match.
    ///
    /// An engine renderer reads the clock the missiles fly by every frame
    /// (<see cref="MatchPresenter.CurrentTickFractional"/>), and gets a scene only when something changed. The web
    /// client's <c>globe.js</c> cannot read that clock each frame across JS interop. It estimates the tick from
    /// <see cref="CurrentTickFractional"/> and the tick rate, and gets a new scene at a resync interval while missiles
    /// fly.
    ///
    /// The scene types are client-side view models, not serialized game state. They carry only ids and state that
    /// changes. Names, positions and colours are in the baked globe. The web client serializes the scene types to
    /// <c>globe.js</c> with System.Text.Json, through their public properties.
    /// </summary>
    public sealed class SceneState
    {
        /// <summary>
        /// The current tick of the scenes' source when the scene was created. In a match it includes the sub-tick part
        /// (<see cref="MatchmakingFlow.MatchCurrentTickFractional"/>).
        /// </summary>
        public double CurrentTickFractional { get; set; }

        /// <summary> The bloc of the local player's nation, which the renderer highlights, or -1 for none. </summary>
        public int SelfBlocId { get; set; } = -1;

        public IReadOnlyList<CityView> Cities { get; set; } = Array.Empty<CityView>();
        public IReadOnlyList<MissileView> Missiles { get; set; } = Array.Empty<MissileView>();
    }

    /// <summary> A city. The renderer finds its position in the baked globe by <see cref="Id"/>. </summary>
    public sealed class CityView
    {
        public int Id { get; set; }
        public bool Alive { get; set; } = true;

        /// <summary>
        /// The city's remaining population, which the renderer shows as the city's label. With -1, as in the menu demo,
        /// the renderer shows the baked city name.
        /// </summary>
        public int Population { get; set; } = -1;

        /// <summary>
        /// Whether the local player's armed warhead can be launched at the city. The renderer marks such a city with a
        /// reticle.
        /// </summary>
        public bool Targetable { get; set; }
    }

    /// <summary>
    /// A missile in flight from <see cref="FromCityId"/> to <see cref="ToCityId"/>. <see cref="LaunchTick"/> and
    /// <see cref="ImpactTick"/> are on the clock of <see cref="SceneState.CurrentTickFractional"/>.
    /// </summary>
    public sealed class MissileView
    {
        public int Id { get; set; }
        public int FromCityId { get; set; }
        public int ToCityId { get; set; }
        public long LaunchTick { get; set; }
        public long ImpactTick { get; set; }

        /// <summary>
        /// The warhead's yield, which the renderer sizes the missile and its detonation by. 0 when not set, as in the
        /// menu demo.
        /// </summary>
        public int Megatons { get; set; }
    }
}
