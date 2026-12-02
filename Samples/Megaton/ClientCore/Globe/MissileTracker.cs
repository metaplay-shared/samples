using System.Collections.Generic;

namespace Game.ClientCore
{
    /// <summary>A missile in flight, and how much of its flight is behind it.</summary>
    public readonly struct MissileFlight
    {
        public readonly MissileView Missile;

        /// <summary>From 0 at launch to just under 1. A missile that reaches 1 has detonated.</summary>
        public readonly float Progress;

        public MissileFlight(MissileView missile, float progress)
        {
            Missile  = missile;
            Progress = progress;
        }
    }

    /// <summary>
    /// The missiles a globe renderer draws, reconciled against each <see cref="SceneState"/>. A missile new to the
    /// scene launches. A missile whose flight reaches its end detonates. A missile the scene stops listing detonates if
    /// it had about arrived (<see cref="LandedSlackTicks"/>), and is withdrawn otherwise.
    ///
    /// The renderer calls <see cref="Update"/> every frame with the scene it shows and the current tick. It then draws
    /// what changed (<see cref="Launched"/>, <see cref="Detonated"/>, <see cref="Withdrawn"/>) and places each missile
    /// of <see cref="InFlight"/> by its progress. An update allocates nothing unless the scene is a new one. Index the
    /// lists with a <c>for</c> loop, because <c>foreach</c> over an <see cref="IReadOnlyList{T}"/> allocates an
    /// enumerator.
    /// </summary>
    public sealed class MissileTracker
    {
        /// <summary>
        /// How many ticks before its impact tick a missile the scene stops listing counts as landed: the scene drops a
        /// missile at its impact tick, which the renderer's clock may not have reached when the scene arrives.
        /// </summary>
        public const double LandedSlackTicks = 2;

        readonly List<MissileFlight> _inFlight   = new List<MissileFlight>();
        readonly HashSet<int>        _inFlightIds = new HashSet<int>();
        readonly List<MissileView>   _launched   = new List<MissileView>();
        readonly List<MissileView>   _detonated  = new List<MissileView>();
        readonly List<MissileView>   _withdrawn  = new List<MissileView>();
        readonly HashSet<int>        _listedIds  = new HashSet<int>();

        /// <summary>
        /// The ids of missiles that have detonated or been withdrawn. A scene may still list such a missile, and its id
        /// here keeps it from launching again. An id is forgotten once a scene does not list it.
        /// </summary>
        readonly HashSet<int> _retiredIds = new HashSet<int>();

        SceneState _scene;

        /// <summary>The missiles in flight after the last <see cref="Update"/>, in launch order.</summary>
        public IReadOnlyList<MissileFlight> InFlight => _inFlight;

        /// <summary>
        /// The missiles the last <see cref="Update"/> launched. They are in <see cref="InFlight"/> too, unless they
        /// also detonated.
        /// </summary>
        public IReadOnlyList<MissileView> Launched => _launched;

        /// <summary>The missiles that reached their target in the last <see cref="Update"/>.</summary>
        public IReadOnlyList<MissileView> Detonated => _detonated;

        /// <summary>The missiles the scene stopped listing before they arrived, in the last <see cref="Update"/>.</summary>
        public IReadOnlyList<MissileView> Withdrawn => _withdrawn;

        /// <summary>
        /// Reconciles the missiles with <paramref name="scene"/> when it is not the scene of the last call, and advances
        /// the flights to <paramref name="currentTickFractional"/>, the current tick of the scene's source
        /// (<see cref="MatchPresenter.CurrentTickFractional"/>). A missile that a new scene lists and whose flight is
        /// already over is in both <see cref="Launched"/> and <see cref="Detonated"/>. <paramref name="scene"/> may be
        /// null before the first scene.
        /// </summary>
        public void Update(SceneState scene, double currentTickFractional)
        {
            _launched.Clear();
            _detonated.Clear();
            _withdrawn.Clear();

            if (scene != null && !ReferenceEquals(scene, _scene))
            {
                _scene = scene;
                ReconcileScene(scene, currentTickFractional);
            }

            AdvanceFlights(currentTickFractional);
        }

        /// <summary>Forgets every missile, for a renderer that starts over, such as at the start of a match.</summary>
        public void Reset()
        {
            _inFlight.Clear();
            _inFlightIds.Clear();
            _launched.Clear();
            _detonated.Clear();
            _withdrawn.Clear();
            _retiredIds.Clear();
            _scene = null;
        }

        void ReconcileScene(SceneState scene, double currentTickFractional)
        {
            IReadOnlyList<MissileView> missiles = scene.Missiles;
            _listedIds.Clear();
            for (int ndx = 0; ndx < missiles.Count; ndx++)
                _listedIds.Add(missiles[ndx].Id);

            // Forget the retired ids the scene no longer lists before retiring more, so a missile retired now is still
            // kept from launching again by the next scene.
            _retiredIds.RemoveWhere(IsNotListed);

            for (int ndx = 0; ndx < missiles.Count; ndx++)
            {
                MissileView missile = missiles[ndx];
                if (_inFlightIds.Contains(missile.Id) || _retiredIds.Contains(missile.Id))
                    continue;
                _inFlight.Add(new MissileFlight(missile, 0f));
                _inFlightIds.Add(missile.Id);
                _launched.Add(missile);
            }

            int kept = 0;
            for (int ndx = 0; ndx < _inFlight.Count; ndx++)
            {
                MissileFlight flight = _inFlight[ndx];
                if (_listedIds.Contains(flight.Missile.Id))
                {
                    _inFlight[kept++] = flight;
                    continue;
                }

                Retire(flight.Missile);
                if (currentTickFractional >= flight.Missile.ImpactTick - LandedSlackTicks)
                    _detonated.Add(flight.Missile);
                else
                    _withdrawn.Add(flight.Missile);
            }
            _inFlight.RemoveRange(kept, _inFlight.Count - kept);
        }

        void AdvanceFlights(double currentTickFractional)
        {
            int kept = 0;
            for (int ndx = 0; ndx < _inFlight.Count; ndx++)
            {
                MissileView missile  = _inFlight[ndx].Missile;
                float       progress = MissileArc.ComputeProgress(missile, currentTickFractional);
                if (progress >= 1f)
                {
                    Retire(missile);
                    _detonated.Add(missile);
                    continue;
                }
                _inFlight[kept++] = new MissileFlight(missile, progress);
            }
            _inFlight.RemoveRange(kept, _inFlight.Count - kept);
        }

        void Retire(MissileView missile)
        {
            _inFlightIds.Remove(missile.Id);
            _retiredIds.Add(missile.Id);
        }

        bool IsNotListed(int id) => !_listedIds.Contains(id);
    }
}
