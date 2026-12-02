// TEST CODE. Not part of the game: see ClientTesting/README.md.

using Game.ClientCore;
using Game.ClientTesting;
using Game.UnityClient.Globe;
using Game.UnityClient.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.UIElements;

namespace Game.UnityClient.Testing
{
    /// <summary>
    /// Test code: this client as the autoplay scenarios of <c>ClientTesting/</c> play it, for the end-to-end tests
    /// (<c>WebClient.Tests/AutoplayTests.cs</c>). It does nothing unless the command line has
    /// <c>-megaton-autoplay</c> (<see cref="AutoplayOptions.TryParse"/>). With it, it plays the scenario, writes the
    /// run's lines to the log, and quits with exit code 0 when the scenario passed and 1 otherwise. Release builds
    /// ignore the command line.
    ///
    /// The scenarios are not here: this is only how they reach this client. A press goes to the button of the screens
    /// as a pointer's or a keyboard's does, and fails when the button is missing, hidden or disabled. A tap goes
    /// through <see cref="GlobeControls.TapAt"/>, where the globe draws the city.
    /// </summary>
    public sealed class AutoplayDriver : MonoBehaviour, IAutoplayClient
    {
        [SerializeField] ApplicationStateManager _app;
        [SerializeField] GameUi        _ui;
        [SerializeField] GlobeRenderer _renderer;
        [SerializeField] GlobeCamera   _camera;
        [SerializeField] GlobeControls _controls;

        /// <summary>How many frames may wait to be encoded and written before the scenario waits for them.</summary>
        const int MaxPendingWrites = 8;

        AutoplayOptions _options;
        VisualElement   _screens;

        /// <summary>
        /// Whether the screen shows a frame that <see cref="ShowReplayFrameAsync"/> asked for.
        /// <see cref="CaptureAsync"/> then saves it as a frame of the video.
        /// </summary>
        bool _showsReplayFrame;

        /// <summary>The frames of the video scenario that are being encoded and written off the main thread.</summary>
        readonly Queue<Task> _frameWrites = new Queue<Task>();

        void Awake()
        {
#if DEBUG
            _options = AutoplayRunner.ReadOptions(Environment.GetCommandLineArgs(), WriteLogLine, out bool isInvalid);
            if (isInvalid)
                Application.Quit(1);
#endif
            enabled = _options != null;

            // The video scenario sets the recording's frame itself, and lets the engine's clock run only for the one
            // frame it asks for (ShowReplayFrameAsync). Until its first frame, the recording and the clock stand still.
            if (_options != null && _options.Scenario == "video")
            {
                _app.Replay?.SetFrame(0);
                Time.timeScale = 0f;
            }
        }

        // Start, not Awake: the panel's root exists once the UIDocument is enabled.
        async void Start()
        {
            _screens = _ui.GetComponent<UIDocument>().rootVisualElement;
            bool passed = await AutoplayRunner.RunAsync(this, _options, () => Time.realtimeSinceStartupAsDouble);
            try
            {
                while (_frameWrites.Count > 0)
                    await _frameWrites.Dequeue();
            }
            catch (Exception ex)
            {
                WriteLogLine(AutoplayLog.FormatVerdict(false, $"a frame could not be saved: {ex.Message}"));
                passed = false;
            }
            Application.Quit(passed ? 0 : 1);
        }

        public Task<AutoplayState> ReadStateAsync() =>
            Task.FromResult(AutoplayStateReader.ReadState(_app.Matchmaking, _app.Presenter, _app.SessionLoop));

        public Task PressAsync(AutoplayButton button)
        {
            switch (button)
            {
                case AutoplayButton.Play:         Press("menu", "play"); break;
                case AutoplayButton.StartNow:     Press("finding-match", "start-now"); break;
                case AutoplayButton.LeaveQueue:   Press("finding-match", "leave-queue"); break;
                case AutoplayButton.ReturnToMenu: Press("round-over", "return"); break;
                case AutoplayButton.Reconnect:    Press("connection", "reconnect"); break;
                default: throw new ArgumentOutOfRangeException(nameof(button));
            }
            return Task.CompletedTask;
        }

        public Task PressWarheadAsync(int megatons)
        {
            Press("match-hud", $"tile-{AutoplayStateReader.FindWarhead(_app.Presenter.Hud, megatons)}");
            return Task.CompletedTask;
        }

