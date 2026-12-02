using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.UnityClient.Globe
{
    /// <summary>
    /// The player's hands on the globe, from the Globe action map of the controls asset: a drag turns the camera, the
    /// mouse wheel or a two-finger pinch zooms it, and a tap that barely moved picks the city under it
    /// (<see cref="CityTapped"/>). A press that starts on a control of the screens is left to the screens.
    /// </summary>
    public sealed class GlobeControls : MonoBehaviour
    {
        /// <summary>How far, in pixels, a press may move and still be a tap rather than a drag.</summary>
        const float TapSlop = 6f;

        [SerializeField] InputActionAsset _controls;
        [SerializeField] GlobeCamera      _camera;
        [SerializeField] GlobeRenderer    _renderer;
        /// <summary>How much a frame of mouse wheel scrolling zooms. Platforms scale the wheel's values differently, so only its direction counts.</summary>
        [SerializeField] float _wheelZoomPerNotch = 1.1f;

        InputAction _point;
        InputAction _press;
        InputAction _zoom;
        InputAction _secondTouchPosition;
        InputAction _secondTouchPress;

        bool    _pressing;
        bool    _dragging;
        Vector2 _pressStart;
        Vector2 _lastPoint;
        float   _lastPinchDistance;

        /// <summary>
        /// Decides whether a screen position, in pixels from the bottom left, is over one of the screens' controls, which
        /// a press there is for. Null when nothing is.
        /// </summary>
        public Func<Vector2, bool> IsOverControl { get; set; }

        /// <summary>Raised with the world city id when the player taps a city the globe lets them pick.</summary>
        public event Action<int> CityTapped;

        void OnEnable()
        {
            InputActionMap map = _controls.FindActionMap("Globe", throwIfNotFound: true);
            _point               = map.FindAction("Point", throwIfNotFound: true);
            _press               = map.FindAction("Press", throwIfNotFound: true);
            _zoom                = map.FindAction("Zoom", throwIfNotFound: true);
            _secondTouchPosition = map.FindAction("SecondTouchPosition", throwIfNotFound: true);
            _secondTouchPress    = map.FindAction("SecondTouchPress", throwIfNotFound: true);
            map.Enable();
        }

        void OnDisable() => _controls.FindActionMap("Globe")?.Disable();

        /// <summary>
        /// A tap at a screen position, in pixels from the bottom left: raise <see cref="CityTapped"/> for the city under it
        /// that the globe lets the player pick. Returns whether there was one.
        /// </summary>
        public bool TapAt(Vector2 screenPosition)
        {
            if (!_renderer.TryPickCity(screenPosition, out int cityId))
                return false;
            CityTapped?.Invoke(cityId);
            return true;
        }

        void Update()
        {
            Vector2 point = _point.ReadValue<Vector2>();

            if (_press.WasPressedThisFrame() && !(IsOverControl?.Invoke(point) ?? false))
            {
                _pressing   = true;
                _dragging   = false;
                _pressStart = point;
                _lastPoint  = point;
                _camera.StopTurning();
            }

            if (_pressing && _secondTouchPress.IsPressed())
            {
                // Two fingers: a pinch zooms, and the drag stops being a tap.
                _dragging = true;
                float distance = Vector2.Distance(point, _secondTouchPosition.ReadValue<Vector2>());
                if (_lastPinchDistance > 0 && distance > 0)
                    _camera.Zoom(distance / _lastPinchDistance);
                _lastPinchDistance = distance;
                _lastPoint = point;
            }
            else if (_pressing && _press.IsPressed())
            {
                _lastPinchDistance = 0;
                if (!_dragging && Vector2.Distance(point, _pressStart) > TapSlop)
                    _dragging = true;
                if (_dragging)
                    _camera.Orbit(point - _lastPoint);
                _lastPoint = point;
            }

            if (_pressing && _press.WasReleasedThisFrame())
            {
                _pressing          = false;
                _lastPinchDistance = 0;
                if (!_dragging)
                    TapAt(point);
            }

            float wheel = _zoom.ReadValue<float>();
            if (wheel != 0 && !(IsOverControl?.Invoke(point) ?? false))
                _camera.Zoom(wheel > 0 ? _wheelZoomPerNotch : 1f / _wheelZoomPerNotch);
        }
    }
}
