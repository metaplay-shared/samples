using Game.ClientCore;
using UnityEngine;

namespace Game.UnityClient.Globe
{
    /// <summary>
    /// A missile in flight (the Missile prefab): its arc drawn up to the warhead, a wider glow along the arc, and the
    /// warhead itself as a bright head in a halo. The arc follows <see cref="MissileArc"/>, the same path every client
    /// draws, and brightens towards the target. <see cref="GlobeRenderer"/> moves it along its flight and fades it out
    /// after it lands.
    /// </summary>
    public sealed class MissileTrail : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [SerializeField] LineRenderer _line;
        [SerializeField] LineRenderer _glow;
        [SerializeField] Renderer     _head;
        [SerializeField] Renderer     _halo;

        readonly Vector3[] _path   = new Vector3[MissileArc.SegmentCount + 1];
        readonly Vector3[] _drawn  = new Vector3[MissileArc.SegmentCount + 1];
        readonly GradientColorKey[] _colorKeys = new GradientColorKey[4];
        readonly GradientAlphaKey[] _alphaKeys = new GradientAlphaKey[2];
        readonly Gradient           _gradient  = new Gradient();
        Vector3               _headScale;
        Vector3               _haloScale;
        MaterialPropertyBlock _properties;
        Color                 _color;
        Color                 _headColor;
        float                 _fadeTime;
        float                 _fadeDuration;
        /// <summary>How much of the whole arc the lines draw, from 0 to 1.</summary>
        float                 _drawnShare;

        /// <summary>The size of the warhead and its detonation, from its yield (<see cref="MissileArc.ComputeYieldScale"/>).</summary>
        public float Scale { get; private set; }

        /// <summary>Where the missile lands, on the globe's surface.</summary>
        public Vector3 Target { get; private set; }

        /// <summary>The colour of the bloc it was launched from.</summary>
        public Color Color => _color;

        /// <summary>Start a missile from <paramref name="from"/> to <paramref name="to"/>, both on the globe's surface.</summary>
        public void Launch(MissileView missile, Vector3 from, Vector3 to, Color color)
        {
            Scale      = MissileArc.ComputeYieldScale(missile.Megatons);
            Target     = to;
            _color     = color;
            gameObject.name = $"Missile {missile.Id}";

            System.Numerics.Vector3[] path = MissileArc.CreatePath(ConvertToNumerics(from), ConvertToNumerics(to));
            for (int ndx = 0; ndx < path.Length; ndx++)
                _path[ndx] = new Vector3(path[ndx].X, path[ndx].Y, path[ndx].Z);

            _properties ??= new MaterialPropertyBlock();
            _headColor  =   _head.sharedMaterial.GetColor(BaseColorId);
            _drawnShare = 0f;
            ShowOpacity(1f);
            ShowProgress(0f, pulse: 0f);
        }

        /// <summary>
        /// Draw the missile <paramref name="progress"/> (0 to 1) through its flight. <paramref name="pulse"/>, from -1
        /// to 1, throbs the head and its halo.
        /// </summary>
        public void ShowProgress(float progress, float pulse)
        {
            float position = Mathf.Clamp01(progress) * MissileArc.SegmentCount;
            int   index    = Mathf.Min((int)position, MissileArc.SegmentCount - 1);
            // The head glides between the arc's points, so it moves smoothly though the arc is sampled coarsely.
            Vector3 head = Vector3.Lerp(_path[index], _path[index + 1], position - index);

            for (int ndx = 0; ndx <= index; ndx++)
                _drawn[ndx] = _path[ndx];
            _drawn[index + 1] = head;
            ShowArc(_drawn, index + 2, position / MissileArc.SegmentCount);

            _head.transform.localPosition = head;
            _head.transform.localScale    = _headScale * ((1f + pulse * 0.18f) * Scale);
            _halo.transform.localPosition = head;
            _halo.transform.localScale    = _haloScale * ((1f + pulse * 0.3f) * Scale);
        }

        /// <summary>Turn the halo to face the camera.</summary>
        public void FaceCamera(Quaternion cameraRotation) => _halo.transform.rotation = cameraRotation;

        /// <summary>The missile landed or left the scene: draw its whole arc, if it landed, and start fading it out.</summary>
        public void StartFade(bool landed, float duration)
        {
            _fadeTime     = 0f;
            _fadeDuration = duration;
            if (landed)
            {
                ShowArc(_path, _path.Length, drawnShare: 1f);
                _head.gameObject.SetActive(false);
                _halo.gameObject.SetActive(false);
            }
        }

        /// <summary>Advance the fade. Returns false once it is over and the missile can be released.</summary>
        public bool AdvanceFade(float deltaTime)
        {
            _fadeTime += deltaTime;
            ShowOpacity(Mathf.Max(0f, 1f - _fadeTime / _fadeDuration));
            return _fadeTime < _fadeDuration;
        }

        void Awake()
        {
            // The prefab sizes the head and the halo for a mid-sized warhead; a missile scales them by its yield.
            _headScale = _head.transform.localScale;
            _haloScale = _halo.transform.localScale;
        }

        void OnEnable()
        {
            _head.gameObject.SetActive(true);
            _halo.gameObject.SetActive(true);
        }

        /// <summary>
        /// Draw the first <paramref name="pointCount"/> of <paramref name="points"/> as the arc, which is
        /// <paramref name="drawnShare"/> (0 to 1) of the whole one.
        /// </summary>
        void ShowArc(Vector3[] points, int pointCount, float drawnShare)
        {
            _line.positionCount = pointCount;
            _line.SetPositions(points);
            _glow.positionCount = pointCount;
            _glow.SetPositions(points);
            _drawnShare = drawnShare;
            ShowGradient();
        }

        void ShowOpacity(float opacity)
        {
            _alphaKeys[0] = new GradientAlphaKey(opacity, 0f);
            _alphaKeys[1] = new GradientAlphaKey(opacity, 1f);
            ShowGradient();

            Color head = _headColor;
            head.a = opacity;
            _properties.SetColor(BaseColorId, head);
            _head.SetPropertyBlock(_properties);
            Color halo = _color;
            halo.a = opacity;
            _properties.SetColor(BaseColorId, halo);
            _halo.SetPropertyBlock(_properties);
        }

        /// <summary>
        /// Colour the drawn part of the arc by where each point is on the whole arc, so the colour at a point stays the
        /// same as the missile flies.
        /// </summary>
        void ShowGradient()
        {
            for (int ndx = 0; ndx < _colorKeys.Length; ndx++)
            {
                float share = ndx / (float)(_colorKeys.Length - 1);
                _colorKeys[ndx] = new GradientColorKey(ComputeArcColor(share * _drawnShare), share);
            }
            _gradient.SetKeys(_colorKeys, _alphaKeys);
            _line.colorGradient = _gradient;
            _glow.colorGradient = _gradient;
        }

        /// <summary>
        /// The arc's colour at <paramref name="share"/> (0 to 1) of the way from the launch site to the target: it
        /// brightens towards the target, and whitens a little at the end, as the web client's does.
        /// </summary>
        Color ComputeArcColor(float share) => Color.Lerp(_color * (0.55f + 0.9f * share), Color.white, share * share * 0.3f);

        static System.Numerics.Vector3 ConvertToNumerics(Vector3 v) => new System.Numerics.Vector3(v.x, v.y, v.z);
    }
}
