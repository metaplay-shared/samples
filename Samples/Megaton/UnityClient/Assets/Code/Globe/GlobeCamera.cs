using Game.ClientCore;
using UnityEngine;

namespace Game.UnityClient.Globe
{
    /// <summary>
    /// Orbits the camera around the globe at its centre: it turns with <see cref="Orbit"/> and keeps turning for a
    /// moment after, zooms with <see cref="Zoom"/> between a near and a far limit, and drifts slowly on its own while
    /// <see cref="AutoRotate"/> is on, as the menu's globe does. It never pans.
    ///
    /// At the default zoom the globe and its atmosphere fill a share of the narrower side of <see cref="Frame"/>, the
    /// part of the screen the screens leave free, as <see cref="GlobeFraming"/> computes it, and sit at its centre: the
    /// projection is shifted off-centre, so the globe stays round wherever the frame is.
    ///
    /// It moves in LateUpdate, before the other scripts' LateUpdate, which project the globe onto the screen from where
    /// the camera is in the frame that renders, as the city labels do.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [DefaultExecutionOrder(-100)]
    public sealed class GlobeCamera : MonoBehaviour
    {
        /// <summary>How much of its turning speed the camera keeps per second after a drag.</summary>
        [SerializeField] float _orbitDamping = 0.02f;

        Camera _camera;
        /// <summary>Where the camera looks from.</summary>
        readonly GlobeOrbit _orbit = new GlobeOrbit();
        /// <summary>The zoom: 1 at the distance that frames the globe, larger closer in.</summary>
        float   _zoom = 1f;
        Vector2 _velocity;
        bool    _draggedThisFrame;
        float   _initialAzimuth;
        float   _initialPolar;
        Rect    _shownFrame = new Rect(0, 0, 1, 1);
        float   _framedDistance;

        /// <summary>Whether the camera drifts around the globe on its own.</summary>
        public bool AutoRotate { get; set; } = true;

        /// <summary>
        /// The part of the screen to frame the globe in, in viewport coordinates (0 to 1 from the bottom left). The
        /// camera eases to a new frame.
        /// </summary>
        public Rect Frame { get; set; } = new Rect(0, 0, 1, 1);

        /// <summary>The camera that draws the globe.</summary>
        public Camera Camera => _camera;

        void Awake()
        {
            _camera = GetComponent<Camera>();
            SetDirection(transform.position);
            _initialAzimuth = _orbit.Azimuth;
            _initialPolar   = _orbit.Polar;
            ApplyFrame();
        }

        /// <summary>Turn the camera by a drag of <paramref name="pixels"/> across the screen, y up.</summary>
        public void Orbit(Vector2 pixels)
        {
            // The globe follows the pointer: a drag to the right turns the camera left, a drag up turns it south.
            // A drag across the screen's whole height turns it half a turn, as the web client's does.
            Vector2 turn = new Vector2(-pixels.x, pixels.y) * (Mathf.PI / Screen.height);
            _velocity = turn / Mathf.Max(Time.deltaTime, 1e-3f);
            _draggedThisFrame = true;
            Turn(turn);
        }

        /// <summary>Move the camera closer by <paramref name="factor"/> (above 1) or further (below 1).</summary>
        public void Zoom(float factor) =>
            _zoom = Mathf.Clamp(_zoom * factor, _framedDistance / GlobeOrbit.MaxDistance, _framedDistance / GlobeOrbit.MinDistance);

        /// <summary>Stop the turning a drag left behind, when a new drag starts.</summary>
        public void StopTurning() => _velocity = Vector2.zero;

        /// <summary>Turn the camera to look at the globe along <paramref name="direction"/>, keeping its zoom.</summary>
        public void FocusOn(Vector3 direction)
        {
            SetDirection(direction);
            _velocity = Vector2.zero;
            ApplyPosition();
        }

        /// <summary>Put the camera back where the scene placed it, at the default zoom.</summary>
        public void ResetView()
        {
            _orbit.Azimuth = _initialAzimuth;
            _orbit.Polar   = _initialPolar;
            _zoom     = 1f;
            _velocity = Vector2.zero;
            ApplyPosition();
        }

        void LateUpdate()
        {
            // A drag turns the camera itself; after it, the camera keeps turning at the drag's speed, slowing down.
            float deltaTime = Time.deltaTime;
            if (!_draggedThisFrame)
            {
                Turn(_velocity * deltaTime);
                _velocity *= Mathf.Pow(_orbitDamping, deltaTime);
            }
            _draggedThisFrame = false;
            if (AutoRotate)
                _orbit.Turn(GlobeOrbit.AutoRotateSpeed * deltaTime, 0f);

            float ease = 1f - Mathf.Exp(-8f * deltaTime);
            _shownFrame = Rect.MinMaxRect(
                Mathf.Lerp(_shownFrame.xMin, Frame.xMin, ease), Mathf.Lerp(_shownFrame.yMin, Frame.yMin, ease),
                Mathf.Lerp(_shownFrame.xMax, Frame.xMax, ease), Mathf.Lerp(_shownFrame.yMax, Frame.yMax, ease));
            ApplyFrame();
        }

        void Turn(Vector2 radians) => _orbit.Turn(radians.x, radians.y);

        void SetDirection(Vector3 direction) => _orbit.FocusOn(new System.Numerics.Vector3(direction.x, direction.y, direction.z));

        /// <summary>
        /// Fit the globe into <see cref="_shownFrame"/>: find the distance that frames it there (<see cref="GlobeFraming"/>),
        /// and shift the projection so the globe's centre is the frame's.
        /// </summary>
        void ApplyFrame()
        {
            // The frame's narrower side, in screen heights.
            float frameSize = Mathf.Min(_shownFrame.width * _camera.aspect, _shownFrame.height);
            _framedDistance = GlobeFraming.ComputeFramedDistance(frameSize, 1f, _camera.fieldOfView);
            ApplyPosition();

            _camera.ResetProjectionMatrix();
            Matrix4x4 projection = _camera.projectionMatrix;
            projection.m02 = 1f - 2f * _shownFrame.center.x;
            projection.m12 = 1f - 2f * _shownFrame.center.y;
            _camera.projectionMatrix = projection;
        }

        void ApplyPosition()
        {
            float                   distance = Mathf.Clamp(_framedDistance / _zoom, GlobeOrbit.MinDistance, GlobeOrbit.MaxDistance);
            System.Numerics.Vector3 orbit    = _orbit.ComputeDirection();
            Vector3                 direction = new Vector3(orbit.X, orbit.Y, orbit.Z);
            transform.SetPositionAndRotation(direction * distance, Quaternion.LookRotation(-direction, Vector3.up));
        }
    }
}
