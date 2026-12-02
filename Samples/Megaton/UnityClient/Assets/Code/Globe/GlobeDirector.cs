using Game.ClientCore;
using Metaplay.Core;
using System;
using UnityEngine;

namespace Game.UnityClient.Globe
{
    /// <summary>
    /// Shows on the globe what the <see cref="MatchPresenter"/> decides: it gives the renderer each new scene, starts the
    /// renderer and the camera over between the menu and a match, lets the camera drift on the menu, and turns the
    /// player's taps on cities into launches. The renderer moves the missiles every frame by the presenter's clock. A
    /// recorded match (<see cref="ApplicationStateManager.Replay"/>) takes no taps or drags.
    /// </summary>
    public sealed class GlobeDirector : MonoBehaviour
    {
        [SerializeField] ApplicationStateManager _app;
        [SerializeField] GlobeRenderer           _renderer;
        [SerializeField] GlobeCamera             _camera;
        [SerializeField] GlobeControls           _controls;

        /// <summary>
        /// The direction to face the globe from at the start of a match instead of the player's own cities, or null to
        /// face them: where a development player's <c>-megaton-camera</c> says, or else where a recorded match says
        /// (<see cref="ReplayOptions.ComputeCameraDirection"/>).
        /// </summary>
        Vector3? _matchCameraDirection;

        void Awake() => _renderer.ReadCurrentTick = () => _app.Presenter.CurrentTickFractional;

        // Start, not Awake: the application state manager has loaded a recorded match in its Awake.
        void Start()
        {
            _controls.enabled = _app.Replay == null;

            string cameraSwitch = null;
#if DEBUG
            cameraSwitch = ReplayOptions.FindCameraSwitch(Environment.GetCommandLineArgs());
#endif
            System.Numerics.Vector3? direction = ReplayOptions.ComputeCameraDirection(cameraSwitch, _app.Replay, out string warning);
            if (warning != null)
                Debug.LogWarning($"[Megaton] {warning}");
            if (direction is System.Numerics.Vector3 facing)
                _matchCameraDirection = GlobeAsset.ConvertToUnitySpace(facing.X, facing.Y, facing.Z);
        }

        void OnEnable()  => _controls.CityTapped += OnCityTapped;
        void OnDisable() => _controls.CityTapped -= OnCityTapped;

        void Update()
        {
            MatchPresenter presenter = _app.Presenter;
            if (presenter.SceneStartsOver)
            {
                _renderer.ResetScene();
                _camera.ResetView();
                FocusOnHome(presenter);
            }
            if (presenter.SceneChanged)
                _renderer.SetScene(presenter.Scene);
            _camera.AutoRotate = !presenter.ShowsMatch;
        }

        /// <summary>
        /// Turn the camera to the player's own cities at the start of a match, or to <see cref="_matchCameraDirection"/>
        /// when it is set.
        /// </summary>
        void FocusOnHome(MatchPresenter presenter)
        {
            MatchHud         hud    = presenter.Hud;
            MatchGlobeLayout layout = presenter.Layout;
            if (layout == null || hud.Self == null)
                return;
            if (_matchCameraDirection is Vector3 direction)
            {
                _camera.FocusOn(direction);
                return;
            }
            Vector3 home = Vector3.zero;
            for (int cityIndex = 0; cityIndex < hud.Self.Cities.Count; cityIndex++)
                home += _renderer.Cities[layout.GetCityId(hud.SelfId, cityIndex)].Normal;
            _camera.FocusOn(home);
        }

        /// <summary>
        /// The player tapped a city. When the presenter launches at it, show the launch at once, before the server
        /// confirms it.
        /// </summary>
        void OnCityTapped(int worldCityId)
        {
            if (_app.Presenter.TryLaunchAt(worldCityId, MetaTime.Now, out MatchHudLaunch launch))
                _renderer.ShowLaunch(launch.FromCityId, launch.ToCityId);
        }
    }
}