        /// <summary>
        /// Press a button of one of the screens of <c>UI/Main.uxml</c> through its submit event, which is what a
        /// click and a keyboard's Enter both send it.
        /// </summary>
        void Press(string screenName, string buttonName)
        {
            Button button = _screens.Q(screenName)?.Q<Button>(buttonName);
            if (button == null)
                throw new AutoplayFailedException($"the {screenName} screen has no button '{buttonName}'");
            if (!GameUi.IsDisplayedInHierarchy(button) || button.resolvedStyle.visibility != Visibility.Visible)
                throw new AutoplayFailedException($"the button '{buttonName}' of the {screenName} screen is hidden");
            if (!button.enabledInHierarchy)
                throw new AutoplayFailedException($"the button '{buttonName}' of the {screenName} screen is disabled");
            using (NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled())
            {
                submit.target = button;
                button.SendEvent(submit);
            }
        }

        /// <summary>
        /// Turn the camera to the city, and tap it where it is on the screen a frame later. A city that stopped being
        /// a target in that frame, as when a missile destroyed it or the round ended, is not tapped, and the scenario's
        /// next read of the state decides what it does.
        /// </summary>
        public async Task TapCityAsync(int cityId)
        {
            _camera.FocusOn(_renderer.Cities[cityId].Normal);
            await Awaitable.NextFrameAsync();
            if (!IsTarget(cityId))
                return;

            Vector2? position = _renderer.GetCityScreenPosition(cityId);
            if (position == null)
                throw new AutoplayFailedException($"city {cityId} is not on the screen after turning the globe to it");
            if (_ui.IsOverControl(position.Value))
                throw new AutoplayFailedException($"a control of the screens covers city {cityId}");
            if (!_controls.TapAt(position.Value))
                throw new AutoplayFailedException($"tapping city {cityId} picked no city");
        }

        bool IsTarget(int cityId)
        {
            MatchPresenter presenter = _app.Presenter;
            if (presenter.Screen != ClientScreen.Match || presenter.Scene == null)
                return false;
            foreach (CityView city in presenter.Scene.Cities)
            {
                if (city.Id == cityId)
                    return city.Targetable;
            }
            return false;
        }

        /// <summary>Waits in real time, because the engine's clock stands still in the video scenario.</summary>
        public async Task WaitAsync(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end)
                await Awaitable.NextFrameAsync();
        }

        /// <summary>
        /// Save what the screen shows as the PNG file <paramref name="path"/>, in a client that renders. A frame
        /// of the video scenario is saved at 896x1792: a window of that size as it is, and a smaller window of the same
        /// 1:2 aspect, such as one of 448x896 that fits a landscape screen, at a whole multiple of its size. Its PNG is
        /// encoded and written off the main thread.
        /// </summary>
        public async Task CaptureAsync(string path)
        {
            if (Application.isBatchMode)
                return;

            // A screenshot has the frame once the frame has rendered. The engine's clock stands still between the video
            // scenario's frames, so this frame shows what the frame the scenario asked for showed.
            await Awaitable.EndOfFrameAsync();
            if (!_showsReplayFrame)
            {
                Texture2D screenshot = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(path, screenshot.EncodeToPNG());
                Destroy(screenshot);
                return;
            }

            int            superSize = Mathf.Max(1, Mathf.RoundToInt((float)VideoScenario.FrameHeight / Screen.height));
            Texture2D      frame     = ScreenCapture.CaptureScreenshotAsTexture(superSize);
            byte[]         pixels    = frame.GetRawTextureData();
            GraphicsFormat format    = frame.graphicsFormat;
            uint           width     = (uint)frame.width;
            uint           height    = (uint)frame.height;
            Destroy(frame);
            if (width != VideoScenario.FrameWidth || height != VideoScenario.FrameHeight)
                throw new AutoplayFailedException($"the frame is {width}x{height}, not {VideoScenario.FrameWidth}x{VideoScenario.FrameHeight}: start the player in a window of 448x896 or of 896x1792");

            _frameWrites.Enqueue(Task.Run(() => File.WriteAllBytes(path, ImageConversion.EncodeArrayToPNG(pixels, format, width, height))));
            while (_frameWrites.Count > MaxPendingWrites)
                await _frameWrites.Dequeue();
        }

        public Task<int> ReadReplayFrameCountAsync() =>
            Task.FromResult(ReplayPlayback.CountFramesWhenShown(_app.Replay, _app.Presenter));

        /// <summary>
        /// Shows the frame in the next engine frame, and returns after that frame has rendered. The engine's clock runs
        /// for that one frame only, by 1/60 s (<c>Time.captureFramerate</c>), so everything that moves by
        /// <see cref="Time.time"/> moves one frame of the video, however many engine frames pass until the next call.
        /// </summary>
        public async Task ShowReplayFrameAsync(int frame)
        {
            _app.Replay.SetFrame(frame);
            Time.timeScale = 1f;
            await Awaitable.NextFrameAsync();
            await Awaitable.EndOfFrameAsync();
            Time.timeScale = 0f;
            _showsReplayFrame = true;
        }

        // Without a stack trace, which a development player adds to every log line.
        public void WriteLogLine(string line) => Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, this, "{0}", line);
    }
}
