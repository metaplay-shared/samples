using UnityEngine;

namespace Game.UnityClient.Globe
{
    /// <summary>
    /// The stars behind the globe: a particle system whose particles are placed once, at random on a thick shell far
    /// around the globe, and never move or die. The system emits nothing itself, and is paused once they are placed.
    /// </summary>
    [RequireComponent(typeof(ParticleSystem))]
    public sealed class StarField : MonoBehaviour
    {
        [SerializeField] int   _count       = 2500;
        [SerializeField] float _innerRadius = 2200f;
        [SerializeField] float _outerRadius = 3700f;
        [SerializeField] float _size        = 5f;
        [SerializeField] int   _seed        = 1;

        void Start()
        {
            ParticleSystem         system = GetComponent<ParticleSystem>();
            ParticleSystem.Particle[] stars = new ParticleSystem.Particle[_count];
            System.Random random = new System.Random(_seed);
            Color32 color = system.main.startColor.color;
            for (int ndx = 0; ndx < stars.Length; ndx++)
            {
                Vector3 direction = new Vector3((float)random.NextDouble() * 2 - 1, (float)random.NextDouble() * 2 - 1, (float)random.NextDouble() * 2 - 1);
                if (direction.sqrMagnitude < 1e-4f || direction.sqrMagnitude > 1f)
                {
                    ndx--;
                    continue;
                }
                stars[ndx].position          = direction.normalized * Mathf.Lerp(_innerRadius, _outerRadius, (float)random.NextDouble());
                stars[ndx].startSize         = _size * (0.6f + 0.8f * (float)random.NextDouble());
                stars[ndx].startColor        = color;
                stars[ndx].startLifetime     = 1e9f;
                stars[ndx].remainingLifetime = 1e9f;
            }
            system.SetParticles(stars, stars.Length);
            // Paused, the system still draws the stars but no longer simulates them every frame.
            system.Pause();
        }
    }
}
