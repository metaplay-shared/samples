using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Game.Logic;

namespace Game.ClientCore
{
    /// <summary>
    /// The scenes of the main-menu globe: random missile launches between cities of different blocs, on a clock of
    /// its own. <see cref="MatchPresenter"/> calls <see cref="Update"/> every frame. In a match,
    /// <see cref="MatchSceneSource"/> creates the scenes instead.
    /// </summary>
    public sealed class DemoSceneSource
    {
        private const int MaxMissiles = 20;

        /// <summary> How often the feed launches missiles and produces a new scene. </summary>
        static readonly TimeSpan UpdateInterval = TimeSpan.FromMilliseconds(650);

        private readonly CityView[] _cityViews;
        private readonly WorldTopology.BlocInfo[] _attackerBlocs;  // blocs that have at least one city

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Random _rng = new Random();
        private TimeSpan? _lastUpdateAt;

        private readonly List<MissileView> _missiles = new List<MissileView>();
        private int _nextMissileId = 1;

        /// <summary> The scene the last <see cref="Update"/> created, or an empty scene before the first. </summary>
        public SceneState Scene { get; private set; } = new SceneState();

        /// <summary>
        /// The demo's clock, in ticks since the demo started, at the match's tick rate. The missiles' ticks are on this
        /// clock, and a renderer reads it each frame to place the missiles.
        /// </summary>
        public double CurrentTickFractional => _clock.Elapsed.TotalSeconds * MatchModel.TicksPerSecondConst;

        private long CurrentTick => (long)CurrentTickFractional;
        private int Defcon => Math.Max(1, 5 - (int)(_clock.Elapsed.TotalSeconds / 11));

        public DemoSceneSource(WorldTopology topology)
        {
            _cityViews = topology.Blocs
                .SelectMany(b => b.CityIds.Select(cityId => new CityView { Id = cityId, Alive = true }))
                .ToArray();
            _attackerBlocs = topology.Blocs.Where(b => b.CityIds.Count > 0).ToArray();
        }

        /// <summary>
        /// Creates a new <see cref="Scene"/> when <see cref="UpdateInterval"/> has passed since the last one. The first
        /// call always creates one. Returns whether <see cref="Scene"/> changed.
        /// </summary>
        public bool Update()
        {
            TimeSpan elapsed = _clock.Elapsed;
            if (_lastUpdateAt is TimeSpan last && elapsed - last < UpdateInterval)
                return false;
            _lastUpdateAt = elapsed;

            long currentTick = CurrentTick;
            int defcon = Defcon;

            _missiles.RemoveAll(missile => missile.ImpactTick <= currentTick);

            // Launch between 1 and 6 - DEFCON missiles, so more missiles fly as DEFCON drops.
            if (_attackerBlocs.Length >= 2 && _missiles.Count < MaxMissiles)
            {
                int burst = 1 + _rng.Next(Math.Max(1, 6 - defcon));
                for (int b = 0; b < burst && _missiles.Count < MaxMissiles; b++)
                    Launch(currentTick);
            }

            Publish(currentTick);
            return true;
        }

        private void Launch(long currentTick)
        {
            // A random attacker, and a random target bloc other than the attacker.
            int attackerIndex = _rng.Next(_attackerBlocs.Length);
            int targetIndex = _rng.Next(_attackerBlocs.Length - 1);
            if (targetIndex >= attackerIndex)
                targetIndex++;

            WorldTopology.BlocInfo attacker = _attackerBlocs[attackerIndex];
            WorldTopology.BlocInfo target = _attackerBlocs[targetIndex];

            _missiles.Add(new MissileView
            {
                Id = _nextMissileId++,
                FromCityId = attacker.CityIds[_rng.Next(attacker.CityIds.Count)],
                ToCityId = target.CityIds[_rng.Next(target.CityIds.Count)],
                LaunchTick = currentTick,
                ImpactTick = currentTick + MatchModel.MissileTravelTicks,
            });
        }

        private void Publish(long currentTick)
        {
            Scene = new SceneState
            {
                // The whole tick of this update, without a sub-tick part.
                CurrentTickFractional = currentTick,
                Cities = _cityViews,
                Missiles = _missiles.ToArray(),
            };
        }
    }
}
