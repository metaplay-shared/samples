using System;
using UnityEngine;

namespace Game.UnityClient.Globe
{
    /// <summary>
    /// A one-shot effect on the globe's surface (the Detonation, LaunchFlash and TargetPing prefabs): particle systems
    /// that lie flat on the surface along the effect's forward axis, or face the camera. The prefab's root particle
    /// system stops last and calls back, which returns the effect to its pool. Each play takes its particles' random
    /// numbers from a seed it is given, so the same play looks the same every time, as in a capture of a recorded match.
    /// </summary>
    [RequireComponent(typeof(ParticleSystem))]
    public sealed class GlobeEffect : MonoBehaviour
    {
        /// <summary>The particle systems drawn in the colour the effect is played in; the others keep their own.</summary>
        [SerializeField] ParticleSystem[] _tinted = Array.Empty<ParticleSystem>();

        ParticleSystem   _root;
        ParticleSystem[] _systems;

        /// <summary>Raised when the effect has finished, for its pool.</summary>
        public event Action<GlobeEffect> Finished;

        void Awake()
        {
            _root    = GetComponent<ParticleSystem>();
            _systems = GetComponentsInChildren<ParticleSystem>(includeInactive: true);
        }

        /// <summary>
        /// Play the effect at <paramref name="surfacePosition"/>, <paramref name="scale"/> times its size, with the tinted
        /// parts in <paramref name="tint"/>, and its particles' random numbers from <paramref name="seed"/>.
        /// </summary>
        public void Play(Vector3 surfacePosition, float scale, Color tint, uint seed)
        {
            transform.SetLocalPositionAndRotation(surfacePosition, Quaternion.LookRotation(surfacePosition.normalized));
            transform.localScale = Vector3.one * scale;
            foreach (ParticleSystem system in _tinted)
            {
                ParticleSystem.MainModule main = system.main;
                Color color = tint;
                color.a = main.startColor.color.a;
                main.startColor = color;
            }
            // A system takes a new seed only while it is stopped, as an effect from the pool is.
            for (int ndx = 0; ndx < _systems.Length; ndx++)
            {
                _systems[ndx].useAutoRandomSeed = false;
                _systems[ndx].randomSeed        = seed * 31u + (uint)ndx;
            }
            _root.Play(withChildren: true);
        }

        /// <summary>Stop the effect at once and clear its particles, which returns it to its pool.</summary>
        public void Stop() => _root.Stop(withChildren: true, ParticleSystemStopBehavior.StopEmittingAndClear);

        void OnParticleSystemStopped() => Finished?.Invoke(this);
    }
}
