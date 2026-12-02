using System;
using UnityEngine;

namespace Game.UnityClient.Globe
{
    /// <summary>
    /// One city on the globe (the City prefab): a pip and a ring in its bloc's colour, a larger ring when it is the
    /// player's own, a pulsing reticle while it is a launch target, and a crater once it is destroyed. The marker sits
    /// on the globe's surface with its forward axis along the surface normal, so its flat parts lie on the surface. Its
    /// collider is the tap target, larger than the pip so that it is easy to hit on a phone.
    /// </summary>
    public sealed class CityMarker : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [SerializeField] Renderer _pip;
        [SerializeField] Renderer _ring;
        [SerializeField] Renderer _homeRing;
        [SerializeField] Renderer _reticleOuter;
        [SerializeField] Renderer _reticleInner;
        [SerializeField] GameObject _crater;
        [SerializeField] Collider _tapTarget;

        MaterialPropertyBlock _properties;
        Vector3               _pipScale;
        Color                 _reticleOuterColor;
        Color                 _reticleInnerColor;

        /// <summary>The world city id.</summary>
        public int Id { get; private set; }

        /// <summary>The city's name in the baked globe.</summary>
        public string Name { get; private set; }

        /// <summary>The direction from the globe's centre to the city.</summary>
        public Vector3 Normal { get; private set; }

        /// <summary>The colour of the city's bloc.</summary>
        public Color Color { get; private set; }

        /// <summary>Whether the scene lists the city. A match shows only its nations' cities.</summary>
        public bool IsShown { get; private set; } = true;

        public bool IsAlive { get; private set; } = true;

        public bool IsHome { get; private set; }

        public bool IsTargetable { get; private set; }

        /// <summary>What the city's label says: its remaining population in a match, otherwise its name.</summary>
        public string LabelText { get; private set; }

        /// <summary>
        /// Place the marker on the globe for city <paramref name="id"/>, in its bloc's colour.
        /// <paramref name="getBlocMaterial"/> gives a material in a colour that every city of that colour shares, so the
        /// SRP Batcher draws them together.
        /// </summary>
        public void Initialize(int id, string cityName, Vector3 surfacePosition, Color color, Func<Material, Color, Material> getBlocMaterial)
        {
            Id        = id;
            Name      = cityName;
            LabelText = cityName;
            Normal    = surfacePosition.normalized;
            Color     = color;
            transform.SetLocalPositionAndRotation(surfacePosition, Quaternion.LookRotation(Normal));
            gameObject.name = $"City {id} {cityName}";

            _pipScale   = _pip.transform.localScale;
            _pip.sharedMaterial      = getBlocMaterial(_pip.sharedMaterial, color);
            _ring.sharedMaterial     = getBlocMaterial(_ring.sharedMaterial, color);
            _homeRing.sharedMaterial = getBlocMaterial(_homeRing.sharedMaterial, color);
            // Only the targets' reticles pulse, each with its own properties.
            _properties = new MaterialPropertyBlock();
            _reticleOuterColor = _reticleOuter.sharedMaterial.GetColor(BaseColorId);
            _reticleInnerColor = _reticleInner.sharedMaterial.GetColor(BaseColorId);
            ShowState();
        }

        /// <summary>Show what a scene says about the city.</summary>
        public void SetState(bool shown, bool alive, bool home, bool targetable, string labelText)
        {
            if (shown == IsShown && alive == IsAlive && home == IsHome && targetable == IsTargetable && labelText == LabelText)
                return;

            IsShown      = shown;
            IsAlive      = alive;
            IsHome       = home;
            IsTargetable = targetable;
            LabelText    = labelText;
            ShowState();
        }

        /// <summary>Whether a tap can pick the city: it is shown, alive, and on the side of the globe facing the camera.</summary>
        public bool CanBePicked(Vector3 cameraPosition) => IsShown && IsAlive && Vector3.Dot(Normal, cameraPosition.normalized) > 0;

        /// <summary>
        /// Pulse the reticle: <paramref name="phase"/> is shared by every targetable city, so they all pulse together.
        /// </summary>
        public void ShowReticlePulse(float phase)
        {
            if (!IsTargetable)
                return;

            float a = 0.5f + 0.5f * Mathf.Sin(phase);
            float b = 0.5f + 0.5f * Mathf.Sin(phase + Mathf.PI * 0.66f);
            _reticleOuter.transform.localScale = Vector3.one * (1.0f + 0.20f * a);
            _reticleInner.transform.localScale = Vector3.one * (1.0f + 0.12f * (1 - a));
            SetAlpha(_reticleOuter, _reticleOuterColor, 0.35f + 0.55f * a);
            SetAlpha(_reticleInner, _reticleInnerColor, 0.30f + 0.50f * b);
        }

        /// <summary>
        /// Set the alpha of an additive reticle from the web client's (<see cref="LinearBlending"/>).
        /// </summary>
        void SetAlpha(Renderer target, Color color, float alpha)
        {
            color.a = LinearBlending.ConvertLightAlpha(alpha);
            _properties.SetColor(BaseColorId, color);
            target.SetPropertyBlock(_properties);
        }

        void ShowState()
        {
            bool drawn = IsShown && IsAlive;
            _pip.gameObject.SetActive(drawn);
            _pip.transform.localScale = _pipScale * (IsHome ? 1.7f : 1.0f);
            _ring.gameObject.SetActive(drawn && !IsHome);
            _homeRing.gameObject.SetActive(drawn && IsHome);
            _reticleOuter.gameObject.SetActive(IsTargetable);
            _reticleInner.gameObject.SetActive(IsTargetable);
            _crater.SetActive(IsShown && !IsAlive);
            _tapTarget.enabled = drawn;
        }
    }
}
